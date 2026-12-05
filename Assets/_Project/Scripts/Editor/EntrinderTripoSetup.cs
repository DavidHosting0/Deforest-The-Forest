#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Imports Tripo Entrinder FBX (from Entrinder.glb), applies PBR textures, builds
    /// Resources prefab used by <see cref="FactoryMachineVisualFactory"/>.
    /// Batch: -executeMethod DeforestTheForest.EditorTools.EntrinderTripoSetup.Run
    /// </summary>
    public static class EntrinderTripoSetup
    {
        public const string ModelFolder = "Assets/_Project/Art/Models/Machines/Entrinder";
        public const string ModelPath = ModelFolder + "/Entrinder.fbx";
        public const string GlbPath = ModelFolder + "/Entrinder.glb";
        public const string TextureFolder = ModelFolder + "/Textures";
        public const string PreviewPath = ModelFolder + "/Entrinder_preview.png";
        public const string MaterialPath = "Assets/_Project/Materials/Mat_Entrinder.mat";
        public const string ResourcesFolder = "Assets/_Project/Resources/Machines";
        public const string PrefabPath = ResourcesFolder + "/Machine_Entrinder.prefab";

        /// <summary>World size from Tripo transform (metres). Datasheet 4×2×3 is logical; visual includes walkway.</summary>
        public static readonly Vector3 VisualSizeMeters = new Vector3(6.0f, 2.28f, 2.69f);

        [MenuItem("Tools/Deforest/Setup Entrinder Tripo Model")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            if (!File.Exists(ModelPath.Replace("Assets/", Application.dataPath + "/").Replace('/', Path.DirectorySeparatorChar)) &&
                !File.Exists(Path.GetFullPath(ModelPath)))
            {
                // Allow relative project path check via AssetDatabase after refresh.
            }

            if (AssetDatabase.LoadAssetAtPath<Object>(ModelPath) == null)
            {
                Debug.LogError("[Deforest] Entrinder.fbx missing at " + ModelPath + " — convert Entrinder.glb first.");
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
            Debug.Log("[Deforest] Entrinder Tripo setup done → " + PrefabPath);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static string TexPath(string suffix, string ext)
        {
            return TextureFolder + "/Entrinder_" + suffix + ext;
        }

        private static void ConfigureTextures()
        {
            SetTexture(TexPath("basecolor", ".jpg"), srgb: true, normal: false);
            SetTexture(TexPath("normal", ".png"), srgb: false, normal: true);
            SetTexture(TexPath("orm", ".jpg"), srgb: false, normal: false);
            SetTexture(TexPath("metallicSmoothness", ".png"), srgb: false, normal: false, alpha: true);
        }

        private static void ConfigurePreviewSprite()
        {
            TextureImporter ti = AssetImporter.GetAtPath(PreviewPath) as TextureImporter;
            if (ti == null)
            {
                Debug.LogWarning("[Deforest] Entrinder_preview.png importer missing.");
                return;
            }

            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.maxTextureSize = 2048;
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
                mat = new Material(shader) { name = "Mat_Entrinder" };
            }

            mat.shader = shader;
            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("basecolor", ".jpg"));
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
                Debug.LogError("[Deforest] Cannot build Entrinder prefab (fbx/material missing).");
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

            var root = new GameObject("Machine_Entrinder");
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            var reference = (GameObject)PrefabUtility.InstantiatePrefab(fbx, model.transform);
            reference.name = "Reference";

            // Apply PBR material to every renderer; keep Roller_* node names for RotatingParts.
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

            // Model is already pivot-grounded centre (~6×2.28×2.69). Re-centre if Blender shifted.
            Bounds bounds = ComputeBounds(model);
            model.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            bounds = ComputeBounds(model);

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
            Debug.Log(
                "[Deforest] Entrinder prefab size=" + bounds.size +
                " rollers=" + CountNamed(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), "Roller_"));
        }

        private static int CountNamed(GameObject root, string prefix)
        {
            if (root == null) return 0;
            int n = 0;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith(prefix)) n++;
            }

            return n;
        }

        private static Bounds ComputeBounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return new Bounds(go.transform.position, Vector3.zero);
            }

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                b.Encapsulate(renderers[i].bounds);
            }

            // Convert to local space of go.
            Vector3 localCenter = go.transform.InverseTransformPoint(b.center);
            Vector3 localSize = go.transform.InverseTransformVector(b.size);
            localSize = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y), Mathf.Abs(localSize.z));
            return new Bounds(localCenter, localSize);
        }
    }
}
#endif
