#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;
using DeforestTheForest.World;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// PlayMode smoke for Carlo play bugs: trunk collision, harvester fell, skycrane hull/speed.
    /// Batch: Unity.exe -batchmode -projectPath . -executeMethod DeforestTheForest.EditorTools.GaragePlayBugsVerifyCli.RunBatch -logFile Logs/play-bugs-verify.log
    /// Report: %TEMP%\deforest-play-bugs-verify-report.txt and Temp/play-bugs-verify-report.txt
    /// </summary>
    public static class GaragePlayBugsVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private static readonly StringBuilder Report = new StringBuilder();

        private static bool _failed;
        private static bool _exitWhenDone;
        private static int _stage;
        private static int _frames;
        private static float _stageTimer;
        private static FleetVehicle _pickup;
        private static FleetVehicle _harvester;
        private static ChopableTree _collisionTree;
        private static ChopableTree _harvestTree;
        private static Vector3 _pickupStart;
        private static float _pickupStartDist;
        private static HarvesterFellModule _fell;
        private static int _felledBefore;

        [InitializeOnLoadMethod]
        private static void AutoStartFromFlag()
        {
            EditorApplication.delayCall += TryConsumeFlag;
            EditorApplication.update -= PollFlag;
            EditorApplication.update += PollFlag;
        }

        private static void PollFlag() => TryConsumeFlag();

        private static void TryConsumeFlag()
        {
            string flag = Path.Combine(Path.GetTempPath(), "deforest-run-play-bugs-verify.flag");
            if (!File.Exists(flag) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            File.Delete(flag);
            _exitWhenDone = false;
            StartVerify();
        }

        [MenuItem("Tools/Deforest/Vehicles/Verify Play Bugs (Trunk/Harvester/Heli)")]
        public static void Run()
        {
            _exitWhenDone = false;
            StartVerify();
        }

        /// <summary>Batchmode entry — keeps the editor alive via update until Exit.</summary>
        public static void RunBatch()
        {
            _exitWhenDone = true;
            StartVerify();
        }

        private static void StartVerify()
        {
            Report.Clear();
            _failed = false;
            _stage = 0;
            _frames = 0;
            _stageTimer = 0f;
            _pickup = null;
            _harvester = null;
            _collisionTree = null;
            _harvestTree = null;
            _fell = null;

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            _frames++;
            _stageTimer += Time.unscaledDeltaTime;

            // Wait for scene boot / intro settle.
            if (_stage == 0)
            {
                if (_frames < 20 || _stageTimer < 1.5f)
                {
                    return;
                }

                RainforestIntro intro = Object.FindAnyObjectByType<RainforestIntro>();
                intro?.BeginPlay();
                _stage = 1;
                _stageTimer = 0f;
                return;
            }

            if (_stage == 1)
            {
                if (_stageTimer < 0.8f)
                {
                    return;
                }

                RunSkycraneStaticChecks();
                if (!BeginPickupTrunkTest())
                {
                    Finish();
                    return;
                }

                _stage = 2;
                _stageTimer = 0f;
                return;
            }

            if (_stage == 2)
            {
                if (_stageTimer < 2.8f)
                {
                    return;
                }

                FinishPickupTrunkTest();
                if (!BeginHarvesterTest())
                {
                    Finish();
                    return;
                }

                _stage = 3;
                _stageTimer = 0f;
                return;
            }

            if (_stage == 3)
            {
                if (_harvestTree != null && _harvestTree.CurrentState != ChopableTree.TreeState.Standing)
                {
                    FinishHarvesterTest(success: true);
                    Finish();
                    return;
                }

                if (_stageTimer < 28f)
                {
                    return;
                }

                FinishHarvesterTest(success: false);
                Finish();
            }
        }

        private static void RunSkycraneStaticChecks()
        {
            VehicleFleetManager fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            Check(fleet != null, "fleet present");
            if (fleet == null)
            {
                return;
            }

            VehicleDefinitionSO skyDef = fleet.FindDefinition("Skycrane");
            Check(skyDef != null && skyDef.maxSpeedKmh >= 140f,
                "Skycrane maxSpeedKmh >= 140 (got " + (skyDef != null ? skyDef.maxSpeedKmh : -1) + ")");
            if (skyDef == null || skyDef.vehiclePrefab == null)
            {
                return;
            }

            FirstPersonController player = Object.FindAnyObjectByType<FirstPersonController>();
            Vector3 origin = player != null
                ? player.transform.position + player.transform.right * 12f
                : new Vector3(20f, 2f, 20f);
            origin.y = WorldTerrainQuery.GetGroundHeight(origin.x, origin.z) + 0.2f;
            GameObject skyGo = Object.Instantiate(skyDef.vehiclePrefab, origin, Quaternion.identity);
            BoxCollider solid = null;
            BoxCollider[] boxes = skyGo.GetComponents<BoxCollider>();
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null && !boxes[i].isTrigger)
                {
                    solid = boxes[i];
                    break;
                }
            }

            Check(solid != null && solid.size.x <= 4.5f && solid.size.y <= 3.5f && solid.size.z <= 10.5f,
                "Skycrane hull collider shrunk (size=" + (solid != null ? solid.size.ToString("F2") : "null") + ")");
            SkycraneFlightModule skyMod = skyGo.GetComponent<SkycraneFlightModule>();
            Check(skyMod != null && skyMod.MaxAirspeedMps >= 38f,
                "Skycrane MaxAirspeedMps >= 38 (got " + (skyMod != null ? skyMod.MaxAirspeedMps : -1f) + ")");
            Object.Destroy(skyGo);
        }

        private static bool BeginPickupTrunkTest()
        {
            VehicleFleetManager fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            FirstPersonController player = Object.FindAnyObjectByType<FirstPersonController>();
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance ?? Object.FindAnyObjectByType<ForestZoneStreamer>();
            Check(fleet != null && player != null, "fleet+player present");
            if (fleet == null || player == null)
            {
                return false;
            }

            Vector3 near = player.transform.position + player.transform.forward * 10f;
            _collisionTree = EnsureStandingTreeNear(streamer, near);
            Check(_collisionTree != null, "standing ChopableTree for collision");
            if (_collisionTree == null)
            {
                return false;
            }

            streamer?.EnsurePhysicsNear(_collisionTree.transform.position, 10f);
            Physics.SyncTransforms();

            Vector3 treePos = _collisionTree.transform.position;
            Vector3 toTree = treePos - player.transform.position;
            toTree.y = 0f;
            if (toTree.sqrMagnitude < 0.01f)
            {
                toTree = Vector3.forward;
            }

            toTree.Normalize();
            Vector3 spawn = treePos - toTree * 7.5f;
            spawn.y = WorldTerrainQuery.GetGroundHeight(spawn.x, spawn.z) + 0.15f;
            VehicleDefinitionSO pickupDef = fleet.FindDefinition("Pickup");
            Check(pickupDef != null, "Pickup def");
            if (pickupDef == null)
            {
                return false;
            }

            _pickup = fleet.SpawnVehicle(pickupDef, spawn, Quaternion.LookRotation(toTree, Vector3.up), null);
            Check(_pickup?.Agent != null, "Pickup spawned");
            if (_pickup?.Agent == null)
            {
                return false;
            }

            player.TeleportTo(spawn + Vector3.right * 2.5f, Quaternion.LookRotation(toTree).eulerAngles.y, 0f);
            _pickup.Agent.Board(player.gameObject);
            Check(_pickup.Agent.IsBoarded, "Pickup boarded");
            _pickupStart = _pickup.Agent.transform.position;
            _pickupStartDist = HorizontalDistance(_pickupStart, treePos);
            _pickup.Agent.SetTestDriveInput(new Vector2(0f, 1f));
            return true;
        }

        private static void FinishPickupTrunkTest()
        {
            if (_pickup?.Agent == null || _collisionTree == null)
            {
                return;
            }

            _pickup.Agent.ClearTestDriveInput();
            Vector3 after = _pickup.Agent.transform.position;
            float traveled = Vector3.Distance(_pickupStart, after);
            float endDist = HorizontalDistance(after, _collisionTree.transform.position);
            // Center-to-trunk distance: vehicle body extends forward, so contact clears ~ trunk + ~0.7m.
            float minClearance = Mathf.Max(1.1f, _collisionTree.TrunkRadius + 0.7f);
            Check(traveled > 1.0f, "Pickup moved toward tree (" + traveled.ToString("F2") + "m)");
            Check(endDist + 0.35f < _pickupStartDist,
                "Pickup closed distance to trunk (start=" + _pickupStartDist.ToString("F2") + " end=" + endDist.ToString("F2") + ")");
            Check(endDist >= minClearance * 0.75f,
                "Pickup stopped on trunk hitbox (endDist=" + endDist.ToString("F2") + " min~" + minClearance.ToString("F2") + ")");
            Check(endDist > 1.1f, "Pickup did not phase through trunk core (endDist=" + endDist.ToString("F2") + ")");

            if (_pickup.Agent.IsBoarded)
            {
                _pickup.Agent.Disembark(force: true);
            }

            Object.Destroy(_pickup.GameObject);
            _pickup = null;
        }

        private static bool BeginHarvesterTest()
        {
            VehicleFleetManager fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            FirstPersonController player = Object.FindAnyObjectByType<FirstPersonController>();
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance ?? Object.FindAnyObjectByType<ForestZoneStreamer>();
            if (fleet == null || player == null)
            {
                return false;
            }

            Vector3 near = player.transform.position + player.transform.forward * 8f + player.transform.right * -4f;
            _harvestTree = EnsureStandingTreeNear(streamer, near);
            Check(_harvestTree != null, "standing ChopableTree for harvester");
            if (_harvestTree == null)
            {
                return false;
            }

            VehicleDefinitionSO harvDef = fleet.FindDefinition("Harvester");
            Check(harvDef != null, "Harvester def");
            if (harvDef == null)
            {
                return false;
            }

            Vector3 treePos = _harvestTree.transform.position;
            Vector3 toTree = treePos - player.transform.position;
            toTree.y = 0f;
            if (toTree.sqrMagnitude < 0.01f)
            {
                toTree = Vector3.forward;
            }

            toTree.Normalize();
            Vector3 hSpawn = treePos - toTree * 4.5f;
            hSpawn.y = WorldTerrainQuery.GetGroundHeight(hSpawn.x, hSpawn.z) + 0.15f;
            _harvester = fleet.SpawnVehicle(harvDef, hSpawn, Quaternion.LookRotation(toTree, Vector3.up), null);
            Check(_harvester?.Agent != null, "Harvester spawned");
            _fell = _harvester?.GameObject.GetComponent<HarvesterFellModule>();
            Check(_fell != null, "HarvesterFellModule present");
            if (_harvester?.Agent == null || _fell == null)
            {
                return false;
            }

            player.TeleportTo(hSpawn + Vector3.right * 2.5f, Quaternion.LookRotation(toTree).eulerAngles.y, 0f);
            _harvester.Agent.Board(player.gameObject);
            streamer?.EnsurePhysicsNear(_harvester.Agent.transform.position, _fell.ReachMeters + 3f);
            _felledBefore = streamer != null ? streamer.TreesFelled : 0;
            bool toggled = _fell.TryPrimaryAction();
            Check(toggled && _fell.IsAutoFellEnabled, "Harvester [G] auto-fell enabled");
            return true;
        }

        private static void FinishHarvesterTest(bool success)
        {
            string progress = _fell != null ? _fell.WorkProgress01.ToString("F2") : "?";
            string active = _fell != null && _fell.ActiveTree != null ? "yes" : "no";
            string state = _harvestTree != null ? _harvestTree.CurrentState.ToString() : "null";
            Check(success, "Harvester felled tree (state=" + state + ", progress=" + progress + ", active=" + active + ")");

            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (streamer != null)
            {
                Check(streamer.TreesFelled > _felledBefore,
                    "ForestZoneStreamer TreesFelled advanced (" + _felledBefore + " -> " + streamer.TreesFelled + ")");
            }

            if (_harvester?.Agent != null && _harvester.Agent.IsBoarded)
            {
                _harvester.Agent.Disembark(force: true);
            }

            if (_harvester?.GameObject != null)
            {
                Object.Destroy(_harvester.GameObject);
            }

            _harvester = null;
            _fell = null;
        }

        private static ChopableTree EnsureStandingTreeNear(ForestZoneStreamer streamer, Vector3 near)
        {
            ChopableTree[] existing = Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
            ChopableTree best = null;
            float bestSqr = 45f * 45f;
            for (int i = 0; i < existing.Length; i++)
            {
                ChopableTree t = existing[i];
                if (t == null || t.CurrentState != ChopableTree.TreeState.Standing || !t.CanBeChopped)
                {
                    continue;
                }

                float sqr = (t.transform.position - near).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = t;
                }
            }

            if (best != null)
            {
                streamer?.EnsurePhysicsNear(best.transform.position, 10f);
                return best;
            }

            if (streamer != null)
            {
                Vector3 origin = near + Vector3.up * 1.5f;
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.forward), 14f);
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.left), 14f);
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.right), 14f);
                streamer.EnsurePhysicsNear(near, 16f);
            }

            existing = Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
            for (int i = 0; i < existing.Length; i++)
            {
                ChopableTree t = existing[i];
                if (t != null && t.CurrentState == ChopableTree.TreeState.Standing && t.CanBeChopped)
                {
                    return t;
                }
            }

            return null;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static void Check(bool ok, string label)
        {
            Report.AppendLine((ok ? "PASS: " : "FAIL: ") + label);
            if (!ok)
            {
                _failed = true;
            }
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Report.AppendLine(_failed ? "RESULT: FAIL" : "RESULT: PASS");
            string text = Report.ToString();
            string temp = Path.Combine(Path.GetTempPath(), "deforest-play-bugs-verify-report.txt");
            File.WriteAllText(temp, text);
            Directory.CreateDirectory("Temp");
            File.WriteAllText(Path.Combine("Temp", "play-bugs-verify-report.txt"), text);
            if (_failed)
            {
                Debug.LogError("[PlayBugsVerify]\n" + text);
            }
            else
            {
                Debug.Log("[PlayBugsVerify]\n" + text);
            }

            EditorApplication.isPlaying = false;
            if (_exitWhenDone)
            {
                EditorApplication.delayCall += () => EditorApplication.Exit(_failed ? 1 : 0);
            }
        }
    }
}
#endif
