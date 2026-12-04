#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Configures imported Tripo vehicle FBXs + 5-livery 2048px basecolor textures,
    /// generates Mat_&lt;VehicleId&gt;.mat materials, and assembles rigged Vehicle_&lt;VehicleId&gt;.prefab
    /// assets with promoted markers (Seat, CargoAnchor, FuelCapAnchor, ExitPoint_L/R) at localScale=(1,1,1).
    /// Batch: -executeMethod DeforestTheForest.EditorTools.VehiclePrefabSetup.RunBatch
    /// </summary>
    public static class VehiclePrefabSetup
    {
        public const string ModelsRoot = "Assets/_Project/Art/Models/Vehicles";
        public const string MaterialsRoot = "Assets/_Project/Materials/Vehicles";
        public const string PrefabsRoot = "Assets/_Project/Prefabs/Vehicles";

        public static readonly string[] VehicleIds =
        {
            "LogTruck",
            "Tractor",
            "Skidder",
            "Pickup",
            "Forwarder",
            "Harvester",
            "ChipperTruck",
            "LongLogTruck",
            "HeavyLogTruck",
            "MobileSawmill",
            "BiomassTruck",
            "Skycrane",
            "TankerTruck",
            "ContainerTruck",
        };

        public static readonly string[] LiveryIds =
        {
            "Default",
            "ForestryGreen",
            "HazardYellow",
            "TimberRed",
            "SteelSlate",
        };

        [MenuItem("Tools/Deforest/Setup Tripo Vehicle Prefabs")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            EnsureFolderHierarchy();

            int built = 0;
            foreach (string vehicleId in VehicleIds)
            {
                if (SetupVehicle(vehicleId))
                {
                    built++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Deforest] VehiclePrefabSetup completed: {built}/{VehicleIds.Length} vehicles configured.");
        }

        public static void RunBatch()
        {
            try
            {
                Run();
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("[Deforest] VehiclePrefabSetup failed: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void EnsureFolderHierarchy()
        {
            EnsureFolder("Assets/_Project/Materials", "Vehicles");
            EnsureFolder("Assets/_Project/Prefabs", "Vehicles");
        }

        private static void EnsureFolder(string parent, string name)
        {
            string full = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(full))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private static bool SetupVehicle(string vehicleId)
        {
            string modelFolder = $"{ModelsRoot}/{vehicleId}";
            string fbxPath = $"{modelFolder}/{vehicleId}.fbx";
            string rigJsonPath = $"{modelFolder}/{vehicleId}_rig.json";

            if (!File.Exists(fbxPath))
            {
                Debug.LogWarning($"[Deforest] Missing vehicle FBX: {fbxPath}");
                return false;
            }

            foreach (string liveryId in LiveryIds)
            {
                string texPath = $"{modelFolder}/Textures/{vehicleId}_{liveryId}_basecolor.png";
                ConfigureTexture(texPath);
            }

            ConfigureModel(fbxPath);

            string defaultTexPath = $"{modelFolder}/Textures/{vehicleId}_Default_basecolor.png";
            Material mainMat = BuildMaterial(vehicleId, defaultTexPath);
            Material rotorBlurMat = vehicleId == "Skycrane" ? BuildRotorBlurMaterial() : null;

            BuildPrefab(vehicleId, fbxPath, rigJsonPath, mainMat, rotorBlurMat);
            return true;
        }

        private static void ConfigureTexture(string texPath)
        {
            TextureImporter ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti == null)
            {
                return;
            }

            bool dirty = false;
            if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
            if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
            if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; dirty = true; }
            if (ti.filterMode != FilterMode.Bilinear) { ti.filterMode = FilterMode.Bilinear; dirty = true; }
            if (ti.anisoLevel != 4) { ti.anisoLevel = 4; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.CompressedHQ) { ti.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (dirty)
            {
                ti.SaveAndReimport();
            }
        }

        private static void ConfigureModel(string fbxPath)
        {
            ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi == null)
            {
                return;
            }

            bool already = mi.materialImportMode == ModelImporterMaterialImportMode.None
                           && mi.preserveHierarchy
                           && mi.useFileScale
                           && !mi.bakeAxisConversion
                           && !mi.addCollider
                           && Mathf.Approximately(mi.globalScale, 1f);
            if (already)
            {
                return;
            }

            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.globalScale = 1f;
            mi.useFileUnits = true;
            mi.useFileScale = true;
            mi.preserveHierarchy = true;
            mi.bakeAxisConversion = false;
            mi.weldVertices = true;
            mi.isReadable = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importAnimation = false;
            mi.addCollider = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.SaveAndReimport();
        }

        private static Material BuildMaterial(string vehicleId, string defaultTexPath)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            string matPath = $"{MaterialsRoot}/Mat_{vehicleId}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader) { name = $"Mat_{vehicleId}" };
            }
            else
            {
                mat.shader = shader;
            }

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(defaultTexPath);
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.12f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.35f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.35f);

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static Material BuildRotorBlurMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            string matPath = $"{MaterialsRoot}/Mat_Skycrane_RotorBlur.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader) { name = "Mat_Skycrane_RotorBlur" };
            }
            else
            {
                mat.shader = shader;
            }

            Color col = new Color(0.75f, 0.78f, 0.82f, 0.16f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 3f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            mat.renderQueue = 3000;

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static void BuildPrefab(
            string vehicleId,
            string fbxPath,
            string rigJsonPath,
            Material mainMat,
            Material rotorBlurMat)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbx == null)
            {
                return;
            }

            var root = new GameObject($"Vehicle_{vehicleId}");
            var modelGo = (GameObject)PrefabUtility.InstantiatePrefab(fbx, root.transform);
            modelGo.name = "Model";
            modelGo.transform.localPosition = Vector3.zero;
            modelGo.transform.localRotation = Quaternion.identity;
            modelGo.transform.localScale = Vector3.one;

            MeshRenderer[] renderers = modelGo.GetComponentsInChildren<MeshRenderer>(true);
            foreach (MeshRenderer mr in renderers)
            {
                if (vehicleId == "Skycrane" && mr.gameObject.name == "MainRotorBlurDisc")
                {
                    if (rotorBlurMat != null)
                    {
                        mr.sharedMaterial = rotorBlurMat;
                    }
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.enabled = false;
                }
                else if (mainMat != null)
                {
                    int slotCount = Mathf.Max(1, mr.sharedMaterials.Length);
                    Material[] mats = new Material[slotCount];
                    for (int i = 0; i < slotCount; i++) mats[i] = mainMat;
                    mr.sharedMaterials = mats;
                }
            }

            // Parse rig JSON for promoted markers & colliders
            Vector3 seatPos = new Vector3(0f, 1.75f, 0.5f);
            Vector3 cargoPos = new Vector3(0f, 1.2f, -1.0f);
            Vector3 fuelPos = new Vector3(1.0f, 1.0f, 0.5f);
            Vector3 exitL = new Vector3(-2.0f, 0.1f, 0.5f);
            Vector3 exitR = new Vector3(2.0f, 0.1f, 0.5f);
            Vector3 colCenter = new Vector3(0f, 1.4f, 0f);
            Vector3 colSize = new Vector3(2.4f, 2.8f, 6.0f);

            if (File.Exists(rigJsonPath))
            {
                string json = File.ReadAllText(rigJsonPath);
                cargoPos = ReadVec3Field(json, "cargoAnchor", cargoPos);
                fuelPos = ReadVec3Field(json, "fuelCapAnchor", fuelPos);
                exitL = ReadVec3Field(json, "exitPointL", exitL);
                exitR = ReadVec3Field(json, "exitPointR", exitR);
                colCenter = ReadVec3Field(json, "colliderCenter", colCenter);
                colSize = ReadVec3Field(json, "colliderSize", colSize);
                seatPos = ReadFirstSeat(json, seatPos);
            }

            CreateMarker(root.transform, "Seat", seatPos);
            CreateMarker(root.transform, "CargoAnchor", cargoPos);
            CreateMarker(root.transform, "FuelCapAnchor", fuelPos);
            CreateMarker(root.transform, "ExitPoint_L", exitL);
            CreateMarker(root.transform, "ExitPoint_R", exitR);

            BoxCollider solid = root.AddComponent<BoxCollider>();
            solid.center = colCenter;
            solid.size = colSize;

            BoxCollider dumpTrigger = root.AddComponent<BoxCollider>();
            dumpTrigger.isTrigger = true;
            dumpTrigger.center = colCenter;
            dumpTrigger.size = colSize + new Vector3(0.4f, 0.2f, 0.4f);

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            LODGroup lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[]
            {
                new LOD(0.015f, renderers)
            });
            lodGroup.RecalculateBounds();

            string prefabPath = $"{PrefabsRoot}/Vehicle_{vehicleId}.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
        }

        private static void CreateMarker(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
        }

        private static Vector3 ReadVec3Field(string json, string fieldName, Vector3 fallback)
        {
            string key = $"\"{fieldName}\"";
            int idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return fallback;
            int open = json.IndexOf('[', idx);
            int close = json.IndexOf(']', open + 1);
            if (open < 0 || close < 0) return fallback;
            string[] parts = json.Substring(open + 1, close - open - 1).Split(',');
            if (parts.Length < 3) return fallback;
            if (float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            {
                return new Vector3(x, y, z);
            }
            return fallback;
        }

        private static Vector3 ReadFirstSeat(string json, Vector3 fallback)
        {
            int idx = json.IndexOf("\"seats\"", StringComparison.Ordinal);
            if (idx < 0) return fallback;
            int outerOpen = json.IndexOf('[', idx);
            int innerOpen = outerOpen >= 0 ? json.IndexOf('[', outerOpen + 1) : -1;
            int innerClose = innerOpen >= 0 ? json.IndexOf(']', innerOpen + 1) : -1;
            if (innerOpen < 0 || innerClose < 0) return fallback;
            string[] parts = json.Substring(innerOpen + 1, innerClose - innerOpen - 1).Split(',');
            if (parts.Length < 3) return fallback;
            if (float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            {
                return new Vector3(x, y, z);
            }
            return fallback;
        }
    }
}
#endif
