using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using DeforestTheForest.TreesAndLogs;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Turns the 9 imported Tripo tree FBX files into 36 ready-to-use prefabs (9 trees x 4 palettes):
    /// materials, LOD meshes, a LODGroup and capsule trunk colliders derived from <TreeId>_collider.json.
    /// The canopy never gets a collider; only the trunk blocks the player and receives chop rays.
    /// </summary>
    internal static class TreeVariantBuilder
    {
        private const float MaterialSmoothness = 0.04f;
        private const int Lod1Triangles = 1100;
        private const int Lod2Triangles = 260;
        private const float ColliderRadiusScale = 0.94f;

        public static readonly StringBuilder LastReport = new StringBuilder();

        [MenuItem("Deforest/Trees/Rebuild Tripo Tree Prefabs")]
        public static void RebuildMenu()
        {
            EnsureAll(true);
        }

        public static bool AllVariantsExist()
        {
            for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
            {
                if (AssetDatabase.LoadAssetAtPath<Mesh>(TreeVariantCatalog.LodMeshPath(TreeVariantCatalog.TreeIds[t], 3)) == null)
                {
                    return false;
                }

                for (int p = 0; p < TreeVariantCatalog.Palettes.Length; p++)
                {
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(TreeVariantCatalog.TreeIds[t], TreeVariantCatalog.Palettes[p])) == null)
                    {
                        return false;
                    }
                }
            }

            for (int c = 0; c < TreeVariantCatalog.CharredTreeIds.Length; c++)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(TreeVariantCatalog.CharredTreeIds[c], TreeVariantCatalog.CharredPalette)) == null)
                {
                    return false;
                }
            }

            return true;
        }

        public static GameObject LoadVariantPrefab(string treeId, string palette)
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(treeId, palette));
        }

        public static Material LoadMaterial(string treeId, string palette)
        {
            return AssetDatabase.LoadAssetAtPath<Material>(TreeVariantCatalog.MaterialPath(treeId, palette));
        }

        /// <summary>Swaps the palette of a placed tree instance (all LOD renderers share one material).</summary>
        public static void ApplyPalette(GameObject treeRoot, int treeIndex, int paletteIndex)
        {
            Material material = LoadMaterial(TreeVariantCatalog.TreeIds[treeIndex], TreeVariantCatalog.Palettes[paletteIndex]);
            if (material == null || treeRoot == null)
            {
                return;
            }

            foreach (Renderer renderer in treeRoot.GetComponentsInChildren<Renderer>(true))
            {
                Material[] shared = renderer.sharedMaterials;
                for (int i = 0; i < shared.Length; i++)
                {
                    shared[i] = material;
                }

                renderer.sharedMaterials = shared;
            }
        }

        public static void EnsureAll(bool force)
        {
            if (!force && AllVariantsExist())
            {
                return;
            }

            LastReport.Clear();
            EnsureFolder(TreeVariantCatalog.MaterialRoot);
            for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
            {
                BuildTree(TreeVariantCatalog.TreeIds[t]);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Deforest] Tripo tree prefabs rebuilt.\n" + LastReport);
        }

        /// <summary>The Tripo FBX meshes are authored Z-up without an axis conversion, so they are stood up on import.</summary>
        public static readonly Quaternion SourceRotation = Quaternion.Euler(-90f, 0f, 0f);

        private static void BuildTree(string id)
        {
            string fbxPath = TreeVariantCatalog.FbxPath(id);
            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceSynchronousImport);
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            TreeColliderSpec spec = TreeColliderSpec.Load(TreeVariantCatalog.TreeDirectory(id), id);
            if (fbx == null || spec == null)
            {
                throw new InvalidOperationException($"[Deforest] Tree '{id}' is missing its FBX or collider json.");
            }

            EnsureFolder($"{TreeVariantCatalog.PrefabRoot}/{id}/LOD");
            fbx = EnsureImportScale(id, fbxPath, spec, fbx);

            Scene scratch = EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject probe = (GameObject)PrefabUtility.InstantiatePrefab(fbx, scratch);
                Measure measure = MeasureSource(probe, spec);
                LastReport.AppendLine(
                    $"{id}: height={measure.Height:0.###}m (rec {spec.recommended_ingame_height_m}) sx={measure.SignX:+0;-0} sz={measure.SignZ:+0;-0} " +
                    $"base=({measure.BaseOffset.x:0.##},{measure.BaseOffset.z:0.##}) srcTris={measure.Triangles.Length / 3} minY={measure.MinY:0.###}");

                float unit = measure.Height / Mathf.Max(0.0001f, spec.model_units_height);
                Bounds meshBounds = new Bounds(measure.Vertices[0], Vector3.zero);
                float lowSliceRadius = 0f;
                for (int i = 0; i < measure.Vertices.Length; i++)
                {
                    meshBounds.Encapsulate(measure.Vertices[i]);
                    if (measure.Vertices[i].y < measure.MinY + spec.trunk_height * unit * 0.25f)
                    {
                        Vector2 d = new Vector2(measure.Vertices[i].x - measure.BaseOffset.x, measure.Vertices[i].z - measure.BaseOffset.z);
                        lowSliceRadius = Mathf.Max(lowSliceRadius, d.magnitude);
                    }
                }

                LastReport.AppendLine(
                    $"   meshSize=({meshBounds.size.x:0.##},{meshBounds.size.y:0.##},{meshBounds.size.z:0.##}) specSize=({spec.total_bounds.size[0] * unit:0.##},{spec.total_bounds.size[1] * unit:0.##},{spec.total_bounds.size[2] * unit:0.##}) " +
                    $"lowSliceMaxR={lowSliceRadius:0.##} specTrunkR={spec.trunk_radius * unit:0.##}");
                List<TreeMeshDecimator.Prism> prisms = BuildPrisms(spec, unit, measure);

                int treeIndex = Array.IndexOf(TreeVariantCatalog.TreeIds, id);
                bool conifer = treeIndex >= 0 && TreeVariantCatalog.UsesCedarDefinition[treeIndex];
                float trunkTopY = measure.MinY + spec.trunk_height * unit;

                Mesh lod1 = SaveMesh(TreeMeshDecimator.Build($"{id}_LOD1", measure.Vertices, measure.Uvs, measure.Triangles, Lod1Triangles, prisms), TreeVariantCatalog.LodMeshPath(id, 1));
                Mesh lod2 = SaveMesh(TreeMeshDecimator.Build($"{id}_LOD2", measure.Vertices, measure.Uvs, measure.Triangles, Lod2Triangles, prisms), TreeVariantCatalog.LodMeshPath(id, 2));
                Mesh lod3 = SaveMesh(TreeMeshDecimator.BuildFarImpostor($"{id}_LOD3", measure.Vertices, measure.Uvs, measure.Triangles, prisms, trunkTopY, conifer), TreeVariantCatalog.LodMeshPath(id, 3));
                LastReport.AppendLine($"   LOD1 tris={lod1.triangles.Length / 3} LOD2 tris={lod2.triangles.Length / 3} LOD3 tris={lod3.triangles.Length / 3}");

                for (int p = 0; p < TreeVariantCatalog.Palettes.Length; p++)
                {
                    string palette = TreeVariantCatalog.Palettes[p];
                    Material material = BuildMaterial(id, palette);
                    BuildVariantPrefab(id, palette, fbx, lod1, lod2, lod3, material, spec, unit, measure, prisms);
                }

                if (Array.IndexOf(TreeVariantCatalog.CharredTreeIds, id) >= 0)
                {
                    Material charredMat = BuildMaterial(id, TreeVariantCatalog.CharredPalette);
                    BuildVariantPrefab(id, TreeVariantCatalog.CharredPalette, fbx, lod1, lod2, lod3, charredMat, spec, unit, measure, prisms);
                }

                Object.DestroyImmediate(probe);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scratch);
            }
        }

        /// <summary>
        /// The Tripo FBX files are not normalised to one unit tall (and are centred on their bounds), so the
        /// importer scale is derived from the measured mesh once and stored in the .meta (idempotent afterwards).
        /// </summary>
        private static GameObject EnsureImportScale(string id, string fbxPath, TreeColliderSpec spec, GameObject fbx)
        {
            float target = spec.recommended_ingame_height_m;
            for (int pass = 0; pass < 2; pass++)
            {
                float measured = MeasureImportedHeight(fbx);
                if (measured <= 0.0001f || Mathf.Abs(measured - target) / target < 0.004f)
                {
                    return fbx;
                }

                ModelImporter importer = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
                float next = importer.globalScale * target / measured;
                LastReport.AppendLine($"{id}: import scale {importer.globalScale:0.####} -> {next:0.####} (measured {measured:0.###}m, target {target:0.###}m)");
                importer.useFileScale = false;
                importer.globalScale = next;
                importer.SaveAndReimport();
                fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            }

            return fbx;
        }

        private static float MeasureImportedHeight(GameObject fbx)
        {
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            foreach (MeshFilter filter in fbx.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                {
                    continue;
                }

                Matrix4x4 m = Matrix4x4.Rotate(SourceRotation) * fbx.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (Vector3 v in filter.sharedMesh.vertices)
                {
                    float y = m.MultiplyPoint3x4(v).y;
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                }
            }

            return maxY > minY ? maxY - minY : 0f;
        }

        private sealed class Measure
        {
            public Vector3[] Vertices;
            public Vector2[] Uvs;
            public int[] Triangles;
            public float Height;
            public float MinY;
            public float SignX = 1f;
            public float SignZ = 1f;
            public Vector3 BaseOffset;
        }

        private static Measure MeasureSource(GameObject probe, TreeColliderSpec spec)
        {
            MeshFilter[] filters = probe.GetComponentsInChildren<MeshFilter>(true);
            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            for (int f = 0; f < filters.Length; f++)
            {
                Mesh mesh = filters[f].sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                Matrix4x4 toRoot = Matrix4x4.Rotate(SourceRotation) * probe.transform.worldToLocalMatrix * filters[f].transform.localToWorldMatrix;
                Vector3[] mv = mesh.vertices;
                Vector2[] mu = mesh.uv;
                int offset = verts.Count;
                for (int i = 0; i < mv.Length; i++)
                {
                    verts.Add(toRoot.MultiplyPoint3x4(mv[i]));
                    uvs.Add(mu != null && mu.Length == mv.Length ? mu[i] : Vector2.zero);
                }

                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    int[] st = mesh.GetTriangles(s);
                    for (int i = 0; i < st.Length; i++)
                    {
                        tris.Add(st[i] + offset);
                    }
                }
            }

            if (verts.Count == 0)
            {
                throw new InvalidOperationException($"[Deforest] {spec.tree_id} has no mesh data.");
            }

            Measure m = new Measure { Vertices = verts.ToArray(), Uvs = uvs.ToArray(), Triangles = tris.ToArray() };
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < m.Vertices.Length; i++)
            {
                minY = Mathf.Min(minY, m.Vertices[i].y);
                maxY = Mathf.Max(maxY, m.Vertices[i].y);
            }

            m.MinY = minY;
            m.Height = maxY - minY;

            // Centroid of the lowest slice approximates the trunk base (diagnostic against the json base).
            float unit = m.Height / Mathf.Max(0.0001f, spec.model_units_height);
            Vector2 sum = Vector2.zero;
            int count = 0;
            for (int i = 0; i < m.Vertices.Length; i++)
            {
                if (m.Vertices[i].y < minY + m.Height * 0.04f)
                {
                    sum += new Vector2(m.Vertices[i].x, m.Vertices[i].z);
                    count++;
                }
            }

            Vector2 meshBase = count > 0 ? sum / count : Vector2.zero;
            Vector2 jsonBase = new Vector2(spec.trunk_base_xz[0], spec.trunk_base_xz[1]) * unit;
            LastReport.AppendLine($"   {spec.tree_id}: meshBase=({meshBase.x:0.##},{meshBase.y:0.##}) jsonBase=({jsonBase.x:0.##},{jsonBase.y:0.##}) slice={count}");
            // Measured across all nine trees: the FBX x axis is mirrored relative to the json (glTF) coordinates.
            m.SignX = -1f;
            m.SignZ = 1f;

            m.BaseOffset = new Vector3(jsonBase.x * m.SignX, minY, jsonBase.y * m.SignZ);
            return m;
        }

        private static Vector3 MapPoint(float[] p, float unit, Measure m)
        {
            return new Vector3(p[0] * m.SignX * unit, p[1] * unit + m.MinY, p[2] * m.SignZ * unit);
        }

        private static List<TreeMeshDecimator.Prism> BuildPrisms(TreeColliderSpec spec, float unit, Measure m)
        {
            List<TreeMeshDecimator.Prism> list = new List<TreeMeshDecimator.Prism>();
            for (int i = 0; i < spec.trunk_segments.Length; i++)
            {
                TreeSegmentSpec seg = spec.trunk_segments[i];
                list.Add(new TreeMeshDecimator.Prism
                {
                    A = MapPoint(seg.start, unit, m),
                    B = MapPoint(seg.end, unit, m),
                    Radius = seg.radius * unit * 0.9f
                });
            }

            return list;
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Material BuildMaterial(string id, string palette)
        {
            string path = TreeVariantCatalog.MaterialPath(id, palette);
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

            material.name = $"Mat_{id}_{palette}";
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TreeVariantCatalog.TexturePath(id, palette));
            if (texture == null)
            {
                Debug.LogError($"[Deforest] Missing tree palette texture {TreeVariantCatalog.TexturePath(id, palette)}");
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

        private static void BuildVariantPrefab(string id, string palette, GameObject fbx, Mesh lod1, Mesh lod2, Mesh lod3, Material material,
            TreeColliderSpec spec, float unit, Measure measure, List<TreeMeshDecimator.Prism> prisms)
        {
            GameObject root = new GameObject($"{id}_{palette}");
            Vector3 offset = -measure.BaseOffset;

            GameObject lod0Object = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
            lod0Object.name = "LOD0";
            lod0Object.transform.localPosition = offset;
            lod0Object.transform.localRotation = SourceRotation;
            lod0Object.transform.localScale = Vector3.one;
            Renderer[] lod0Renderers = lod0Object.GetComponentsInChildren<Renderer>(true);
            ConfigureRenderers(lod0Renderers, material, true);

            // Shadows only on near LOD0; mid/far LODs skip shadow-map passes.
            Renderer[] lod1Renderers = { BuildLodRenderer(root.transform, "LOD1", lod1, material, offset, false) };
            Renderer[] lod2Renderers = { BuildLodRenderer(root.transform, "LOD2", lod2, material, offset, false) };
            Renderer[] lod3Renderers = { BuildLodRenderer(root.transform, "LOD3", lod3, material, offset, false) };

            GameObject colliders = new GameObject("TrunkColliders");
            colliders.transform.SetParent(root.transform, false);
            float maxRadius = 0f;
            for (int i = 0; i < spec.trunk_segments.Length; i++)
            {
                TreeSegmentSpec seg = spec.trunk_segments[i];
                Vector3 a = MapPoint(seg.start, unit, measure) + offset;
                Vector3 b = MapPoint(seg.end, unit, measure) + offset;
                float radius = seg.radius * unit * ColliderRadiusScale;
                maxRadius = Mathf.Max(maxRadius, radius);
                Vector3 axis = b - a;
                float length = axis.magnitude;

                GameObject go = new GameObject($"TrunkCapsule_{i}");
                go.transform.SetParent(colliders.transform, false);
                go.transform.localPosition = (a + b) * 0.5f;
                go.transform.localRotation = length > 0.001f ? Quaternion.FromToRotation(Vector3.up, axis / length) : Quaternion.identity;
                CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
                capsule.direction = 1;
                capsule.radius = radius;
                capsule.height = length + radius * 2f;
                capsule.center = Vector3.zero;
            }

            TreeVariantInfo info = root.AddComponent<TreeVariantInfo>();
            info.Configure(id, palette, measure.Height, spec.trunk_radius * unit * ColliderRadiusScale, spec.trunk_height * unit);

            LODGroup group = root.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            group.SetLODs(new[]
            {
                new LOD(0.28f, lod0Renderers),
                new LOD(0.11f, lod1Renderers),
                new LOD(0.055f, lod2Renderers),
                new LOD(0.020f, lod3Renderers)
            });
            group.RecalculateBounds();

            string path = TreeVariantCatalog.VariantPrefabPath(id, palette);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static Renderer BuildLodRenderer(Transform parent, string name, Mesh mesh, Material material, Vector3 offset, bool castShadows)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = offset;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            ConfigureRenderers(new Renderer[] { renderer }, material, castShadows);
            return renderer;
        }

        private static void ConfigureRenderers(Renderer[] renderers, Material material, bool castShadows)
        {
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] shared = renderers[r].sharedMaterials;
                if (shared.Length == 0)
                {
                    shared = new Material[1];
                }

                for (int i = 0; i < shared.Length; i++)
                {
                    shared[i] = material;
                }

                renderers[r].sharedMaterials = shared;
                renderers[r].shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderers[r].receiveShadows = true;
                renderers[r].lightProbeUsage = LightProbeUsage.Off;
                renderers[r].reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderers[r].motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }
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

        /// <summary>
        /// Headless checks: every prefab has capsule trunk colliders only (none up in the canopy), and a
        /// horizontal ray at trunk height hits while one through the canopy misses.
        /// </summary>
        public static bool Verify(StringBuilder report)
        {
            bool ok = true;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
                {
                    string id = TreeVariantCatalog.TreeIds[t];
                    TreeColliderSpec spec = TreeColliderSpec.Load(TreeVariantCatalog.TreeDirectory(id), id);
                    for (int p = 0; p < TreeVariantCatalog.Palettes.Length; p++)
                    {
                        string palette = TreeVariantCatalog.Palettes[p];
                        GameObject prefab = LoadVariantPrefab(id, palette);
                        if (prefab == null)
                        {
                            report.AppendLine($"FAIL {id}_{palette}: prefab missing");
                            ok = false;
                            continue;
                        }

                        ok &= VerifyPrefab(prefab, id, palette, spec, report, p == 0);
                    }

                    if (Array.IndexOf(TreeVariantCatalog.CharredTreeIds, id) >= 0)
                    {
                        GameObject charredPrefab = LoadVariantPrefab(id, TreeVariantCatalog.CharredPalette);
                        if (charredPrefab == null)
                        {
                            report.AppendLine($"FAIL {id}_{TreeVariantCatalog.CharredPalette}: prefab missing");
                            ok = false;
                        }
                        else
                        {
                            ok &= VerifyPrefab(charredPrefab, id, TreeVariantCatalog.CharredPalette, spec, report, false);
                        }
                    }
                }
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            return ok;
        }

        private static float TrunkFit(GameObject instance, float trunkTop)
        {
            CapsuleCollider[] capsules = instance.GetComponentsInChildren<CapsuleCollider>(true);
            Transform lod0 = instance.transform.Find("LOD0");
            int total = 0;
            int inside = 0;
            foreach (MeshFilter filter in lod0.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                {
                    continue;
                }

                foreach (Vector3 local in filter.sharedMesh.vertices)
                {
                    Vector3 w = filter.transform.TransformPoint(local);
                    if (w.y > trunkTop * 0.5f)
                    {
                        continue;
                    }

                    total++;
                    for (int c = 0; c < capsules.Length; c++)
                    {
                        CapsuleCollider cap = capsules[c];
                        Vector3 up = cap.transform.up;
                        float half = Mathf.Max(0f, cap.height * 0.5f - cap.radius) * cap.transform.lossyScale.y;
                        Vector3 centre = cap.transform.TransformPoint(cap.center);
                        Vector3 a = centre - up * half;
                        Vector3 axis = up * (half * 2f);
                        float t = axis.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(w - a, axis) / axis.sqrMagnitude) : 0f;
                        if (Vector3.Distance(w, a + axis * t) <= cap.radius * 1.4f)
                        {
                            inside++;
                            break;
                        }
                    }
                }
            }

            return total == 0 ? 1f : inside / (float)total;
        }

        private static bool VerifyPrefab(GameObject prefab, string id, string palette, TreeColliderSpec spec, StringBuilder report, bool detailed)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.position = Vector3.zero;
            Physics.SyncTransforms();
            bool ok = true;
            string label = $"{id}_{palette}";
            try
            {
                TreeVariantInfo info = instance.GetComponent<TreeVariantInfo>();
                if (info == null)
                {
                    report.AppendLine($"FAIL {label}: no TreeVariantInfo");
                    return false;
                }

                Collider[] all = instance.GetComponentsInChildren<Collider>(true);
                int capsules = 0;
                float topOfColliders = 0f;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] is CapsuleCollider)
                    {
                        capsules++;
                        topOfColliders = Mathf.Max(topOfColliders, all[i].bounds.max.y);
                    }
                    else
                    {
                        report.AppendLine($"FAIL {label}: non-capsule collider {all[i].GetType().Name} on {all[i].name}");
                        ok = false;
                    }
                }

                if (capsules < 1)
                {
                    report.AppendLine($"FAIL {label}: no trunk capsule");
                    return false;
                }

                float trunkTop = info.TrunkHeightMeters;
                float height = info.HeightMeters;
                if (topOfColliders > trunkTop + info.TrunkRadiusMeters * 1.2f + 0.2f)
                {
                    report.AppendLine($"FAIL {label}: collider reaches y={topOfColliders:0.00} above trunk top {trunkTop:0.00}");
                    ok = false;
                }

                if (topOfColliders > height * 0.6f)
                {
                    report.AppendLine($"FAIL {label}: collider covers canopy (y={topOfColliders:0.00} of {height:0.00})");
                    ok = false;
                }

                CapsuleCollider mid = instance.GetComponentsInChildren<CapsuleCollider>(true)[Mathf.Min(1, capsules - 1)];
                Vector3 aim = mid.bounds.center;
                Vector3 from = aim + new Vector3(0f, 0f, -height - 6f);
                if (!Physics.Raycast(new Ray(from, Vector3.forward), out RaycastHit hit, height + 20f) || hit.collider.GetComponentInParent<TreeVariantInfo>() != instance.GetComponent<TreeVariantInfo>())
                {
                    report.AppendLine($"FAIL {label}: trunk-height ray at y={aim.y:0.00} missed the trunk");
                    ok = false;
                }

                Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
                Bounds canopy = new Bounds(renderers[0].bounds.center, Vector3.zero);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i].gameObject.name == "LOD0" || renderers[i].transform.IsChildOf(instance.transform.Find("LOD0")))
                    {
                        canopy.Encapsulate(renderers[i].bounds);
                    }
                }

                float canopyY = (trunkTop + height) * 0.5f + info.TrunkRadiusMeters * 0.5f;
                canopyY = Mathf.Max(canopyY, topOfColliders + 0.5f);
                Vector3 canopyAim = new Vector3(canopy.center.x, canopyY, canopy.center.z);
                if (Physics.Raycast(new Ray(canopyAim + new Vector3(0f, 0f, -height - 6f), Vector3.forward), out RaycastHit canopyHit, height + 20f))
                {
                    report.AppendLine($"FAIL {label}: canopy ray at y={canopyY:0.00} hit {canopyHit.collider.name}");
                    ok = false;
                }

                float fit = TrunkFit(instance, trunkTop);
                if (fit < 0.5f)
                {
                    report.AppendLine($"FAIL {label}: only {fit * 100f:0}% of the lower trunk mesh lies inside the capsules");
                    ok = false;
                }

                if (detailed)
                {
                    report.AppendLine($"     trunk fit {fit * 100f:0}% of lower mesh vertices within 1.4x capsule radius");
                    report.AppendLine(
                        $"ok   {id}: capsules={capsules} colliderTop={topOfColliders:0.00}m trunkTop={trunkTop:0.00}m height={height:0.00}m (spec {spec.recommended_ingame_height_m}m) radius={info.TrunkRadiusMeters:0.00}m");
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }

            return ok;
        }
    }
}
