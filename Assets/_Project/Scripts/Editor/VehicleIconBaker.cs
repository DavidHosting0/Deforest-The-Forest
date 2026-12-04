using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Renders the 14 vehicle prefabs into transparent thumbnails (<c>Art/UI/VehicleIcons/&lt;Id&gt;.png</c>) for the Garage UI
    /// and binds them to <see cref="VehicleDefinitionSO.icon"/>. Uses an isolated empty scene, so the open scene is replaced
    /// only when run from the CLI.
    /// Menu: Deforest/Vehicles/Bake Garage Icons.  CLI: -executeMethod DeforestTheForest.EditorTools.VehicleIconBaker.BakeAllCli
    /// </summary>
    public static class VehicleIconBaker
    {
        private const int Width = 768;
        private const int Height = 576;
        private const float Fov = 28f;
        private const float YawDegrees = 142f;
        private const float PitchDegrees = 13f;

        [MenuItem("Deforest/Vehicles/Bake Garage Icons")]
        public static void BakeFromMenu()
        {
            if (!EditorUtility.DisplayDialog("Garage-Icons rendern",
                    "Die aktuelle Szene wird verlassen (ungespeicherte Änderungen gehen verloren). Fortfahren?", "Rendern", "Abbrechen"))
            {
                return;
            }

            int baked = Bake();
            Debug.Log("[VehicleIconBaker] Baked " + baked + " icons. Reopen your scene.");
        }

        public static void BakeAllCli()
        {
            int code = 0;
            try
            {
                int baked = Bake();
                Debug.Log("[VehicleIconBaker] Baked " + baked + " icons.");
                if (baked != VehicleAssetBuilder.VehicleIds.Length) code = 2;
            }
            catch (Exception ex)
            {
                Debug.LogError("[VehicleIconBaker] " + ex);
                code = 1;
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        public static int Bake()
        {
            Directory.CreateDirectory(VehicleAssetBuilder.IconFolder);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject rig = new GameObject("IconBakeRig");
            Light key = new GameObject("Key", typeof(Light)).GetComponent<Light>();
            key.transform.SetParent(rig.transform, false);
            key.type = LightType.Directional;
            key.intensity = 1.35f;
            key.color = new Color(1f, 0.96f, 0.88f);
            key.shadows = LightShadows.None;
            key.transform.rotation = Quaternion.Euler(42f, -35f, 0f);

            Light fill = new GameObject("Fill", typeof(Light)).GetComponent<Light>();
            fill.transform.SetParent(rig.transform, false);
            fill.type = LightType.Directional;
            fill.intensity = 0.55f;
            fill.color = new Color(0.72f, 0.82f, 1f);
            fill.shadows = LightShadows.None;
            fill.transform.rotation = Quaternion.Euler(18f, 150f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.58f, 0.60f, 0.62f);
            RenderSettings.fog = false;

            Camera cam = new GameObject("IconCam", typeof(Camera)).GetComponent<Camera>();
            cam.transform.SetParent(rig.transform, false);
            cam.enabled = false;
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 400f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.allowHDR = false;
            cam.allowMSAA = false;

            int baked = 0;
            string[] ids = VehicleAssetBuilder.VehicleIds;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VehicleAssetBuilder.PrefabFolder + "/Vehicle_" + id + ".prefab");
                VehicleDefinitionSO def = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(VehicleAssetBuilder.DataFolder + "/VehicleDef_" + id + ".asset");
                if (prefab == null)
                {
                    Debug.LogWarning("[VehicleIconBaker] Missing prefab for " + id);
                    continue;
                }

                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.transform.position = new Vector3(0f, 100f, 0f);
                instance.transform.rotation = Quaternion.identity;
                if (def != null)
                {
                    VehicleLiveryController.PaintInstance(instance, def, 0);
                }

                Texture2D tex = RenderCutout(cam, instance);
                UnityEngine.Object.DestroyImmediate(instance);
                if (tex == null)
                {
                    Debug.LogWarning("[VehicleIconBaker] No renderable bounds for " + id);
                    continue;
                }

                string path = VehicleAssetBuilder.IconFolder + "/" + id + ".png";
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                ConfigureImporter(path);

                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (def != null && sprite != null)
                {
                    def.icon = sprite;
                    EditorUtility.SetDirty(def);
                }

                baked++;
            }

            UnityEngine.Object.DestroyImmediate(rig);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return baked;
        }

        private static Texture2D RenderCutout(Camera cam, GameObject instance)
        {
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(false);
            bool hasBounds = false;
            Bounds bounds = new Bounds(instance.transform.position, Vector3.zero);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!hasBounds)
                {
                    bounds = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }

            if (!hasBounds)
            {
                return null;
            }

            Quaternion orbit = Quaternion.Euler(PitchDegrees, YawDegrees, 0f);
            Vector3 dir = orbit * Vector3.forward;
            float radius = bounds.extents.magnitude;
            float distance = radius / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad) * 1.02f;
            cam.transform.position = bounds.center + dir * distance;
            cam.transform.LookAt(bounds.center);

            RenderTexture rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            rt.Create();

            Texture2D onBlack = Capture(cam, rt, Color.black);
            Texture2D onWhite = Capture(cam, rt, Color.white);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);

            Color32[] b = onBlack.GetPixels32();
            Color32[] w = onWhite.GetPixels32();
            UnityEngine.Object.DestroyImmediate(onBlack);
            UnityEngine.Object.DestroyImmediate(onWhite);

            Color32[] result = new Color32[b.Length];
            int minX = Width, minY = Height, maxX = -1, maxY = -1;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int idx = y * Width + x;
                    float diff = ((w[idx].r - b[idx].r) + (w[idx].g - b[idx].g) + (w[idx].b - b[idx].b)) / (3f * 255f);
                    float alpha = Mathf.Clamp01(1f - diff);
                    if (alpha < 0.02f)
                    {
                        result[idx] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float inv = 1f / alpha;
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(b[idx].r * inv), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(b[idx].g * inv), 0, 255);
                    byte bl = (byte)Mathf.Clamp(Mathf.RoundToInt(b[idx].b * inv), 0, 255);
                    result[idx] = new Color32(r, g, bl, (byte)Mathf.RoundToInt(alpha * 255f));
                    if (alpha > 0.1f)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                return null;
            }

            int pad = Mathf.RoundToInt(Mathf.Max(maxX - minX, maxY - minY) * 0.04f) + 2;
            minX = Mathf.Max(0, minX - pad);
            maxX = Mathf.Min(Width - 1, maxX + pad);
            minY = Mathf.Max(0, minY - pad);
            maxY = Mathf.Min(Height - 1, maxY + pad);

            int cropW = maxX - minX + 1;
            int cropH = maxY - minY + 1;
            Texture2D outTex = new Texture2D(cropW, cropH, TextureFormat.RGBA32, false);
            Color32[] crop = new Color32[cropW * cropH];
            for (int y = 0; y < cropH; y++)
            {
                Array.Copy(result, (minY + y) * Width + minX, crop, y * cropW, cropW);
            }

            outTex.SetPixels32(crop);
            outTex.Apply(false);
            return outTex;
        }

        private static Texture2D Capture(Camera cam, RenderTexture rt, Color background)
        {
            cam.backgroundColor = background;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply(false);
            RenderTexture.active = previous;
            cam.targetTexture = null;
            return tex;
        }

        private static void ConfigureImporter(string path)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                return;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.sRGBTexture = true;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }
}
