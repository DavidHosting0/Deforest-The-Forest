using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Turns the 7 Tripo world prop FBX files (Assets/_Project/Art/Models/Environment/Props/&lt;AssetName&gt;/) into 19 ready-to-use
    /// prefabs: one GPU-instanced Standard/URP material per colour variant, a baked LOD0 mesh (Tripo Z-up export stood up,
    /// optional placement rotation / cull, scaled to real metres, pivot bottom-centre), a decimated LOD1 mesh and colliders read
    /// from &lt;AssetName&gt;_collider.json. Call <see cref="EnsureAll"/> once, then <see cref="LoadPropPrefab"/>.
    /// </summary>
    public static class WorldPropBuilder
    {
        public const string ModelsRoot = "Assets/_Project/Art/Models/Environment/Props";
        public const string TreesRoot = "Assets/_Project/Art/Models/Environment/Trees";
        public const string MaterialRoot = "Assets/_Project/Materials/Environment/Props";
        public const string PrefabRoot = "Assets/_Project/Prefabs/Environment/Props";
        public const string MeshRoot = "Assets/_Project/Data/Environment/Props/Meshes";

        public const float MaterialSmoothness = 0.05f;

        /// <summary>Tripo FBX files are authored Z-up with a Y-up header, so they are stood up on import (same as the tree pipeline).</summary>
        public static readonly Quaternion SourceRotation = Quaternion.Euler(-90f, 0f, 0f);

        public static readonly string[] AssetNames =
        {
            "RockBoulderCluster",
            "FallenDeadLog",
            "UndergrowthBush",
            "SwampStumpReeds",
            "MushroomMossCluster",
            "TimberRiverBridge",
            "DebrisBarkPile"
        };

        private static readonly string[][] VariantNames =
        {
            new[] { "GreyGranite", "MossyForest", "CharredBasalt" },
            new[] { "WeatheredBrown", "MossySwamp", "CharredBlack" },
            new[] { "SummerGreen", "AutumnDry", "SwampDark" },
            new[] { "MoorGreen", "DryReed" },
            new[] { "RedCap", "AmberCap", "GlowSwamp" },
            new[] { "FreshTimber", "WeatheredPlank" },
            new[] { "FreshChips", "BurntAsh", "PeatMulch" }
        };

        /// <summary>The 4 PIL-recoloured charred tree textures (Variants/&lt;tree_id&gt;_basecolor_charred_dead.png).</summary>
        public static readonly string[] CharredTreeIds = { "chunky_pointed", "windswept_lean", "oval_tall", "oak_branching" };

        public static readonly StringBuilder LastReport = new StringBuilder();

        [Serializable]
        private sealed class PlacementSpec
        {
            public float rotate_z_deg;
            public float cull_above_normalized_height;
            public float[] target_size_m;
        }

        [Serializable]
        private sealed class ColliderEntry
        {
            public string type;
            public float[] center;
            public float[] size;
            public float radius;
            public float height;
            public int direction;
        }

        [Serializable]
        private sealed class PropSpec
        {
            public string asset_name;
            public PlacementSpec placement;
            public int lod1_triangles;
            public bool blocks_player;
            public ColliderEntry[] colliders;
        }

        private sealed class MeshData
        {
            public Vector3[] Vertices;
            public Vector3[] Normals;
            public Vector2[] Uvs;
            public int[] Triangles;
        }

        public static string[] VariantsOf(string assetName)
        {
            int index = Array.IndexOf(AssetNames, assetName);
            return index < 0 ? new string[0] : (string[])VariantNames[index].Clone();
        }

        public static string FbxPath(string assetName) => $"{ModelsRoot}/{assetName}/{assetName}.fbx";
        public static string ColliderJsonPath(string assetName) => $"{ModelsRoot}/{assetName}/{assetName}_collider.json";
        public static string TexturePath(string assetName, string variant) => $"{ModelsRoot}/{assetName}/Textures/{assetName}_{variant}_basecolor.png";
        public static string MaterialPath(string assetName, string variant) => $"{MaterialRoot}/Mat_{assetName}_{variant}.mat";
        public static string PrefabPath(string assetName, string variant) => $"{PrefabRoot}/Prop_{assetName}_{variant}.prefab";
        public static string MeshPath(string assetName, int lod) => $"{MeshRoot}/{assetName}_LOD{lod}.asset";
        public static string CharredTreeTexturePath(string treeId) => $"{TreesRoot}/{treeId}/Variants/{treeId}_basecolor_charred_dead.png";

        [MenuItem("Deforest/World/Rebuild World Prop Prefabs")]
        public static void RebuildMenu()
        {
            EnsureAll(true);
        }

        public static bool AllVariantsExist()
        {
            for (int a = 0; a < AssetNames.Length; a++)
            {
                for (int v = 0; v < VariantNames[a].Length; v++)
                {
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(AssetNames[a], VariantNames[a][v])) == null)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Loads Prop_&lt;assetName&gt;_&lt;variant&gt;.prefab, building all prop prefabs first when it does not exist yet.</summary>
        public static GameObject LoadPropPrefab(string assetName, string variant)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(assetName, variant));
            if (prefab == null && Array.IndexOf(AssetNames, assetName) >= 0)
            {
                EnsureAll(false);
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(assetName, variant));
            }

            return prefab;
        }

        public static Material LoadPropMaterial(string assetName, string variant)
        {
            return AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(assetName, variant));
        }

        /// <summary>Bakes every prop material and prefab (7 models x variants = 19 prefabs). Idempotent; force rebuilds existing ones.</summary>
        public static void EnsureAll(bool force)
        {
            if (!force && AllVariantsExist())
            {
                return;
            }

            LastReport.Clear();
            AssetDatabase.Refresh();
            EnsureFolder(MaterialRoot);
            EnsureFolder(PrefabRoot);
            EnsureFolder(MeshRoot);

            for (int a = 0; a < AssetNames.Length; a++)
            {
                BuildProp(a);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Deforest] World prop prefabs rebuilt.\n" + LastReport);
        }

        /// <summary>Batch entry: Unity.exe -batchmode -executeMethod DeforestTheForest.EditorTools.WorldPropBuilder.RunBatch [-worldPropsForce]</summary>
        public static void RunBatch()
        {
            try
            {
                bool force = Array.IndexOf(Environment.GetCommandLineArgs(), "-worldPropsForce") >= 0;
                EnsureAll(force);
                bool ok = AllVariantsExist();
                Debug.Log(ok ? "[Deforest] WorldPropBuilder OK." : "[Deforest] WorldPropBuilder: prefabs missing.");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError("[Deforest] WorldPropBuilder failed: " + ex);
                EditorApplication.Exit(2);
            }
        }

        private static void BuildProp(int assetIndex)
        {
            string name = AssetNames[assetIndex];
            string fbxPath = FbxPath(name);
            PrepareModelImporter(fbxPath);
            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceSynchronousImport);
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            PropSpec spec = LoadSpec(name);
            if (fbx == null || spec == null || spec.placement == null || spec.placement.target_size_m == null || spec.placement.target_size_m.Length != 3)
            {
                throw new InvalidOperationException($"[Deforest] Prop '{name}' is missing its FBX or collider json.");
            }

            MeshData source = ReadSource(fbx);
            MeshData placed = Place(source, spec.placement, out Vector3 size);
            int targetLod1 = Mathf.Clamp(spec.lod1_triangles > 0 ? spec.lod1_triangles : placed.Triangles.Length / 6, 64, placed.Triangles.Length / 3);
            MeshData reduced = Decimate(placed, targetLod1);

            Mesh lod0 = SaveMesh(ToMesh($"{name}_LOD0", placed), MeshPath(name, 0));
            Mesh lod1 = SaveMesh(ToMesh($"{name}_LOD1", reduced), MeshPath(name, 1));
            LastReport.AppendLine(
                $"{name}: srcTris={source.Triangles.Length / 3} lod0Tris={placed.Triangles.Length / 3} lod1Tris={reduced.Triangles.Length / 3} " +
                $"size=({size.x:0.##},{size.y:0.##},{size.z:0.##})m variants={VariantNames[assetIndex].Length}");

            string[] variants = VariantNames[assetIndex];
            for (int v = 0; v < variants.Length; v++)
            {
                Material material = BuildMaterial(name, variants[v]);
                BuildPrefab(name, variants[v], lod0, lod1, material, spec);
            }
        }

        private static void PrepareModelImporter(string fbxPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                return;
            }

            bool dirty = false;
            if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                dirty = true;
            }

            if (!importer.isReadable)
            {
                importer.isReadable = true;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }

        private static PropSpec LoadSpec(string assetName)
        {
            string path = ColliderJsonPath(assetName);
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonUtility.FromJson<PropSpec>(File.ReadAllText(path));
        }

        private static MeshData ReadSource(GameObject fbx)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            MeshFilter[] filters = fbx.GetComponentsInChildren<MeshFilter>(true);
            for (int f = 0; f < filters.Length; f++)
            {
                Mesh mesh = filters[f].sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                Matrix4x4 toRoot = Matrix4x4.Rotate(SourceRotation) * fbx.transform.worldToLocalMatrix * filters[f].transform.localToWorldMatrix;
                Vector3[] mv = mesh.vertices;
                Vector3[] mn = mesh.normals;
                Vector2[] mu = mesh.uv;
                int offset = verts.Count;
                for (int i = 0; i < mv.Length; i++)
                {
                    verts.Add(toRoot.MultiplyPoint3x4(mv[i]));
                    normals.Add(mn != null && mn.Length == mv.Length ? toRoot.MultiplyVector(mn[i]).normalized : Vector3.up);
                    uvs.Add(mu != null && mu.Length == mv.Length ? mu[i] : Vector2.zero);
                }

                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    int[] idx = mesh.GetTriangles(s);
                    for (int i = 0; i < idx.Length; i++)
                    {
                        tris.Add(idx[i] + offset);
                    }
                }
            }

            if (verts.Count == 0 || tris.Count == 0)
            {
                throw new InvalidOperationException("[Deforest] Prop FBX contains no mesh data.");
            }

            return new MeshData { Vertices = verts.ToArray(), Normals = normals.ToArray(), Uvs = uvs.ToArray(), Triangles = tris.ToArray() };
        }

        /// <summary>Applies the json placement: optional lie-down rotation, roof cull, per-axis scale to real metres, bottom-centre pivot.</summary>
        private static MeshData Place(MeshData src, PlacementSpec placement, out Vector3 finalSize)
        {
            Vector3[] verts = (Vector3[])src.Vertices.Clone();
            Vector3[] normals = (Vector3[])src.Normals.Clone();
            if (Mathf.Abs(placement.rotate_z_deg) > 0.001f)
            {
                Quaternion q = Quaternion.Euler(0f, 0f, placement.rotate_z_deg);
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i] = q * verts[i];
                    normals[i] = q * normals[i];
                }
            }

            int[] tris = src.Triangles;
            if (placement.cull_above_normalized_height > 0.0001f && placement.cull_above_normalized_height < 0.9999f)
            {
                float minY = float.MaxValue;
                float maxY = float.MinValue;
                for (int i = 0; i < verts.Length; i++)
                {
                    minY = Mathf.Min(minY, verts[i].y);
                    maxY = Mathf.Max(maxY, verts[i].y);
                }

                float limit = minY + (maxY - minY) * placement.cull_above_normalized_height;
                List<int> kept = new List<int>(tris.Length);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    float cy = (verts[tris[i]].y + verts[tris[i + 1]].y + verts[tris[i + 2]].y) / 3f;
                    if (cy <= limit)
                    {
                        kept.Add(tris[i]);
                        kept.Add(tris[i + 1]);
                        kept.Add(tris[i + 2]);
                    }
                }

                tris = kept.ToArray();
            }

            int[] remap = new int[verts.Length];
            for (int i = 0; i < remap.Length; i++)
            {
                remap[i] = -1;
            }

            List<Vector3> outVerts = new List<Vector3>();
            List<Vector3> outNormals = new List<Vector3>();
            List<Vector2> outUvs = new List<Vector2>();
            int[] outTris = new int[tris.Length];
            for (int i = 0; i < tris.Length; i++)
            {
                int old = tris[i];
                if (remap[old] < 0)
                {
                    remap[old] = outVerts.Count;
                    outVerts.Add(verts[old]);
                    outNormals.Add(normals[old]);
                    outUvs.Add(src.Uvs[old]);
                }

                outTris[i] = remap[old];
            }

            Bounds bounds = new Bounds(outVerts[0], Vector3.zero);
            for (int i = 1; i < outVerts.Count; i++)
            {
                bounds.Encapsulate(outVerts[i]);
            }

            Vector3 target = new Vector3(placement.target_size_m[0], placement.target_size_m[1], placement.target_size_m[2]);
            Vector3 scale = new Vector3(
                target.x / Mathf.Max(0.0001f, bounds.size.x),
                target.y / Mathf.Max(0.0001f, bounds.size.y),
                target.z / Mathf.Max(0.0001f, bounds.size.z));
            Vector3 origin = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            Vector3[] finalVerts = new Vector3[outVerts.Count];
            Vector3[] finalNormals = new Vector3[outVerts.Count];
            for (int i = 0; i < finalVerts.Length; i++)
            {
                Vector3 p = outVerts[i] - origin;
                finalVerts[i] = new Vector3(p.x * scale.x, p.y * scale.y, p.z * scale.z);
                Vector3 n = outNormals[i];
                Vector3 nn = new Vector3(n.x / scale.x, n.y / scale.y, n.z / scale.z);
                finalNormals[i] = nn.sqrMagnitude > 1e-10f ? nn.normalized : Vector3.up;
            }

            finalSize = target;
            return new MeshData { Vertices = finalVerts, Normals = finalNormals, Uvs = outUvs.ToArray(), Triangles = outTris };
        }

        /// <summary>Vertex-clustering decimation: the grid cell size is bisected until the triangle count fits the LOD1 budget.</summary>
        private static MeshData Decimate(MeshData src, int targetTriangles)
        {
            Bounds bounds = new Bounds(src.Vertices[0], Vector3.zero);
            for (int i = 1; i < src.Vertices.Length; i++)
            {
                bounds.Encapsulate(src.Vertices[i]);
            }

            float lo = 0.0005f;
            float hi = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            MeshData best = null;
            for (int iteration = 0; iteration < 22; iteration++)
            {
                float cell = (lo + hi) * 0.5f;
                MeshData candidate = Cluster(src, bounds.min, cell);
                int count = candidate.Triangles.Length / 3;
                if (count > targetTriangles)
                {
                    lo = cell;
                }
                else
                {
                    hi = cell;
                    best = candidate;
                }
            }

            return best ?? Cluster(src, bounds.min, hi);
        }

        private static MeshData Cluster(MeshData src, Vector3 origin, float cell)
        {
            Dictionary<Vector3Int, int> cells = new Dictionary<Vector3Int, int>();
            int[] map = new int[src.Vertices.Length];
            List<Vector3> sum = new List<Vector3>();
            List<Vector3> normalSum = new List<Vector3>();
            List<Vector2> uv = new List<Vector2>();
            List<int> counts = new List<int>();
            for (int i = 0; i < src.Vertices.Length; i++)
            {
                Vector3 p = src.Vertices[i] - origin;
                Vector3Int key = new Vector3Int(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
                if (!cells.TryGetValue(key, out int index))
                {
                    index = sum.Count;
                    cells[key] = index;
                    sum.Add(Vector3.zero);
                    normalSum.Add(Vector3.zero);
                    uv.Add(src.Uvs[i]);
                    counts.Add(0);
                }

                sum[index] += src.Vertices[i];
                normalSum[index] += src.Normals[i];
                counts[index]++;
                map[i] = index;
            }

            List<int> tris = new List<int>();
            HashSet<long> seen = new HashSet<long>();
            for (int i = 0; i + 2 < src.Triangles.Length; i += 3)
            {
                int a = map[src.Triangles[i]];
                int b = map[src.Triangles[i + 1]];
                int c = map[src.Triangles[i + 2]];
                if (a == b || b == c || a == c)
                {
                    continue;
                }

                int min = Mathf.Min(a, Mathf.Min(b, c));
                int max = Mathf.Max(a, Mathf.Max(b, c));
                int mid = a + b + c - min - max;
                long hash = ((long)min * 1000003L + mid) * 1000003L + max;
                if (!seen.Add(hash))
                {
                    continue;
                }

                tris.Add(a);
                tris.Add(b);
                tris.Add(c);
            }

            MeshData result = new MeshData
            {
                Vertices = new Vector3[sum.Count],
                Normals = new Vector3[sum.Count],
                Uvs = uv.ToArray(),
                Triangles = tris.ToArray()
            };
            for (int i = 0; i < sum.Count; i++)
            {
                result.Vertices[i] = sum[i] / Mathf.Max(1, counts[i]);
                Vector3 n = normalSum[i];
                result.Normals[i] = n.sqrMagnitude > 1e-10f ? n.normalized : Vector3.up;
            }

            return result;
        }

        private static Mesh ToMesh(string name, MeshData data)
        {
            Mesh mesh = new Mesh { name = name };
            if (data.Vertices.Length > 65000)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }

            mesh.vertices = data.Vertices;
            mesh.normals = data.Normals;
            mesh.uv = data.Uvs;
            mesh.triangles = data.Triangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }

            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        private static Material BuildMaterial(string assetName, string variant)
        {
            string path = MaterialPath(assetName, variant);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = GraphicsSettings.currentRenderPipeline != null
                ? Shader.Find("Universal Render Pipeline/Lit")
                : Shader.Find("Standard");
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            material.name = $"Mat_{assetName}_{variant}";
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath(assetName, variant));
            if (texture == null)
            {
                Debug.LogError($"[Deforest] Missing prop texture {TexturePath(assetName, variant)}");
            }

            material.mainTexture = texture;
            material.color = Color.white;
            if (material.HasProperty("_BaseMap"))
            {
                material.SetTexture("_BaseMap", texture);
                material.SetColor("_BaseColor", Color.white);
                material.SetFloat("_Smoothness", MaterialSmoothness);
                material.SetFloat("_Metallic", 0f);
            }
            else
            {
                material.SetFloat("_Glossiness", MaterialSmoothness);
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_SpecularHighlights", 0f);
                material.SetFloat("_GlossyReflections", 0f);
                material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            }

            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildPrefab(string assetName, string variant, Mesh lod0, Mesh lod1, Material material, PropSpec spec)
        {
            GameObject root = new GameObject($"Prop_{assetName}_{variant}");
            try
            {
                Renderer[] lod0Renderers = { BuildLodRenderer(root.transform, "LOD0", lod0, material, true) };
                Renderer[] lod1Renderers = { BuildLodRenderer(root.transform, "LOD1", lod1, material, false) };

                if (spec.blocks_player && spec.colliders != null && spec.colliders.Length > 0)
                {
                    GameObject colliders = new GameObject("Colliders");
                    colliders.transform.SetParent(root.transform, false);
                    for (int i = 0; i < spec.colliders.Length; i++)
                    {
                        AddCollider(colliders, spec.colliders[i]);
                    }
                }

                LODGroup group = root.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                group.animateCrossFading = false;
                group.SetLODs(new[]
                {
                    new LOD(0.30f, lod0Renderers),
                    new LOD(0.04f, lod1Renderers)
                });
                group.RecalculateBounds();

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(assetName, variant));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Renderer BuildLodRenderer(Transform parent, string name, Mesh mesh, Material material, bool castShadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            return renderer;
        }

        private static void AddCollider(GameObject host, ColliderEntry entry)
        {
            Vector3 center = entry.center != null && entry.center.Length == 3
                ? new Vector3(entry.center[0], entry.center[1], entry.center[2])
                : Vector3.zero;
            if (entry.type == "capsule")
            {
                CapsuleCollider capsule = host.AddComponent<CapsuleCollider>();
                capsule.center = center;
                capsule.radius = entry.radius;
                capsule.height = Mathf.Max(entry.height, entry.radius * 2f);
                capsule.direction = Mathf.Clamp(entry.direction, 0, 2);
                return;
            }

            BoxCollider box = host.AddComponent<BoxCollider>();
            box.center = center;
            box.size = entry.size != null && entry.size.Length == 3
                ? new Vector3(entry.size[0], entry.size[1], entry.size[2])
                : Vector3.one;
        }

        private static void EnsureFolder(string assetFolder)
        {
            string[] parts = assetFolder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
