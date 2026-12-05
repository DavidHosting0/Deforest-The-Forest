#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Imports the Tripo-generated starter cabin FBX (green plank walls, open workshop/carport, metal roof):
    /// texture settings, packed metallic/smoothness map, Standard material and the environment prefab used by
    /// the VerticalSlice builder. Batch: -executeMethod DeforestTheForest.EditorTools.StarterHouseSetup.Run
    /// </summary>
    public static class StarterHouseSetup
    {
        public const string ModelFolder = "Assets/_Project/Art/Models/Buildings/StarterHouse";
        public const string ModelPath = ModelFolder + "/StarterHouse.fbx";
        public const string TextureFolder = ModelFolder + "/Textures";
        public const string MaterialPath = "Assets/_Project/Materials/Mat_StarterHouse.mat";
        public const string PrefabPath = "Assets/_Project/Prefabs/Environment/StarterHouse_Visual.prefab";

        /// <summary>Target footprint width (longest horizontal side) in metres (player-scale ~0.5 of the original 24 m hub).</summary>
        public const float TargetWidthMeters = 12.0f;

        /// <summary>
        /// Prefab-local anchors for the cabin hub: doors/ramp face -Z, lean-to workshop on +X, log pile on -X.
        /// XZ are scaled with <see cref="TargetWidthMeters"/>; Y stays player-height for interactables.
        /// </summary>
        public static readonly System.Collections.Generic.KeyValuePair<string, Vector3>[] Anchors =
        {
            new System.Collections.Generic.KeyValuePair<string, Vector3>("Spawn", new Vector3(0.0f, 1.15f, -3.75f)),
            new System.Collections.Generic.KeyValuePair<string, Vector3>("ToolShop", new Vector3(2.75f, 2.0f, 0.25f)),
            new System.Collections.Generic.KeyValuePair<string, Vector3>("UpgradeShop", new Vector3(0.1f, 2.0f, 0.6f)),
            new System.Collections.Generic.KeyValuePair<string, Vector3>("VehicleSpawn", new Vector3(0.0f, 1.2f, -5.0f)),
            new System.Collections.Generic.KeyValuePair<string, Vector3>("DeliveryZone", new Vector3(0.0f, 1.6f, -2.75f)),
            new System.Collections.Generic.KeyValuePair<string, Vector3>("ConveyorPort", new Vector3(-3.75f, 0.4f, -0.75f)),
        };

        [MenuItem("Tools/Deforest/Setup Starter House Model")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            EnsureImported();
            Debug.Log("[Deforest] Starter house setup done.");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        /// <summary>Idempotent: textures, packed map, model importer, material and visual prefab.</summary>
        public static GameObject EnsureImported()
        {
            ConfigureTextures();
            ConfigureModel();
            Material material = BuildMaterial();
            return BuildPrefab(material);
        }

        private static string TexPath(string suffix, string ext = ".jpg")
        {
            return TextureFolder + "/StarterHouse_" + suffix + ext;
        }

        private static void ConfigureTextures()
        {
            string packedPath = TexPath("metallicSmoothness", ".png");
            if (!File.Exists(packedPath))
            {
                WritePackedMetallicSmoothness(packedPath);
                AssetDatabase.ImportAsset(packedPath, ImportAssetOptions.ForceUpdate);
            }

            SetTexture(TexPath("basecolor"), srgb: true, normal: false);
            SetTexture(TexPath("normal"), srgb: false, normal: true);
            SetTexture(TexPath("metallic"), srgb: false, normal: false);
            SetTexture(TexPath("roughness"), srgb: false, normal: false);
            SetTexture(TexPath("rm"), srgb: false, normal: false);
            SetTexture(packedPath, srgb: false, normal: false, alpha: true);
        }

        private static void SetTexture(string path, bool srgb, bool normal, bool alpha = false)
        {
            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null)
            {
                Debug.LogError("[Deforest] Missing texture importer " + path);
                return;
            }

            bool dirty = false;
            TextureImporterType wantType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            TextureImporterAlphaSource wantAlpha = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            if (ti.textureType != wantType || ti.sRGBTexture != srgb || ti.alphaSource != wantAlpha ||
                ti.maxTextureSize != 2048 || !ti.mipmapEnabled)
            {
                dirty = true;
            }

            if (!dirty)
            {
                return;
            }

            ti.textureType = wantType;
            ti.sRGBTexture = srgb;
            ti.alphaSource = wantAlpha;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = 8192;
            ti.isReadable = false;
            ti.SaveAndReimport();
        }

        /// <summary>Unity Standard: R = metallic, A = smoothness (1 - roughness).</summary>
        private static void WritePackedMetallicSmoothness(string assetPath)
        {
            var metallic = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            var rough = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            ImageConversion.LoadImage(metallic, File.ReadAllBytes(TexPath("metallic")));
            ImageConversion.LoadImage(rough, File.ReadAllBytes(TexPath("roughness")));

            if (metallic.width != rough.width || metallic.height != rough.height)
            {
                Debug.LogWarning("[Deforest] Starter house metallic/roughness sizes differ; roughness resampled.");
                rough = Resize(rough, metallic.width, metallic.height);
            }

            Color32[] m = metallic.GetPixels32();
            Color32[] r = rough.GetPixels32();
            var packed = new Color32[m.Length];
            for (int i = 0; i < m.Length; i++)
            {
                packed[i] = new Color32(m[i].r, 0, 0, (byte)(255 - r[i].r));
            }

            var outTex = new Texture2D(metallic.width, metallic.height, TextureFormat.RGBA32, false, true);
            outTex.SetPixels32(packed);
            outTex.Apply();
            File.WriteAllBytes(assetPath, outTex.EncodeToPNG());
            Object.DestroyImmediate(metallic);
            Object.DestroyImmediate(rough);
            Object.DestroyImmediate(outTex);
        }

        private static Texture2D Resize(Texture2D src, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            dst.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return dst;
        }

        private static void ConfigureModel()
        {
            ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[Deforest] Missing model importer " + ModelPath);
                return;
            }

            bool already = importer.materialImportMode == ModelImporterMaterialImportMode.None && importer.isReadable &&
                           !importer.addCollider && importer.bakeAxisConversion;
            if (already)
            {
                return;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            // Readable so the walk-in MeshCollider cooks identically in the editor and in player builds.
            importer.isReadable = true;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importBlendShapes = false;
            importer.importVisibility = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.addCollider = false;
            importer.bakeAxisConversion = true;
            importer.SaveAndReimport();
        }

        private static Material BuildMaterial()
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("[Deforest] Standard shader not found.");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader) { name = "Mat_StarterHouse" };
            }

            mat.shader = shader;
            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("basecolor"));
            Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("normal"));
            Texture2D msTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("metallicSmoothness", ".png"));

            mat.SetTexture("_MainTex", baseTex);
            mat.SetColor("_Color", Color.white);
            mat.SetTexture("_BumpMap", normalTex);
            mat.SetFloat("_BumpScale", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", msTex);
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Glossiness", 1f);
            mat.SetFloat("_GlossMapScale", 1f);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.EnableKeyword("_METALLICGLOSSMAP");

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        /// <summary>Visual-only prefab: FBX scaled to <see cref="TargetWidthMeters"/>, base on y = 0, footprint centred.</summary>
        private static GameObject BuildPrefab(Material material)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (fbx == null || material == null)
            {
                Debug.LogError("[Deforest] Cannot build starter house prefab (fbx/material missing).");
                return null;
            }

            var root = new GameObject("StarterHouse_Visual");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
            model.name = "Model";

            Bounds raw = ComputeBounds(model);
            float longest = Mathf.Max(raw.size.x, raw.size.z);
            float scale = longest > 0.0001f ? TargetWidthMeters / longest : 1f;
            model.transform.localScale = Vector3.one * scale;

            Bounds scaled = ComputeBounds(model);
            model.transform.localPosition = new Vector3(-scaled.center.x, -scaled.min.y, -scaled.center.z);
            scaled = ComputeBounds(model);

            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++)
                {
                    mats[i] = material;
                }

                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }

            foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                MeshCollider mc = mf.gameObject.GetComponent<MeshCollider>();
                if (mc == null)
                {
                    mc = mf.gameObject.AddComponent<MeshCollider>();
                }

                mc.sharedMesh = mf.sharedMesh;
                mc.convex = false;
            }

            Transform anchors = new GameObject("Anchors").transform;
            anchors.SetParent(root.transform, false);
            foreach (var a in Anchors)
            {
                var t = new GameObject(a.Key).transform;
                t.SetParent(anchors, false);
                t.localPosition = a.Value;
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[Deforest] Starter house prefab: scale={scale:F4} size={scaled.size} (raw {raw.size})");
            return saved;
        }

        internal static Bounds ComputeBounds(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++)
            {
                b.Encapsulate(rs[i].bounds);
            }

            return b;
        }

    }
}
#endif
