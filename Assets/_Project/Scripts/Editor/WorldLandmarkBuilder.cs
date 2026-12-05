#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Spawns Blender-designed landmarks (lookout towers, ruined watchtower, cabins, bridges, cairns)
    /// from <c>world_landmarks.json</c> as real scene geometry for the 6144 m open world.
    /// </summary>
    public static class WorldLandmarkBuilder
    {
        public const string RootName = "WorldOpenLandmarks";
        public const string PrefabFolder = "Assets/_Project/Prefabs/Environment/World";
        public const string PrefabPath = PrefabFolder + "/WorldOpenLandmarks.prefab";
        public const string MaterialFolder = "Assets/_Project/Materials/Environment/Landmarks";

        [Serializable]
        private class LandmarkFile
        {
            public LandmarkDto[] landmarks;
        }

        [Serializable]
        public class LandmarkDto
        {
            public string id;
            public string type;
            public string name;
            public string variant;
            public float x;
            public float z;
            public float ground_y_m;
            public float height_offset_m;
            public float yaw_deg;
            public float model_height_m;
            public float footprint_m;
            public float deck_length_m;
            public float span_m;
        }

        private struct MeshBuild
        {
            public List<Vector3> Verts;
            public List<int> Tris;
            public List<Color> Colors;
        }

        [MenuItem("Tools/Deforest/World/Build Open-World Landmarks Prefab")]
        public static void BuildAllMenu()
        {
            BuildPrefab();
        }

        public static GameObject BuildPrefab()
        {
            EnsureFolder("Assets/_Project/Prefabs/Environment", "World");
            EnsureFolder("Assets/_Project/Materials/Environment", "Landmarks");

            LandmarkDto[] landmarks = LoadLandmarks();
            if (landmarks == null || landmarks.Length == 0)
            {
                throw new InvalidOperationException("[WorldLandmarkBuilder] No landmarks found in world_landmarks.json");
            }

            Material wood = EnsureUnlit("Mat_LandmarkWood", new Color(0.45f, 0.30f, 0.16f));
            Material woodDark = EnsureUnlit("Mat_LandmarkWoodDark", new Color(0.28f, 0.18f, 0.10f));
            Material roof = EnsureUnlit("Mat_LandmarkRoof", new Color(0.55f, 0.22f, 0.14f));
            Material stone = EnsureUnlit("Mat_LandmarkStone", new Color(0.50f, 0.49f, 0.48f));
            Material stoneDark = EnsureUnlit("Mat_LandmarkStoneDark", new Color(0.34f, 0.34f, 0.35f));

            GameObject root = new GameObject(RootName);
            try
            {
                for (int i = 0; i < landmarks.Length; i++)
                {
                    LandmarkDto lm = landmarks[i];
                    GameObject go = BuildLandmarkObject(lm, wood, woodDark, roof, stone, stoneDark);
                    go.name = $"Landmark_{lm.id}_{lm.type}";
                    go.transform.SetParent(root.transform, false);
                    float y = lm.ground_y_m + lm.height_offset_m;
                    go.transform.position = new Vector3(lm.x, y, lm.z);
                    go.transform.rotation = Quaternion.Euler(0f, lm.yaw_deg, 0f);
                }

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[WorldLandmarkBuilder] Saved {landmarks.Length} landmarks → {PrefabPath}");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static GameObject SpawnInActiveScene()
        {
            GameObject existing = GameObject.Find(RootName);
            if (existing != null)
            {
                Object.DestroyImmediate(existing);
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                prefab = BuildPrefab();
            }
            else
            {
                // Rebuild so geometry always matches current JSON.
                prefab = BuildPrefab();
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = RootName;
            return instance;
        }

        public static LandmarkDto[] LoadLandmarks()
        {
            string json = null;
            TextAsset ta = Resources.Load<TextAsset>("Terrain/world_landmarks");
            if (ta != null && !string.IsNullOrEmpty(ta.text))
            {
                json = ta.text;
            }
            else if (File.Exists(BlenderOpenWorldTerrainBuilder.LandmarksAssetPath))
            {
                json = File.ReadAllText(BlenderOpenWorldTerrainBuilder.LandmarksAssetPath);
            }
            else if (File.Exists(BlenderOpenWorldTerrainBuilder.LandmarksExportPath))
            {
                json = File.ReadAllText(BlenderOpenWorldTerrainBuilder.LandmarksExportPath);
            }

            if (string.IsNullOrEmpty(json))
            {
                return Array.Empty<LandmarkDto>();
            }

            LandmarkFile file = JsonUtility.FromJson<LandmarkFile>(json);
            return file != null && file.landmarks != null ? file.landmarks : Array.Empty<LandmarkDto>();
        }

        public static int CountLookoutAndRuined(LandmarkDto[] landmarks)
        {
            int n = 0;
            if (landmarks == null)
            {
                return 0;
            }

            for (int i = 0; i < landmarks.Length; i++)
            {
                string t = landmarks[i].type;
                if (t == "lookout_tower" || t == "ruined_watchtower")
                {
                    n++;
                }
            }

            return n;
        }

        private static GameObject BuildLandmarkObject(
            LandmarkDto lm,
            Material wood,
            Material woodDark,
            Material roof,
            Material stone,
            Material stoneDark)
        {
            GameObject go = new GameObject(lm.id);
            Mesh mesh;
            Material mat;

            switch (lm.type)
            {
                case "lookout_tower":
                    mesh = BuildLookoutTowerMesh(lm.model_height_m > 1f ? lm.model_height_m : 14f);
                    mat = wood;
                    break;
                case "ruined_watchtower":
                    mesh = BuildRuinedWatchtowerMesh();
                    mat = stone;
                    break;
                case "hunter_cabin":
                    mesh = BuildCabinMesh();
                    mat = woodDark;
                    break;
                case "wooden_footbridge":
                    mesh = BuildFootbridgeMesh(lm.deck_length_m > 1f ? lm.deck_length_m : 12f);
                    mat = wood;
                    break;
                case "stone_bridge":
                    mesh = BuildStoneBridgeMesh(lm.span_m > 1f ? lm.span_m : 10f);
                    mat = stone;
                    break;
                case "charcoal_kiln_shed":
                    mesh = BuildKilnMesh();
                    mat = woodDark;
                    break;
                default:
                    mesh = BuildCairnMesh();
                    mat = stoneDark;
                    break;
            }

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            MeshCollider col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            return go;
        }

        private static Mesh BuildLookoutTowerMesh(float height)
        {
            MeshBuild mb = NewMesh();
            float baseW = 5.6f;
            float topW = 3.6f;
            float platformZ = Mathf.Max(6f, height - 3.4f);
            Vector2[] corners = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };

            for (int i = 0; i < 4; i++)
            {
                Vector2 c = corners[i];
                float x0 = c.x * baseW * 0.5f;
                float z0 = c.y * baseW * 0.5f;
                float x1 = c.x * topW * 0.5f;
                float z1 = c.y * topW * 0.5f;
                AddBox(mb, new Vector3((x0 + x1) * 0.5f, platformZ * 0.5f, (z0 + z1) * 0.5f),
                    new Vector3(0.4f, platformZ, 0.4f), new Color(0.45f, 0.30f, 0.16f));
                AddBox(mb, new Vector3(x1, platformZ + 1.2f, z1), new Vector3(0.3f, 2.4f, 0.3f), new Color(0.40f, 0.26f, 0.14f));
            }

            float[] levels = { platformZ * 0.34f, platformZ * 0.67f, platformZ };
            for (int li = 0; li < levels.Length; li++)
            {
                float y = levels[li];
                float w = Mathf.Lerp(baseW, topW, y / platformZ);
                AddBox(mb, new Vector3(0f, y, 0f), new Vector3(w, 0.24f, w), new Color(0.28f, 0.18f, 0.10f));
            }

            AddBox(mb, new Vector3(0f, platformZ, 0f), new Vector3(4.7f, 0.32f, 4.7f), new Color(0.55f, 0.38f, 0.20f));
            AddBox(mb, new Vector3(0f, platformZ + 1.05f, -2.3f), new Vector3(4.6f, 1.1f, 0.12f), new Color(0.40f, 0.26f, 0.14f));
            AddBox(mb, new Vector3(0f, platformZ + 1.05f, 2.3f), new Vector3(4.6f, 1.1f, 0.12f), new Color(0.40f, 0.26f, 0.14f));
            AddBox(mb, new Vector3(-2.3f, platformZ + 1.05f, 0f), new Vector3(0.12f, 1.1f, 4.6f), new Color(0.40f, 0.26f, 0.14f));
            AddBox(mb, new Vector3(2.3f, platformZ + 1.05f, 0f), new Vector3(0.12f, 1.1f, 4.6f), new Color(0.40f, 0.26f, 0.14f));

            float roofY = platformZ + 2.4f;
            AddPyramid(mb, new Vector3(0f, roofY, 0f), 3.7f, Mathf.Max(1.2f, height - roofY), new Color(0.55f, 0.22f, 0.14f));
            return ToMesh(mb, "LookoutTower");
        }

        private static Mesh BuildRuinedWatchtowerMesh()
        {
            MeshBuild mb = NewMesh();
            const int n = 10;
            const float r = 3.4f;
            const float t = 1.0f;
            float[] hv = { 9.6f, 8.7f, 7.4f, 5.6f, 4.0f, 3.2f, 4.4f, 6.8f, 8.4f, 9.2f };
            for (int k = 0; k < n; k++)
            {
                float a0 = (Mathf.PI * 2f) * k / n;
                float a1 = (Mathf.PI * 2f) * (k + 1) / n;
                Vector3 o0 = new Vector3(Mathf.Cos(a0) * r, 0f, Mathf.Sin(a0) * r);
                Vector3 o1 = new Vector3(Mathf.Cos(a1) * r, 0f, Mathf.Sin(a1) * r);
                Vector3 i0 = new Vector3(Mathf.Cos(a0) * (r - t), 0f, Mathf.Sin(a0) * (r - t));
                Vector3 i1 = new Vector3(Mathf.Cos(a1) * (r - t), 0f, Mathf.Sin(a1) * (r - t));
                float h = hv[k];
                Color c = (k % 2 == 0) ? new Color(0.50f, 0.49f, 0.50f) : new Color(0.40f, 0.40f, 0.41f);
                AddQuad(mb, o0, o1, o1 + Vector3.up * h, o0 + Vector3.up * h, c);
                AddQuad(mb, i1, i0, i0 + Vector3.up * (h * 0.92f), i1 + Vector3.up * (h * 0.92f), c * 0.85f);
            }

            AddBox(mb, new Vector3(2.8f, 0.4f, -1.2f), new Vector3(2.2f, 0.8f, 1.6f), new Color(0.34f, 0.34f, 0.35f));
            AddBox(mb, new Vector3(-1.5f, 0.25f, 2.6f), new Vector3(1.4f, 0.5f, 1.1f), new Color(0.42f, 0.41f, 0.40f));
            return ToMesh(mb, "RuinedWatchtower");
        }

        private static Mesh BuildCabinMesh()
        {
            MeshBuild mb = NewMesh();
            AddBox(mb, new Vector3(0f, 1.2f, 0f), new Vector3(6.2f, 2.4f, 4.4f), new Color(0.28f, 0.18f, 0.10f));
            AddBox(mb, new Vector3(0f, 2.9f, 0f), new Vector3(7.0f, 0.35f, 5.2f), new Color(0.55f, 0.22f, 0.14f));
            AddBox(mb, new Vector3(3.6f, 2.2f, 0.2f), new Vector3(0.9f, 4.4f, 1.1f), new Color(0.45f, 0.44f, 0.43f));
            return ToMesh(mb, "HunterCabin");
        }

        private static Mesh BuildFootbridgeMesh(float length)
        {
            MeshBuild mb = NewMesh();
            AddBox(mb, new Vector3(0f, 0.28f, 0f), new Vector3(2.2f, 0.14f, length), new Color(0.50f, 0.34f, 0.18f));
            AddBox(mb, new Vector3(-1.0f, 0.7f, 0f), new Vector3(0.12f, 1.2f, length), new Color(0.40f, 0.26f, 0.14f));
            AddBox(mb, new Vector3(1.0f, 0.7f, 0f), new Vector3(0.12f, 1.2f, length), new Color(0.40f, 0.26f, 0.14f));
            return ToMesh(mb, "Footbridge");
        }

        private static Mesh BuildStoneBridgeMesh(float span)
        {
            MeshBuild mb = NewMesh();
            float length = span + 8f;
            AddBox(mb, new Vector3(0f, -0.3f, 0f), new Vector3(4.6f, 1.35f, length), new Color(0.50f, 0.49f, 0.48f));
            AddBox(mb, new Vector3(-2.0f, 0.8f, 0f), new Vector3(0.6f, 0.9f, length), new Color(0.34f, 0.34f, 0.35f));
            AddBox(mb, new Vector3(2.0f, 0.8f, 0f), new Vector3(0.6f, 0.9f, length), new Color(0.34f, 0.34f, 0.35f));
            return ToMesh(mb, "StoneBridge");
        }

        private static Mesh BuildKilnMesh()
        {
            MeshBuild mb = NewMesh();
            AddBox(mb, new Vector3(0f, 1.1f, 0f), new Vector3(5.2f, 2.2f, 3.6f), new Color(0.28f, 0.18f, 0.10f));
            AddBox(mb, new Vector3(0f, 2.5f, 0f), new Vector3(5.6f, 0.3f, 4.0f), new Color(0.40f, 0.26f, 0.14f));
            return ToMesh(mb, "KilnShed");
        }

        private static Mesh BuildCairnMesh()
        {
            MeshBuild mb = NewMesh();
            AddBox(mb, new Vector3(0f, 0.35f, 0f), new Vector3(1.4f, 0.7f, 1.4f), new Color(0.45f, 0.44f, 0.43f));
            AddBox(mb, new Vector3(0.1f, 0.9f, -0.05f), new Vector3(1.0f, 0.55f, 1.0f), new Color(0.50f, 0.49f, 0.48f));
            AddBox(mb, new Vector3(-0.05f, 1.35f, 0.08f), new Vector3(0.7f, 0.45f, 0.7f), new Color(0.40f, 0.40f, 0.41f));
            return ToMesh(mb, "Cairn");
        }

        private static MeshBuild NewMesh()
        {
            return new MeshBuild
            {
                Verts = new List<Vector3>(256),
                Tris = new List<int>(512),
                Colors = new List<Color>(256)
            };
        }

        private static void AddBox(MeshBuild mb, Vector3 center, Vector3 size, Color color)
        {
            Vector3 h = size * 0.5f;
            Vector3[] v =
            {
                center + new Vector3(-h.x, -h.y, -h.z),
                center + new Vector3(h.x, -h.y, -h.z),
                center + new Vector3(h.x, -h.y, h.z),
                center + new Vector3(-h.x, -h.y, h.z),
                center + new Vector3(-h.x, h.y, -h.z),
                center + new Vector3(h.x, h.y, -h.z),
                center + new Vector3(h.x, h.y, h.z),
                center + new Vector3(-h.x, h.y, h.z)
            };
            int[][] faces =
            {
                new[] { 0, 1, 5, 4 },
                new[] { 1, 2, 6, 5 },
                new[] { 2, 3, 7, 6 },
                new[] { 3, 0, 4, 7 },
                new[] { 4, 5, 6, 7 },
                new[] { 3, 2, 1, 0 }
            };
            for (int f = 0; f < faces.Length; f++)
            {
                AddQuad(mb, v[faces[f][0]], v[faces[f][1]], v[faces[f][2]], v[faces[f][3]], color);
            }
        }

        private static void AddPyramid(MeshBuild mb, Vector3 baseCenter, float width, float height, Color color)
        {
            float h = width * 0.5f;
            Vector3 tip = baseCenter + Vector3.up * height;
            Vector3 a = baseCenter + new Vector3(-h, 0f, -h);
            Vector3 b = baseCenter + new Vector3(h, 0f, -h);
            Vector3 c = baseCenter + new Vector3(h, 0f, h);
            Vector3 d = baseCenter + new Vector3(-h, 0f, h);
            AddTri(mb, a, b, tip, color);
            AddTri(mb, b, c, tip, color);
            AddTri(mb, c, d, tip, color);
            AddTri(mb, d, a, tip, color);
        }

        private static void AddQuad(MeshBuild mb, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int i = mb.Verts.Count;
            mb.Verts.Add(a);
            mb.Verts.Add(b);
            mb.Verts.Add(c);
            mb.Verts.Add(d);
            mb.Colors.Add(color);
            mb.Colors.Add(color);
            mb.Colors.Add(color);
            mb.Colors.Add(color);
            mb.Tris.Add(i);
            mb.Tris.Add(i + 1);
            mb.Tris.Add(i + 2);
            mb.Tris.Add(i);
            mb.Tris.Add(i + 2);
            mb.Tris.Add(i + 3);
        }

        private static void AddTri(MeshBuild mb, Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int i = mb.Verts.Count;
            mb.Verts.Add(a);
            mb.Verts.Add(b);
            mb.Verts.Add(c);
            mb.Colors.Add(color);
            mb.Colors.Add(color);
            mb.Colors.Add(color);
            mb.Tris.Add(i);
            mb.Tris.Add(i + 1);
            mb.Tris.Add(i + 2);
        }

        private static Mesh ToMesh(MeshBuild mb, string name)
        {
            Mesh mesh = new Mesh { name = name };
            if (mb.Verts.Count > 65000)
            {
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            mesh.SetVertices(mb.Verts);
            mesh.SetColors(mb.Colors);
            mesh.SetTriangles(mb.Tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material EnsureUnlit(string name, Color color)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                                ?? Shader.Find("Unlit/Color")
                                ?? Shader.Find("Standard");
                mat = new Material(shader) { name = name, color = color };
                if (mat.HasProperty("_BaseColor"))
                {
                    mat.SetColor("_BaseColor", color);
                }

                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.color = color;
                if (mat.HasProperty("_BaseColor"))
                {
                    mat.SetColor("_BaseColor", color);
                }

                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(parent, child);
            }
        }
    }
}
#endif
