#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Imports the Tripo-generated Kreissaege FBX: texture settings, packed metallic/smoothness map,
    /// URP Lit material and the runtime visual prefab used by FactoryMachineVisualFactory.
    /// Batch: -executeMethod DeforestTheForest.EditorTools.SawmillTripoSetup.Run
    /// </summary>
    public static class SawmillTripoSetup
    {
        public const string ModelFolder = "Assets/_Project/Art/Models/Machines/Sawmill";
        public const string ModelPath = ModelFolder + "/Sawmill_Kreissaege.fbx";
        public const string BodyModelPath = ModelFolder + "/Sawmill_Kreissaege_Body.fbx";
        public const string BladeModelPath = ModelFolder + "/Sawmill_Kreissaege_Blade.fbx";
        public const string TextureFolder = ModelFolder + "/Textures";
        public const string MaterialPath = "Assets/_Project/Materials/Mat_Sawmill_Kreissaege.mat";
        public const string ResourcesFolder = "Assets/_Project/Resources/Machines";
        public const string PrefabPath = ResourcesFolder + "/Machine_Kreissaege_Station.prefab";

        /// <summary>Longest horizontal side of the machine in metres (belt ports sit just outside this footprint).</summary>
        private const float TargetWidthMeters = 3.4f;

        [MenuItem("Tools/Deforest/Setup Sawmill Tripo Model")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            ConfigureTextures();
            ConfigureModel(ModelPath);
            ConfigureModel(BodyModelPath);
            ConfigureModel(BladeModelPath);
            Material material = BuildMaterial();
            BuildPrefab(material);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Deforest] Sawmill Tripo setup done.");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        public static void Probe()
        {
            AssetDatabase.Refresh();
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (fbx == null)
            {
                Debug.LogError("[Deforest] Probe: FBX not found " + ModelPath);
                EditorApplication.Exit(1);
                return;
            }

            foreach (MeshFilter mf in fbx.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh m = mf.sharedMesh;
                Debug.Log($"[Deforest] Probe mesh '{mf.name}' tris={m.triangles.Length / 3} bounds center={m.bounds.center} size={m.bounds.size} localScale={mf.transform.localScale} localRot={mf.transform.localEulerAngles} materials={mf.GetComponent<MeshRenderer>()?.sharedMaterials.Length}");
            }

            Debug.Log("[Deforest] Probe root scale " + fbx.transform.localScale + " rot " + fbx.transform.localEulerAngles);
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// Renders the sawmill (via the real FactoryMachineVisualFactory path) next to a 1.8 m capsule and the
        /// primitive Holzspalter for scale. Needs a GPU (no -nographics).
        /// -executeMethod DeforestTheForest.EditorTools.SawmillTripoSetup.CapturePreview -capturePath out.png
        /// </summary>
        public static void CapturePreview()
        {
            string outPath = "Logs/sawmill-scene-preview.png";
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-capturePath") outPath = args[i + 1];
            }

            UnityEngine.SceneManagement.Scene scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(2f, 1f, 2f);
            ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.30f, 0.45f, 0.25f) };

            var sawRoot = new GameObject("SawmillMachine");
            sawRoot.transform.position = Vector3.zero;
            DeForest.Factory.FactoryMachineVisualFactory.BuildInto(sawRoot, "kreissaege_station");

            var other = new GameObject("HolzspalterPrimitive");
            other.transform.position = new Vector3(5f, 0f, 1f);
            DeForest.Factory.FactoryMachineVisualFactory.BuildInto(other, "holzspalter");

            var player = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            player.name = "Player1.8m";
            player.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f);
            player.transform.position = new Vector3(-1.9f, 0.9f, -0.9f);

            var lightGo = new GameObject("Sun");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.62f);

            var camGo = new GameObject("Cam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.78f, 0.92f);
            cam.fieldOfView = 40f;
            camGo.transform.position = new Vector3(3.6f, 2.9f, -5.2f);
            camGo.transform.LookAt(new Vector3(1.2f, 0.7f, 0f));

            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".");
            File.WriteAllBytes(outPath, tex.EncodeToPNG());

            int missing = 0;
            foreach (Renderer r in sawRoot.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) missing++;
                }
            }

            Debug.Log($"[Deforest] Sawmill preview written {outPath}; missingMaterials={missing}; sawVisualChildren={sawRoot.transform.childCount}; prefabVisual={(sawRoot.transform.Find("FactoryMachineVisual/Model") != null)}");
            EditorApplication.Exit(0);
        }

        private static string TexPath(string suffix, string ext = ".jpg")
        {
            return TextureFolder + "/Sawmill_Kreissaege_" + suffix + ext;
        }

        private static void ConfigureTextures()
        {
            SetTexture(TexPath("basecolor"), srgb: true, normal: false);
            SetTexture(TexPath("normal"), srgb: false, normal: true);
            SetTexture(TexPath("metallic"), srgb: false, normal: false);
            SetTexture(TexPath("roughness"), srgb: false, normal: false);
            SetTexture(TexPath("rm"), srgb: false, normal: false);

            string packedPath = TexPath("metallicSmoothness", ".png");
            WritePackedMetallicSmoothness(packedPath);
            AssetDatabase.ImportAsset(packedPath, ImportAssetOptions.ForceUpdate);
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

            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = 2048;
            ti.isReadable = false;
            ti.SaveAndReimport();
        }

        private static void WritePackedMetallicSmoothness(string assetPath)
        {
            string metallicFile = TexPath("metallic");
            string roughnessFile = TexPath("roughness");
            var metallic = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            var rough = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            ImageConversion.LoadImage(metallic, File.ReadAllBytes(metallicFile));
            ImageConversion.LoadImage(rough, File.ReadAllBytes(roughnessFile));

            if (metallic.width != rough.width || metallic.height != rough.height)
            {
                rough = Resize(rough, metallic.width, metallic.height);
            }

            Color32[] m = metallic.GetPixels32();
            Color32[] r = rough.GetPixels32();
            var packed = new Color32[m.Length];
            for (int i = 0; i < m.Length; i++)
            {
                byte smooth = (byte)(255 - r[i].r);
                packed[i] = new Color32(m[i].r, 0, 0, smooth);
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
            // The project runs the built-in pipeline (no URP package); prefer URP Lit when it is installed.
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
                mat = new Material(shader) { name = "Mat_Sawmill_Kreissaege" };
            }

            mat.shader = shader;
            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("basecolor"));
            Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath("normal"));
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
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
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
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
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
                Debug.LogError("[Deforest] Cannot build sawmill prefab (fbx/material missing).");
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

            var root = new GameObject("Machine_Kreissaege_Station");
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            var reference = (GameObject)PrefabUtility.InstantiatePrefab(fbx, model.transform);
            reference.name = "Reference";
            model.transform.localPosition = Vector3.zero;
            // Belts run along X, so the saw shaft must point along Z (log passes under the blade edge).
            model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Bounds raw = ComputeBounds(model);
            float longest = Mathf.Max(raw.size.x, raw.size.z);
            float scale = longest > 0.0001f ? TargetWidthMeters / longest : 1f;
            model.transform.localScale = Vector3.one * scale;

            // Pivot bottom-centre: shift so the footprint centre sits at the origin and the base on y = 0.
            Bounds scaled = ComputeBounds(model);
            model.transform.localPosition = new Vector3(-scaled.center.x, -scaled.min.y, -scaled.center.z);
            scaled = ComputeBounds(model);

            // Body and blade FBX share the pivot of the single-mesh FBX, so the footprint above still applies to both.
            GameObject bodyFbx = AssetDatabase.LoadAssetAtPath<GameObject>(BodyModelPath);
            GameObject bladeFbx = AssetDatabase.LoadAssetAtPath<GameObject>(BladeModelPath);
            Transform bladeInstance = null;
            if (bodyFbx != null && bladeFbx != null)
            {
                Object.DestroyImmediate(reference);
                var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyFbx, model.transform);
                body.name = "Body";
                var blade = (GameObject)PrefabUtility.InstantiatePrefab(bladeFbx, model.transform);
                blade.name = "Blade";
                bladeInstance = blade.transform;
            }
            else
            {
                reference.name = "Body";
                Debug.LogWarning("[Deforest] Body/Blade FBX missing: using the single-mesh FBX with the procedural blade fallback.");
            }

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

            BoxCollider box = root.AddComponent<BoxCollider>();
            Vector3 localCenter = root.transform.InverseTransformPoint(scaled.center);
            box.center = localCenter;
            box.size = scaled.size;

            ConfigureAnimator(root, model, scaled, BuildBladeMaterial(), bladeInstance);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[Deforest] Sawmill prefab: scale={scale:F4} size={scaled.size} (raw {raw.size})");
        }

        // Calibration of the Tripo mesh, as fractions of the scaled bounds so they survive a width change.
        // Shaft axis = local Z, blade plane = XY, blade sits slightly in front of the footprint centre (-Z, towards the control box).
        private static readonly Vector3 BladeCenterFraction = new Vector3(0f, 0.6215f, -0.0882f);
        private const float BladeTipRadiusPerHeight = 0.378f;
        private const float BladeRootRadiusPerHeight = 0.330f;
        private const float BladeThicknessPerHeight = 0.104f;
        private static readonly Vector3 LampFraction = new Vector3(-0.22f, 0.354f, -0.38f);
        private static readonly Vector3 DustFraction = new Vector3(0.06f, 0.38f, -0.0882f);

        /// <summary>Node names that mark a real, separately exported blade mesh inside the FBX.</summary>
        private static readonly string[] BladeNodeHints = { "blade", "saegeblatt", "sägeblatt", "sawdisc", "saw_disc" };

        private static Material BuildBladeMaterial()
        {
            const string path = "Assets/_Project/Materials/Mat_Sawmill_Blade.mat";
            Shader shader = Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = "Mat_Sawmill_Blade" };
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.color = new Color(0.70f, 0.72f, 0.76f);
            mat.SetFloat("_Metallic", 0.85f);
            mat.SetFloat("_Glossiness", 0.58f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Transform FindBladeNode(GameObject model)
        {
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length < 2)
            {
                return null;
            }

            foreach (Renderer r in renderers)
            {
                string n = r.gameObject.name.ToLowerInvariant();
                foreach (string hint in BladeNodeHints)
                {
                    if (n.Contains(hint))
                    {
                        return r.transform;
                    }
                }
            }

            return null;
        }

        private static void ConfigureAnimator(GameObject root, GameObject model, Bounds scaled, Material bladeMaterial, Transform bladeInstance)
        {
            SawmillAnimator animator = root.AddComponent<SawmillAnimator>();
            var so = new SerializedObject(animator);
            Vector3 size = scaled.size;
            Vector3 center = scaled.center;
            float minY = scaled.min.y;
            float height = size.y;

            Vector3 Frac(Vector3 f) => new Vector3(center.x + f.x * size.x, minY + f.y * height, center.z + f.z * size.z);

            so.FindProperty("vibrationTarget").objectReferenceValue = model.transform;
            so.FindProperty("bladeMaterial").objectReferenceValue = bladeMaterial;
            so.FindProperty("proceduralCenter").vector3Value = Frac(BladeCenterFraction);
            so.FindProperty("proceduralTipRadius").floatValue = BladeTipRadiusPerHeight * height;
            so.FindProperty("proceduralRootRadius").floatValue = BladeRootRadiusPerHeight * height;
            so.FindProperty("proceduralThickness").floatValue = BladeThicknessPerHeight * height;
            so.FindProperty("lampLocalPosition").vector3Value = Frac(LampFraction);
            so.FindProperty("dustLocalPosition").vector3Value = Frac(DustFraction);

            Transform bladeNode = bladeInstance != null ? bladeInstance : FindBladeNode(model);
            if (bladeInstance != null)
            {
                // The blade FBX has its origin at the hub and spins around its local X; that is the root Z shaft axis after the Y 90 turn.
                so.FindProperty("bladeMode").enumValueIndex = (int)SawmillBladeMode.SeparatePart;
                so.FindProperty("bladePart").objectReferenceValue = bladeInstance;
                so.FindProperty("bladePivotLocal").vector3Value = Vector3.zero;
                Debug.Log("[Deforest] Sawmill blade: separate Blade FBX spins around its hub; procedural disc stays as fallback only.");
            }
            else if (bladeNode != null)
            {
                Bounds partBounds = bladeNode.GetComponentInChildren<Renderer>(true).bounds;
                so.FindProperty("bladeMode").enumValueIndex = (int)SawmillBladeMode.SeparatePart;
                so.FindProperty("bladePart").objectReferenceValue = bladeNode;
                so.FindProperty("bladePivotLocal").vector3Value = bladeNode.InverseTransformPoint(partBounds.center);
                Debug.Log($"[Deforest] Sawmill blade: separate part '{bladeNode.name}' will spin (pivot {partBounds.center}).");
            }
            else
            {
                so.FindProperty("bladeMode").enumValueIndex = (int)SawmillBladeMode.Procedural;
                Debug.Log("[Deforest] Sawmill blade: no separate blade node in the FBX, using the procedural disc fallback.");
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Bounds ComputeBounds(GameObject go)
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
