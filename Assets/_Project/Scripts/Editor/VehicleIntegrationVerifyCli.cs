#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;
using DeforestTheForest.World;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// End-to-end Stream E verification + PlayMode frame/contact-sheet capture for all 14 vehicles,
    /// Garage UI (Buy / Upgrades / Paint), FuelStationPad, VehicleHudOverlay, and Save/Load round-trip.
    ///
    /// CLI entrypoints (invoke without -quit and without -nographics; exits itself):
    ///   -executeMethod DeforestTheForest.EditorTools.VehicleIntegrationVerifyCli.SetupAndRebuildScene
    ///   -executeMethod DeforestTheForest.EditorTools.VehicleIntegrationVerifyCli.RunAll
    ///   -executeMethod DeforestTheForest.EditorTools.VehicleIntegrationVerifyCli.RunTestsOnly
    /// </summary>
    public static class VehicleIntegrationVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/vehicle-integration-verify-report.txt";
        private const string WindowsStoreMediaDir =
            @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\vehicles";
        private const string LinuxStoreMediaDir =
            "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/vehicles";

        private const string LogPrefabPath = "Assets/_Project/Prefabs/TreesAndLogs/Log.prefab";
        private const string TreePrefabPath = "Assets/_Project/Prefabs/Environment/Trees/oak_branching/ChopTree_oak_branching.prefab";
        private const string TreeDefPath = "Assets/_Project/Data/Trees/TreeDef_Oak.asset";

        private const int FrameW = 1280;
        private const int FrameH = 720;
        private const int FramesPerVehicle = 8;
        private const int SimTicksPerCapturedFrame = 12;

        private enum Phase
        {
            Idle = 0,
            WaitIntro = 1,
            WaitPostIntro = 2,
            SystemsAndGarage = 3,
            VehicleSetup = 4,
            VehicleSimulateAndCapture = 5,
            VehicleVerifyAndTeardown = 6,
            Done = 7
        }

        private static readonly StringBuilder Report = new StringBuilder();
        private static readonly List<float> FrameDeltaMs = new List<float>(2048);
        private static readonly List<GameObject> SpawnedProps = new List<GameObject>(16);
        private static readonly List<Texture2D> CapturedFrames = new List<Texture2D>(FramesPerVehicle);
        private static readonly List<Texture2D> GarageFrames = new List<Texture2D>(8);

        private static Phase _phase;
        private static int _frames;
        private static bool _failed;
        private static bool _captureShots;
        private static string _mediaDir;

        private static VehicleFleetManager _fleet;
        private static EconomyManager _economy;
        private static GameManager _gameManager;
        private static ForestZoneStreamer _forest;
        private static SaveSystem _save;
        private static FirstPersonController _player;
        private static RainforestIntro _intro;
        private static Garage _garage;
        private static GarageVehiclePanelUI _garageUi;
        private static VehicleHudOverlay _hudOverlay;
        private static FuelStationPad _fuelPad;

        private static GameObject _logPrefab;
        private static GameObject _treePrefab;
        private static TreeDefinition _treeDef;

        private static int _vehicleIndex;
        private static int _captureStep;
        private static int _subTick;
        private static FleetVehicle _activeVehicle;
        private static FleetVehicle _tankerTargetVehicle;
        private static ChopableTree _activeTestTree;
        private static Camera _verifyCam;

        private static Vector3 _startPos;
        private static Quaternion _wheelFLStartRot;
        private static Quaternion _wheelRL5StartRot;
        private static Quaternion _pivotFLStartRot;
        private static Quaternion _craneBaseStartRot;
        private static Quaternion _craneBoomStartRot;
        private static Quaternion _mainRotorStartRot;
        private static Quaternion _sawStartRot;
        private static Quaternion _chipperDrumStartRot;
        private static Quaternion _winchDrumStartRot;
        private static float _tankerTargetFuelBefore;
        private static bool _containerSlot1HiddenAtLv0;

        // ------------------------------------------------------------------ CLI Entrypoints

        [MenuItem("Tools/Deforest/Vehicles/Setup Prefabs & Rebuild VerticalSlice")]
        public static void SetupAndRebuildScene()
        {
            bool batch = Application.isBatchMode;
            try
            {
                if (File.Exists(ScenePath))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }

                VehicleAssetBuilder.BuildAll();
                VehiclePrefabSetup.Run();
                VerticalSliceBuilder.Build();
                bool ok = VerifyStaticAssets();
                if (batch)
                {
                    EditorApplication.Exit(ok ? 0 : 1);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[VehicleIntegrationVerify] SetupAndRebuildScene failed: " + ex);
                if (batch)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        [MenuItem("Tools/Deforest/Vehicles/Verify Integration (PlayMode + Capture)")]
        public static void RunAll()
        {
            _captureShots = true;
            StartVerify();
        }

        [MenuItem("Tools/Deforest/Vehicles/Verify Integration (Tests Only)")]
        public static void RunTestsOnly()
        {
            _captureShots = false;
            StartVerify();
        }

        // ------------------------------------------------------------------ Setup & Static Checks

        private static void StartVerify()
        {
            Report.Clear();
            FrameDeltaMs.Clear();
            SpawnedProps.Clear();
            ClearTextures(CapturedFrames);
            ClearTextures(GarageFrames);
            _failed = false;

            _mediaDir = ResolveMediaDir();
            if (_captureShots)
            {
                Directory.CreateDirectory(_mediaDir);
                Directory.CreateDirectory(Path.Combine(_mediaDir, "frames"));
            }

            Report.AppendLine($"vehicle-integration verify utc={DateTime.UtcNow:o}");
            Report.AppendLine($"unity={Application.unityVersion} mediaDir={_mediaDir} capture={_captureShots}");

            // Ensure prefabs, SOs, and scene exist & pass static verification before PlayMode.
            if (!VerifyStaticAssets())
            {
                Debug.LogWarning("[VehicleIntegrationVerify] Static check spotted missing setup; running VehiclePrefabSetup + BuildAll first.");
                VehicleAssetBuilder.BuildAll();
                VehiclePrefabSetup.Run();
                VerifyStaticAssets();
            }

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (Object.FindFirstObjectByType<VehicleFleetManager>() == null ||
                Object.FindFirstObjectByType<FuelStationPad>() == null ||
                Object.FindFirstObjectByType<GarageVehiclePanelUI>(FindObjectsInactive.Include) == null)
            {
                Debug.LogWarning("[VehicleIntegrationVerify] Scene lacks vehicle wiring; running VerticalSliceBuilder.Build().");
                VerticalSliceBuilder.Build();
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            _phase = Phase.WaitIntro;
            _frames = 0;
            _vehicleIndex = 0;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static bool VerifyStaticAssets()
        {
            bool allOk = true;
            VehicleFuelConfigSO fuelCfg = VehicleAssetBuilder.LoadFuelConfig();
            if (fuelCfg == null)
            {
                Check(false, "Static: VehicleFuelConfig.asset missing");
                allOk = false;
            }
            else
            {
                Check(true, "Static: VehicleFuelConfig.asset present");
            }

            string[] ids = VehicleAssetBuilder.VehicleIds;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                VehicleDefinitionSO def = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(VehicleAssetBuilder.GetAssetPath(id));
                bool hasDef = def != null;
                bool hasPrefab = hasDef && def.vehiclePrefab != null;
                bool has5Liveries = hasDef && def.liveries != null && def.liveries.Length == VehicleDefinitionSO.LiveryCount;
                if (has5Liveries)
                {
                    for (int l = 0; l < def.liveries.Length; l++)
                    {
                        if (def.liveries[l].baseColorTexture == null)
                        {
                            has5Liveries = false;
                            break;
                        }
                    }
                }

                bool prefabOk = false;
                if (hasPrefab)
                {
                    GameObject p = def.vehiclePrefab;
                    prefabOk = p.GetComponent<VehicleAgent>() != null
                               && p.GetComponent<VehicleAgent>().DefinitionSO == def
                               && p.GetComponent<VehicleUpgradeComponent>() != null
                               && p.GetComponent<VehicleFuelComponent>() != null
                               && p.GetComponent<VehicleLiveryController>() != null
                               && p.GetComponent<VehicleAnimatorController>() != null
                               && p.GetComponent<VehicleCameraRig>() != null
                               && p.GetComponent<IVehicleFunctionModule>() != null
                               && p.transform.Find("Seat") != null
                               && p.transform.Find("CargoAnchor") != null;

                    if (id == "HeavyLogTruck")
                    {
                        prefabOk &= FindDescendant(p.transform, "Wheel_RL5") != null
                                    && p.transform.Find("Seat_1") != null;
                    }
                    else if (id == "Harvester")
                    {
                        prefabOk &= FindDescendant(p.transform, "ClampArm_L") != null
                                    && FindDescendant(p.transform, "HarvesterSawBlade") != null;
                    }
                    else if (id == "Forwarder")
                    {
                        prefabOk &= FindDescendant(p.transform, "CraneBase") != null
                                    && FindDescendant(p.transform, "GrappleClaw_L") != null;
                    }
                    else if (id == "Skycrane")
                    {
                        prefabOk &= FindDescendant(p.transform, "MainRotorBlurDisc") != null
                                    && FindDescendant(p.transform, "WinchHook") != null;
                    }
                    else if (id == "ContainerTruck")
                    {
                        prefabOk &= FindDescendant(p.transform, "ContainerSlot_1") != null;
                    }
                }

                bool rowOk = hasDef && hasPrefab && has5Liveries && prefabOk;
                Check(rowOk, $"Static[{id}]: def={hasDef} prefab={hasPrefab} liveries5={has5Liveries} components+rig={prefabOk}");
                allOk &= rowOk;
            }

            return allOk;
        }

        private static void Check(bool ok, string message)
        {
            Report.AppendLine((ok ? "PASS " : "FAIL ") + message);
            if (!ok)
            {
                _failed = true;
                Debug.LogError("[VehicleIntegrationVerify] FAIL: " + message);
            }
        }

        // ------------------------------------------------------------------ PlayMode Loop

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            if (Time.unscaledDeltaTime > 0f && Time.unscaledDeltaTime < 0.5f)
            {
                FrameDeltaMs.Add(Time.unscaledDeltaTime * 1000f);
            }

            _frames++;

            switch (_phase)
            {
                case Phase.WaitIntro:
                    if (_frames < 8) return;
                    _intro = Object.FindAnyObjectByType<RainforestIntro>();
                    if (_intro != null)
                    {
                        _intro.BeginPlay();
                    }

                    _phase = Phase.WaitPostIntro;
                    _frames = 0;
                    return;

                case Phase.WaitPostIntro:
                    if (_frames < 12) return;
                    BindSceneReferences();
                    _phase = Phase.SystemsAndGarage;
                    _frames = 0;
                    return;

                case Phase.SystemsAndGarage:
                    RunSystemsGarageFuelSaveChecks();
                    _vehicleIndex = 0;
                    _phase = Phase.VehicleSetup;
                    _frames = 0;
                    return;

                case Phase.VehicleSetup:
                    if (_vehicleIndex >= VehicleAssetBuilder.VehicleIds.Length)
                    {
                        _phase = Phase.Done;
                        Finish();
                        return;
                    }

                    SetupCurrentVehicleTest(VehicleAssetBuilder.VehicleIds[_vehicleIndex]);
                    _captureStep = 0;
                    _subTick = 0;
                    _phase = Phase.VehicleSimulateAndCapture;
                    return;

                case Phase.VehicleSimulateAndCapture:
                    TickCurrentVehicleCapture();
                    return;

                case Phase.VehicleVerifyAndTeardown:
                    VerifyAndTeardownCurrentVehicle(VehicleAssetBuilder.VehicleIds[_vehicleIndex]);
                    _vehicleIndex++;
                    _phase = Phase.VehicleSetup;
                    return;
            }
        }

        private static void BindSceneReferences()
        {
            _fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            _economy = Object.FindAnyObjectByType<EconomyManager>();
            _gameManager = Object.FindAnyObjectByType<GameManager>();
            _forest = Object.FindAnyObjectByType<ForestZoneStreamer>();
            _save = Object.FindAnyObjectByType<SaveSystem>();
            _player = Object.FindAnyObjectByType<FirstPersonController>();
            _garage = Object.FindAnyObjectByType<Garage>();
            _garageUi = Object.FindAnyObjectByType<GarageVehiclePanelUI>();
            _hudOverlay = Object.FindAnyObjectByType<VehicleHudOverlay>();
            _fuelPad = Object.FindAnyObjectByType<FuelStationPad>();

            _logPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LogPrefabPath);
            _treePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TreePrefabPath);
            _treeDef = AssetDatabase.LoadAssetAtPath<TreeDefinition>(TreeDefPath);

            Check(_fleet != null && _fleet.Catalog != null && _fleet.Catalog.Count == 14,
                $"Scene: VehicleFleetManager catalog count={_fleet?.Catalog?.Count ?? 0}");
            Check(_garage != null && _garageUi != null, "Scene: Garage & GarageVehiclePanelUI present");
            Check(_hudOverlay != null, "Scene: VehicleHudOverlay present");
            Check(_fuelPad != null, "Scene: FuelStationPad present");
            Check(_player != null, "Scene: FirstPersonController present");
            Check(_logPrefab != null && _treePrefab != null, "Assets: Log.prefab & ChopTree prefab loaded");

            if (_economy != null)
            {
                _economy.AddMoney(5000000d, "VerifyGrant", Vector3.zero);
            }

            if (_gameManager != null)
            {
                _gameManager.ApplyLoadedState(20, 0d, 0d, Array.Empty<GameManager.ResourceAmount>());
            }

            if (_fleet != null)
            {
                _fleet.SetGarageTier(3);
            }

            if (_verifyCam == null)
            {
                var camGo = new GameObject("VehicleVerifyCamera");
                _verifyCam = camGo.AddComponent<Camera>();
                _verifyCam.fieldOfView = 48f;
                _verifyCam.nearClipPlane = 0.1f;
                _verifyCam.farClipPlane = 1500f;
                _verifyCam.clearFlags = CameraClearFlags.Skybox;
                _verifyCam.enabled = false;
            }
        }

        // ------------------------------------------------------------------ Systems / Garage / Fuel / Save

        private static void RunSystemsGarageFuelSaveChecks()
        {
            if (_fleet == null)
            {
                return;
            }

            // 1. Garage UI Buy / Upgrades / Paint + Livery showcase
            VehicleDefinitionSO logTruckDef = _fleet.FindDefinition("LogTruck");
            Vector3 padPos = new Vector3(24f, WorldTerrainQuery.GetGroundHeight(24f, -6f) + 0.1f, -6f);
            FleetVehicle bought = _fleet.PurchaseVehicle(logTruckDef, padPos, Quaternion.identity, out string buyErr);
            Check(bought != null && string.IsNullOrEmpty(buyErr), $"Garage: Purchase LogTruck ok err='{buyErr}'");

            if (bought != null)
            {
                bool upgOk = bought.Upgrades != null && bought.Upgrades.TryPurchase(0, _economy) && bought.Upgrades.GetLevel(0) == 1;
                Check(upgOk, "Garage: Upgrade Slot 0 purchased via EconomyManager");

                bool liveryOk = bought.Livery != null && bought.Livery.TryUnlockAndApply(1, _economy) && bought.Livery.LiveryIndex == 1;
                Check(liveryOk, "Garage: Livery 1 (ForestryGreen) unlocked & applied");

                if (_garageUi != null)
                {
                    _garageUi.OpenGarage(_fleet, null, null);
                    Check(_garageUi.IsOpen, "GarageUI: OpenGarage opens modal");

                    if (_captureShots)
                    {
                        CaptureUiCanvasFrame(GarageFrames, 0, _garageUi.GetComponentInParent<Canvas>());
                        _garageUi.SelectTab(GarageVehiclePanelUI.GarageTab.Upgrades);
                        CaptureUiCanvasFrame(GarageFrames, 1, _garageUi.GetComponentInParent<Canvas>());
                        _garageUi.SelectTab(GarageVehiclePanelUI.GarageTab.Paint);
                        CaptureUiCanvasFrame(GarageFrames, 2, _garageUi.GetComponentInParent<Canvas>());
                    }

                    _garageUi.CloseMenu();
                    Check(!_garageUi.IsOpen, "GarageUI: CloseMenu closes modal");
                }

                // Capture all 5 liveries on LogTruck
                if (_captureShots && bought.Livery != null)
                {
                    for (int l = 0; l < VehicleDefinitionSO.LiveryCount; l++)
                    {
                        bought.Livery.PreviewLivery(l);
                        PositionVerifyCamera(bought.GameObject.transform, 7.2f, 2.8f, 35f);
                        GarageFrames.Add(RenderCamToTexture(_verifyCam));
                    }

                    bought.Livery.EndPreview();
                    SaveContactSheet(GarageFrames, Path.Combine(_mediaDir, "garage_ui_and_liveries_contact_sheet.png"), 4, 2);
                    ClearTextures(GarageFrames);
                }

                // 2. FuelStationPad refuel check
                if (_fuelPad != null && bought.Fuel != null)
                {
                    bought.GameObject.transform.position = _fuelPad.transform.position + Vector3.up * 0.1f;
                    bought.Fuel.SetFuelLiters(10f);
                    float before = bought.Fuel.CurrentFuelLiters;
                    float refilled = _fuelPad.Refuel(bought.Fuel, 1.0f);
                    float after = bought.Fuel.CurrentFuelLiters;
                    Check(refilled > 1f && after > before + 1f, $"FuelStationPad: refilled {before:0.0}L -> {after:0.0}L");
                }

                // 3. Save/Load round-trip via VehicleFleetManager
                string savedJson = _fleet.CaptureSaveJson();
                int prevCount = _fleet.Vehicles.Count;
                _fleet.ApplySaveJson("{\"garageTierUnlocked\":1,\"vehicles\":[]}");
                Check(_fleet.Vehicles.Count == 0, "FleetSave: Clear via empty JSON");
                _fleet.ApplySaveJson(savedJson);
                bool restored = _fleet.Vehicles.Count == prevCount
                                && _fleet.Vehicles[0].Livery != null
                                && _fleet.Vehicles[0].Livery.LiveryIndex == 1
                                && _fleet.Vehicles[0].Upgrades != null
                                && _fleet.Vehicles[0].Upgrades.GetLevel(0) == 1;
                Check(restored, $"FleetSave: Round-trip restored count={_fleet.Vehicles.Count} livery=1 upg0=1");
            }

            // Clean fleet before isolated 14-vehicle test loop
            _fleet.ApplySaveJson("{\"garageTierUnlocked\":3,\"vehicles\":[]}");
        }

        // ------------------------------------------------------------------ 14-Vehicle PlayMode Loop

        private static void SetupCurrentVehicleTest(string vehicleId)
        {
            CleanupCurrentVehicleProps();
            ClearTextures(CapturedFrames);
            _activeVehicle = null;
            _tankerTargetVehicle = null;
            _activeTestTree = null;

            VehicleDefinitionSO def = _fleet.FindDefinition(vehicleId);
            if (def == null)
            {
                Check(false, $"Vehicle[{vehicleId}]: Definition missing in fleet catalog");
                return;
            }

            Vector3 testOrigin = new Vector3(0f, WorldTerrainQuery.GetGroundHeight(0f, 34f) + 0.15f, 34f);
            _activeVehicle = _fleet.SpawnVehicle(def, testOrigin, Quaternion.identity, null);
            if (_activeVehicle == null || !_activeVehicle.IsAlive)
            {
                Check(false, $"Vehicle[{vehicleId}]: Spawn failed");
                return;
            }

            GameObject go = _activeVehicle.GameObject;
            Transform t = go.transform;
            _startPos = t.position;

            // Record initial transforms for animation delta checks
            _wheelFLStartRot = GetLocalRotOrIdentity(t, "Wheel_FL");
            _wheelRL5StartRot = GetLocalRotOrIdentity(t, "Wheel_RL5");
            _pivotFLStartRot = GetLocalRotOrIdentity(t, "WheelPivot_FL");
            _craneBaseStartRot = GetLocalRotOrIdentity(t, "CraneBase");
            _craneBoomStartRot = GetLocalRotOrIdentity(t, "CraneBoom");
            _mainRotorStartRot = GetLocalRotOrIdentity(t, "MainRotor");
            _sawStartRot = GetLocalRotOrIdentity(t, vehicleId == "Harvester" ? "HarvesterSawBlade" : "SawBlade");
            _chipperDrumStartRot = GetLocalRotOrIdentity(t, "ChipperDrum");
            _winchDrumStartRot = GetLocalRotOrIdentity(t, "WinchDrum");

            if (vehicleId == "ContainerTruck")
            {
                Transform slot1 = FindDescendant(t, "ContainerSlot_1");
                _containerSlot1HiddenAtLv0 = slot1 == null || !slot1.gameObject.activeSelf;
                Check(_containerSlot1HiddenAtLv0, "Vehicle[ContainerTruck]: ContainerSlot_1 hidden at lv0");
                if (_activeVehicle.Upgrades != null)
                {
                    _activeVehicle.Upgrades.TryPurchase(0, _economy);
                }
            }

            // Spawn vehicle-specific test targets
            if (vehicleId == "Harvester" && _treePrefab != null)
            {
                Vector3 treePos = testOrigin + new Vector3(0f, 0f, 5.2f);
                treePos.y = WorldTerrainQuery.GetGroundHeight(treePos.x, treePos.z);
                GameObject treeGo = Object.Instantiate(_treePrefab, treePos, Quaternion.identity);
                SpawnedProps.Add(treeGo);
                _activeTestTree = treeGo.GetComponent<ChopableTree>();
            }
            else if (vehicleId == "Skidder")
            {
                SpawnTestLogs(testOrigin + new Vector3(0f, 0.25f, -5.2f), 4, 0.8f);
            }
            else if (vehicleId == "LogTruck" || vehicleId == "LongLogTruck" || vehicleId == "HeavyLogTruck"
                     || vehicleId == "Tractor" || vehicleId == "Pickup" || vehicleId == "Forwarder"
                     || vehicleId == "ChipperTruck" || vehicleId == "MobileSawmill")
            {
                SpawnTestLogs(testOrigin + new Vector3(2.2f, 0.25f, 1.5f), 4, 0.7f);
            }
            else if (vehicleId == "BiomassTruck")
            {
                BiomassBulkModule bio = go.GetComponent<BiomassBulkModule>();
                bio?.TryAcceptBulk("wood_chips", 40);
            }
            else if (vehicleId == "TankerTruck")
            {
                VehicleDefinitionSO pickupDef = _fleet.FindDefinition("Pickup");
                Vector3 targetPos = testOrigin + new Vector3(3.8f, 0f, 0f);
                targetPos.y = WorldTerrainQuery.GetGroundHeight(targetPos.x, targetPos.z) + 0.1f;
                _tankerTargetVehicle = _fleet.SpawnVehicle(pickupDef, targetPos, Quaternion.identity, null);
                if (_tankerTargetVehicle?.Fuel != null)
                {
                    _tankerTargetVehicle.Fuel.SetFuelLiters(2f);
                    _tankerTargetFuelBefore = _tankerTargetVehicle.Fuel.CurrentFuelLiters;
                }
            }

            // Board vehicle as player
            bool boarded = _activeVehicle.Agent != null && _activeVehicle.Agent.Board(_player.gameObject);
            Check(boarded && VehicleAgent.ActiveDriver == _activeVehicle.Agent,
                $"Vehicle[{vehicleId}]: Board ok");

            // Verify multi-seat switching if > 1 seat
            if (boarded && _activeVehicle.Agent.SeatCount > 1)
            {
                bool s1 = _activeVehicle.Agent.SwitchSeat(1);
                bool s0 = _activeVehicle.Agent.SwitchSeat(0);
                Check(s1 && s0, $"Vehicle[{vehicleId}]: Multi-seat switch [0]<->[1] ok");
            }

            // Ensure primary module action activates on step 0
            IVehicleFunctionModule mod = go.GetComponent<IVehicleFunctionModule>();
            mod?.TryPrimaryAction();
        }

        private static void TickCurrentVehicleCapture()
        {
            if (_activeVehicle == null || !_activeVehicle.IsAlive)
            {
                _phase = Phase.VehicleVerifyAndTeardown;
                return;
            }

            string vehicleId = _activeVehicle.Definition.vehicleId;
            IVehicleFunctionModule mod = _activeVehicle.GameObject.GetComponent<IVehicleFunctionModule>();
            SkycraneFlightModule sky = _activeVehicle.GameObject.GetComponent<SkycraneFlightModule>();

            // Scripted input per step
            if (vehicleId == "Skycrane" && sky != null)
            {
                if (_captureStep < 4)
                {
                    sky.SetTestFlightInput(new Vector2(0.35f, 0.85f), climb: true, descend: false);
                }
                else if (_captureStep < 6)
                {
                    sky.SetTestFlightInput(new Vector2(0.75f, 1.0f), climb: false, descend: false);
                }
                else
                {
                    sky.SetTestFlightInput(Vector2.zero, climb: false, descend: true);
                }
            }
            else if (_activeVehicle.Agent != null)
            {
                // Step 0-1: stationary module work (Crane / Harvester / Chipper / Tanker / Hatch); Step 2-5: drive + steer; Step 6-7: unload
                if (_captureStep < 2)
                {
                    _activeVehicle.Agent.SetTestDriveInput(Vector2.zero);
                }
                else if (_captureStep < 6)
                {
                    _activeVehicle.Agent.SetTestDriveInput(new Vector2(0.85f, 1.0f));
                }
                else
                {
                    _activeVehicle.Agent.SetTestDriveInput(Vector2.zero);
                    if (_captureStep == 6 && _subTick == 0)
                    {
                        mod?.TryUnloadAction();
                    }
                }
            }

            _subTick++;
            if (_subTick < SimTicksPerCapturedFrame)
            {
                return;
            }

            _subTick = 0;

            if (_captureShots)
            {
                float yaw = 30f + _captureStep * 32f;
                float dist = vehicleId == "Skycrane" || vehicleId == "HeavyLogTruck" || vehicleId == "LongLogTruck" ? 12.5f : 8.5f;
                float height = vehicleId == "Skycrane" ? 4.2f : 3.2f;
                PositionVerifyCamera(_activeVehicle.GameObject.transform, dist, height, yaw);
                Texture2D frameTex = RenderCamToTexture(_verifyCam);
                CapturedFrames.Add(frameTex);

                string frameDir = Path.Combine(_mediaDir, "frames", vehicleId);
                Directory.CreateDirectory(frameDir);
                File.WriteAllBytes(Path.Combine(frameDir, $"frame_{_captureStep:00}.png"), frameTex.EncodeToPNG());
            }

            _captureStep++;
            if (_captureStep >= FramesPerVehicle)
            {
                _phase = Phase.VehicleVerifyAndTeardown;
            }
        }

        private static void VerifyAndTeardownCurrentVehicle(string vehicleId)
        {
            if (_activeVehicle != null && _activeVehicle.IsAlive)
            {
                GameObject go = _activeVehicle.GameObject;
                Transform t = go.transform;

                bool hudBound = _hudOverlay == null || _hudOverlay.BoundVehicle == _activeVehicle.Agent;
                Check(hudBound, $"Vehicle[{vehicleId}]: VehicleHudOverlay bound while boarded");

                if (vehicleId == "Skycrane")
                {
                    SkycraneFlightModule sky = go.GetComponent<SkycraneFlightModule>();
                    float horizDist = Vector2.Distance(new Vector2(_startPos.x, _startPos.z), new Vector2(t.position.x, t.position.z));
                    float mainRotorAngle = Quaternion.Angle(_mainRotorStartRot, GetLocalRotOrIdentity(t, "MainRotor"));
                    Transform blur = FindDescendant(t, "MainRotorBlurDisc");
                    Renderer blurRen = blur != null ? blur.GetComponent<Renderer>() : null;
                    Check(sky != null && sky.AltitudeAgl > 1.5f, $"Vehicle[Skycrane]: Airborne AGL={sky?.AltitudeAgl ?? 0f:0.0}m");
                    Check(horizDist > 1.0f && mainRotorAngle > 10f && blurRen != null && blurRen.enabled,
                        $"Vehicle[Skycrane]: moved={horizDist:0.0}m rotorDelta={mainRotorAngle:0.0}deg blur={blurRen?.enabled}");
                }
                else
                {
                    float dist = Vector3.Distance(_startPos, t.position);
                    float wheelDelta = Quaternion.Angle(_wheelFLStartRot, GetLocalRotOrIdentity(t, "Wheel_FL"));
                    float steerDelta = Quaternion.Angle(_pivotFLStartRot, GetLocalRotOrIdentity(t, "WheelPivot_FL"));
                    Check(dist > 1.2f && wheelDelta > 10f && steerDelta > 5f,
                        $"Vehicle[{vehicleId}]: moved={dist:0.0}m wheelSpin={wheelDelta:0.0}deg steer={steerDelta:0.0}deg");

                    if (vehicleId == "HeavyLogTruck")
                    {
                        float rl5Delta = Quaternion.Angle(_wheelRL5StartRot, GetLocalRotOrIdentity(t, "Wheel_RL5"));
                        Check(rl5Delta > 10f, $"Vehicle[HeavyLogTruck]: Wheel_RL5 spins ({rl5Delta:0.0}deg)");
                    }
                    else if (vehicleId == "Harvester")
                    {
                        float sawDelta = Quaternion.Angle(_sawStartRot, GetLocalRotOrIdentity(t, "HarvesterSawBlade"));
                        float craneDelta = Quaternion.Angle(_craneBaseStartRot, GetLocalRotOrIdentity(t, "CraneBase"))
                                           + Quaternion.Angle(_craneBoomStartRot, GetLocalRotOrIdentity(t, "CraneBoom"));
                        Check(craneDelta > 2f || sawDelta > 10f,
                            $"Vehicle[Harvester]: craneDelta={craneDelta:0.0}deg sawDelta={sawDelta:0.0}deg");
                    }
                    else if (vehicleId == "Forwarder")
                    {
                        float craneDelta = Quaternion.Angle(_craneBaseStartRot, GetLocalRotOrIdentity(t, "CraneBase"))
                                           + Quaternion.Angle(_craneBoomStartRot, GetLocalRotOrIdentity(t, "CraneBoom"));
                        Check(craneDelta > 2f, $"Vehicle[Forwarder]: craneDelta={craneDelta:0.0}deg");
                    }
                    else if (vehicleId == "Skidder")
                    {
                        float drumDelta = Quaternion.Angle(_winchDrumStartRot, GetLocalRotOrIdentity(t, "WinchDrum"));
                        Check(drumDelta > 5f, $"Vehicle[Skidder]: WinchDrum delta={drumDelta:0.0}deg");
                    }
                    else if (vehicleId == "ChipperTruck")
                    {
                        float drumDelta = Quaternion.Angle(_chipperDrumStartRot, GetLocalRotOrIdentity(t, "ChipperDrum"));
                        Check(drumDelta > 10f, $"Vehicle[ChipperTruck]: ChipperDrum delta={drumDelta:0.0}deg");
                    }
                    else if (vehicleId == "MobileSawmill")
                    {
                        float sawDelta = Quaternion.Angle(_sawStartRot, GetLocalRotOrIdentity(t, "SawBlade"));
                        Check(sawDelta > 10f, $"Vehicle[MobileSawmill]: SawBlade delta={sawDelta:0.0}deg");
                    }
                    else if (vehicleId == "BiomassTruck")
                    {
                        VehicleAnimatorController anim = _activeVehicle.Animator;
                        Check(anim != null && anim.TipperTilt01 > 0.1f, $"Vehicle[BiomassTruck]: TipperTilt01={anim?.TipperTilt01 ?? 0f:0.00}");
                    }
                    else if (vehicleId == "TankerTruck")
                    {
                        float after = _tankerTargetVehicle?.Fuel != null ? _tankerTargetVehicle.Fuel.CurrentFuelLiters : 0f;
                        TankerRefuelModule tanker = go.GetComponent<TankerRefuelModule>();
                        bool tTransfer = tanker != null && tanker.TryTransferCargoToDrive();
                        Check(after > _tankerTargetFuelBefore + 1f && tTransfer,
                            $"Vehicle[TankerTruck]: refueled target {_tankerTargetFuelBefore:0.0}L->{after:0.0}L transferToDrive={tTransfer}");
                    }
                    else if (vehicleId == "ContainerTruck")
                    {
                        Transform slot1 = FindDescendant(t, "ContainerSlot_1");
                        Check(slot1 != null && slot1.gameObject.activeSelf, "Vehicle[ContainerTruck]: ContainerSlot_1 active after Slot 0 upgrade");
                    }
                }

                // Disembark & verify player scale integrity
                _activeVehicle.Agent?.Disembark(force: false);
                bool disembarked = _activeVehicle.Agent == null || !_activeVehicle.Agent.IsBoarded;
                bool playerScaleOk = _player == null || Vector3.Distance(_player.transform.localScale, Vector3.one) < 0.01f;
                Check(disembarked && playerScaleOk,
                    $"Vehicle[{vehicleId}]: Disembark ok playerScale={_player?.transform.localScale}");

                if (_captureShots && CapturedFrames.Count > 0)
                {
                    SaveContactSheet(CapturedFrames, Path.Combine(_mediaDir, $"{vehicleId}_contact_sheet.png"), 4, 2);
                }
            }

            CleanupCurrentVehicleProps();
            ClearTextures(CapturedFrames);
            _fleet?.ApplySaveJson("{\"garageTierUnlocked\":3,\"vehicles\":[]}");
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;

            if (FrameDeltaMs.Count > 0)
            {
                FrameDeltaMs.Sort();
                float sum = 0f;
                for (int i = 0; i < FrameDeltaMs.Count; i++) sum += FrameDeltaMs[i];
                float avg = sum / FrameDeltaMs.Count;
                float p95 = FrameDeltaMs[Mathf.Clamp((int)(FrameDeltaMs.Count * 0.95f), 0, FrameDeltaMs.Count - 1)];
                float max = FrameDeltaMs[FrameDeltaMs.Count - 1];
                Report.AppendLine($"PERF frames={FrameDeltaMs.Count} avgMs={avg:0.00} p95Ms={p95:0.00} maxMs={max:0.00} avgFps={(1000f / Mathf.Max(0.1f, avg)):0.0}");
            }

            Report.AppendLine(_failed ? "RESULT: FAIL" : "RESULT: PASS");
            string dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(ReportPath, Report.ToString(), Encoding.UTF8);
            Debug.Log("[VehicleIntegrationVerify]\n" + Report);

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(_failed ? 1 : 0);
            }
            else
            {
                EditorApplication.isPlaying = false;
            }
        }

        // ------------------------------------------------------------------ Helpers

        private static void SpawnTestLogs(Vector3 center, int count, float spacing)
        {
            if (_logPrefab == null) return;
            for (int i = 0; i < count; i++)
            {
                Vector3 pos = center + new Vector3((i % 2 == 0 ? -0.45f : 0.45f), 0.1f, (i / 2) * spacing);
                GameObject logGo = Object.Instantiate(_logPrefab, pos, Quaternion.Euler(0f, 90f, 0f));
                SpawnedProps.Add(logGo);
                LogPiece piece = logGo.GetComponent<LogPiece>();
                if (piece != null && _treeDef != null)
                {
                    piece.Initialize(_treeDef);
                }
            }
        }

        private static void CleanupCurrentVehicleProps()
        {
            for (int i = 0; i < SpawnedProps.Count; i++)
            {
                if (SpawnedProps[i] != null)
                {
                    Object.Destroy(SpawnedProps[i]);
                }
            }

            SpawnedProps.Clear();
            _activeTestTree = null;
        }

        private static Transform FindDescendant(Transform root, string exactName)
        {
            if (root == null) return null;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform c = root.GetChild(i);
                if (string.Equals(c.name, exactName, StringComparison.Ordinal))
                {
                    return c;
                }

                Transform deep = FindDescendant(c, exactName);
                if (deep != null) return deep;
            }

            return null;
        }

        private static Quaternion GetLocalRotOrIdentity(Transform root, string nodeName)
        {
            Transform node = FindDescendant(root, nodeName);
            return node != null ? node.localRotation : Quaternion.identity;
        }

        private static void PositionVerifyCamera(Transform target, float distance, float height, float orbitYawDeg)
        {
            if (_verifyCam == null || target == null) return;
            Quaternion orbit = Quaternion.Euler(0f, target.eulerAngles.y + orbitYawDeg, 0f);
            Vector3 offset = orbit * new Vector3(0f, height, distance);
            Vector3 camPos = target.position + offset;
            float ground = WorldTerrainQuery.GetGroundHeight(camPos.x, camPos.z);
            if (!float.IsNaN(ground) && camPos.y < ground + 0.8f)
            {
                camPos.y = ground + 0.8f;
            }

            _verifyCam.transform.position = camPos;
            _verifyCam.transform.LookAt(target.position + Vector3.up * 1.3f);
        }

        private static Texture2D RenderCamToTexture(Camera cam)
        {
            var rt = new RenderTexture(FrameW, FrameH, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(FrameW, FrameH, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, FrameW, FrameH), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            return tex;
        }

        private static void CaptureUiCanvasFrame(List<Texture2D> list, int index, Canvas hudCanvas)
        {
            if (_verifyCam == null) return;
            RenderMode prevMode = hudCanvas != null ? hudCanvas.renderMode : RenderMode.ScreenSpaceOverlay;
            Camera prevCam = hudCanvas != null ? hudCanvas.worldCamera : null;
            float prevPlane = hudCanvas != null ? hudCanvas.planeDistance : 100f;

            _verifyCam.transform.position = new Vector3(24f, 6f, -20f);
            _verifyCam.transform.LookAt(new Vector3(20f, 1.5f, -6f));

            if (hudCanvas != null)
            {
                hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                hudCanvas.worldCamera = _verifyCam;
                hudCanvas.planeDistance = 2f;
                Canvas.ForceUpdateCanvases();
            }

            Texture2D tex = RenderCamToTexture(_verifyCam);
            while (list.Count <= index) list.Add(null);
            list[index] = tex;

            if (hudCanvas != null)
            {
                hudCanvas.renderMode = prevMode;
                hudCanvas.worldCamera = prevCam;
                hudCanvas.planeDistance = prevPlane;
            }
        }

        private static void SaveContactSheet(List<Texture2D> frames, string outPath, int cols, int rows)
        {
            if (frames == null || frames.Count == 0) return;
            int cellW = 640;
            int cellH = 360;
            int sheetW = cols * cellW;
            int sheetH = rows * cellH;
            Texture2D sheet = new Texture2D(sheetW, sheetH, TextureFormat.RGB24, false);

            Color[] clear = new Color[sheetW * sheetH];
            for (int i = 0; i < clear.Length; i++) clear[i] = new Color(0.08f, 0.10f, 0.12f, 1f);
            sheet.SetPixels(clear);

            for (int idx = 0; idx < frames.Count && idx < cols * rows; idx++)
            {
                Texture2D src = frames[idx];
                if (src == null) continue;
                int c = idx % cols;
                int r = rows - 1 - (idx / cols);
                int dstX = c * cellW;
                int dstY = r * cellH;
                for (int y = 0; y < cellH; y++)
                {
                    float v = (y + 0.5f) / cellH;
                    for (int x = 0; x < cellW; x++)
                    {
                        float u = (x + 0.5f) / cellW;
                        sheet.SetPixel(dstX + x, dstY + y, src.GetPixelBilinear(u, v));
                    }
                }
            }

            sheet.Apply();
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
        }

        private static void ClearTextures(List<Texture2D> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    Object.DestroyImmediate(list[i]);
                }
            }

            list.Clear();
        }

        private static string ResolveMediaDir()
        {
            string env = Environment.GetEnvironmentVariable("DEFOREST_VEHICLE_MEDIA_DIR");
            if (!string.IsNullOrEmpty(env))
            {
                return env;
            }

            if (Directory.Exists("/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media"))
            {
                return LinuxStoreMediaDir;
            }

            if ((Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer) &&
                Directory.Exists(@"C:\Users\ytmad"))
            {
                return WindowsStoreMediaDir;
            }

            return Path.GetFullPath("Logs/VehicleMedia");
        }
    }
}
#endif
