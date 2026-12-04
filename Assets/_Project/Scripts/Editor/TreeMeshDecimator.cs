using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Builds distance LOD meshes for the Tripo trees by vertex clustering. Tripo textures are flat colour
    /// islands, so each output triangle simply samples the UV of the nearest source triangle (flat shaded).
    /// Trunk prisms are always added so a decimated canopy never hides the trunk.
    /// </summary>
    internal static class TreeMeshDecimator
    {
        public struct Prism
        {
            public Vector3 A;
            public Vector3 B;
            public float Radius;
        }

        private const int PrismSides = 8;

        public static Mesh Build(string name, Vector3[] verts, Vector2[] uvs, int[] tris, int targetTris, IList<Prism> trunk)
        {
            int triCount = tris.Length / 3;
            Vector3[] center = new Vector3[triCount];
            Vector3[] normal = new Vector3[triCount];
            Vector2[] uv = new Vector2[triCount];
            Bounds bounds = new Bounds(verts[0], Vector3.zero);
            for (int i = 0; i < verts.Length; i++)
            {
                bounds.Encapsulate(verts[i]);
            }

            for (int t = 0; t < triCount; t++)
            {
                int i0 = tris[t * 3];
                int i1 = tris[t * 3 + 1];
                int i2 = tris[t * 3 + 2];
                center[t] = (verts[i0] + verts[i1] + verts[i2]) / 3f;
                normal[t] = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]).normalized;
                uv[t] = uvs != null && uvs.Length == verts.Length ? (uvs[i0] + uvs[i1] + uvs[i2]) / 3f : Vector2.zero;
            }

            int prismTris = trunk != null ? trunk.Count * PrismSides * 2 : 0;
            int clusterTarget = Mathf.Max(24, targetTris - prismTris);
            float extent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            float lo = extent * 0.004f;
            float hi = extent * 0.6f;
            for (int iter = 0; iter < 24; iter++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Cluster(verts, tris, bounds.min, mid, out _, out _, out List<int[]> kept) && kept.Count > clusterTarget)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            Cluster(verts, tris, bounds.min, hi, out int[] vertexCluster, out List<Vector3> clusterPos, out List<int[]> triangles);

            List<Vector3> outPos = new List<Vector3>(triangles.Count * 3 + prismTris * 3);
            List<Vector3> outNormal = new List<Vector3>(outPos.Capacity);
            List<Vector2> outUv = new List<Vector2>(outPos.Capacity);

            for (int i = 0; i < triangles.Count; i++)
            {
                Vector3 a = clusterPos[triangles[i][0]];
                Vector3 b = clusterPos[triangles[i][1]];
                Vector3 c = clusterPos[triangles[i][2]];
                AddTriangle(a, b, c, center, normal, uv, outPos, outNormal, outUv, null);
            }

            if (trunk != null)
            {
                for (int s = 0; s < trunk.Count; s++)
                {
                    AddPrism(trunk[s], center, normal, uv, outPos, outNormal, outUv);
                }
            }

            Mesh mesh = new Mesh { name = name };
            if (outPos.Count > 65000)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }

            int[] indices = new int[outPos.Count];
            for (int i = 0; i < indices.Length; i++)
            {
                indices[i] = i;
            }

            mesh.SetVertices(outPos);
            mesh.SetNormals(outNormal);
            mesh.SetUVs(0, outUv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static bool Cluster(Vector3[] verts, int[] tris, Vector3 origin, float cell, out int[] vertexCluster, out List<Vector3> clusterPos, out List<int[]> kept)
        {
            Dictionary<long, int> ids = new Dictionary<long, int>(verts.Length);
            vertexCluster = new int[verts.Length];
            List<Vector3> sums = new List<Vector3>();
            List<int> counts = new List<int>();
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 p = verts[i] - origin;
                long key = (long)Mathf.FloorToInt(p.x / cell)
                           | ((long)Mathf.FloorToInt(p.y / cell) << 21)
                           | ((long)Mathf.FloorToInt(p.z / cell) << 42);
                if (!ids.TryGetValue(key, out int id))
                {
                    id = sums.Count;
                    ids[key] = id;
                    sums.Add(Vector3.zero);
                    counts.Add(0);
                }

                vertexCluster[i] = id;
                sums[id] += verts[i];
                counts[id]++;
            }

            clusterPos = new List<Vector3>(sums.Count);
            for (int i = 0; i < sums.Count; i++)
            {
                clusterPos.Add(sums[i] / counts[i]);
            }

            HashSet<long> seen = new HashSet<long>();
            kept = new List<int[]>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = vertexCluster[tris[t]];
                int b = vertexCluster[tris[t + 1]];
                int c = vertexCluster[tris[t + 2]];
                if (a == b || b == c || a == c)
                {
                    continue;
                }

                int lowId = Mathf.Min(a, Mathf.Min(b, c));
                int highId = Mathf.Max(a, Mathf.Max(b, c));
                int midId = a + b + c - lowId - highId;
                long sorted = lowId | ((long)midId << 21) | ((long)highId << 42);
                if (seen.Add(sorted))
                {
                    kept.Add(new[] { a, b, c });
                }
            }

            return true;
        }

        private static void AddPrism(Prism prism, Vector3[] center, Vector3[] normal, Vector2[] uv, List<Vector3> pos, List<Vector3> nrm, List<Vector2> uvOut)
        {
            Vector3 axis = prism.B - prism.A;
            if (axis.sqrMagnitude < 1e-6f)
            {
                return;
            }

            axis.Normalize();
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            for (int i = 0; i < PrismSides; i++)
            {
                float a0 = i / (float)PrismSides * Mathf.PI * 2f;
                float a1 = (i + 1) / (float)PrismSides * Mathf.PI * 2f;
                Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                Vector3 a0p = prism.A + d0 * prism.Radius;
                Vector3 a1p = prism.A + d1 * prism.Radius;
                Vector3 b0p = prism.B + d0 * prism.Radius;
                Vector3 b1p = prism.B + d1 * prism.Radius;
                Vector3 outward = (d0 + d1).normalized;
                AddTriangle(a0p, b0p, b1p, center, normal, uv, pos, nrm, uvOut, outward);
                AddTriangle(a0p, b1p, a1p, center, normal, uv, pos, nrm, uvOut, outward);
            }
        }

        private static void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3[] center, Vector3[] normal, Vector2[] uv, List<Vector3> pos, List<Vector3> nrm, List<Vector2> uvOut, Vector3? forcedOutward)
        {
            Vector3 face = Vector3.Cross(b - a, c - a);
            if (face.sqrMagnitude < 1e-10f)
            {
                return;
            }

            face.Normalize();
            Vector3 centroid = (a + b + c) / 3f;
            int nearest = 0;
            float best = float.MaxValue;
            for (int i = 0; i < center.Length; i++)
            {
                float d = (center[i] - centroid).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = i;
                }
            }

            float reference = forcedOutward.HasValue ? Vector3.Dot(face, forcedOutward.Value) : Vector3.Dot(face, normal[nearest]);
            if (reference < 0f)
            {
                Vector3 swap = b;
                b = c;
                c = swap;
                face = -face;
            }

            pos.Add(a);
            pos.Add(b);
            pos.Add(c);
            nrm.Add(face);
            nrm.Add(face);
            nrm.Add(face);
            Vector2 sample = uv[nearest];
            uvOut.Add(sample);
            uvOut.Add(sample);
            uvOut.Add(sample);
        }
    }
}
