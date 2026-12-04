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
        private const int FarTrunkSides = 5;

        public static Mesh BuildFarImpostor(string name, Vector3[] verts, Vector2[] uvs, int[] tris, IList<Prism> trunk, float trunkTopY, bool conifer)
        {
            int triCount = tris.Length / 3;
            Vector3[] center = new Vector3[triCount];
            Vector3[] normal = new Vector3[triCount];
            Vector2[] uv = new Vector2[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int i0 = tris[t * 3];
                int i1 = tris[t * 3 + 1];
                int i2 = tris[t * 3 + 2];
                center[t] = (verts[i0] + verts[i1] + verts[i2]) / 3f;
                normal[t] = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]).normalized;
                uv[t] = uvs != null && uvs.Length == verts.Length ? (uvs[i0] + uvs[i1] + uvs[i2]) / 3f : Vector2.zero;
            }

            List<Vector3> outPos = new List<Vector3>(120);
            List<Vector3> outNormal = new List<Vector3>(120);
            List<Vector2> outUv = new List<Vector2>(120);

            float thresholdY = trunkTopY * 0.72f;
            var trunkCenters = new List<Vector3>();
            var trunkNormals = new List<Vector3>();
            var trunkUvs = new List<Vector2>();
            var canopyCenters = new List<Vector3>();
            var canopyNormals = new List<Vector3>();
            var canopyUvs = new List<Vector2>();

            for (int t = 0; t < triCount; t++)
            {
                if (center[t].y <= trunkTopY)
                {
                    trunkCenters.Add(center[t]);
                    trunkNormals.Add(normal[t]);
                    trunkUvs.Add(uv[t]);
                }

                if (center[t].y >= thresholdY)
                {
                    canopyCenters.Add(center[t]);
                    canopyNormals.Add(normal[t]);
                    canopyUvs.Add(uv[t]);
                }
            }

            Vector3[] tC = trunkCenters.Count > 0 ? trunkCenters.ToArray() : center;
            Vector3[] tN = trunkNormals.Count > 0 ? trunkNormals.ToArray() : normal;
            Vector2[] tU = trunkUvs.Count > 0 ? trunkUvs.ToArray() : uv;
            Vector3[] cC = canopyCenters.Count > 0 ? canopyCenters.ToArray() : center;
            Vector3[] cN = canopyNormals.Count > 0 ? canopyNormals.ToArray() : normal;
            Vector2[] cU = canopyUvs.Count > 0 ? canopyUvs.ToArray() : uv;

            // 1) Simplified 5-sided tapered trunk from base up into lower canopy.
            if (trunk != null && trunk.Count > 0)
            {
                Vector3 baseA = trunk[0].A;
                Vector3 topB = trunk[trunk.Count - 1].B;
                float rBase = Mathf.Max(0.14f, trunk[0].Radius);
                float rTop = Mathf.Max(0.10f, trunk[trunk.Count - 1].Radius * 0.75f);
                Vector3 axis = topB - baseA;
                if (axis.sqrMagnitude > 1e-6f)
                {
                    axis.Normalize();
                    Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                    Vector3 v = Vector3.Cross(axis, u);
                    for (int i = 0; i < FarTrunkSides; i++)
                    {
                        float a0 = i / (float)FarTrunkSides * Mathf.PI * 2f;
                        float a1 = (i + 1) / (float)FarTrunkSides * Mathf.PI * 2f;
                        Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                        Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                        Vector3 a0p = baseA + d0 * rBase;
                        Vector3 a1p = baseA + d1 * rBase;
                        Vector3 b0p = topB + d0 * rTop;
                        Vector3 b1p = topB + d1 * rTop;
                        Vector3 outward = (d0 + d1).normalized;
                        AddTriangle(a0p, b0p, b1p, tC, tN, tU, outPos, outNormal, outUv, outward);
                        AddTriangle(a0p, b1p, a1p, tC, tN, tU, outPos, outNormal, outUv, outward);
                    }
                }
            }

            // 2) Single low-poly canopy blob (20-tri icosphere) fitted to canopy bounds and palette-sampled per face.
            Bounds canopy = new Bounds();
            bool hasCanopy = false;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].y < thresholdY)
                {
                    continue;
                }

                if (!hasCanopy)
                {
                    canopy = new Bounds(verts[i], Vector3.zero);
                    hasCanopy = true;
                }
                else
                {
                    canopy.Encapsulate(verts[i]);
                }
            }

            if (!hasCanopy)
            {
                canopy = new Bounds(verts[0], Vector3.zero);
                for (int i = 1; i < verts.Length; i++)
                {
                    canopy.Encapsulate(verts[i]);
                }
            }

            Vector3 cCenter = canopy.center;
            Vector3 cExtents = Vector3.Max(canopy.extents * 0.94f, new Vector3(0.5f, 0.5f, 0.5f));

            float phi = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] icoVerts =
            {
                new Vector3(-1f,  phi, 0f).normalized,
                new Vector3( 1f,  phi, 0f).normalized,
                new Vector3(-1f, -phi, 0f).normalized,
                new Vector3( 1f, -phi, 0f).normalized,
                new Vector3(0f, -1f,  phi).normalized,
                new Vector3(0f,  1f,  phi).normalized,
                new Vector3(0f, -1f, -phi).normalized,
                new Vector3(0f,  1f, -phi).normalized,
                new Vector3( phi, 0f, -1f).normalized,
                new Vector3( phi, 0f,  1f).normalized,
                new Vector3(-phi, 0f, -1f).normalized,
                new Vector3(-phi, 0f,  1f).normalized
            };

            for (int i = 0; i < icoVerts.Length; i++)
            {
                Vector3 p = icoVerts[i];
                if (conifer && p.y > 0f)
                {
                    float taper = 1f - 0.45f * p.y;
                    p.x *= taper;
                    p.z *= taper;
                }

                icoVerts[i] = cCenter + Vector3.Scale(p, cExtents);
            }

            int[] icoTris =
            {
                0, 11, 5,   0, 5, 1,    0, 1, 7,    0, 7, 10,   0, 10, 11,
                1, 5, 9,    5, 11, 4,   11, 10, 2,  10, 7, 6,   7, 1, 8,
                3, 9, 4,    3, 4, 2,    3, 2, 6,    3, 6, 8,    3, 8, 9,
                4, 9, 5,    2, 4, 11,   6, 2, 10,   8, 6, 7,    9, 8, 1
            };

            for (int t = 0; t < icoTris.Length; t += 3)
            {
                Vector3 a = icoVerts[icoTris[t]];
                Vector3 b = icoVerts[icoTris[t + 1]];
                Vector3 c = icoVerts[icoTris[t + 2]];
                Vector3 outward = ((a + b + c) / 3f - cCenter).normalized;
                AddTriangle(a, b, c, cC, cN, cU, outPos, outNormal, outUv, outward);
            }

            Mesh mesh = new Mesh { name = name };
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
