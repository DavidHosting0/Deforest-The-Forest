#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.Machines;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Configures imported Tripo vehicle FBXs + 5-livery 2048px basecolor textures,
    /// generates Mat_&lt;VehicleId&gt;.mat materials, builds all 14 Vehicle_&lt;VehicleId&gt;.prefab
    /// assets with promoted markers, runtime gameplay components and function modules,
    /// and binds all prefabs + liveries back onto VehicleDef_&lt;VehicleId&gt;.asset.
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
            VehicleAssetBuilder.BuildAll();
            VehicleFuelConfigSO fuelConfig = VehicleAssetBuilder.LoadFuelConfig();

            int built = 0;
            foreach (string vehicleId in VehicleIds)
            {
                if (SetupVehicle(vehicleId, fuelConfig))
                {
                    built++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            VehicleAssetBuilder.BindAllPrefabsAndLiveries();
            VehicleAssetBuilder.VerifyAll();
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

        private static bool SetupVehicle(string vehicleId, VehicleFuelConfigSO fuelConfig)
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
            VehicleDefinitionSO definition = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(VehicleAssetBuilder.GetAssetPath(vehicleId));

            BuildPrefab(vehicleId, fbxPath, rigJsonPath, mainMat, rotorBlurMat, definition, fuelConfig);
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

            Color col = new Color(0.18f, 0.20f, 0.22f, 0.35f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 3f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;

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
            Material rotorBlurMat,
            VehicleDefinitionSO definition,
            VehicleFuelConfigSO fuelConfig)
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
            List<Renderer> lodRenderers = new List<Renderer>(renderers.Length);
            foreach (MeshRenderer mr in renderers)
            {
                if (vehicleId == "Skycrane" && mr.gameObject.name == "MainRotorBlurDisc")
                {
                    if (rotorBlurMat != null)
                    {
                        mr.sharedMaterial = rotorBlurMat;
                    }

                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.enabled = false;
                    continue;
                }

                if (mainMat != null)
                {
                    int slotCount = Mathf.Max(1, mr.sharedMaterials.Length);
                    Material[] mats = new Material[slotCount];
                    for (int i = 0; i < slotCount; i++) mats[i] = mainMat;
                    mr.sharedMaterials = mats;
                }

                lodRenderers.Add(mr);
            }

            // Parse rig JSON for promoted markers & colliders
            List<Vector3> seats = new List<Vector3>(3);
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
                ReadAllSeats(json, seats);
            }

            if (seats.Count == 0)
            {
                seats.Add(new Vector3(0f, 1.75f, 0.5f));
            }

            Transform primarySeat = CreateMarker(root.transform, "Seat", seats[0]);
            for (int i = 1; i < seats.Count && i < 3; i++)
            {
                CreateMarker(root.transform, "Seat_" + i, seats[i]);
            }

            Transform cargoAnchor = CreateMarker(root.transform, "CargoAnchor", cargoPos);
            Transform fuelCapAnchor = CreateMarker(root.transform, "FuelCapAnchor", fuelPos);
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
                new LOD(0.015f, lodRenderers.ToArray())
            });
            lodGroup.RecalculateBounds();

            AttachRuntimeComponents(root, vehicleId, definition, fuelConfig, primarySeat, cargoAnchor, fuelCapAnchor, exitL);

            int interactableLayer = LayerMask.NameToLayer("Interactable");
            if (interactableLayer >= 0)
            {
                SetLayerRecursively(root, interactableLayer);
            }

            string prefabPath = $"{PrefabsRoot}/Vehicle_{vehicleId}.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
        }

        private static void AttachRuntimeComponents(
            GameObject root,
            string vehicleId,
            VehicleDefinitionSO definition,
            VehicleFuelConfigSO fuelConfig,
            Transform seat,
            Transform cargoAnchor,
            Transform fuelCapAnchor,
            Vector3 exitL)
        {
            VehicleAgent agent = root.AddComponent<VehicleAgent>();
            using (SerializedObject so = new SerializedObject(agent))
            {
                so.FindProperty("definitionSO").objectReferenceValue = definition;
                so.FindProperty("seatPoint").objectReferenceValue = seat;
                so.FindProperty("cargoAnchor").objectReferenceValue = cargoAnchor;
                so.FindProperty("exitOffset").vector3Value = exitL;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleUpgradeComponent upgrades = root.AddComponent<VehicleUpgradeComponent>();
            using (SerializedObject so = new SerializedObject(upgrades))
            {
                so.FindProperty("definition").objectReferenceValue = definition;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleFuelComponent fuel = root.AddComponent<VehicleFuelComponent>();
            using (SerializedObject so = new SerializedObject(fuel))
            {
                so.FindProperty("definition").objectReferenceValue = definition;
                so.FindProperty("config").objectReferenceValue = fuelConfig;
                so.FindProperty("fuelCapAnchor").objectReferenceValue = fuelCapAnchor;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleLiveryController livery = root.AddComponent<VehicleLiveryController>();
            using (SerializedObject so = new SerializedObject(livery))
            {
                so.FindProperty("definition").objectReferenceValue = definition;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleAnimatorController animator = root.AddComponent<VehicleAnimatorController>();
            using (SerializedObject so = new SerializedObject(animator))
            {
                so.FindProperty("definition").objectReferenceValue = definition;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleCargoBedVisual cargoBed = root.AddComponent<VehicleCargoBedVisual>();
            using (SerializedObject so = new SerializedObject(cargoBed))
            {
                so.FindProperty("cargoAnchor").objectReferenceValue = cargoAnchor;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            VehicleCameraRig cameraRig = root.AddComponent<VehicleCameraRig>();
            VehicleCameraProfile camProfile = definition != null
                ? definition.GetEffectiveCameraProfile()
                : VehicleDefinitionSO.GetPresetCameraProfile(vehicleId);
            using (SerializedObject so = new SerializedObject(cameraRig))
            {
                so.FindProperty("definition").objectReferenceValue = definition;
                so.FindProperty("chaseDistance").floatValue = camProfile.chaseDistance;
                so.FindProperty("chaseHeight").floatValue = camProfile.chasePivotOffset.y;
                so.FindProperty("chasePitchDegrees").floatValue = camProfile.chasePitchDegrees;
                so.FindProperty("bellyDistance").floatValue = camProfile.bellyDistance;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            AttachFunctionModule(root, vehicleId);
        }

        private static void AttachFunctionModule(GameObject root, string vehicleId)
        {
            switch (vehicleId)
            {
                case "LogTruck":
                case "LongLogTruck":
                case "HeavyLogTruck":
                    root.AddComponent<LogHaulerModule>();
                    break;
                case "Tractor":
                case "Pickup":
                    root.AddComponent<MixedCargoModule>();
                    break;
                case "Skidder":
                    root.AddComponent<SkidderWinchModule>();
                    break;
                case "Forwarder":
                    root.AddComponent<ForwarderCraneModule>();
                    break;
                case "Harvester":
                    root.AddComponent<HarvesterFellModule>();
                    break;
                case "ChipperTruck":
                    root.AddComponent<MobileChipperModule>();
                    break;
                case "MobileSawmill":
                    root.AddComponent<MobileSawmillModule>();
                    break;
                case "BiomassTruck":
                    root.AddComponent<BiomassBulkModule>();
                    break;
                case "Skycrane":
                    root.AddComponent<SkycraneFlightModule>();
                    break;
                case "TankerTruck":
                    root.AddComponent<TankerRefuelModule>();
                    break;
                case "ContainerTruck":
                    root.AddComponent<ContainerLogisticsModule>();
                    break;
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
            }
        }

        private static Transform CreateMarker(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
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

        private static void ReadAllSeats(string json, List<Vector3> results)
        {
            results.Clear();
            int idx = json.IndexOf("\"seats\"", StringComparison.Ordinal);
            if (idx < 0) return;
            int outerOpen = json.IndexOf('[', idx);
            if (outerOpen < 0) return;

            int depth = 0;
            int innerStart = -1;
            for (int i = outerOpen; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '[')
                {
                    depth++;
                    if (depth == 2) innerStart = i + 1;
                }
                else if (c == ']')
                {
                    if (depth == 2 && innerStart >= 0)
                    {
                        string[] parts = json.Substring(innerStart, i - innerStart).Split(',');
                        if (parts.Length >= 3 &&
                            float.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                            float.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                            float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
                        {
                            results.Add(new Vector3(x, y, z));
                        }

                        innerStart = -1;
                    }

                    depth--;
                    if (depth <= 0) break;
                }
            }
        }
    }
}
#endif
