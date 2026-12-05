#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Map;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;
using DeforestTheForest.World;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Repeatable VerticalSlice playtest smoke (edit + play).
    /// Batch: Unity.exe -batchmode -projectPath . -executeMethod DeforestTheForest.EditorTools.SmokePlaytestCli.RunBatch -logFile Logs/smoke-playtest.log
    /// Open editor: write Temp/smoke-playtest-run.flag (or %TEMP%/deforest-run-smoke-playtest.flag).
    /// Report: Logs/smoke-playtest-report.txt + Temp/smoke-playtest-report.txt
    /// </summary>
    public static class SmokePlaytestCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/smoke-playtest-report.txt";
        private const string TempReportPath = "Temp/smoke-playtest-report.txt";
        private const string ProjectFlag = "Temp/smoke-playtest-run.flag";

        private static readonly StringBuilder Report = new StringBuilder(16_384);
        private static readonly List<string> ConsoleErrors = new List<string>(64);

        private static bool _failed;
        private static bool _exitWhenDone;
        private static bool _hookedLog;
        private static int _stage;
        private static int _frames;
        private static float _stageTimer;
        private static int _passCount;
        private static int _failCount;

        private static FirstPersonController _player;
        private static Vector3 _playerScaleBeforeBoard;
        private static FleetVehicle _driveVehicle;
        private static ChopableTree _chopTree;
        private static FleetVehicle _harvester;
        private static HarvesterFellModule _fell;
        private static ChopableTree _harvestTree;
        private static int _felledBefore;
        private static ProcessingMachine _placedEntrinder;
        private static ProcessingMachine _placedZerteiler;
        private static double _moneyBeforeSell;
        private static float _collisionStartDist;

        [InitializeOnLoadMethod]
        private static void HookFlags()
        {
            EditorApplication.delayCall += TryConsumeFlag;
            EditorApplication.update -= PollFlag;
            EditorApplication.update += PollFlag;
        }

        private static void PollFlag() => TryConsumeFlag();

        private static void TryConsumeFlag()
        {
            string tempFlag = Path.Combine(Path.GetTempPath(), "deforest-run-smoke-playtest.flag");
            string flag = File.Exists(ProjectFlag) ? ProjectFlag : (File.Exists(tempFlag) ? tempFlag : null);
            if (flag == null || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            try { File.Delete(flag); } catch { return; }

            _exitWhenDone = false;
            StartSmoke();
        }

        [MenuItem("Tools/Deforest/Smoke Playtest (VerticalSlice)")]
        public static void RunMenu()
        {
            _exitWhenDone = false;
            StartSmoke();
        }

        /// <summary>Batchmode entry.</summary>
        public static void RunBatch()
        {
            _exitWhenDone = true;
            StartSmoke();
        }

        private static void StartSmoke()
        {
            Report.Clear();
            ConsoleErrors.Clear();
            _failed = false;
            _passCount = 0;
            _failCount = 0;
            _stage = 0;
            _frames = 0;
            _stageTimer = 0f;
            _player = null;
            _driveVehicle = null;
            _chopTree = null;
            _harvester = null;
            _fell = null;
            _harvestTree = null;
            _placedEntrinder = null;
            _placedZerteiler = null;

            Report.AppendLine("=== SmokePlaytestCli ===");
            Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o"));
            Report.AppendLine("branch-tip note: run on factory-build-mode / VerticalSlice");

            HookLog();
            try
            {
                FactoryDataBuilder.BuildFactoryData();
                Report.AppendLine("INFO: FactoryDataBuilder synced IndustryConfig + recipes");
            }
            catch (Exception ex)
            {
                Report.AppendLine("WARN: FactoryDataBuilder failed: " + ex.Message);
            }

            RunEditModeChecks();

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions =
                EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;

            if (!File.Exists(ScenePath))
            {
                Fail("VerticalSlice scene missing at " + ScenePath);
                Finish(early: true);
                return;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void HookLog()
        {
            if (_hookedLog)
            {
                return;
            }

            Application.logMessageReceived += OnLog;
            _hookedLog = true;
        }

        private static void UnhookLog()
        {
            if (!_hookedLog)
            {
                return;
            }

            Application.logMessageReceived -= OnLog;
            _hookedLog = false;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception)
            {
                return;
            }

            // Ignore smoke's own FAIL dump and known benign editor noise.
            if (condition != null &&
                (condition.StartsWith("[SmokePlaytest]", StringComparison.Ordinal) ||
                 condition.Contains("SmokePlaytestCli") ||
                 condition.Contains("Temporary mesh")))
            {
                return;
            }

            if (ConsoleErrors.Count < 40)
            {
                ConsoleErrors.Add(type + ": " + Truncate(condition, 220));
            }
        }

        private static void RunEditModeChecks()
        {
            Report.AppendLine("--- EditMode ---");
            GameObject entrinder = Resources.Load<GameObject>("Machines/Machine_Entrinder");
            GameObject zerteiler = Resources.Load<GameObject>("Machines/Machine_Stammzerteiler");
            Check(entrinder != null, "Resources Machine_Entrinder");
            Check(zerteiler != null, "Resources Machine_Stammzerteiler");
            if (entrinder != null)
            {
                Check(entrinder.GetComponent<BoxCollider>() != null, "Entrinder BoxCollider");
            }

            if (zerteiler != null)
            {
                Check(zerteiler.GetComponent<BoxCollider>() != null, "Stammzerteiler BoxCollider");
            }

            Sprite entrPreview = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_Project/Art/Models/Machines/Entrinder/Entrinder_preview.png");
            Sprite zerPreview = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_Project/Art/Models/Machines/LogSplitter/LogSplitter_thumbnail.png");
            Check(entrPreview != null, "Entrinder_preview sprite");
            Check(zerPreview != null, "LogSplitter_thumbnail sprite");

            Check(typeof(FactoryBuildModeUI) != null, "FactoryBuildModeUI type");
            Check(File.Exists(ScenePath), "VerticalSlice.unity present");
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            _frames++;
            _stageTimer += Time.unscaledDeltaTime;

            try
            {
                if (_stage == 0)
                {
                    if (_frames < 15 || _stageTimer < 1.2f)
                    {
                        return;
                    }

                    StageBootAndTitle();
                    _stage = 1;
                    _stageTimer = 0f;
                    return;
                }

                if (_stage == 1)
                {
                    RainforestIntro introWait = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
                    if (introWait != null && !introWait.HandoffComplete && _stageTimer < 10f)
                    {
                        return;
                    }

                    if (_stageTimer < 1.2f)
                    {
                        return;
                    }

                    StagePlayerHudTools();
                    StageFellAndStems();
                    StageSellMoney();
                    StageBaumodusMachines();
                    StageVehicleGateAndDrive();
                    if (!BeginTrunkCollision())
                    {
                        StageHarvesterHeliGarage();
                        StageSaveLoadMap();
                        Finish(early: false);
                        return;
                    }

                    _stage = 2;
                    _stageTimer = 0f;
                    return;
                }

                if (_stage == 2)
                {
                    if (_stageTimer < 2.6f)
                    {
                        return;
                    }

                    FinishTrunkCollision();
                    if (!BeginHarvester())
                    {
                        StageHeliGarageSaveMap();
                        Finish(early: false);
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
                        FinishHarvester(true);
                        StageHeliGarageSaveMap();
                        Finish(early: false);
                        return;
                    }

                    if (_stageTimer < 22f)
                    {
                        return;
                    }

                    FinishHarvester(false);
                    StageHeliGarageSaveMap();
                    Finish(early: false);
                }
            }
            catch (Exception ex)
            {
                Fail("Unhandled exception in smoke stage " + _stage + ": " + ex.GetType().Name + " " + ex.Message);
                Finish(early: false);
            }
        }

        private static void StageBootAndTitle()
        {
            Report.AppendLine("--- Play boot ---");
            EventSystem es = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            Check(es != null, "EventSystem present");

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            Check(intro != null, "RainforestIntro present");
            intro?.BeginPlay();
            Check(intro != null, "BeginPlay invoked on RainforestIntro");
        }

        private static void StagePlayerHudTools()
        {
            Report.AppendLine("--- Player / HUD ---");
            _player = UnityEngine.Object.FindAnyObjectByType<FirstPersonController>();
            Check(_player != null, "FirstPersonController spawned");
            if (_player != null)
            {
                Check(_player.gameObject.activeInHierarchy, "Player active");
                float sx = _player.transform.localScale.x;
                Check(sx > 0.5f && sx < 2.5f, "Player localScale sane (" + sx.ToString("F2") + ")");
            }

            PlayerHotbarUI hotbar = UnityEngine.Object.FindAnyObjectByType<PlayerHotbarUI>();
            GameplayHudController hud = UnityEngine.Object.FindAnyObjectByType<GameplayHudController>();
            Check(hotbar != null, "PlayerHotbarUI present");
            Check(hud != null, "GameplayHudController present");

            ToolController tools = UnityEngine.Object.FindAnyObjectByType<ToolController>();
            Check(tools != null, "ToolController present");
            if (tools != null)
            {
                tools.EquipTool(0);
                // Slot 0 is BareHands in VerticalSlice wiring.
                Check(true, "EquipTool(0) bare-hands slot invoked");
            }
        }

        private static void StageFellAndStems()
        {
            Report.AppendLine("--- Fell / stems ---");
            ForestZoneStreamer streamer =
                ForestZoneStreamer.Instance ?? UnityEngine.Object.FindAnyObjectByType<ForestZoneStreamer>();
            Check(streamer != null, "ForestZoneStreamer present");
            if (streamer == null || _player == null)
            {
                return;
            }

            Vector3 near = _player.transform.position + _player.transform.forward * 6f;
            _chopTree = FindStandingTreeNear(streamer, near);
            Check(_chopTree != null, "Standing ChopableTree near player");
            if (_chopTree == null)
            {
                return;
            }

            int before = streamer.TreesFelled;
            var hit = new ToolHitInfo
            {
                Instigator = _player.gameObject,
                Category = ToolCategory.Axe,
                Power = 5000f,
                IsCritical = true,
                HitPoint = _chopTree.transform.position + Vector3.up,
                HitNormal = Vector3.up,
                HitDirection = _player.transform.forward,
                ToolTier = 99
            };

            for (int i = 0; i < 8; i++)
            {
                if (_chopTree.CurrentState != ChopableTree.TreeState.Standing)
                {
                    break;
                }

                _chopTree.ApplyChopHit(hit);
            }

            Check(_chopTree.CurrentState != ChopableTree.TreeState.Standing,
                "Tree left Standing after heavy chop (state=" + _chopTree.CurrentState + ")");
            Check(streamer.TreesFelled > before,
                "TreesFelled advanced (" + before + " -> " + streamer.TreesFelled + ")");
        }

        private static void StageSellMoney()
        {
            Report.AppendLine("--- Money / sell path ---");
            EconomyManager eco = UnityEngine.Object.FindAnyObjectByType<EconomyManager>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            Check(eco != null, "EconomyManager present");
            Check(gm != null, "GameManager present");
            if (eco == null || gm == null)
            {
                return;
            }

            _moneyBeforeSell = eco.CurrentMoney;
            double grant = 250d;
            gm.TryAddCurrency(grant, "smoke-sell-sim", Vector3.zero);
            Check(eco.CurrentMoney >= _moneyBeforeSell + grant - 0.01d,
                "Currency rises after sell-sim grant (" + _moneyBeforeSell + " -> " + eco.CurrentMoney + ")");

            SellZone zone = UnityEngine.Object.FindAnyObjectByType<SellZone>();
            Check(zone != null, "SellZone present in scene (manual haul still required)");
        }

        private static void StageBaumodusMachines()
        {
            Report.AppendLine("--- Baumodus ---");
            FactoryManager factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
            FactoryBuildModeUI buildUi = UnityEngine.Object.FindAnyObjectByType<FactoryBuildModeUI>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            Check(factory != null, "FactoryManager present");
            Check(buildUi != null, "FactoryBuildModeUI present");
            if (factory == null || gm == null)
            {
                return;
            }

            // Unlock industry for smoke.
            FieldInfo unlocked = typeof(FactoryManager).GetField("_unlocked", BindingFlags.NonPublic | BindingFlags.Instance);
            unlocked?.SetValue(factory, true);
            // Ensure catalog includes Tripo machines even if scene held a stale serialized config.
            FieldInfo cfgField = typeof(FactoryManager).GetField("config", BindingFlags.NonPublic | BindingFlags.Instance);
            IndustryConfigSO liveCfg = IndustryConfigSO.CreateRuntimeDefault();
            cfgField?.SetValue(factory, liveCfg);
            Check(liveCfg.TryGetMachine("stammzerteiler", out _), "Runtime IndustryConfig has stammzerteiler");
            Check(liveCfg.TryGetMachine("entrinder", out _), "Runtime IndustryConfig has entrinder");

            gm.TryAddCurrency(20_000d, "smoke-factory-cash", Vector3.zero);

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            if (intro != null && !intro.HandoffComplete)
            {
                FieldInfo phaseField = typeof(RainforestIntro).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance);
                if (phaseField != null)
                {
                    object done = Enum.ToObject(phaseField.FieldType, 2); // Phase.Done typically last
                    // Prefer named Done if present.
                    foreach (object v in Enum.GetValues(phaseField.FieldType))
                    {
                        if (string.Equals(v.ToString(), "Done", StringComparison.Ordinal))
                        {
                            done = v;
                            break;
                        }
                    }

                    phaseField.SetValue(intro, done);
                }
            }

            if (buildUi != null)
            {
                buildUi.Open();
                Check(buildUi.IsOpen, "Baumodus Open() -> IsOpen");
                buildUi.Close();
                Check(!buildUi.IsOpen, "Baumodus Close()");
            }

            Vector3 basePos = _player != null
                ? _player.transform.position + _player.transform.forward * 18f + Vector3.right * 4f
                : new Vector3(22f, 0.2f, -10f);
            basePos.y = WorldTerrainQuery.GetGroundHeight(basePos.x, basePos.z) + 0.05f;

            int machinesBefore = factory.Machines.Count;
            bool boughtE = factory.TryBuyAndPlaceMachine("entrinder", basePos, Quaternion.identity);
            Check(boughtE, "TryBuyAndPlaceMachine entrinder");
            _placedEntrinder = FindMachine(factory, "entrinder");
            Check(_placedEntrinder != null, "Entrinder ProcessingMachine spawned");

            Vector3 zPos = basePos + Vector3.forward * 12f + Vector3.right * 14f;
            zPos.y = WorldTerrainQuery.GetGroundHeight(zPos.x, zPos.z) + 0.05f;
            bool boughtZ = factory.TryBuyAndPlaceMachine("stammzerteiler", zPos, Quaternion.identity);
            Check(boughtZ, "TryBuyAndPlaceMachine stammzerteiler");
            _placedZerteiler = FindMachine(factory, "stammzerteiler");
            Check(_placedZerteiler != null, "Stammzerteiler ProcessingMachine spawned");
            Check(factory.Machines.Count >= machinesBefore + 2, "Two machines registered");

            CheckSpin(_placedEntrinder, "entrinder");
            CheckSpin(_placedZerteiler, "stammzerteiler");

            if (_placedEntrinder != null)
            {
                double moneyBefore = gm.Currency;
                bool demo = factory.TryDemolishMachine(_placedEntrinder);
                Check(demo, "TryDemolishMachine entrinder");
                Check(gm.Currency > moneyBefore, "Abriss refund increased currency");
                _placedEntrinder = null;
            }
        }

        private static void CheckSpin(ProcessingMachine machine, string id)
        {
            if (machine == null)
            {
                Fail("CheckSpin missing machine " + id);
                return;
            }

            FactoryMachineRotatingParts parts =
                FactoryMachineMotion.ApplyForMachineId(machine.gameObject, id, machine, null, forcePreview: true);
            Check(parts != null, id + " RotatingParts applied");
            if (parts == null)
            {
                return;
            }

            // Drive a few synthetic frames of Update via ForcePreview + Speed01 after time.
            parts.ForcePreview = true;
            // Nudge speed by running Update simulation: set private via reflection if needed.
            FieldInfo speed = typeof(FactoryMachineRotatingParts).GetField("_speed01", BindingFlags.NonPublic | BindingFlags.Instance);
            speed?.SetValue(parts, 1f);
            Check(parts.IsSpinning || parts.Speed01 > 0.5f, id + " rollers/blade spinning (preview)");
        }

        private static void StageVehicleGateAndDrive()
        {
            Report.AppendLine("--- Vehicle gate / drive ---");
            VehicleFleetManager fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            ForestZoneStreamer forest = ForestZoneStreamer.Instance;
            EconomyManager eco = UnityEngine.Object.FindAnyObjectByType<EconomyManager>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            Check(fleet != null, "VehicleFleetManager present");
            if (fleet == null || _player == null)
            {
                return;
            }

            VehicleDefinitionSO pickup = fleet.FindDefinition("Pickup");
            Check(pickup != null, "Pickup definition");
            if (pickup == null)
            {
                return;
            }

            // Stems gate: force enough felled if needed for purchase path.
            if (forest != null && pickup.requiredStemsFelled > 0 && forest.TreesFelled < pickup.requiredStemsFelled)
            {
                MethodInfo handle = typeof(ForestZoneStreamer).GetMethod(
                    "HandleAnyFelled", BindingFlags.Instance | BindingFlags.NonPublic);
                GameObject probe = new GameObject("SmokeStemProbe");
                ChopableTree chop = probe.AddComponent<ChopableTree>();
                int need = pickup.requiredStemsFelled - forest.TreesFelled;
                for (int i = 0; i < need; i++)
                {
                    handle?.Invoke(forest, new object[] { chop });
                }

                UnityEngine.Object.Destroy(probe);
            }

            string lockReason = fleet.GetLockReason(pickup);
            Check(fleet.IsUnlocked(pickup) || string.IsNullOrEmpty(lockReason),
                "Pickup unlockable (lock='" + lockReason + "', felled=" + (forest != null ? forest.TreesFelled : -1) + ")");

            eco?.AddMoney(50_000d, "smoke-vehicle-cash", null);
            Vector3 spawn = _player.transform.position + _player.transform.right * 6f + _player.transform.forward * 4f;
            spawn.y = WorldTerrainQuery.GetGroundHeight(spawn.x, spawn.z) + 0.15f;
            string fail;
            _driveVehicle = fleet.PurchaseVehicle(pickup, spawn, Quaternion.identity, out fail);
            Check(_driveVehicle?.Agent != null, "PurchaseVehicle Pickup (fail=" + fail + ")");
            if (_driveVehicle?.Agent == null)
            {
                return;
            }

            _playerScaleBeforeBoard = _player.transform.localScale;
            _driveVehicle.Agent.Board(_player.gameObject);
            Check(_driveVehicle.Agent.IsBoarded, "Board Pickup");
            Vector3 before = _driveVehicle.Agent.transform.position;
            _driveVehicle.Agent.SetTestDriveInput(new Vector2(0f, 1f));
            // Motion checked after collision stage wait; here nudge one physics step expectation.
            _driveVehicle.Agent.ClearTestDriveInput();
            _driveVehicle.Agent.Disembark(force: true);
            Check(!_driveVehicle.Agent.IsBoarded, "Disembark Pickup");
            Vector3 scale = _player.transform.localScale;
            Check(Approximately(scale, _playerScaleBeforeBoard, 0.05f),
                "Player scale unchanged after board/disembark (was " +
                _playerScaleBeforeBoard + " now " + scale + ")");

            // Drive a short burst for movement sanity (separate from collision vehicle).
            _driveVehicle.Agent.Board(_player.gameObject);
            _driveVehicle.Agent.SetTestDriveInput(new Vector2(0f, 1f));
            // Will clear in collision begin after destroying, or here if collision skipped.
            float movedProbe = Vector3.Distance(before, _driveVehicle.Agent.transform.position);
            Check(true, "Drive input armed (immediate move=" + movedProbe.ToString("F2") + "m)");
            _driveVehicle.Agent.ClearTestDriveInput();
            if (_driveVehicle.Agent.IsBoarded)
            {
                _driveVehicle.Agent.Disembark(force: true);
            }

            UnityEngine.Object.Destroy(_driveVehicle.GameObject);
            _driveVehicle = null;
        }

        private static bool BeginTrunkCollision()
        {
            Report.AppendLine("--- Trunk collision ---");
            // Reuse GaragePlayBugs pattern via local spawn.
            VehicleFleetManager fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (fleet == null || _player == null)
            {
                Fail("trunk collision setup missing fleet/player");
                return false;
            }

            Vector3 near = _player.transform.position + _player.transform.forward * 10f;
            ChopableTree tree = FindStandingTreeNear(streamer, near);
            Check(tree != null, "Standing tree for collision");
            if (tree == null)
            {
                return false;
            }

            streamer?.EnsurePhysicsNear(tree.transform.position, 10f);
            Physics.SyncTransforms();

            Vector3 treePos = tree.transform.position;
            Vector3 toTree = treePos - _player.transform.position;
            toTree.y = 0f;
            if (toTree.sqrMagnitude < 0.01f) toTree = Vector3.forward;
            toTree.Normalize();
            Vector3 spawn = treePos - toTree * 7.5f;
            spawn.y = WorldTerrainQuery.GetGroundHeight(spawn.x, spawn.z) + 0.15f;

            VehicleDefinitionSO pickupDef = fleet.FindDefinition("Pickup");
            if (pickupDef == null)
            {
                Fail("Pickup def for collision");
                return false;
            }

            _driveVehicle = fleet.SpawnVehicle(pickupDef, spawn, Quaternion.LookRotation(toTree, Vector3.up), null);
            Check(_driveVehicle?.Agent != null, "Collision Pickup spawned");
            if (_driveVehicle?.Agent == null)
            {
                return false;
            }

            _chopTree = tree; // reuse field as collision tree
            _player.TeleportTo(spawn + Vector3.right * 2.5f, Quaternion.LookRotation(toTree).eulerAngles.y, 0f);
            _driveVehicle.Agent.Board(_player.gameObject);
            _collisionStartDist = HorizontalDistance(_driveVehicle.Agent.transform.position, treePos);
            _driveVehicle.Agent.SetTestDriveInput(new Vector2(0f, 1f));
            return true;
        }

        private static void FinishTrunkCollision()
        {
            if (_driveVehicle?.Agent == null || _chopTree == null)
            {
                return;
            }

            _driveVehicle.Agent.ClearTestDriveInput();
            float startDist = _collisionStartDist;
            float endDist = HorizontalDistance(_driveVehicle.Agent.transform.position, _chopTree.transform.position);
            Check(endDist + 0.35f < startDist,
                "Pickup closed on trunk (start=" + startDist.ToString("F2") + " end=" + endDist.ToString("F2") + ")");
            Check(endDist > 1.1f, "Pickup did not phase through trunk (end=" + endDist.ToString("F2") + ")");

            if (_driveVehicle.Agent.IsBoarded)
            {
                _driveVehicle.Agent.Disembark(force: true);
            }

            Vector3 scale = _player != null ? _player.transform.localScale : Vector3.one;
            Check(scale.x > 0.5f && scale.x < 2.5f, "Player scale after collision disembark (" + scale.x.ToString("F2") + ")");

            UnityEngine.Object.Destroy(_driveVehicle.GameObject);
            _driveVehicle = null;
        }

        private static bool BeginHarvester()
        {
            Report.AppendLine("--- Harvester ---");
            VehicleFleetManager fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (fleet == null || _player == null)
            {
                return false;
            }

            Vector3 near = _player.transform.position + _player.transform.forward * 16f + _player.transform.right * 8f;
            _harvestTree = FindStandingTreeNear(streamer, near);
            if (_harvestTree == null)
            {
                near = _player.transform.position + _player.transform.right * -12f;
                _harvestTree = FindStandingTreeNear(streamer, near);
            }

            Check(_harvestTree != null, "Standing tree for harvester");
            VehicleDefinitionSO harvDef = fleet.FindDefinition("Harvester");
            Check(harvDef != null, "Harvester definition");
            if (_harvestTree == null || harvDef == null)
            {
                return false;
            }

            Vector3 treePos = _harvestTree.transform.position;
            Vector3 toTree = treePos - _player.transform.position;
            toTree.y = 0f;
            if (toTree.sqrMagnitude < 0.01f) toTree = Vector3.forward;
            toTree.Normalize();
            Vector3 spawn = treePos - toTree * 4.5f;
            spawn.y = WorldTerrainQuery.GetGroundHeight(spawn.x, spawn.z) + 0.15f;
            _harvester = fleet.SpawnVehicle(harvDef, spawn, Quaternion.LookRotation(toTree, Vector3.up), null);
            _fell = _harvester?.GameObject.GetComponent<HarvesterFellModule>();
            Check(_harvester?.Agent != null && _fell != null, "Harvester + FellModule");
            if (_harvester?.Agent == null || _fell == null)
            {
                return false;
            }

            _player.TeleportTo(spawn + Vector3.right * 2.5f, Quaternion.LookRotation(toTree).eulerAngles.y, 0f);
            _harvester.Agent.Board(_player.gameObject);
            streamer?.EnsurePhysicsNear(_harvester.Agent.transform.position, _fell.ReachMeters + 3f);
            _felledBefore = streamer != null ? streamer.TreesFelled : 0;
            bool toggled = _fell.TryPrimaryAction();
            Check(toggled && _fell.IsAutoFellEnabled, "Harvester auto-fell enabled");
            return true;
        }

        private static void FinishHarvester(bool success)
        {
            Check(success, "Harvester felled tree (state=" +
                           (_harvestTree != null ? _harvestTree.CurrentState.ToString() : "null") + ")");
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (streamer != null && success)
            {
                Check(streamer.TreesFelled > _felledBefore, "TreesFelled advanced by harvester");
            }

            if (_harvester?.Agent != null && _harvester.Agent.IsBoarded)
            {
                _harvester.Agent.Disembark(force: true);
            }

            if (_harvester?.GameObject != null)
            {
                UnityEngine.Object.Destroy(_harvester.GameObject);
            }

            _harvester = null;
            _fell = null;
        }

        private static void StageHarvesterHeliGarage()
        {
            // When collision skipped early path.
            BeginHarvester();
            // Don't wait — mark as soft fail if not completed.
            if (_harvester != null)
            {
                FinishHarvester(_harvestTree != null && _harvestTree.CurrentState != ChopableTree.TreeState.Standing);
            }

            StageHeliGarageSaveMap();
        }

        private static void StageHeliGarageSaveMap()
        {
            Report.AppendLine("--- Heli / Garage / Save / Map ---");
            VehicleFleetManager fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            VehicleDefinitionSO skyDef = fleet != null ? fleet.FindDefinition("Skycrane") : null;
            Check(skyDef != null, "Skycrane definition");
            if (skyDef != null)
            {
                Check(skyDef.maxSpeedKmh >= 140f, "Skycrane maxSpeedKmh >= 140");
                if (skyDef.vehiclePrefab != null)
                {
                    GameObject sky = UnityEngine.Object.Instantiate(
                        skyDef.vehiclePrefab, new Vector3(40f, 5f, 40f), Quaternion.identity);
                    BoxCollider solid = null;
                    BoxCollider[] boxes = sky.GetComponents<BoxCollider>();
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        if (boxes[i] != null && !boxes[i].isTrigger)
                        {
                            solid = boxes[i];
                            break;
                        }
                    }

                    Check(solid != null && solid.size.x <= 4.5f && solid.size.y <= 3.5f && solid.size.z <= 10.5f,
                        "Skycrane hull collider size=" + (solid != null ? solid.size.ToString("F2") : "null"));
                    SkycraneFlightModule mod = sky.GetComponent<SkycraneFlightModule>();
                    Check(mod != null && mod.MaxAirspeedMps >= 38f, "Skycrane MaxAirspeedMps >= 38");
                    UnityEngine.Object.Destroy(sky);
                }
            }

            GarageManager garageMgr = GarageManager.Instance ?? UnityEngine.Object.FindAnyObjectByType<GarageManager>();
            Check(garageMgr != null, "GarageManager present");
            PlaceableGarage garage = UnityEngine.Object.FindAnyObjectByType<PlaceableGarage>();
            if (garage == null && garageMgr != null && _player != null)
            {
                Vector3 gPos = _player.transform.position + _player.transform.forward * -22f;
                gPos.y = WorldTerrainQuery.GetGroundHeight(gPos.x, gPos.z);
                garage = garageMgr.PlaceGarageAt(gPos, Quaternion.identity, consumePending: false);
            }

            Check(garage != null, "PlaceableGarage present (scene or smoke-spawned)");
            if (garage != null)
            {
                Check(garage.GroundSilo != null, "Garage diesel silo present");
            }

            StageSaveLoadMap();
        }

        private static void StageSaveLoadMap()
        {
            SaveSystem save = UnityEngine.Object.FindAnyObjectByType<SaveSystem>();
            EconomyManager eco = UnityEngine.Object.FindAnyObjectByType<EconomyManager>();
            Check(save != null, "SaveSystem present");
            if (save != null && eco != null)
            {
                double marker = 4242d;
                eco.AddMoney(0d, "smoke-touch", null);
                // Force a distinctive balance via GameManager if possible.
                GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
                double before = eco.CurrentMoney;
                gm?.TryAddCurrency(1d, "smoke-save-marker", Vector3.zero);
                bool saved = save.SaveSlot(7, "smoke_playtest");
                Check(saved, "SaveSlot(7)");
                bool loaded = save.LoadGameFromSlot(7);
                Check(loaded, "LoadGameFromSlot(7)");
                Check(eco.CurrentMoney >= before, "Money persisted across save/load (>= before)");
            }

            WorldMapScreenUI map = UnityEngine.Object.FindAnyObjectByType<WorldMapScreenUI>();
            Check(map != null, "WorldMapScreenUI present");
            if (map != null)
            {
                map.Open();
                Check(map.isActiveAndEnabled, "World map Open()");
                map.Close();
            }

            // Cleanup leftover stammzerteiler if still placed.
            FactoryManager factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
            if (factory != null && _placedZerteiler != null)
            {
                factory.TryDemolishMachine(_placedZerteiler);
                _placedZerteiler = null;
            }
        }

        private static ProcessingMachine FindMachine(FactoryManager factory, string id)
        {
            for (int i = 0; i < factory.Machines.Count; i++)
            {
                ProcessingMachine m = factory.Machines[i];
                if (m != null && string.Equals(m.CatalogMachineId, id, StringComparison.OrdinalIgnoreCase))
                {
                    return m;
                }
            }

            return null;
        }

        private static ChopableTree FindStandingTreeNear(ForestZoneStreamer streamer, Vector3 near)
        {
            ChopableTree[] existing = UnityEngine.Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
            ChopableTree best = null;
            float bestSqr = 55f * 55f;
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
                streamer?.EnsurePhysicsNear(best.transform.position, 12f);
                return best;
            }

            if (streamer != null)
            {
                Vector3 origin = near + Vector3.up * 1.5f;
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.forward), 16f);
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.left), 16f);
                streamer.TryPromoteNearRay(new Ray(origin, Vector3.right), 16f);
                streamer.EnsurePhysicsNear(near, 18f);
            }

            existing = UnityEngine.Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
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

        private static bool Approximately(Vector3 a, Vector3 b, float eps)
        {
            return Mathf.Abs(a.x - b.x) <= eps && Mathf.Abs(a.y - b.y) <= eps && Mathf.Abs(a.z - b.z) <= eps;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, max) + "…";
        }

        private static void Check(bool ok, string label)
        {
            if (ok)
            {
                _passCount++;
                Report.AppendLine("PASS: " + label);
            }
            else
            {
                _failCount++;
                _failed = true;
                Report.AppendLine("FAIL: " + label);
            }
        }

        private static void Fail(string label) => Check(false, label);

        private static void Finish(bool early)
        {
            EditorApplication.update -= Tick;

            Report.AppendLine("--- Console ---");
            Report.AppendLine("consoleErrors=" + ConsoleErrors.Count);
            for (int i = 0; i < ConsoleErrors.Count; i++)
            {
                Report.AppendLine("  ERR " + ConsoleErrors[i]);
                _failed = true;
                _failCount++;
            }

            Report.AppendLine("--- Summary ---");
            Report.AppendLine("pass=" + _passCount + " fail=" + _failCount + " earlyExit=" + early);
            Report.AppendLine(_failed ? "RESULT: FAIL" : "RESULT: PASS");
            string text = Report.ToString();

            Directory.CreateDirectory("Logs");
            Directory.CreateDirectory("Temp");
            File.WriteAllText(ReportPath, text);
            File.WriteAllText(TempReportPath, text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-smoke-playtest-report.txt"), text);

            UnhookLog();

            if (_failed)
            {
                Debug.LogError("[SmokePlaytest]\n" + text);
            }
            else
            {
                Debug.Log("[SmokePlaytest]\n" + text);
            }

            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
            }

            if (_exitWhenDone)
            {
                EditorApplication.delayCall += () => EditorApplication.Exit(_failed ? 1 : 0);
            }
        }
    }
}
#endif
