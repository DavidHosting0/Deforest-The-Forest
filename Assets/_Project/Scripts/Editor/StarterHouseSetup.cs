#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Imports the Tripo-generated Starter House ("Trade &amp; Supply") FBX: texture settings, packed
    /// metallic/smoothness map, Standard material and the environment prefab used by the VerticalSlice builder.
    /// Batch: -executeMethod DeforestTheForest.EditorTools.StarterHouseSetup.Run
    /// </summary>
    public static class StarterHouseSetup
    {
        public const string ModelFolder = "Assets/_Project/Art/Models/Buildings/StarterHouse";
        public const string ModelPath = ModelFolder + "/StarterHouse.fbx";
        public const string TextureFolder = ModelFolder + "/Textures";
        public const string MaterialPath = "Assets/_Project/Materials/Mat_StarterHouse.mat";
        public const string PrefabPath = "Assets/_Project/Prefabs/Environment/StarterHouse_Visual.prefab";

        /// <summary>Target footprint width (longest horizontal side) in metres.</summary>
        public const float TargetWidthMeters = 24f;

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
            ti.maxTextureSize = 2048;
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

        /// <summary>
        /// Diagnostic: renders top / front / side views with a metre grid and dumps a downward raycast
        /// height grid of the scaled MeshCollider so walk-in colliders can be authored from real numbers.
        /// -executeMethod DeforestTheForest.EditorTools.StarterHouseSetup.Probe
        /// </summary>
        public static void Probe()
        {
            AssetDatabase.Refresh();
            GameObject prefab = EnsureImported();
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Bounds b = ComputeBounds(go);
            var sb = new StringBuilder();
            sb.AppendLine($"bounds center={b.center} size={b.size} min={b.min} max={b.max}");

            MeshFilter[] mfs = go.GetComponentsInChildren<MeshFilter>(true);
            foreach (MeshFilter mf in mfs)
            {
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                sb.AppendLine($"mesh {mf.name} tris={mf.sharedMesh.triangles.Length / 3} readable={mf.sharedMesh.isReadable}");
            }

            Physics.SyncTransforms();

            float step = 1f;
            for (float z = b.max.z; z >= b.min.z - 0.01f; z -= step)
            {
                var line = new StringBuilder($"z={z,6:0.0} |");
                for (float x = b.min.x; x <= b.max.x + 0.01f; x += step)
                {
                    float top = b.max.y + 1f;
                    var origin = new Vector3(x, top, z);
                    float first = float.NaN;
                    int hits = 0;
                    float lastY = top;
                    string chain = "";
                    for (int i = 0; i < 6; i++)
                    {
                        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 100f))
                        {
                            break;
                        }

                        if (i == 0) first = hit.point.y;
                        hits++;
                        lastY = hit.point.y;
                        chain += (i == 0 ? "" : ">") + hit.point.y.ToString("0.0");
                        origin = hit.point + Vector3.down * 0.02f;
                    }

                    line.Append(hits == 0 ? "   .   " : $" {chain,-6}");
                }

                sb.AppendLine(line.ToString());
            }

            sb.AppendLine("x from " + b.min.x + " step " + step);
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/starterhouse-probe.txt", sb.ToString());

            Capture(go, b, "top", new Vector3(0f, 1f, 0f), new Vector3(0, 90, 0), b.center + Vector3.up * 40f, Mathf.Max(b.extents.x, b.extents.z) * 1.1f, true);
            Capture(go, b, "front", Vector3.zero, new Vector3(0, 0, 0), b.center + new Vector3(0, 0, -40f), b.extents.y * 1.4f, false);
            Capture(go, b, "right", Vector3.zero, new Vector3(0, -90, 0), b.center + new Vector3(40f, 0, 0), b.extents.y * 1.4f, false);
            Capture(go, b, "persp", Vector3.zero, new Vector3(35, 30, 0), b.center + Quaternion.Euler(35, 30, 0) * Vector3.back * 45f, 0f, false);
            EditorApplication.Exit(0);
        }

        public static void ProbeAnchors()
        {
            AssetDatabase.Refresh();
            GameObject prefab = EnsureImported();
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            }

            Physics.SyncTransforms();
            var sb = new StringBuilder();
            sb.AppendLine("FLOOR height (ray down from y=3.2). cols x=-5..10 step 1");
            for (float z = 4f; z >= -10f; z -= 1f)
            {
                var line = new StringBuilder($"z={z,5:0.0} ");
                for (float x = -5f; x <= 10f; x += 1f)
                {
                    line.Append(Physics.Raycast(new Vector3(x, 3.2f, z), Vector3.down, out RaycastHit h, 6f) ? $"{h.point.y,5:0.00}" : "  -- ");
                }

                sb.AppendLine(line.ToString());
            }

            sb.AppendLine("COUNTER scan: horizontal rays toward +z from z=-1, heights 1.4 1.8 2.2 2.6; per x");
            for (float x = -5f; x <= 8f; x += 0.5f)
            {
                var line = new StringBuilder($"x={x,5:0.0} ");
                foreach (float y in new[] { 1.4f, 1.8f, 2.2f, 2.6f, 3.2f })
                {
                    line.Append(Physics.Raycast(new Vector3(x, y, -1f), Vector3.forward, out RaycastHit h, 12f) ? $"{h.point.z,6:0.00}" : "  --  ");
                }

                sb.AppendLine(line.ToString());
            }

            sb.AppendLine("RAILS: floor height along z for x=7..13 (ray down from y=4)");
            for (float z = 3f; z >= -9f; z -= 1f)
            {
                var line = new StringBuilder($"z={z,5:0.0} ");
                for (float x = 6f; x <= 14f; x += 1f)
                {
                    line.Append(Physics.Raycast(new Vector3(x, 4f, z), Vector3.down, out RaycastHit h, 8f) ? $"{h.point.y,5:0.00}" : "  -- ");
                }

                sb.AppendLine(line.ToString());
            }

            File.WriteAllText("Logs/starterhouse-anchors.txt", sb.ToString());
            EditorApplication.Exit(0);
        }

        public static void ProbeWalk()
        {
            AssetDatabase.Refresh();
            GameObject prefab = EnsureImported();
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            }

            Physics.SyncTransforms();
            var sb = new StringBuilder();
            float cell = 0.5f;
            for (float z = 10f; z >= -10f; z -= cell)
            {
                var line = new StringBuilder($"z={z,5:0.0} ");
                for (float x = -12.5f; x <= 14f; x += cell)
                {
                    var c = new Vector3(x, 0f, z);
                    bool blocked = Physics.CheckCapsule(c + Vector3.up * 1.55f, c + Vector3.up * 3.1f, 0.30f);
                    bool groundBelow = Physics.Raycast(c + Vector3.up * 1.5f, Vector3.down, out RaycastHit gh, 3f);
                    bool roofed = Physics.Raycast(c + Vector3.up * 3.2f, Vector3.up, 12f);
                    char ch;
                    if (blocked) ch = '#';
                    else if (!groundBelow) ch = ' ';
                    else ch = roofed ? 'r' : (gh.point.y > 0.8f ? '.' : ',');
                    line.Append(ch);
                }

                sb.AppendLine(line.ToString());
            }

            sb.AppendLine("x from -12.5 step 0.5 (col index*0.5-12.5)");
            File.WriteAllText("Logs/starterhouse-walkmap.txt", sb.ToString());
            EditorApplication.Exit(0);
        }

        private static void Capture(GameObject go, Bounds b, string label, Vector3 unused, Vector3 euler, Vector3 pos, float orthoSize, bool grid)
        {
            var lightGo = new GameObject("Sun");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.6f, 0.62f, 0.66f);

            var camGo = new GameObject("Cam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.78f, 0.92f);
            camGo.transform.position = pos;
            if (label == "top")
            {
                camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else if (label == "persp")
            {
                camGo.transform.position = b.center + new Vector3(18f, 22f, -36f);
                camGo.transform.LookAt(b.center);
            }
            else
            {
                camGo.transform.rotation = Quaternion.Euler(euler);
            }

            if (orthoSize > 0f)
            {
                cam.orthographic = true;
                cam.orthographicSize = orthoSize;
            }
            else
            {
                cam.fieldOfView = 40f;
            }

            int w = 1400, h = 1400;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            if (grid && orthoSize > 0f)
            {
                float pxPerM = h / (2f * orthoSize);
                for (int m = -40; m <= 40; m += 2)
                {
                    int px = Mathf.RoundToInt(w * 0.5f + (m - b.center.x) * pxPerM);
                    int pz = Mathf.RoundToInt(h * 0.5f + (m - b.center.z) * pxPerM);
                    Color c = m == 0 ? Color.red : (m % 4 == 0 ? new Color(0f, 0f, 0f, 1f) : new Color(1f, 1f, 1f, 1f));
                    if (px >= 0 && px < w) for (int y = 0; y < h; y += 2) tex.SetPixel(px, y, c);
                    if (pz >= 0 && pz < h) for (int x = 0; x < w; x += 2) tex.SetPixel(x, pz, c);
                }
            }

            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes($"Logs/starterhouse-probe-{label}.png", tex.EncodeToPNG());
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
        }
    }
}
#endif
