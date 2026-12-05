#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Imports Tripo LogSplitter / Stammzerteiler FBX, applies PBR textures, builds
    /// Resources prefab used by <see cref="FactoryMachineVisualFactory"/>.
    /// Batch: -executeMethod DeforestTheForest.EditorTools.StammzerteilerTripoSetup.Run
    /// </summary>
    public static class StammzerteilerTripoSetup
    {
        public const string ModelFolder = "Assets/_Project/Art/Models/Machines/LogSplitter";
        public const string ModelPath = ModelFolder + "/LogSplitter.fbx";
        public const string TextureFolder = ModelFolder + "/Textures";
        public const string PreviewPath = ModelFolder + "/LogSplitter_thumbnail.png";
        public const string MaterialPath = "Assets/_Project/Materials/Mat_Stammzerteiler.mat";
        public const string ResourcesFolder = "Assets/_Project/Resources/Machines";
        public const string PrefabPath = ResourcesFolder + "/Machine_Stammzerteiler.prefab";

        /// <summary>
        /// After Y+90° alignment to factory belt (+X feed): datasheet length 6 along X,
        /// width 3 along Z, height 3 along Y. Raw Tripo Unity AABB is ~3×3×6 (X×Y×Z).
        /// </summary>
        public static readonly Vector3 VisualSizeMeters = new Vector3(6f, 3f, 3f);

        [MenuItem("Tools/Deforest/Setup Stammzerteiler Tripo Model")]
        public static void Run()
        {
            AssetDatabase.Refresh();

            if (AssetDatabase.LoadAssetAtPath<Object>(ModelPath) == null)
            {
                Debug.LogError("[Deforest] LogSplitter.fbx missing at " + ModelPath);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            ConfigureTextures();
            ConfigurePreviewSprite();
            ConfigureModel(ModelPath);
            Material material = BuildMaterial();
            BuildPrefab(material);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Deforest] Stammzerteiler Tripo setup done → " + PrefabPath);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static string TexPath(string suffix, string ext)
        {
            return TextureFolder + "/LogSplitter_" + suffix + ext;
        }

        private static void ConfigureTextures()
        {
            SetTexture(TexPath("basecolor", ".png"), srgb: true, normal: false);
            SetTexture(TexPath("normal", ".png"), srgb: false, normal: true);
            SetTexture(TexPath("metallicRoughness", ".png"), srgb: false, normal: false);
            SetTexture(TexPath("metallicSmoothness", ".png"), srgb: false, normal: false, alpha: true);
        }

        private static void ConfigurePreviewSprite()
        {
            TextureImporter ti = AssetImporter.GetAtPath(PreviewPath) as TextureImporter;
            if (ti == null)
            {
                Debug.LogWarning("[Deforest] LogSplitter_thumbnail.png importer missing.");
                return;
            }

            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.maxTextureSize = 1024;
            ti.SaveAndReimport();
        }

        private static void SetTexture(string path, bool srgb, bool normal, bool alpha = false)
        {
            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null)
            {
                Debug.LogWarning("[Deforest] Missing texture " + path);
                return;
            }

            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = 2048;
            ti.isReadable = false;
            ti.SaveAndReimport();
        }

        private static void ConfigureModel(string path)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                Debug.LogWarning("[Deforest] No model importer for " + path);
                return;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.isReadable = false;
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
            Shader urp = Shader.Find("Universal Render Pipeline/Lit");
            Shader shader = urp != null ? urp : Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("[Deforest] Neither URP Lit nor Standard shader found.");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader) { name = "Mat_Stammzerteiler" };
            }

            mat.shader = shader;
            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("basecolor", ".png"));
            Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("normal", ".png"));
            Texture2D msTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("metallicSmoothness", ".png"));

            if (urp != null)
            {
                mat.SetTexture("_BaseMap", baseTex);
                mat.SetColor("_BaseColor", Color.white);
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_MetallicGlossMap", msTex);
                mat.SetFloat("_Metallic", 1f);
                mat.SetFloat("_Smoothness", 1f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                mat.SetTexture("_MainTex", baseTex);
                mat.SetColor("_Color", Color.white);
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_MetallicGlossMap", msTex);
                mat.SetFloat("_Metallic", 1f);
                mat.SetFloat("_Glossiness", 1f);
                mat.SetFloat("_GlossMapScale", 1f);
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }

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

        private static void BuildPrefab(Material material)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (fbx == null || material == null)
            {
                Debug.LogError("[Deforest] Cannot build Stammzerteiler prefab (fbx/material missing).");
                return;
            }

            if (!AssetDatabase.IsValidFolder("Assets/_Project/Resources"))
            {
                AssetDatabase.CreateFolder("Assets/_Project", "Resources");
            }

            if (!AssetDatabase.IsValidFolder(ResourcesFolder))
            {
                AssetDatabase.CreateFolder("Assets/_Project/Resources", "Machines");
            }

            var root = new GameObject("Machine_Stammzerteiler");
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            var reference = (GameObject)PrefabUtility.InstantiatePrefab(fbx, model.transform);
            reference.name = "Reference";

            // Raw Tripo Unity AABB ~3×3×6 (width×height×length on Z). Rotate so length aligns with factory +X feed.
            model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    mats[m] = material;
                }

                renderers[i].sharedMaterials = mats;
            }

            // Bounds in root local space (root has identity transform; model may be rotated).
            Bounds bounds = ComputeLocalBounds(root.transform, root);
            model.transform.localPosition += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            bounds = ComputeLocalBounds(root.transform, root);

            BoxCollider box = root.GetComponent<BoxCollider>();
            if (box == null)
            {
                box = root.AddComponent<BoxCollider>();
            }

            box.size = bounds.size;
            box.center = bounds.center;
            box.isTrigger = false;

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Debug.Log(
                "[Deforest] Stammzerteiler prefab size=" + bounds.size +
                " saw=" + (FindNamed(prefab, "SawBlade") != null) +
                " rollers=" + (FindNamed(prefab, "Rollers") != null));
        }

        private static Transform FindNamed(GameObject root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t;
            }

            return null;
        }

        /// <summary>Axis-aligned bounds of all renderers expressed in <paramref name="space"/> local coords.</summary>
        private static Bounds ComputeLocalBounds(Transform space, GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return new Bounds(Vector3.zero, Vector3.zero);
            }

            bool init = false;
            Bounds local = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                Bounds wb = renderers[i].bounds;
                Vector3 c = wb.center;
                Vector3 e = wb.extents;
                for (int x = -1; x <= 1; x += 2)
                {
                    for (int y = -1; y <= 1; y += 2)
                    {
                        for (int z = -1; z <= 1; z += 2)
                        {
                            Vector3 world = c + new Vector3(e.x * x, e.y * y, e.z * z);
                            Vector3 lp = space.InverseTransformPoint(world);
                            if (!init)
                            {
                                local = new Bounds(lp, Vector3.zero);
                                init = true;
                            }
                            else
                            {
                                local.Encapsulate(lp);
                            }
                        }
                    }
                }
            }

            return local;
        }
    }
}
#endif

