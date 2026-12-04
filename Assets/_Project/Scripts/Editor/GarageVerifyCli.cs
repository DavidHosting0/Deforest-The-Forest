#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Player;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.Vehicles;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// End-to-end verification of the placeable garage in PlayMode: pricing, purchase, placement of two garages,
    /// per-garage silo independence, diesel order totals (5000 L at 1.80 = 9000), refuel draw-down, empty-silo block,
    /// heli fuel separation, shared fleet, repair and sell, door animation, save/load and screenshot capture.
    ///
    /// CLI entrypoints (do not pass -quit and do not pass -nographics; the tool exits by itself):
    ///   -executeMethod DeforestTheForest.EditorTools.GarageVerifyCli.RunAll        (checks + screenshots)
    ///   -executeMethod DeforestTheForest.EditorTools.GarageVerifyCli.RunTestsOnly  (checks only)
    ///   -executeMethod DeforestTheForest.EditorTools.GarageVerifyCli.BuildOnly     (prefab + scene wiring, then exit)
    /// </summary>
    public static class GarageVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/garage-verify-report.txt";
        private const string WindowsStoreMediaDir =
            @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\garage";
        private const string LinuxStoreMediaDir = "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/garage";

        private const int ShotW = 1920;
        private const int ShotH = 1080;
        private const float Tolerance = 0.01f;

        private static readonly StringBuilder Report = new StringBuilder();
        private static readonly List<string> Shots = new List<string>();

        private static readonly Stack<IEnumerator> RoutineStack = new Stack<IEnumerator>();
        private static float _waitUntil;
        private static int _waitFrames;
        private static bool _failed;
        private static bool _captureShots;
        private static string _mediaDir;
        private static Camera _cam;

        private static VehicleFleetManager _fleet;
        private static EconomyManager _economy;
        private static SaveSystem _save;
        private static FirstPersonController _player;
        private static RainforestIntro _intro;
        private static GarageManager _manager;
        private static GarageVehiclePanelUI _vehiclePanel;

        // ------------------------------------------------------------------ entry points

        [MenuItem("Tools/Deforest/Garage/Verify (PlayMode + Capture)")]
        public static void RunAll()
        {
            _captureShots = true;
            StartVerify();
        }

        [MenuItem("Tools/Deforest/Garage/Verify (Tests Only)")]
        public static void RunTestsOnly()
        {
            _captureShots = false;
            StartVerify();
        }

        public static void BuildOnly()
        {
            bool ok = false;
            try
            {
                GaragePrefabBuilder.BuildPrefab(out int parts);
                if (File.Exists(ScenePath))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    GaragePrefabBuilder.EnsureSceneWiring();
                    EditorSceneManager.SaveOpenScenes();
                }

                ok = GaragePrefabBuilder.LoadPrefab() != null;
                Debug.Log($"[GarageVerify] BuildOnly ok={ok} fbxParts={parts}");
            }
            catch (Exception ex)
            {
                Debug.LogError("[GarageVerify] BuildOnly failed: " + ex);
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        private static void StartVerify()
        {
            Report.Clear();
            Shots.Clear();
            _failed = false;
            RoutineStack.Clear();
            _waitFrames = 0;
            _waitUntil = 0f;
            _mediaDir = ResolveMediaDir();
            if (_captureShots)
            {
                Directory.CreateDirectory(_mediaDir);
            }

            Report.AppendLine($"garage verify utc={DateTime.UtcNow:o}");
            Report.AppendLine($"unity={Application.unityVersion} mediaDir={_mediaDir} capture={_captureShots}");

            GaragePrefabBuilder.BuildPrefab(out int parts);
            Report.AppendLine($"prefab built, fbxParts={parts}");
            VerifyPrefabStatic();

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (Object.FindFirstObjectByType<VehicleFleetManager>() == null)
            {
                VerticalSliceBuilder.Build();
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            GaragePrefabBuilder.EnsureSceneWiring();
            EditorSceneManager.SaveOpenScenes();

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        // ------------------------------------------------------------------ static prefab checks

        private static void VerifyPrefabStatic()
        {
            GameObject prefab = GaragePrefabBuilder.LoadPrefab();
            Check(prefab != null, "Static: PlaceableGarage.prefab exists at " + GaragePrefabBuilder.PrefabPath);
            if (prefab == null)
            {
                return;
            }

            Check(prefab.GetComponent<PlaceableGarage>() != null, "Static: prefab root has PlaceableGarage");
            Check(prefab.GetComponent<GarageAnimator>() != null, "Static: prefab root has GarageAnimator");

            GarageDieselSilo[] tanks = prefab.GetComponentsInChildren<GarageDieselSilo>(true);
            int ground = 0;
            int heli = 0;
            for (int i = 0; i < tanks.Length; i++)
            {
                if (tanks[i].Kind == GarageFuelKind.HeliFuel) heli++;
                else ground++;
            }

            Check(ground == 1 && heli == 1, $"Static: exactly one ground silo and one heli tank (ground={ground}, heli={heli})");

            FuelStationPad[] pads = prefab.GetComponentsInChildren<FuelStationPad>(true);
            int bound = 0;
            for (int i = 0; i < pads.Length; i++)
            {
                if (pads[i].IsGarageBound) bound++;
            }

            Check(pads.Length == 3 && bound == 3, $"Static: 3 garage-bound fuel pads, 2 truck lanes + 1 heli pad (pads={pads.Length}, bound={bound})");
            GaragePumpPoint[] pumpPoints = prefab.GetComponentsInChildren<GaragePumpPoint>(true);
            Check(pumpPoints.Length == GarageLayout.PumpSlots.Length + 1, $"Static: {GarageLayout.PumpSlots.Length} diesel pump points + 1 heli pump point (found {pumpPoints.Length})");
            Check(prefab.GetComponentInChildren<GarageLaptopTerminal>(true) != null, "Static: laptop terminal present");
            Check(prefab.GetComponentInChildren<GarageWorkshopConsole>(true) != null, "Static: workshop console present");

            List<string> missing = new List<string>();
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                RequireNode(prefab.transform, GarageLayout.Names.BayDoorName(i), missing);
                RequireNode(prefab.transform, GarageLayout.Names.ParkBayPrefix + (i + 1), missing);
            }

            string[] required =
            {
                GarageLayout.Names.DoorPanel, GarageLayout.Names.Lamp, GarageLayout.Names.Sock, GarageLayout.Names.SiloGauge,
                GarageLayout.Names.HoseReel, GarageLayout.Names.HoseNozzle, GarageLayout.Names.Nozzle,
                GarageLayout.Names.Display, GarageLayout.Names.LaptopScreen, GarageLayout.Names.ServicePad,
                GarageLayout.Names.HeliPadSurface, GarageLayout.Names.HeliPumpAnchor, GarageLayout.Names.LaptopStand,
                GarageLayout.Names.Laptop, GarageLayout.Names.HeliPump
            };
            for (int i = 0; i < required.Length; i++)
            {
                RequireNode(prefab.transform, required[i], missing);
            }

            Check(missing.Count == 0, "Static: animation nodes present" + (missing.Count > 0 ? " - missing: " + string.Join(", ", missing) : string.Empty));

            int unsavedMaterials = 0;
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && !EditorUtility.IsPersistent(mats[m])) unsavedMaterials++;
                }
            }

            Check(unsavedMaterials == 0, "Static: all prefab materials are saved assets (unsaved=" + unsavedMaterials + ")");

            VerifyFootprintJson(prefab);
        }

        [Serializable] private class JsonOverall { public float[] boundsMin_unity; public float[] boundsMax_unity; }
        [Serializable] private class JsonPlacement { public float[] position_unity; public float rotationY_deg; }
        [Serializable] private class JsonSlot { public string slot; public float[] position_unity; public float rotationY_deg; }
        [Serializable] private class JsonLocation { public string location; public float[] position_unity; }
        [Serializable]
        private class JsonPlacements
        {
            public JsonPlacement GarageBuilding;
            public JsonSlot[] GarageBayDoors;
            public JsonPlacement FuelCanopy;
            public JsonSlot[] FuelPumps;
            public JsonPlacement DieselSilo;
            public JsonPlacement HelipadDeck;
            public JsonPlacement HeliPumpUnit;
            public JsonPlacement Windsock;
            public JsonLocation[] Beacons;
            public JsonLocation[] Bollards;
        }

        [Serializable]
        private class JsonEntry
        {
            public string id;
            public float[] approach_unity;
            public float[] threshold_unity;
            public float[] park_unity;
            public float[] entryFront_unity;
            public float[] stopCenter_unity;
            public float[] exitRear_unity;
        }

        [Serializable] private class JsonLaptop { public float[] world_unity; public float[] playerStand_unity; public float radius_m; }
        [Serializable] private class JsonHeliPad { public float[] touchdown_unity; }
        [Serializable] private class JsonHeliPump { public float[] world_unity; }
        [Serializable] private class JsonInteraction { public JsonLaptop officeLaptop; public JsonHeliPad heliPad; public JsonHeliPump heliPump; }

        [Serializable]
        private class JsonFootprint
        {
            public int schemaVersion;
            public JsonOverall overallFootprint;
            public JsonPlacements placements;
            public JsonEntry[] truckEntryPoints;
            public JsonInteraction interactionPoints;
        }

        private static Vector3 V(float[] a)
        {
            return a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : new Vector3(float.NaN, float.NaN, float.NaN);
        }

        private static bool Same(Vector3 a, Vector3 b, float tolerance = 0.02f)
        {
            return (a - b).sqrMagnitude <= tolerance * tolerance;
        }

        private static Transform FindIn(Transform root, string nodeName)
        {
            return PlaceableGarage.FindDeep(root, nodeName);
        }

        private static Vector3 LocalOf(Transform root, Transform node)
        {
            return node == null ? new Vector3(float.NaN, float.NaN, float.NaN) : root.InverseTransformPoint(node.position);
        }

        /// <summary>Compares GarageLayout and the baked prefab with GarageFootprint.json (schemaVersion 3).</summary>
        private static void VerifyFootprintJson(GameObject prefab)
        {
            TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(GarageLayout.FootprintJson);
            Check(asset != null, "JSON: " + GarageLayout.FootprintJson + " exists");
            if (asset == null)
            {
                return;
            }

            JsonFootprint json = JsonUtility.FromJson<JsonFootprint>(asset.text);
            Check(json != null && json.schemaVersion == 3 && json.placements != null, "JSON: schemaVersion 3 parsed");
            if (json == null || json.placements == null)
            {
                return;
            }

            List<string> problems = new List<string>();
            Vector3 min = V(json.overallFootprint.boundsMin_unity);
            Vector3 max = V(json.overallFootprint.boundsMax_unity);
            if (!Same(min, GarageLayout.FootprintMin) || !Same(max, GarageLayout.FootprintMax)) problems.Add("footprint bounds");
            if (!Same(V(json.placements.FuelCanopy.position_unity), GarageLayout.CanopyCenter)) problems.Add("canopy centre");
            if (!Same(V(json.placements.DieselSilo.position_unity), GarageLayout.SiloCenter)) problems.Add("silo centre");
            if (!Same(V(json.placements.HelipadDeck.position_unity), GarageLayout.HeliPadCenter)) problems.Add("helipad deck");
            if (!Same(V(json.placements.HeliPumpUnit.position_unity), GarageLayout.HeliPumpAnchor)) problems.Add("heli pump");
            if (!Same(V(json.placements.Windsock.position_unity), GarageLayout.WindsockBase)) problems.Add("windsock");
            if (!Same(V(json.interactionPoints.officeLaptop.world_unity), GarageLayout.LaptopPosition)) problems.Add("laptop");
            if (!Same(V(json.interactionPoints.officeLaptop.playerStand_unity), GarageLayout.LaptopStand)) problems.Add("laptop stand");
            if (!Same(V(json.interactionPoints.heliPad.touchdown_unity), GarageLayout.HeliTouchdown)) problems.Add("heli touchdown");

            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                JsonSlot door = json.placements.GarageBayDoors != null && i < json.placements.GarageBayDoors.Length ? json.placements.GarageBayDoors[i] : null;
                if (door == null || !Same(V(door.position_unity), GarageLayout.BayThresholdLocal(i))) problems.Add("bay door " + (i + 1));
                JsonEntry entry = FindEntry(json, "Bay" + (i + 1) + "_Entry");
                if (entry == null || !Same(V(entry.approach_unity), GarageLayout.BaySpawnLocal(i)) || !Same(V(entry.park_unity), GarageLayout.BayParkLocal(i))) problems.Add("bay entry " + (i + 1));
            }

            for (int lane = 0; lane < 2; lane++)
            {
                JsonEntry entry = FindEntry(json, "FuelLane_" + (lane + 1));
                bool ok = entry != null
                    && Same(V(entry.stopCenter_unity), new Vector3(GarageLayout.LaneCenterX(lane), 0f, GarageLayout.TruckPadCenterZ))
                    && Mathf.Abs(V(entry.entryFront_unity).z - GarageLayout.FuelLaneEntryZ) < 0.02f
                    && Mathf.Abs(V(entry.exitRear_unity).z - GarageLayout.FuelLaneExitZ) < 0.02f;
                if (!ok) problems.Add("fuel lane " + (lane + 1));
            }

            for (int i = 0; i < GarageLayout.PumpSlots.Length; i++)
            {
                JsonSlot pump = json.placements.FuelPumps != null && i < json.placements.FuelPumps.Length ? json.placements.FuelPumps[i] : null;
                GarageLayout.PumpSlot slot = GarageLayout.PumpSlots[i];
                if (pump == null || !Same(V(pump.position_unity), slot.Position) || Mathf.Abs(Mathf.DeltaAngle(pump.rotationY_deg, slot.Yaw)) > 0.5f) problems.Add("pump " + (i + 1));
            }

            if (json.placements.Beacons == null || json.placements.Beacons.Length != GarageLayout.BeaconPositions.Length) problems.Add("beacon count");
            else for (int i = 0; i < json.placements.Beacons.Length; i++) if (!Same(V(json.placements.Beacons[i].position_unity), GarageLayout.BeaconPositions[i])) problems.Add("beacon " + (i + 1));
            if (json.placements.Bollards == null || json.placements.Bollards.Length != GarageLayout.BollardPositions.Length) problems.Add("bollard count");
            else for (int i = 0; i < json.placements.Bollards.Length; i++) if (!Same(V(json.placements.Bollards[i].position_unity), GarageLayout.BollardPositions[i])) problems.Add("bollard " + (i + 1));

            Check(problems.Count == 0, "JSON: GarageLayout matches GarageFootprint.json" + (problems.Count > 0 ? " - mismatches: " + string.Join(", ", problems) : string.Empty));

            Transform root = prefab.transform;
            List<string> nodeProblems = new List<string>();
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                if (!Same(LocalOf(root, FindIn(root, GarageLayout.Names.BayDoorName(i))), GarageLayout.BayThresholdLocal(i))) nodeProblems.Add("BayDoor" + (i + 1));
                if (!Same(LocalOf(root, FindIn(root, GarageLayout.Names.SpawnBayPrefix + (i + 1))), GarageLayout.BaySpawnLocal(i))) nodeProblems.Add("SpawnBay" + (i + 1));
            }

            for (int i = 0; i < GarageLayout.PumpSlots.Length; i++)
            {
                Transform pump = FindIn(root, GarageLayout.Names.PumpPrefix + (i + 1));
                if (!Same(LocalOf(root, pump), GarageLayout.PumpSlots[i].Position)) nodeProblems.Add("Pump_" + (i + 1));
            }

            if (!Same(LocalOf(root, FindIn(root, GarageLayout.Names.Laptop)), GarageLayout.LaptopPosition)) nodeProblems.Add("Laptop");
            if (!Same(LocalOf(root, FindIn(root, GarageLayout.Names.HeliPump)), GarageLayout.HeliPumpAnchor)) nodeProblems.Add("HeliPump");
            if (!Same(LocalOf(root, FindIn(root, GarageLayout.Names.HeliPadSurface)), GarageLayout.HeliTouchdown)) nodeProblems.Add("HeliPadSurface");
            GarageDieselSilo[] tanks = prefab.GetComponentsInChildren<GarageDieselSilo>(true);
            for (int i = 0; i < tanks.Length; i++)
            {
                if (tanks[i].Kind == GarageFuelKind.HeliFuel && !Same(LocalOf(root, tanks[i].transform), GarageLayout.HeliPumpAnchor)) nodeProblems.Add("HeliTank");
            }

            Check(nodeProblems.Count == 0, "Static: prefab nodes sit on the JSON positions" + (nodeProblems.Count > 0 ? " - off: " + string.Join(", ", nodeProblems) : string.Empty));

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            Bounds bounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] is ParticleSystemRenderer || IsUnder(renderers[i].transform, root, "Apron"))
                {
                    continue;
                }

                Bounds local = LocalBounds(root, renderers[i]);
                if (!any)
                {
                    bounds = local;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(local);
                }
            }

            const float xzTolerance = 0.8f;
            const float yTolerance = 1.7f;
            bool inside = any
                && bounds.min.x >= min.x - xzTolerance && bounds.max.x <= max.x + xzTolerance
                && bounds.min.z >= min.z - xzTolerance && bounds.max.z <= max.z + xzTolerance
                && bounds.min.y >= min.y - 0.3f && bounds.max.y <= max.y + yTolerance;
            Check(inside, $"Static: prefab geometry sits within the JSON footprint (min {bounds.min:0.0}, max {bounds.max:0.0})");
        }

        private static JsonEntry FindEntry(JsonFootprint json, string id)
        {
            if (json.truckEntryPoints != null)
            {
                for (int i = 0; i < json.truckEntryPoints.Length; i++)
                {
                    if (json.truckEntryPoints[i].id == id)
                    {
                        return json.truckEntryPoints[i];
                    }
                }
            }

            return null;
        }

        private static bool IsUnder(Transform node, Transform stop, string ancestorName)
        {
            for (Transform t = node; t != null && t != stop; t = t.parent)
            {
                if (t.name == ancestorName)
                {
                    return true;
                }
            }

            return false;
        }

        private static Bounds LocalBounds(Transform root, Renderer renderer)
        {
            Bounds world = renderer.bounds;
            Vector3 e = world.extents;
            Bounds result = new Bounds(root.InverseTransformPoint(world.center + new Vector3(e.x, e.y, e.z)), Vector3.zero);
            for (int i = 1; i < 8; i++)
            {
                Vector3 corner = world.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                result.Encapsulate(root.InverseTransformPoint(corner));
            }

            return result;
        }

        private static void RequireNode(Transform root, string nodeName, List<string> missing)
        {
            if (PlaceableGarage.FindDeep(root, nodeName) == null)
            {
                missing.Add(nodeName);
            }
        }

        // ------------------------------------------------------------------ tick driver

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            try
            {
                if (_waitFrames > 0)
                {
                    _waitFrames--;
                    return;
                }

                if (_waitUntil > 0f && Time.unscaledTime < _waitUntil)
                {
                    return;
                }

                _waitUntil = 0f;
                if (RoutineStack.Count == 0)
                {
                    RoutineStack.Push(Steps());
                }

                while (RoutineStack.Count > 0)
                {
                    IEnumerator top = RoutineStack.Peek();
                    if (!top.MoveNext())
                    {
                        RoutineStack.Pop();
                        continue;
                    }

                    object yielded = top.Current;
                    if (yielded is IEnumerator nested)
                    {
                        RoutineStack.Push(nested);
                        continue;
                    }

                    if (yielded is int frames)
                    {
                        _waitFrames = Mathf.Max(0, frames);
                    }
                    else if (yielded is float seconds)
                    {
                        _waitUntil = Time.unscaledTime + seconds;
                    }

                    return;
                }

                Finish();
            }
            catch (Exception ex)
            {
                Check(false, "Fatal exception: " + ex);
                Finish();
            }
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Report.AppendLine(_failed ? "RESULT: FAIL" : "RESULT: PASS");
            for (int i = 0; i < Shots.Count; i++)
            {
                Report.AppendLine("SHOT " + Shots[i]);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "Logs");
            File.WriteAllText(ReportPath, Report.ToString(), Encoding.UTF8);
            if (_captureShots && !string.IsNullOrEmpty(_mediaDir))
            {
                File.WriteAllText(Path.Combine(_mediaDir, "garage-verify-report.txt"), Report.ToString(), Encoding.UTF8);
            }

            Debug.Log("[GarageVerify]\n" + Report);
            if (_cam != null)
            {
                Object.Destroy(_cam.gameObject);
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(_failed ? 1 : 0);
            }
            else
            {
                EditorApplication.isPlaying = false;
            }
        }

        private static void Check(bool ok, string message)
        {
            Report.AppendLine((ok ? "PASS " : "FAIL ") + message);
            if (!ok)
            {
                _failed = true;
                Debug.LogError("[GarageVerify] FAIL: " + message);
            }
        }

        private static bool Near(double a, double b, double tolerance = Tolerance) => Math.Abs(a - b) <= tolerance;

        // ------------------------------------------------------------------ the test script

        private static IEnumerator Steps()
        {
            // Intro hand-off.
            for (int i = 0; i < 8; i++) yield return null;
            _intro = Object.FindAnyObjectByType<RainforestIntro>();
            if (_intro != null) _intro.BeginPlay();
            float deadline = Time.unscaledTime + 8f;
            while (_intro != null && !_intro.HandoffComplete && Time.unscaledTime < deadline) yield return null;

            _fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            _economy = Object.FindAnyObjectByType<EconomyManager>();
            _save = Object.FindAnyObjectByType<SaveSystem>();
            _player = Object.FindAnyObjectByType<FirstPersonController>();
            _manager = Object.FindAnyObjectByType<GarageManager>();
            _vehiclePanel = Object.FindAnyObjectByType<GarageVehiclePanelUI>(FindObjectsInactive.Include);

            Check(_manager != null, "Scene: GarageManager present");
            Check(Object.FindAnyObjectByType<GaragePlacementController>() != null, "Scene: GaragePlacementController present");
            Check(_vehiclePanel != null, "Scene: GarageVehiclePanelUI present");
            Check(_fleet != null && _economy != null && _player != null, "Scene: fleet, economy and player present");
            if (_manager == null || _fleet == null || _economy == null || _player == null)
            {
                yield break;
            }

            _economy.AddMoney(5000000d, "GarageVerifyGrant", Vector3.zero);
            _fleet.SetGarageTier(3);
            _manager.RemoveAllGarages();
            yield return 2;

            EnsureCamera();

            // 1. Pricing and purchase.
            _manager.ConfigurePricing(18000d, 1.5f);
            Check(Near(_manager.GetGaragePrice(0), 18000d), "Pricing: first garage costs 18000");
            Check(Near(_manager.GetGaragePrice(1), 27000d), "Pricing: second garage costs 27000 (x1.5)");
            _manager.ConfigurePricing(18000d, 1f);
            Check(Near(_manager.GetGaragePrice(3), 18000d), "Pricing: growth 1.0 gives a fixed price");
            _manager.ConfigurePricing(18000d, 1.5f);

            CampShop[] shops = Object.FindObjectsByType<CampShop>(FindObjectsInactive.Include);
            bool anyShopOffer = false;
            for (int i = 0; i < shops.Length; i++)
            {
                anyShopOffer |= shops[i].HasOfferId(GarageManager.ShopOfferId);
            }

            Check(shops.Length == 0 || anyShopOffer, "Shop: garage offer injected into the camp shop(s)");

            double moneyBefore = _economy.CurrentMoney;
            double priceOne = _manager.GetNextGaragePrice();
            Check(_manager.TryPurchaseGarage(out string purchaseFail), "Buy: first garage purchase succeeds " + purchaseFail);
            Check(Near(moneyBefore - _economy.CurrentMoney, priceOne), "Buy: first purchase charged exactly " + priceOne);
            double priceTwo = _manager.GetNextGaragePrice();
            double moneyMid = _economy.CurrentMoney;
            Check(_manager.TryPurchaseGarage(out purchaseFail), "Buy: second garage purchase succeeds " + purchaseFail);
            Check(Near(moneyMid - _economy.CurrentMoney, priceTwo) && priceTwo > priceOne, "Buy: second garage costs more (" + priceTwo + ")");
            Check(_manager.PendingPlacements == 2, "Buy: two placements pending (" + _manager.PendingPlacements + ")");

            // 2. Placement of two garages.
            Vector3 anchor = _player.transform.position;
            Vector3 siteA = default;
            Vector3 siteB = default;
            bool foundA = false;
            bool foundB = false;
            float yawA = 0f;
            float yawB = 90f;
            for (int ring = 1; ring <= 6 && !foundB; ring++)
            {
                for (int step = 0; step < 12 && !foundB; step++)
                {
                    float angle = step * 30f * Mathf.Deg2Rad;
                    Vector3 candidate = anchor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (ring * 45f);
                    GaragePlacementValidator.Result result = GaragePlacementValidator.Evaluate(candidate, foundA ? yawB : yawA);
                    if (!result.Valid)
                    {
                        continue;
                    }

                    Vector3 origin = new Vector3(candidate.x, result.GroundY, candidate.z);
                    if (!foundA)
                    {
                        siteA = origin;
                        foundA = true;
                    }
                    else if ((origin - siteA).magnitude > 80f)
                    {
                        siteB = origin;
                        foundB = true;
                    }
                }
            }

            Check(foundA && foundB, "Placement: found two valid sites for the garage footprint");
            if (!foundA) siteA = anchor + new Vector3(60f, 0f, 0f);
            if (!foundB) siteB = siteA + new Vector3(90f, 0f, 0f);

            PlaceableGarage a = _manager.PlaceGarageAt(siteA, Quaternion.Euler(0f, yawA, 0f), true);
            PlaceableGarage b = _manager.PlaceGarageAt(siteB, Quaternion.Euler(0f, yawB, 0f), true);
            yield return 3;
            Check(PlaceableGarage.All.Count == 2, "Placement: two garages registered (" + PlaceableGarage.All.Count + ")");
            Check(_manager.PendingPlacements == 0, "Placement: pending placements consumed");
            Check(a != null && b != null && a.GarageId != b.GarageId && a.Number != b.Number, "Placement: garages have unique id and number");
            Check(!GaragePlacementValidator.Evaluate(siteA, yawA).Valid, "Placement: footprint of an existing garage is rejected");
            Check(a.GroundSilo != null && a.HeliTank != null && b.GroundSilo != null && b.HeliTank != null, "Placement: both garages have a ground silo and a heli tank");
            Check(!ReferenceEquals(a.GroundSilo, b.GroundSilo) && !ReferenceEquals(a.HeliTank, b.HeliTank), "Silo: tanks are separate objects per garage");
            Check(!ReferenceEquals(a.GroundSilo, a.HeliTank), "Heli: heli tank is a separate object from the ground silo");

            Physics.SyncTransforms();
            VerifyInteractionReach(a);
            VerifyInteractionReach(b);

            float aStart = a.GroundSilo.StockLiters;
            float bStart = b.GroundSilo.StockLiters;
            float aHeliStart = a.HeliTank.StockLiters;
            float bHeliStart = b.HeliTank.StockLiters;

            // 3. Diesel orders.
            Check(Near(_manager.DieselPricePerLiter, 1.80f), "Diesel: default price per litre is 1.80");
            Check(Near(_manager.QuoteOrder(GarageFuelKind.GroundDiesel, 5000f), 9000d), "Diesel: 5000 L at 1.80 quotes 9000");

            double beforeOrder = _economy.CurrentMoney;
            bool ordered = _manager.TryOrderFuel(a, GarageFuelKind.GroundDiesel, 5000f, out GarageOrderRecord record, out string orderFail);
            Check(ordered, "Diesel: order of 5000 L at garage A succeeds " + orderFail);
            Check(Near(beforeOrder - _economy.CurrentMoney, 9000d), "Diesel: exactly 9000 charged");
            Check(Near(a.GroundSilo.StockLiters, aStart + 5000f, 0.05), "Diesel: garage A silo rose by 5000 L");
            Check(Near(b.GroundSilo.StockLiters, bStart, 0.05), "Silo: garage B silo unchanged by an order at A");
            Check(a.Orders.Count == 1 && b.Orders.Count == 0, "Diesel: order history is per garage (A=1, B=0)");
            Check(record != null && Near(record.total, 9000d) && Near(record.liters, 5000d), "Diesel: history record stores liters and total");

            double beforeBad = _economy.CurrentMoney;
            bool tooMuch = _manager.TryOrderFuel(a, GarageFuelKind.GroundDiesel, 9999f, out _, out string tooMuchReason);
            Check(!tooMuch && Near(beforeBad, _economy.CurrentMoney) && !string.IsNullOrEmpty(tooMuchReason), "Diesel: order above free capacity is refused without charge");

            double beforeHeli = _economy.CurrentMoney;
            bool heliOrdered = _manager.TryOrderFuel(a, GarageFuelKind.HeliFuel, 500f, out _, out _);
            Check(heliOrdered && Near(beforeHeli - _economy.CurrentMoney, 1200d), "Heli: 500 L heli fuel at 2.40 costs 1200");
            Check(Near(a.HeliTank.StockLiters, aHeliStart + 500f, 0.05) && Near(a.GroundSilo.StockLiters, aStart + 5000f, 0.05), "Heli: heli order raised only the heli tank");

            // 4. Terminal UI order at garage B (full UI path).
            _manager.OpenDieselTerminal(b);
            yield return 3;
            DieselOrderTerminalUI terminal = Object.FindAnyObjectByType<DieselOrderTerminalUI>(FindObjectsInactive.Include);
            Check(terminal != null && terminal.IsOpen, "Terminal: diesel terminal opens");
            if (terminal != null && terminal.IsOpen)
            {
                terminal.SetLiters(2500f);
                yield return 2;
                Check(Near(terminal.SelectedLiters, 2500f), "Terminal: quantity 2500 L selected");
                if (_captureShots) yield return CaptureOverlayCanvas("GarageTerminalCanvas", "01_diesel_terminal");
                Button confirm = FindButton("ConfirmButton");
                Check(confirm != null && confirm.interactable, "Terminal: confirm button present and enabled");
                double beforeUi = _economy.CurrentMoney;
                if (confirm != null) confirm.onClick.Invoke();
                yield return 3;
                Check(Near(beforeUi - _economy.CurrentMoney, 4500d), "Terminal: confirm charged exactly 4500 (2500 L)");
                Check(Near(b.GroundSilo.StockLiters, bStart + 2500f, 0.05), "Terminal: garage B silo rose by 2500 L");
                Check(Near(a.GroundSilo.StockLiters, aStart + 5000f, 0.05), "Terminal: garage A silo unaffected by order at B");
                Check(b.Orders.Count == 1, "Terminal: order appears in garage B history");
                if (_captureShots) yield return CaptureOverlayCanvas("GarageTerminalCanvas", "02_diesel_terminal_after_order");
                terminal.Close();
            }

            yield return 2;

            // 5. Shared fleet and vehicles.
            FleetVehicle tractor = SpawnVehicle("Tractor", a.transform.TransformPoint(new Vector3(GarageLayout.LaneCenterX1, 0.2f, GarageLayout.TruckPadCenterZ)), a.transform.rotation);
            FleetVehicle skycrane = SpawnVehicle("Skycrane", a.transform.TransformPoint(GarageLayout.HeliTouchdown + Vector3.up * 0.6f), a.transform.rotation);
            FleetVehicle pickup = SpawnVehicle("Pickup", b.GetSpawnPose(0).position, b.GetSpawnPose(0).rotation);
            Check(tractor != null && skycrane != null && pickup != null, "Fleet: tractor, skycrane and pickup bought");
            if (tractor == null || skycrane == null || pickup == null)
            {
                yield break;
            }

            int fleetCount = _fleet.Vehicles.Count;
            _vehiclePanel.OpenAtGarage(a);
            yield return 3;
            Check(_vehiclePanel.IsOpen && ReferenceEquals(_vehiclePanel.ActiveGarage, a) && a.PanelOpen, "Fleet: vehicle panel opens at garage A");
            int countAtA = _fleet.Vehicles.Count;
            if (_captureShots) yield return CaptureOverlayCanvasOf(VehiclePanelCanvas(), "03_vehicle_panel_garage_a");
            _vehiclePanel.CloseMenu();
            yield return 2;
            _vehiclePanel.OpenAtGarage(b);
            yield return 3;
            Check(_vehiclePanel.IsOpen && ReferenceEquals(_vehiclePanel.ActiveGarage, b) && b.PanelOpen && !a.PanelOpen, "Fleet: vehicle panel opens at garage B and A is closed");
            Check(_fleet.Vehicles.Count == countAtA && countAtA == fleetCount, "Fleet: both garages show the same shared fleet (" + fleetCount + " vehicles)");
            _vehiclePanel.SelectTab(GarageVehiclePanelUI.GarageTab.Fleet);
            yield return 3;
            if (_captureShots) yield return CaptureOverlayCanvasOf(VehiclePanelCanvas(), "04_vehicle_panel_fleet_tab");
            _vehiclePanel.CloseMenu();
            yield return 2;
            Check(!b.PanelOpen, "Fleet: closing the panel clears the garage panel state");

            // 6. Repair and sell.
            tractor.Damage.SetCondition(0.4f);
            double repairCost = _fleet.GetRepairCost(tractor);
            double beforeRepair = _economy.CurrentMoney;
            Check(repairCost > 0d && _fleet.NeedsRepair(tractor), "Repair: damaged tractor needs repair with cost " + repairCost);
            bool repaired = _fleet.TryRepairVehicle(tractor, out double paid, out string repairFail);
            Check(repaired && Near(paid, repairCost) && Near(beforeRepair - _economy.CurrentMoney, repairCost) && Near(tractor.Damage.Condition01, 1f), "Repair: cost charged and condition restored " + repairFail);
            double sellValue = _fleet.GetSellValue(pickup);
            double beforeSell = _economy.CurrentMoney;
            bool sold = _fleet.SellVehicle(pickup, out double payout, out string sellFail);
            Check(sold && payout > 0d && Near(payout, sellValue) && Near(_economy.CurrentMoney - beforeSell, payout), "Sell: pickup sold for " + payout + " " + sellFail);
            Check(_fleet.Vehicles.Count == fleetCount - 1, "Sell: fleet shrank by one");
            Check(Near(_manager.Ledger.repairSpent, repairCost) && _manager.Ledger.repairsDone == 1, "Ledger: repair recorded");
            Check(Near(_manager.Ledger.OperatingCosts, _manager.Ledger.dieselSpent + _manager.Ledger.heliFuelSpent + _manager.Ledger.repairSpent), "Ledger: operating costs are diesel + heli fuel + repairs only (no maintenance)");

            // 7. Refuel draw-down at garage A, truck lane.
            tractor.Fuel.SetFuelLiters(tractor.Fuel.MaxFuelLiters * 0.05f);
            skycrane.Fuel.SetFuelLiters(skycrane.Fuel.MaxFuelLiters * 0.05f);
            FuelStationPad lane = FindPad(a, FuelPadFilter.GroundOnly);
            FuelStationPad heliPad = FindPad(a, FuelPadFilter.AircraftOnly);
            Check(lane != null && heliPad != null, "Pads: garage A has a truck pad and a heli pad");
            if (lane == null || heliPad == null)
            {
                yield break;
            }

            Check(ReferenceEquals(lane.Silo, a.GroundSilo) && ReferenceEquals(heliPad.Silo, a.HeliTank), "Pads: truck pad draws from the ground silo, heli pad from the heli tank");
            Check(!lane.Accepts(skycrane.Fuel, out _) && !heliPad.Accepts(tractor.Fuel, out _), "Pads: truck pad refuses helicopters, heli pad refuses trucks");

            float silo0 = a.GroundSilo.StockLiters;
            float fuel0 = tractor.Fuel.CurrentFuelLiters;
            float bSilo0 = b.GroundSilo.StockLiters;
            float delivered = lane.Refuel(tractor.Fuel, 1f);
            Check(delivered > 0.5f, "Refuel: truck pad delivers fuel (" + delivered.ToString("0.0") + " L)");
            Check(Near(silo0 - a.GroundSilo.StockLiters, delivered, 0.05) && Near(tractor.Fuel.CurrentFuelLiters - fuel0, delivered, 0.05), "Refuel: silo A draw-down equals fuel received");
            Check(Near(b.GroundSilo.StockLiters, bSilo0, 0.001), "Refuel: silo B untouched by refuelling at A");

            lane.AutoFill = true;
            heliPad.AutoFill = true;
            yield return 2.5f;
            Check(lane.ConsumersInside.Count > 0 || tractor.Fuel.Fill01 > 0.9f, "Refuel: tractor is detected on the truck pad volume");
            Check(a.GroundSilo.StockLiters < silo0, "Refuel: automatic fill draws down silo A over time");

            // 8. Empty silo blocks and heli fuel stays independent.
            string blockedMessage = string.Empty;
            Action<FuelStationPad, string> onBlocked = (pad, message) => blockedMessage = message;
            FuelStationPad.RefuelBlocked += onBlocked;
            tractor.Fuel.SetFuelLiters(tractor.Fuel.MaxFuelLiters * 0.05f);
            a.GroundSilo.SetStock(0f);
            float heliStockBefore = a.HeliTank.StockLiters;
            float tractorFuelBefore = tractor.Fuel.CurrentFuelLiters;
            float blockedDelivery = lane.Refuel(tractor.Fuel, 1f);
            yield return 1f;
            FuelStationPad.RefuelBlocked -= onBlocked;
            Check(blockedDelivery <= 0.0001f && Near(tractor.Fuel.CurrentFuelLiters, tractorFuelBefore, 0.01), "Empty: refuelling is blocked when silo A is empty");
            Check(!string.IsNullOrEmpty(blockedMessage) && blockedMessage == a.GroundSilo.EmptyMessage, "Empty: a clear message is shown (" + blockedMessage + ")");
            Check(a.HeliTank.StockLiters < heliStockBefore || skycrane.Fuel.Fill01 > 0.06f, "Heli: skycrane keeps refuelling from the heli tank while the ground silo is empty");
            Check(Near(a.GroundSilo.StockLiters, 0f, 0.001), "Heli: heli refuelling did not touch the ground silo");

            if (_captureShots)
            {
                a.GroundSilo.SetStock(5300f);
                tractor.Fuel.SetFuelLiters(tractor.Fuel.MaxFuelLiters * 0.1f);
            }
            else
            {
                a.GroundSilo.SetStock(aStart + 5000f);
            }

            // 9. Animation: bay door opens when a vehicle is selected in the panel.
            GarageAnimator animator = a.GetComponent<GarageAnimator>();
            Check(animator != null, "Animation: GarageAnimator present on garage A");
            _vehiclePanel.OpenAtGarage(a);
            yield return 2f;
            float doorA = 0f;
            for (int i = 0; i < GarageLayout.BayCount && animator != null; i++)
            {
                doorA = Mathf.Max(doorA, animator.GetDoorOpen01(i));
            }

            GarageAnimator animatorB = b.GetComponent<GarageAnimator>();
            float doorB = 0f;
            for (int i = 0; i < GarageLayout.BayCount && animatorB != null; i++)
            {
                doorB = Mathf.Max(doorB, animatorB.GetDoorOpen01(i));
            }

            Check(doorA > 0.5f, "Animation: a bay door at garage A opens while the panel is open (" + doorA.ToString("0.00") + ")");
            Check(doorB < 0.2f, "Animation: doors at garage B stay independent (" + doorB.ToString("0.00") + ")");
            _vehiclePanel.CloseMenu();
            yield return 2;

            // 10. Screenshots (world).
            if (_captureShots)
            {
                yield return CaptureGarageShots(a, "a");
                yield return CaptureGarageShots(b, "b");
                _manager.OpenOfficePanel(a);
                yield return 3;
                yield return CaptureOverlayCanvas("GarageTerminalCanvas", "20_office_overview");
                GarageOfficePanelUI office = Object.FindAnyObjectByType<GarageOfficePanelUI>(FindObjectsInactive.Include);
                Check(office != null && office.IsOpen, "Office: overview panel opens");
                office?.Close();
                yield return 2;
            }

            // 11. Save and load.
            yield return SaveLoadChecks(a, b);

            // 12. Final independence recap.
            Check(PlaceableGarage.All.Count == 2, "Final: two garages still registered after load");

            _manager.RemoveAllGarages();
            yield return 2;
        }

        /// <summary>
        /// Mimics the player interaction ray (3.2 m, all colliders, triggers included): the first collider hit from the player stand
        /// point must belong to the laptop, console and every pump, so mesh colliders of the real building and canopy do not shadow them.
        /// </summary>
        private static void VerifyInteractionReach(PlaceableGarage garage)
        {
            Transform t = garage.transform;
            string tag = garage.DisplayName + ": ";
            Vector3 eyeLift = Vector3.up * 1.6f;

            Vector3 laptop = t.TransformPoint(GarageLayout.LaptopPosition);
            Vector3 laptopEye = t.TransformPoint(GarageLayout.LaptopStand) + t.rotation * eyeLift;
            Check(RayHits<GarageLaptopTerminal>(laptopEye, laptop + t.up * 0.15f, 3.2f, out string laptopBlocker), tag + "Reach: laptop is targetable from the stand point" + laptopBlocker);

            Vector3 console = t.TransformPoint(GarageLayout.ConsolePosition + Vector3.up * 1.1f);
            Vector3 consoleEye = t.TransformPoint(GarageLayout.ConsolePosition + new Vector3(0f, 1.6f, 1.3f));
            Check(RayHits<GarageWorkshopConsole>(consoleEye, console, 3.2f, out string consoleBlocker), tag + "Reach: workshop console is targetable" + consoleBlocker);

            IReadOnlyList<GaragePumpPoint> pumps = garage.Pumps;
            int reachable = 0;
            List<string> blocked = new List<string>();
            for (int i = 0; i < pumps.Count; i++)
            {
                Transform pump = pumps[i].transform;
                Vector3 target = pump.position + pump.up * 1f;
                Vector3 eye = pump.position + pump.forward * 1.5f + t.rotation * eyeLift;
                if (RayHits<GaragePumpPoint>(eye, target, 3.2f, out string blocker))
                {
                    reachable++;
                }
                else
                {
                    blocked.Add(pump.name + blocker);
                }
            }

            Check(pumps.Count > 0 && reachable == pumps.Count, tag + $"Reach: all {pumps.Count} pump points are targetable" + (blocked.Count > 0 ? " - blocked: " + string.Join(", ", blocked) : string.Empty));
        }

        private static bool RayHits<T>(Vector3 from, Vector3 to, float range, out string blocker) where T : Component
        {
            blocker = string.Empty;
            Vector3 dir = to - from;
            if (!Physics.Raycast(from, dir.normalized, out RaycastHit hit, Mathf.Min(range, dir.magnitude + 0.5f), ~0, QueryTriggerInteraction.Collide))
            {
                blocker = " (ray hit nothing)";
                return false;
            }

            if (hit.collider.GetComponentInParent<T>() != null)
            {
                return true;
            }

            blocker = " (blocked by " + hit.collider.name + ")";
            return false;
        }

        private static IEnumerator SaveLoadChecks(PlaceableGarage a, PlaceableGarage b)
        {
            _manager.PersistToSaveSystem();
            string json = _manager.CaptureSaveJson();
            string stored = _save != null ? _save.GetCustomState(GarageManager.SaveCustomStateKey, string.Empty) : json;
            Check(!string.IsNullOrEmpty(stored), "Save: garage state stored under custom key " + GarageManager.SaveCustomStateKey);

            Snapshot snapA = Snapshot.Of(a);
            Snapshot snapB = Snapshot.Of(b);
            GarageLedgerData ledger = _manager.Ledger;
            double dieselSpent = ledger.dieselSpent;
            double heliSpent = ledger.heliFuelSpent;
            int purchased = _manager.PurchasedCount;

            for (int pass = 0; pass < 2; pass++)
            {
                _manager.RemoveAllGarages();
                yield return 3;
                Check(PlaceableGarage.All.Count == 0, $"Load[{pass}]: garages removed before restore");
                if (pass == 0)
                {
                    _manager.ApplySaveJson(json);
                }
                else
                {
                    _manager.TryLoadFromSaveSystem();
                }

                yield return 3;
                string label = pass == 0 ? "json" : "save system";
                Check(PlaceableGarage.All.Count == 2, $"Load[{label}]: two garages restored (" + PlaceableGarage.All.Count + ")");
                PlaceableGarage ra = PlaceableGarage.FindById(snapA.Id);
                PlaceableGarage rb = PlaceableGarage.FindById(snapB.Id);
                Check(ra != null && rb != null, $"Load[{label}]: garage ids restored");
                if (ra == null || rb == null)
                {
                    continue;
                }

                snapA.Verify(ra, $"Load[{label}] A");
                snapB.Verify(rb, $"Load[{label}] B");
                Check(Near(_manager.Ledger.dieselSpent, dieselSpent) && Near(_manager.Ledger.heliFuelSpent, heliSpent), $"Load[{label}]: ledger restored");
                Check(_manager.PurchasedCount == purchased, $"Load[{label}]: purchased count restored ({_manager.PurchasedCount})");
                Check(ra.GroundSilo != null && rb.GroundSilo != null && !ReferenceEquals(ra.GroundSilo, rb.GroundSilo), $"Load[{label}]: silos are still separate");
            }
        }

        private readonly struct Snapshot
        {
            public readonly string Id;
            public readonly Vector3 Position;
            public readonly float Yaw;
            public readonly float Silo;
            public readonly float Heli;
            public readonly int Orders;
            public readonly double LastOrderTotal;

            private Snapshot(PlaceableGarage garage)
            {
                Id = garage.GarageId;
                Position = garage.transform.position;
                Yaw = garage.transform.eulerAngles.y;
                Silo = garage.GroundSilo != null ? garage.GroundSilo.StockLiters : -1f;
                Heli = garage.HeliTank != null ? garage.HeliTank.StockLiters : -1f;
                Orders = garage.Orders.Count;
                LastOrderTotal = garage.Orders.Count > 0 ? garage.Orders[garage.Orders.Count - 1].total : 0d;
            }

            public static Snapshot Of(PlaceableGarage garage) => new Snapshot(garage);

            public void Verify(PlaceableGarage garage, string label)
            {
                Check((garage.transform.position - Position).magnitude < 0.05f, label + ": position restored");
                Check(Mathf.Abs(Mathf.DeltaAngle(garage.transform.eulerAngles.y, Yaw)) < 0.5f, label + ": rotation restored");
                Check(Near(garage.GroundSilo.StockLiters, Silo, 0.05) && Near(garage.HeliTank.StockLiters, Heli, 0.05), label + ": silo and heli stock restored");
                Check(garage.Orders.Count == Orders && (Orders == 0 || Near(garage.Orders[garage.Orders.Count - 1].total, LastOrderTotal)), label + ": order history restored (" + garage.Orders.Count + ")");
            }
        }

        // ------------------------------------------------------------------ helpers

        private static FleetVehicle SpawnVehicle(string id, Vector3 position, Quaternion rotation)
        {
            VehicleDefinitionSO def = _fleet.FindDefinition(id);
            if (def == null)
            {
                return null;
            }

            return _fleet.PurchaseVehicle(def, position, rotation, out _);
        }

        private static FuelStationPad FindPad(PlaceableGarage garage, FuelPadFilter filter)
        {
            IReadOnlyList<FuelStationPad> pads = garage.Pads;
            for (int i = 0; i < pads.Count; i++)
            {
                if (pads[i] != null && pads[i].Filter == filter)
                {
                    return pads[i];
                }
            }

            return null;
        }

        private static Canvas VehiclePanelCanvas()
        {
            GameObject modal = GameObject.Find("GarageVehicleModal");
            return modal != null ? modal.GetComponentInParent<Canvas>() : null;
        }

        private static Button FindButton(string objectName)
        {
            Button[] buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i].name == objectName)
                {
                    return buttons[i];
                }
            }

            return null;
        }

        private static void EnsureCamera()
        {
            if (_cam != null)
            {
                return;
            }

            GameObject go = new GameObject("GarageVerifyCamera");
            _cam = go.AddComponent<Camera>();
            _cam.fieldOfView = 55f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 1500f;
            _cam.clearFlags = CameraClearFlags.Skybox;
            _cam.enabled = false;
        }

        private static IEnumerator CaptureGarageShots(PlaceableGarage garage, string tag)
        {
            Shot(garage, tag + "_front", new Vector3(-6.4f, 15f, 42f), new Vector3(-6.4f, 2f, -2f));
            yield return 1;
            Shot(garage, tag + "_back_roof", new Vector3(22f, 17f, -32f), GarageLayout.HeliTouchdown);
            yield return 1;
            Shot(garage, tag + "_pumps", new Vector3(-17.5f, 4.5f, 27f), new Vector3(-17.5f, 1.5f, 7f));
            yield return 1;
            Shot(garage, tag + "_silo_side", new Vector3(-8f, 7f, 14f), GarageLayout.SiloCenter + Vector3.up * 3f);
            yield return 1;
            Shot(garage, tag + "_heli_pad", new Vector3(5f, 11f, 6f), GarageLayout.HeliTouchdown);
            yield return 1;
            Shot(garage, tag + "_office_laptop", new Vector3(13.6f, 2.2f, 3.2f), GarageLayout.LaptopPosition);
            yield return 1;
        }

        private static void Shot(PlaceableGarage garage, string name, Vector3 localCamera, Vector3 localTarget)
        {
            if (_cam == null || garage == null)
            {
                return;
            }

            Transform t = garage.transform;
            _cam.transform.position = t.TransformPoint(localCamera);
            _cam.transform.LookAt(t.TransformPoint(localTarget));
            Texture2D tex = Render(_cam, ShotW, ShotH);
            Save(tex, name);
        }

        private static IEnumerator CaptureOverlayCanvas(string canvasName, string fileName)
        {
            Canvas target = null;
            Canvas[] canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include);
            for (int i = 0; i < canvases.Length; i++)
            {
                if (canvases[i].name == canvasName)
                {
                    target = canvases[i];
                    break;
                }
            }

            yield return CaptureOverlayCanvasOf(target, fileName);
        }

        private static IEnumerator CaptureOverlayCanvasOf(Canvas canvas, string fileName)
        {
            if (canvas == null || _cam == null)
            {
                Check(false, "Screenshot: canvas for " + fileName + " not found");
                yield break;
            }

            RenderMode previousMode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            float previousPlane = canvas.planeDistance;

            _cam.transform.position = new Vector3(0f, 500f, 0f);
            _cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _cam;
            canvas.planeDistance = 2f;
            Canvas.ForceUpdateCanvases();
            yield return 1;
            Canvas.ForceUpdateCanvases();

            Texture2D tex = Render(_cam, ShotW, ShotH);
            Save(tex, fileName);

            canvas.renderMode = previousMode;
            canvas.worldCamera = previousCamera;
            canvas.planeDistance = previousPlane;
        }

        private static Texture2D Render(Camera cam, int width, int height)
        {
            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            rt.Release();
            Object.DestroyImmediate(rt);
            return tex;
        }

        private static void Save(Texture2D tex, string name)
        {
            if (!_captureShots || tex == null)
            {
                Object.DestroyImmediate(tex);
                return;
            }

            string path = Path.Combine(_mediaDir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Shots.Add(path);
        }

        private static string ResolveMediaDir()
        {
            string env = Environment.GetEnvironmentVariable("DEFOREST_GARAGE_MEDIA_DIR");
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

            return Path.GetFullPath("Logs/GarageMedia");
        }
    }
}
#endif
