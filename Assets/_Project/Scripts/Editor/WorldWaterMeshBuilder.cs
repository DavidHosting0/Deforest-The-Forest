using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.World;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Bakes the low-poly water for the world: <c>WorldRiversWater</c> (Timber River, Moor Creek, Ash Creek incl. the
    /// W1/W3 lagoon bulges and the W2 stepped cascade, budget 4500 tris) and <c>WorldSwampPools</c> (budget 1000 tris).
    /// Vertex colours: R bank foam, G flow speed (near 1 on the cascade), B depth fade; UV0 holds the flow direction.
    /// Also creates the water/veil/bridge materials and the <c>WorldWaterAndCrossings</c> prefab with bridge sites and
    /// water spot anchors.
    /// </summary>
    public static class WorldWaterMeshBuilder
    {
        public const string Root = "Assets/_Project";
        public const string WorldPrefabFolder = Root + "/Prefabs/Environment/World";
        public const string MeshFolder = WorldPrefabFolder + "/Meshes";
        public const string MaterialFolder = Root + "/Materials";
        public const string RiverMeshPath = MeshFolder + "/WorldRiversWater.asset";
        public const string SwampMeshPath = MeshFolder + "/WorldSwampPools.asset";
        public const string PrefabPath = WorldPrefabFolder + "/WorldWaterAndCrossings.prefab";
        public const int RiverTriangleBudget = 4500;
        public const int SwampTriangleBudget = 1000;

        private const float RowStep = 8f;
        private const float CascadeRowStep = 3f;
        private const float TributaryEndStep = 2f;
        private const float EdgeOverhang = 0.12f;
        private const float ShoreInset = 1.4f;
        private const float RimClip = 640f;
        private const int CascadeSteps = 8;
        private const int SwampPoolSegments = 12;

        [MenuItem("Tools/Deforest/World/Build Water Meshes + Prefab")]
        public static void BuildAllMenu()
        {
            BuildAll();
        }

        public static GameObject BuildAll()
        {
            WorldBiomeMap.Configure(WorldBiomeConfigSO.Active.map);
            EnsureFolder(Root + "/Prefabs/Environment", "World");
            EnsureFolder(WorldPrefabFolder, "Meshes");

            Mesh rivers = SaveMesh(BuildRiverMesh(out int riverTris), RiverMeshPath);
            Mesh pools = SaveMesh(BuildSwampPoolMesh(out int poolTris), SwampMeshPath);
            if (riverTris > RiverTriangleBudget)
            {
                Debug.LogError("[WorldWaterMeshBuilder] River water has " + riverTris + " triangles (budget " + RiverTriangleBudget + ").");
            }

            if (poolTris > SwampTriangleBudget)
            {
                Debug.LogError("[WorldWaterMeshBuilder] Swamp pools have " + poolTris + " triangles (budget " + SwampTriangleBudget + ").");
            }

            Material riverMat = EnsureWaterMaterial("Mat_WorldRiverWater", false);
            Material swampMat = EnsureWaterMaterial("Mat_WorldSwampWater", true);
            Material veilMat = EnsureVeilMaterial();
            Material deckMat = EnsureStandardMaterial("Mat_BridgeWood", new Color(0.52f, 0.37f, 0.22f));
            Material railMat = EnsureStandardMaterial("Mat_BridgeRail", new Color(0.36f, 0.25f, 0.15f));
            Material dockMat = EnsureStandardMaterial("Mat_DockWood", new Color(0.45f, 0.32f, 0.2f));

            GameObject root = new GameObject("WorldWaterAndCrossings");
            try
            {
                AddMeshChild(root.transform, "WorldRiversWater", rivers, riverMat);
                AddMeshChild(root.transform, "WorldSwampPools", pools, swampMat);

                GameObject sites = new GameObject("BridgeSites");
                sites.transform.SetParent(root.transform, false);
                RiverBridgeSite.CreateAll(sites.transform, deckMat, railMat);

                GameObject spots = new GameObject("WaterSpots");
                spots.transform.SetParent(root.transform, false);
                WaterSpotAnchor.CreateAll(spots.transform, dockMat);

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[WorldWaterMeshBuilder] Water baked: rivers " + riverTris + " tris, swamp pools " + poolTris
                          + " tris. Prefab: " + PrefabPath + ". Veil material: " + AssetDatabase.GetAssetPath(veilMat));
                return prefab;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // ---------------------------------------------------------------- rivers

        public static Mesh BuildRiverMesh(out int triangleCount)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Color> colors = new List<Color>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            IReadOnlyList<RiverInfo> rivers = WorldBiomeMap.Rivers;
            WorldBiomeParams p = WorldBiomeConfigSO.Active.map;
            WaterSpotInfo cascade = null;
            for (int i = 0; i < WorldBiomeMap.WaterSpots.Count; i++)
            {
                if (WorldBiomeMap.WaterSpots[i].HeadDrop > 0.5f)
                {
                    cascade = WorldBiomeMap.WaterSpots[i];
                }
            }

            for (int r = 0; r < rivers.Count; r++)
            {
                RiverInfo river = rivers[r];
                float cascadeArc = -1f;
                if (cascade != null && cascade.RiverIndex == river.Index)
                {
                    cascadeArc = NearestArc(river, cascade.Position);
                }

                List<float> arcs = BuildArcList(river, cascadeArc, p.cascadeHalfLength);
                int previousRow = -1;
                for (int i = 0; i < arcs.Count; i++)
                {
                    float arc = arcs[i];
                    WorldBiomeMap.SampleRiverAt(river, arc, out Vector2 pos, out Vector2 tangent, out float halfWidth,
                        out float surfaceY, out float flow, out _);

                    bool clipped = Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.y)) > RimClip;
                    if (!clipped && river.Index > 0)
                    {
                        clipped = WorldBiomeMap.SampleRiverSignedDist(0, pos.x, pos.y) < 0.25f;
                    }

                    if (clipped)
                    {
                        previousRow = -1;
                        continue;
                    }

                    float cascadeWeight = 0f;
                    if (cascadeArc >= 0f)
                    {
                        cascadeWeight = 1f - Mathf.Clamp01((Mathf.Abs(arc - cascadeArc) - 4f) / Mathf.Max(1f, p.cascadeHalfLength - 4f));
                        if (cascadeWeight > 0f)
                        {
                            float stepH = (p.upperShelfWaterY - WorldBiomeMap.WaterY) / CascadeSteps;
                            surfaceY = WorldBiomeMap.WaterY + Mathf.Floor((surfaceY - WorldBiomeMap.WaterY) / stepH) * stepH;
                        }
                    }

                    int row = AddRow(verts, colors, uvs, pos, tangent, halfWidth, surfaceY, Mathf.Clamp01(flow), cascadeWeight, river.WaterDepth);
                    if (previousRow >= 0)
                    {
                        ConnectRows(tris, previousRow, row);
                    }

                    previousRow = row;
                }
            }

            Mesh mesh = BuildMesh("WorldRiversWater", verts, colors, uvs, tris);
            triangleCount = tris.Count / 3;
            return mesh;
        }

        private static List<float> BuildArcList(RiverInfo river, float cascadeArc, float cascadeHalf)
        {
            SortedSet<float> set = new SortedSet<float>();
            for (float a = 0f; a < river.Length; a += RowStep)
            {
                if (cascadeArc >= 0f && Mathf.Abs(a - cascadeArc) < cascadeHalf)
                {
                    continue;
                }

                if (river.Index > 0 && a > river.Length - 28f)
                {
                    continue;
                }

                set.Add(a);
            }

            if (cascadeArc >= 0f)
            {
                for (float a = cascadeArc - cascadeHalf; a <= cascadeArc + cascadeHalf + 0.01f; a += CascadeRowStep)
                {
                    set.Add(Mathf.Clamp(a, 0f, river.Length));
                }
            }

            if (river.Index > 0)
            {
                for (float a = Mathf.Max(0f, river.Length - 28f); a < river.Length; a += TributaryEndStep)
                {
                    set.Add(a);
                }
            }

            set.Add(river.Length);
            return new List<float>(set);
        }

        /// <summary>Five vertices across: outer bank edge, shore inset, centre, shore inset, outer bank edge.</summary>
        private static int AddRow(List<Vector3> verts, List<Color> colors, List<Vector2> uvs, Vector2 pos, Vector2 tangent,
            float halfWidth, float surfaceY, float flow, float cascadeWeight, float nominalDepth)
        {
            int start = verts.Count;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            float outer = halfWidth + EdgeOverhang;
            float inner = Mathf.Max(halfWidth * 0.4f, halfWidth - ShoreInset);
            float[] offsets = { -outer, -inner, 0f, inner, outer };
            float[] foam = { 1f, 0f, 0f, 0f, 1f };
            float g = Mathf.Lerp(flow, 1f, Mathf.Sqrt(Mathf.Clamp01(cascadeWeight)));
            for (int i = 0; i < 5; i++)
            {
                Vector2 xz = pos + normal * offsets[i];
                float depth = WorldBiomeMap.SampleWaterDepth(xz.x, xz.y);
                float b = Mathf.Clamp01(depth / Mathf.Max(0.5f, nominalDepth));
                if (i == 0 || i == 4)
                {
                    b = Mathf.Min(b, 0.08f);
                }

                verts.Add(new Vector3(xz.x, surfaceY, xz.y));
                colors.Add(new Color(foam[i], g, b, 1f));
                uvs.Add(tangent);
            }

            return start;
        }

        private static void ConnectRows(List<int> tris, int a, int b)
        {
            for (int i = 0; i < 4; i++)
            {
                int a0 = a + i;
                int a1 = a + i + 1;
                int b0 = b + i;
                int b1 = b + i + 1;
                tris.Add(a0); tris.Add(b0); tris.Add(a1);
                tris.Add(a1); tris.Add(b0); tris.Add(b1);
            }
        }

        private static float NearestArc(RiverInfo river, Vector2 pos)
        {
            float best = float.MaxValue;
            float arc = 0f;
            for (int i = 0; i < river.Count; i++)
            {
                float d = (river.Points[i] - pos).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    arc = river.Arc[i];
                }
            }

            return arc;
        }

        // ---------------------------------------------------------------- swamp pools

        public static Mesh BuildSwampPoolMesh(out int triangleCount)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Color> colors = new List<Color>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            IReadOnlyList<SwampPoolInfo> pools = WorldBiomeMap.SwampPools;
            for (int i = 0; i < pools.Count; i++)
            {
                SwampPoolInfo pool = pools[i];
                int center = verts.Count;
                verts.Add(new Vector3(pool.Center.x, WorldBiomeMap.WaterY, pool.Center.y));
                colors.Add(new Color(0f, 0.12f, 0.9f, 1f));
                uvs.Add(new Vector2(1f, 0f));

                for (int s = 0; s < SwampPoolSegments; s++)
                {
                    float angle = s / (float)SwampPoolSegments * Mathf.PI * 2f;
                    float wobble = 0.9f + 0.18f * (WorldBiomeMap.Fbm(pool.Center.x + s * 3.1f, pool.Center.y - s * 2.3f, 0.11f, 2, 91f + i) - 0.5f) * 2f;
                    float radius = Mathf.Max(1.5f, pool.Radius * wobble);
                    verts.Add(new Vector3(pool.Center.x + Mathf.Cos(angle) * radius, WorldBiomeMap.WaterY, pool.Center.y + Mathf.Sin(angle) * radius));
                    colors.Add(new Color(1f, 0.12f, 0.05f, 1f));
                    uvs.Add(new Vector2(Mathf.Cos(angle + 1.57f), Mathf.Sin(angle + 1.57f)));
                }

                for (int s = 0; s < SwampPoolSegments; s++)
                {
                    int a = center + 1 + s;
                    int b = center + 1 + (s + 1) % SwampPoolSegments;
                    tris.Add(center); tris.Add(b); tris.Add(a);
                }
            }

            Mesh mesh = BuildMesh("WorldSwampPools", verts, colors, uvs, tris);
            triangleCount = tris.Count / 3;
            return mesh;
        }

        // ---------------------------------------------------------------- assets

        private static Mesh BuildMesh(string name, List<Vector3> verts, List<Color> colors, List<Vector2> uvs, List<int> tris)
        {
            Mesh mesh = new Mesh { name = name, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            Vector3[] normals = new Vector3[verts.Count];
            for (int i = 0; i < normals.Length; i++)
            {
                normals[i] = Vector3.up;
            }

            mesh.normals = normals;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void AddMeshChild(Transform parent, string name, Mesh mesh, Material material)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private static Material EnsureWaterMaterial(string name, bool swamp)
        {
            Shader shader = Shader.Find("Deforest/StylizedLowPolyWater");
            Material mat = LoadOrCreateMaterial(name, shader);
            if (mat.HasProperty("_SwampMode"))
            {
                mat.SetFloat("_SwampMode", swamp ? 1f : 0f);
            }

            if (swamp && mat.HasProperty("_MinAlpha"))
            {
                mat.SetFloat("_MinAlpha", 0.7f);
                mat.SetFloat("_MaxAlpha", 0.94f);
                mat.SetFloat("_WaveAmplitude", 0.03f);
            }

            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureVeilMaterial()
        {
            Material mat = LoadOrCreateMaterial("Mat_FogOfWarVeil", Shader.Find("Deforest/FogOfWarOverlay"));
            mat.renderQueue = (int)RenderQueue.Transparent + 10;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureStandardMaterial(string name, Color color)
        {
            Shader shader = Shader.Find("Standard");
            Material mat = LoadOrCreateMaterial(name, shader);
            mat.color = color;
            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", 0.05f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material LoadOrCreateMaterial(string name, Shader shader)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                if (shader == null)
                {
                    throw new InvalidOperationException("[WorldWaterMeshBuilder] Missing shader for " + name + "; import the shaders first.");
                }

                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }

            return mat;
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
