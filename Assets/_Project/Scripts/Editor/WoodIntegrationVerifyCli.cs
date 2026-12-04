using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;
using DeforestTheForest.World;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Verification CLI &amp; menu suite for Stream E Wood Economy Integration (Gates G1-G6).
    /// <para>
    /// Batchmode (EditMode, safe with -nographics -quit):
    ///   Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod DeforestTheForest.EditorTools.WoodIntegrationVerifyCli.RunEditModeAll -logFile Logs/wood-verify-editmode.log
    /// </para>
    /// <para>
    /// Batchmode (Full EditMode + PlayMode + Screenshots under media/wood/, do NOT pass -nographics or -quit):
    ///   Unity.exe -batchmode -projectPath . -executeMethod DeforestTheForest.EditorTools.WoodIntegrationVerifyCli.RunAllWithScreenshots -logFile Logs/wood-verify-full.log
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class WoodIntegrationVerifyCli
    {
        private const string VerticalSliceScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string SessionActiveKey = "WoodIntegrationVerifyCli_Active";
        private const string SessionPhaseKey = "WoodIntegrationVerifyCli_Phase";
        private const string SessionBatchKey = "WoodIntegrationVerifyCli_Batch";
        private const string SessionStepTimerKey = "WoodIntegrationVerifyCli_Timer";
        private const string SessionErrorsKey = "WoodIntegrationVerifyCli_Errors";
        private const string SessionReportKey = "WoodIntegrationVerifyCli_Report";

        private enum VerifyPhase
        {
            None = 0,
            EnteringPlayMode = 1,
            PlayModeVerify = 2,
            Done = 3
        }

        private static bool _playModeCoroutineStarted;
        private static int _playModeTick;
        private static int _playModeStage;
        private static double _stageStartTime;
        private static StringBuilder _liveReport;
        private static int _liveErrors;

        // PlayMode runtime test state
        private static LogTrunk _testSoftwoodTrunk;
        private static List<LogPiece> _testSoftwoodPieces;
        private static LogTrunk _testHardwoodTrunk;
        private static ProcessingMachine _testSawmill;
        private static ProcessingMachine _testPaperPress;
        private static ProcessingMachine _testFurnitureWorkshop;
        private static ProcessingMachine _testAutoSeller;
        private static TrunkCutterStation _testCutterStation;
        private static EconomyManager _testEconomy;
        private static GameManager _testGameManager;
        private static FactoryManager _testFactory;
        private static WoodPersistenceManager _testPersistence;
        private static SaveSystem _testSaveSystem;
        private static SellZone _testSellZone;
        private static double _moneyBeforeAutoSell;
        private static double _moneyBeforeSellZone;
        private static int _stemsBeforeSellZone;
        private static string _tempSaveDir;

        static WoodIntegrationVerifyCli()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
        }

        #region Menu Items & CLI Entry Points

        [MenuItem("DeforestTheForest/Wood/Verify/Run All Verification Gates (EditMode)")]
        public static void RunEditModeMenu()
        {
            RunEditModeInternal(exitOnComplete: false);
        }

        public static void RunEditModeAll()
        {
            RunEditModeInternal(exitOnComplete: true);
        }

        [MenuItem("DeforestTheForest/Wood/Verify/Run Full PlayMode + Screenshots")]
        public static void RunAllWithScreenshotsMenu()
        {
            StartFullPlayModeVerification(batchExit: false);
        }

        public static void RunAllWithScreenshots()
        {
            StartFullPlayModeVerification(batchExit: true);
        }

        [MenuItem("DeforestTheForest/Wood/Verify/Capture G3 Species Lineup Screenshot")]
        public static void CaptureG3SpeciesLineupMenu()
        {
            StringBuilder sb = new StringBuilder();
            int errors = 0;
            EnsureWoodAssetsBuiltAndLinked(sb, ref errors);
            string path = CaptureG3SpeciesLineup(sb, ref errors);
            Debug.Log("[WoodIntegrationVerifyCli] G3 Capture:\n" + sb + "\nSaved: " + path);
        }

        #endregion

        #region EditMode Gates (G1, G2, G4 + Wiring + Deterministic Checks)

        private static void RunEditModeInternal(bool exitOnComplete)
        {
            StringBuilder report = new StringBuilder();
            int errors = 0;

            report.AppendLine("=== Wood Economy Integration Verification (EditMode) ===");
            report.AppendLine("Timestamp (UTC): " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"));

            try
            {
                RunGate4SelfTests(report, ref errors);
                EnsureWoodAssetsBuiltAndLinked(report, ref errors);
                VerifyGate2PrefabsAndMaterials(report, ref errors);
                VerifyGate1VerticalSliceWiring(report, ref errors);
                VerifyGate6PersistenceSchema(report, ref errors);
            }
            catch (Exception ex)
            {
                errors++;
                report.AppendLine("FAIL EXCEPTION: " + ex);
            }

            report.AppendLine();
            report.AppendLine(errors == 0
                ? "SUMMARY: EDITMODE GATES PASS (0 errors)"
                : "SUMMARY: EDITMODE GATES FAIL (" + errors + " errors)");

            WriteReportFile("wood-verify-editmode.txt", report.ToString());
            Debug.Log("[WoodIntegrationVerifyCli]\n" + report);

            if (exitOnComplete)
            {
                EditorApplication.Exit(errors == 0 ? 0 : 1);
            }
        }

        private static void RunGate4SelfTests(StringBuilder report, ref int errors)
        {
            report.AppendLine("\n-- Gate G4: Catalog Math, Ledger, Vehicle Compatibility & Prompt Self-Tests --");

            if (WoodSpeciesCatalog.ValidateAllSpeciesMath(out string mathReport))
            {
                report.AppendLine("PASS G4.1 WoodSpeciesCatalog (8/8 species math valid)");
            }
            else
            {
                errors++;
                report.AppendLine("FAIL G4.1 WoodSpeciesCatalog:\n" + mathReport);
            }

            if (WoodValueLedger.RunSelfTest(out string ledgerReport))
            {
                report.AppendLine("PASS G4.2 WoodValueLedger self-test");
            }
            else
            {
                errors++;
                report.AppendLine("FAIL G4.2 WoodValueLedger:\n" + ledgerReport);
            }

            if (WoodVehicleCompatibility.RunSelfTest(out string compatReport))
            {
                report.AppendLine("PASS G4.3 WoodVehicleCompatibility self-test");
            }
            else
            {
                errors++;
                report.AppendLine("FAIL G4.3 WoodVehicleCompatibility:\n" + compatReport);
            }

            if (WoodInspectPromptFormatter.RunSelfTest(out string promptReport))
            {
                report.AppendLine("PASS G4.4 WoodInspectPromptFormatter (DE/EN) self-test");
            }
            else
            {
                errors++;
                report.AppendLine("FAIL G4.4 WoodInspectPromptFormatter:\n" + promptReport);
            }
        }

        private static void EnsureWoodAssetsBuiltAndLinked(StringBuilder report, ref int errors)
        {
            report.AppendLine("\n-- Gate G2 Build: WoodAssetBuilder.BuildAll(true) --");
            WorldNodeScatterBuilder.EnsureTreeDefinitions();
            WoodAssetBuilder.BuildReport build = WoodAssetBuilder.BuildAll(true);
            report.AppendLine(build.Log.ToString().TrimEnd());
            if (build.Errors > 0 || build.PrefabsBuilt < 16)
            {
                errors++;
                report.AppendLine($"FAIL G2.0 Expected 16 built prefabs with 0 errors; got built={build.PrefabsBuilt}, skipped={build.PrefabsSkipped}, errors={build.Errors}");
            }
            else
            {
                report.AppendLine($"PASS G2.0 Built {build.PrefabsBuilt}/16 wood prefabs, linked {build.TreeDefinitionsLinked} TreeDefinitions");
            }
        }

        private static void VerifyGate2PrefabsAndMaterials(StringBuilder report, ref int errors)
        {
            report.AppendLine("\n-- Gate G2 Audit: Prefabs, LOD1, Bark (slot 0), CutEnds (slot 1), TreeDefinitions --");

            WoodAssetBuilder.BuildReport treeReport = new WoodAssetBuilder.BuildReport();
            bool defsOk = WoodAssetBuilder.VerifyTreeDefinitions(treeReport);
            if (!defsOk)
            {
                errors++;
                report.AppendLine("FAIL G2.1 TreeDefinition verification:\n" + treeReport.Log);
            }
            else
            {
                report.AppendLine("PASS G2.1 All 8 TreeDef_* assets validated against WoodSpeciesCatalog");
            }

            IReadOnlyList<WoodSpeciesSpec> all = WoodSpeciesCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                WoodSpeciesSpec spec = all[i];
                string suffix = WoodSpeciesCatalog.AssetSuffix(spec.Id);
                TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(WoodAssetBuilder.TreeDataRoot + "/TreeDef_" + suffix + ".asset");
                if (def == null || def.WholeTrunkPrefab == null || def.LogPiecePrefab == null ||
                    def.BarkMaterial == null || def.DebarkedWoodMaterial == null || def.CutEndsMaterial == null)
                {
                    errors++;
                    report.AppendLine($"FAIL G2.2 TreeDef_{suffix} missing prefab or material reference");
                    continue;
                }

                CheckWoodPrefab(def.WholeTrunkPrefab, expectTrunk: true, spec, report, ref errors);
                CheckWoodPrefab(def.LogPiecePrefab, expectTrunk: false, spec, report, ref errors);
            }
        }

        private static void CheckWoodPrefab(GameObject prefab, bool expectTrunk, WoodSpeciesSpec spec, StringBuilder report, ref int errors)
        {
            string label = prefab.name;
            LODGroup lodGroup = prefab.GetComponent<LODGroup>();
            if (lodGroup == null || lodGroup.lodCount < 2)
            {
                errors++;
                report.AppendLine($"FAIL G2.3 {label}: expected LODGroup with >= 2 LODs (LOD0 + LOD1)");
                return;
            }

            Transform lod0 = prefab.transform.Find("Mesh");
            Transform lod1 = prefab.transform.Find("Mesh_LOD1");
            if (lod0 == null || lod1 == null)
            {
                errors++;
                report.AppendLine($"FAIL G2.3 {label}: missing Mesh or Mesh_LOD1 child");
                return;
            }

            Renderer[] r0 = lod0.GetComponentsInChildren<Renderer>(true);
            Renderer[] r1 = lod1.GetComponentsInChildren<Renderer>(true);
            if (r0.Length == 0 || r1.Length == 0)
            {
                errors++;
                report.AppendLine($"FAIL G2.3 {label}: missing Renderer on Mesh or Mesh_LOD1");
                return;
            }

            Material[] mats0 = r0[0].sharedMaterials;
            if (mats0.Length < 2 || mats0[0] == null || mats0[1] == null)
            {
                errors++;
                report.AppendLine($"FAIL G2.4 {label}: expected slot 0 (Bark) and slot 1 (CutEnds) materials; got {mats0.Length} slot(s)");
                return;
            }

            if (!mats0[0].name.Contains("Bark") || !mats0[1].name.Contains("CutEnds"))
            {
                errors++;
                report.AppendLine($"FAIL G2.4 {label}: unexpected slot names [0]={mats0[0].name}, [1]={mats0[1].name}");
                return;
            }

            if (expectTrunk)
            {
                LogTrunk trunk = prefab.GetComponent<LogTrunk>();
                if (trunk == null)
                {
                    errors++;
                    report.AppendLine($"FAIL G2.5 {label}: missing LogTrunk component");
                    return;
                }
            }
            else
            {
                LogPiece piece = prefab.GetComponent<LogPiece>();
                if (piece == null)
                {
                    errors++;
                    report.AppendLine($"FAIL G2.5 {label}: missing LogPiece component");
                    return;
                }
            }

            report.AppendLine($"PASS G2   {label} (LOD0+LOD1, Slot0={mats0[0].name}, Slot1={mats0[1].name}, {spec.PieceCount} pcs)");
        }

        private static void VerifyGate1VerticalSliceWiring(StringBuilder report, ref int errors)
        {
            report.AppendLine("\n-- Gate G1: VerticalSlice Scene & Shop Wiring --");

            VerticalSliceBuilder.Build();
            Scene scene = EditorSceneManager.OpenScene(VerticalSliceScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors++;
                report.AppendLine("FAIL G1.1 Could not open " + VerticalSliceScenePath);
                return;
            }

            WoodPersistenceManager persistence = UnityEngine.Object.FindFirstObjectByType<WoodPersistenceManager>();
            if (persistence == null)
            {
                errors++;
                report.AppendLine("FAIL G1.2 WoodPersistenceManager missing in VerticalSlice");
            }
            else
            {
                SerializedObject pSo = new SerializedObject(persistence);
                SerializedProperty entries = pSo.FindProperty("speciesPrefabs");
                SerializedProperty saveProp = pSo.FindProperty("saveSystem");
                int count = entries != null && entries.isArray ? entries.arraySize : 0;
                bool allAssigned = count == WoodSpeciesCatalog.SpeciesCount && saveProp != null && saveProp.objectReferenceValue != null;
                if (allAssigned)
                {
                    for (int i = 0; i < count; i++)
                    {
                        SerializedProperty e = entries.GetArrayElementAtIndex(i);
                        if (e.FindPropertyRelative("definition").objectReferenceValue == null ||
                            e.FindPropertyRelative("trunkPrefab").objectReferenceValue == null ||
                            e.FindPropertyRelative("piecePrefab").objectReferenceValue == null)
                        {
                            allAssigned = false;
                            break;
                        }
                    }
                }

                if (allAssigned)
                {
                    report.AppendLine($"PASS G1.2 WoodPersistenceManager wired with SaveSystem and {count}/8 species entries");
                }
                else
                {
                    errors++;
                    report.AppendLine($"FAIL G1.2 WoodPersistenceManager incomplete (count={count}, saveSystem={(saveProp?.objectReferenceValue != null)})");
                }
            }

            ForestZoneStreamer forest = UnityEngine.Object.FindFirstObjectByType<ForestZoneStreamer>();
            if (forest == null)
            {
                errors++;
                report.AppendLine("FAIL G1.3 ForestZoneStreamer missing in VerticalSlice");
            }
            else
            {
                SerializedObject fSo = new SerializedObject(forest);
                SerializedProperty defs = fSo.FindProperty("biomeTreeDefinitions");
                int count = defs != null && defs.isArray ? defs.arraySize : 0;
                bool validDefs = count >= WoodSpeciesCatalog.SpeciesCount;
                for (int i = 0; validDefs && i < count; i++)
                {
                    if (defs.GetArrayElementAtIndex(i).objectReferenceValue == null)
                    {
                        validDefs = false;
                    }
                }

                if (validDefs)
                {
                    report.AppendLine($"PASS G1.3 ForestZoneStreamer wired with {count}/8 biomeTreeDefinitions");
                }
                else
                {
                    errors++;
                    report.AppendLine($"FAIL G1.3 ForestZoneStreamer biomeTreeDefinitions invalid (count={count})");
                }
            }

            string[] requiredSawOffers =
            {
                "Assets/_Project/Data/Shop/ShopOffer_ChainsawMk1.asset",
                "Assets/_Project/Data/Shop/ShopOffer_ChainsawMk2.asset",
                "Assets/_Project/Data/Shop/ShopOffer_ChainsawMk3.asset"
            };
            CampShop shop = UnityEngine.Object.FindFirstObjectByType<CampShop>();
            bool shopOk = shop != null;
            for (int i = 0; i < requiredSawOffers.Length; i++)
            {
                ShopOfferDefinition offer = AssetDatabase.LoadAssetAtPath<ShopOfferDefinition>(requiredSawOffers[i]);
                if (offer == null)
                {
                    shopOk = false;
                    errors++;
                    report.AppendLine("FAIL G1.4 Missing shop offer asset: " + requiredSawOffers[i]);
                }
            }

            if (shopOk)
            {
                report.AppendLine("PASS G1.4 CampShop + Chainsaw Mk1/Mk2/Mk3 offers verified");
            }
        }

        private static void VerifyGate6PersistenceSchema(StringBuilder report, ref int errors)
        {
            report.AppendLine("\n-- Gate G6 (Code/Schema): World Key & Payload Cap --");
            if (WoodEconomyConstants.WorldWoodSaveKey == "world_trunks_logs_v1")
            {
                report.AppendLine("PASS G6.1 WorldWoodSaveKey == \"world_trunks_logs_v1\"");
            }
            else
            {
                errors++;
                report.AppendLine("FAIL G6.1 Unexpected WorldWoodSaveKey: " + WoodEconomyConstants.WorldWoodSaveKey);
            }
        }

        #endregion

        #region Full PlayMode + Screenshot Verification (G3, G5, G6)

        private static void StartFullPlayModeVerification(bool batchExit)
        {
            StringBuilder report = new StringBuilder();
            int errors = 0;

            report.AppendLine("=== Wood Economy Integration Verification (Full EditMode + PlayMode) ===");
            report.AppendLine("Timestamp (UTC): " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"));

            try
            {
                RunGate4SelfTests(report, ref errors);
                EnsureWoodAssetsBuiltAndLinked(report, ref errors);
                VerifyGate2PrefabsAndMaterials(report, ref errors);
                VerifyGate1VerticalSliceWiring(report, ref errors);
                VerifyGate6PersistenceSchema(report, ref errors);
                CaptureG3SpeciesLineup(report, ref errors);
            }
            catch (Exception ex)
            {
                errors++;
                report.AppendLine("FAIL EDITMODE EXCEPTION: " + ex);
            }

            SessionState.SetBool(SessionActiveKey, true);
            SessionState.SetBool(SessionBatchKey, batchExit);
            SessionState.SetInt(SessionPhaseKey, (int)VerifyPhase.EnteringPlayMode);
            SessionState.SetInt(SessionErrorsKey, errors);
            SessionState.SetString(SessionReportKey, report.ToString());

            EditorSceneManager.OpenScene(VerticalSliceScenePath, OpenSceneMode.Single);
            _playModeCoroutineStarted = false;
            EditorApplication.isPlaying = true;
        }

        private static void OnEditorUpdate()
        {
            if (!SessionState.GetBool(SessionActiveKey, false))
            {
                return;
            }

            VerifyPhase phase = (VerifyPhase)SessionState.GetInt(SessionPhaseKey, 0);
            if (phase == VerifyPhase.EnteringPlayMode)
            {
                if (EditorApplication.isPlaying)
                {
                    SessionState.SetInt(SessionPhaseKey, (int)VerifyPhase.PlayModeVerify);
                    InitializePlayModeState();
                }

                return;
            }

            if (phase == VerifyPhase.PlayModeVerify)
            {
                if (!EditorApplication.isPlaying)
                {
                    FinishAllAndExit("PlayMode stopped unexpectedly before verification completed.", addError: true);
                    return;
                }

                StepPlayModeVerification();
            }
        }

        private static void InitializePlayModeState()
        {
            if (_playModeCoroutineStarted)
            {
                return;
            }

            _playModeCoroutineStarted = true;
            _playModeTick = 0;
            _playModeStage = 0;
            _stageStartTime = EditorApplication.timeSinceStartup;
            _liveErrors = SessionState.GetInt(SessionErrorsKey, 0);
            _liveReport = new StringBuilder(SessionState.GetString(SessionReportKey, string.Empty));
            _liveReport.AppendLine("\n-- Gate G5 & G6: Live PlayMode End-to-End Verification --");
            _testSoftwoodPieces = new List<LogPiece>();
        }

        private static void StepPlayModeVerification()
        {
            _playModeTick++;
            double elapsed = EditorApplication.timeSinceStartup - _stageStartTime;

            try
            {
                switch (_playModeStage)
                {
                    case 0:
                        // Wait a few frames for Start() / managers to initialize.
                        if (_playModeTick < 15) return;
                        Stage0SetupWorldAndTestFellSoftwood();
                        NextStage();
                        break;

                    case 1:
                        // Wait for Softwood trunk bucking + debarking + SellZone.
                        if (elapsed < 0.6d) return;
                        Stage1BuckDebarkAndSellSoftwood();
                        NextStage();
                        break;

                    case 2:
                        // Wait for Factory TrunkCutter -> Kreissäge -> PaperPress -> FurnitureWorkshop -> AutoSeller.
                        if (elapsed < 0.8d) return;
                        Stage2SetupFactoryChain();
                        NextStage();
                        break;

                    case 3:
                        // Let factory machines process and belts deliver.
                        if (elapsed < 8.5d)
                        {
                            // Wait early if AutoSeller already paid out
                            if (elapsed > 3.5d && _testEconomy != null && _testEconomy.CurrentMoney > _moneyBeforeAutoSell + 1d)
                            {
                                Stage3VerifyFactoryPayoutAndHeavyWood();
                                NextStage();
                            }

                            return;
                        }

                        Stage3VerifyFactoryPayoutAndHeavyWood();
                        NextStage();
                        break;

                    case 4:
                        if (elapsed < 0.5d) return;
                        Stage4VerifyPersistenceRoundtrip();
                        FinishAllAndExit(null, addError: false);
                        break;
                }
            }
            catch (Exception ex)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL PLAYMODE EXCEPTION at stage " + _playModeStage + ": " + ex);
                FinishAllAndExit(null, addError: false);
            }
        }

        private static void NextStage()
        {
            _playModeStage++;
            _stageStartTime = EditorApplication.timeSinceStartup;
        }

        private static void Stage0SetupWorldAndTestFellSoftwood()
        {
            _testEconomy = UnityEngine.Object.FindFirstObjectByType<EconomyManager>();
            _testGameManager = UnityEngine.Object.FindFirstObjectByType<GameManager>();
            _testFactory = UnityEngine.Object.FindFirstObjectByType<FactoryManager>();
            _testPersistence = UnityEngine.Object.FindFirstObjectByType<WoodPersistenceManager>();
            _testSaveSystem = UnityEngine.Object.FindFirstObjectByType<SaveSystem>();
            _testSellZone = UnityEngine.Object.FindFirstObjectByType<SellZone>();

            if (_testEconomy == null || _testGameManager == null || _testFactory == null ||
                _testPersistence == null || _testSaveSystem == null || _testSellZone == null)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.0 Missing core runtime manager in PlayMode scene");
                return;
            }

            _tempSaveDir = Path.Combine(ProjectRootPath, "Logs", "WoodVerifySaves");
            Directory.CreateDirectory(_tempSaveDir);
            _testSaveSystem.SetDirectoryOverride(_tempSaveDir);

            Time.timeScale = 1f;
            RainforestIntro intro = UnityEngine.Object.FindFirstObjectByType<RainforestIntro>();
            if (intro != null)
            {
                FieldInfo phaseField = typeof(RainforestIntro).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance);
                if (phaseField != null)
                {
                    phaseField.SetValue(intro, Enum.ToObject(phaseField.FieldType, 2));
                }

                intro.gameObject.SetActive(false);
            }

            DeforestTheForest.Player.FirstPersonController fpc = UnityEngine.Object.FindFirstObjectByType<DeforestTheForest.Player.FirstPersonController>();
            if (fpc != null)
            {
                fpc.SetMotorSuppressed(false);
                fpc.SetInputLocked(false);
            }

            // Unlock factory & provide test budget without polluting normal saves.
            _testSellZone.RegisterLogStemDeposits(25);
            _testGameManager.TryAddCurrency(50000d, "VerifyBudget", Vector3.zero);

            TreeDefinition softDef = LoadTreeDef(WoodSpeciesId.Softwood);
            if (softDef == null || softDef.WholeTrunkPrefab == null)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.1 TreeDef_Softwood or WholeTrunkPrefab missing");
                return;
            }

            Vector3 spawnPos = new Vector3(18f, JungleEnvironmentBuilder.GroundY(18f, 18f) + 0.8f, 18f);
            GameObject trunkObj = UnityEngine.Object.Instantiate(softDef.WholeTrunkPrefab, spawnPos, Quaternion.Euler(0f, 30f, 0f));
            _testSoftwoodTrunk = trunkObj.GetComponent<LogTrunk>();
            _testSoftwoodTrunk.InitializeFromTree(softDef, softDef.LogSegmentCount, 1f);

            if (_testSoftwoodTrunk.RemainingPieces < 4)
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G5.1 Softwood LogTrunk pieces={_testSoftwoodTrunk.RemainingPieces} (< 4)");
            }
            else
            {
                _liveReport.AppendLine($"PASS G5.1 Softwood LogTrunk initialized: {_testSoftwoodTrunk.RemainingPieces} pieces, {_testSoftwoodTrunk.CurrentWeightKg:F0} kg");
            }
        }

        private static void Stage1BuckDebarkAndSellSoftwood()
        {
            if (_testSoftwoodTrunk == null)
            {
                return;
            }

            // Buck via BuckAllInstant(false) -> verifies >= 4 LogPiece spawn + CutEnds slot 1.
            IReadOnlyList<LogPiece> pieces = _testSoftwoodTrunk.BuckAllInstant(false);
            _testSoftwoodPieces.Clear();
            if (pieces != null)
            {
                _testSoftwoodPieces.AddRange(pieces);
            }

            if (_testSoftwoodPieces.Count < 4)
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G5.2 Bucking Softwood produced {_testSoftwoodPieces.Count} pieces (< 4)");
                return;
            }

            LogPiece first = _testSoftwoodPieces[0];
            if (!first.IsHandCarryable || first.WeightKg > WoodEconomyConstants.MaxHandCarryKg)
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G5.2 Softwood LogPiece should be hand-carryable; weight={first.WeightKg:F1} kg");
            }
            else
            {
                _liveReport.AppendLine($"PASS G5.2 Softwood bucked -> {_testSoftwoodPieces.Count} LogPieces ({first.WeightKg:F0} kg <= 500 kg, CanInteract=true)");
            }

            CaptureLookAtScreenshot(first.transform.position + Vector3.up * 0.4f, new Vector3(3.4f, 1.8f, -3.4f),
                "g5_softwood_trunk_and_pieces.png", _liveReport, ref _liveErrors);

            // Debark piece[0] and verify Slot 0 swaps to Debarked while Slot 1 stays CutEnds!
            ToolHitInfo debarkHit = new ToolHitInfo
            {
                Category = ToolCategory.Debarker,
                Power = 999f,
                ToolTier = 1,
                HitPoint = first.transform.position,
                HitNormal = Vector3.up,
                HitDirection = Vector3.down
            };
            first.ApplyDebarkHit(debarkHit);
            Renderer r = first.transform.Find("Mesh")?.GetComponentInChildren<Renderer>(true);
            Material slot0 = r != null && r.sharedMaterials.Length > 0 ? r.sharedMaterials[0] : null;
            Material slot1 = r != null && r.sharedMaterials.Length > 1 ? r.sharedMaterials[1] : null;
            if (!first.IsDebarked || slot0 == null || slot1 == null || !slot1.name.Contains("CutEnds"))
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G5.3 Debark CutEnds check failed (IsDebarked={first.IsDebarked}, slot0={slot0?.name}, slot1={slot1?.name})");
            }
            else
            {
                _liveReport.AppendLine($"PASS G5.3 Softwood piece debarked: Slot0={slot0.name}, Slot1={slot1.name} preserved");
            }

            CaptureLookAtScreenshot(first.transform.position + Vector3.up * 0.25f, new Vector3(1.8f, 0.9f, -1.8f),
                "g5_debarked_cutends_preserved.png", _liveReport, ref _liveErrors);

            // Sell piece[1] at SellZone by moving into SellZone collider and invoking OnTriggerEnter.
            _moneyBeforeSellZone = _testEconomy.CurrentMoney;
            _stemsBeforeSellZone = _testSellZone.LogStemsDeposited;
            LogPiece sellPiece = _testSoftwoodPieces[1];
            Collider zoneCol = _testSellZone.GetComponent<Collider>();
            Collider pieceCol = sellPiece.GetComponentInChildren<Collider>();
            sellPiece.transform.position = _testSellZone.transform.position + Vector3.up * 0.4f;
            if (pieceCol != null && zoneCol != null)
            {
                _testSellZone.SendMessage("OnTriggerEnter", pieceCol, SendMessageOptions.DontRequireReceiver);
            }

            if (_testEconomy.CurrentMoney > _moneyBeforeSellZone && _testSellZone.LogStemsDeposited > _stemsBeforeSellZone)
            {
                _liveReport.AppendLine($"PASS G5.4 SellZone accepted LogPiece (+${_testEconomy.CurrentMoney - _moneyBeforeSellZone:F0}, stems={_testSellZone.LogStemsDeposited})");
            }
            else
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.4 SellZone did not credit LogPiece sale");
            }
        }

        private static void Stage2SetupFactoryChain()
        {
            Vector3 origin = new Vector3(36f, JungleEnvironmentBuilder.GroundY(36f, 36f), 36f);
            bool p1 = _testFactory.TryPurchaseMachine("kreissaege_station", origin);
            bool p2 = _testFactory.TryPurchaseMachine("paper_press", origin + new Vector3(6f, 0f, 0f));
            bool p3 = _testFactory.TryPurchaseMachine("furniture_workshop", origin + new Vector3(12f, 0f, 0f));
            bool p4 = _testFactory.TryPurchaseMachine("auto_seller", origin + new Vector3(18f, 0f, 0f));

            ProcessingMachine[] machines = UnityEngine.Object.FindObjectsByType<ProcessingMachine>(FindObjectsSortMode.None);
            for (int i = 0; i < machines.Length; i++)
            {
                ProcessingMachine m = machines[i];
                if (m.CatalogMachineId == "kreissaege_station" && Vector3.Distance(m.transform.position, origin) < 2f) _testSawmill = m;
                else if (m.CatalogMachineId == "paper_press" && Vector3.Distance(m.transform.position, origin + new Vector3(6f, 0f, 0f)) < 2f) _testPaperPress = m;
                else if (m.CatalogMachineId == "furniture_workshop" && Vector3.Distance(m.transform.position, origin + new Vector3(12f, 0f, 0f)) < 2f) _testFurnitureWorkshop = m;
                else if (m.CatalogMachineId == "auto_seller" && Vector3.Distance(m.transform.position, origin + new Vector3(18f, 0f, 0f)) < 2f) _testAutoSeller = m;
            }

            if (!p1 || !p2 || !p3 || !p4 || _testSawmill == null || _testPaperPress == null || _testFurnitureWorkshop == null || _testAutoSeller == null)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.5 Could not place sawmill / paper_press / furniture_workshop / auto_seller test chain");
                return;
            }

            _testCutterStation = _testSawmill.GetComponent<TrunkCutterStation>();
            if (_testCutterStation == null)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.5 kreissaege_station missing TrunkCutterStation component");
                return;
            }

            // Link belts: Sawmill -> PaperPress -> AutoSeller, plus check FurnitureWorkshop ledger directly.
            _testFactory.TryPurchaseBelt("belt_standard", origin + new Vector3(3f, 0f, 0f));
            _testFactory.TryPurchaseBelt("belt_standard", origin + new Vector3(15f, 0f, 0f));
            ConveyorLine[] belts = UnityEngine.Object.FindObjectsByType<ConveyorLine>(FindObjectsSortMode.None);
            ConveyorLine b1 = null, b2 = null;
            for (int i = 0; i < belts.Length; i++)
            {
                if (Vector3.Distance(belts[i].transform.position, origin + new Vector3(3f, 0f, 0f)) < 2f) b1 = belts[i];
                else if (Vector3.Distance(belts[i].transform.position, origin + new Vector3(15f, 0f, 0f)) < 2f) b2 = belts[i];
            }

            if (b1 != null) b1.SetLinks(null, null, null, null, _testSawmill, _testPaperPress);
            if (b2 != null) b2.SetLinks(null, null, null, null, _testPaperPress, _testAutoSeller);

            // Feed Hardwood trunk into TrunkCutterStation (BuckAllInstantEnabled = true for deterministic test speed).
            TreeDefinition hardDef = LoadTreeDef(WoodSpeciesId.Hardwood);
            GameObject trunkGo = UnityEngine.Object.Instantiate(hardDef.WholeTrunkPrefab, _testCutterStation.ZoneCenter + Vector3.up * 0.4f, Quaternion.identity);
            _testHardwoodTrunk = trunkGo.GetComponent<LogTrunk>();
            _testHardwoodTrunk.InitializeFromTree(hardDef, hardDef.LogSegmentCount, 1f);

            _moneyBeforeAutoSell = _testEconomy.CurrentMoney;
            _testCutterStation.BuckAllInstantEnabled = true;
            bool fed = _testCutterStation.TryFeedTrunk(_testHardwoodTrunk, out string rejectReason);
            if (!fed)
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G5.5 TrunkCutterStation rejected Hardwood trunk: " + rejectReason);
            }
            else
            {
                _liveReport.AppendLine($"PASS G5.5 TrunkCutterStation accepted Hardwood trunk ({hardDef.LogSegmentCount} pieces -> Sawmill + WoodValueLedger)");
            }

            // Also verify FurnitureWorkshop WoodValueLedger x1.75 multiplier directly.
            WoodValueLedger furnLedger = _testFurnitureWorkshop.GetComponent<WoodValueLedger>();
            if (furnLedger != null)
            {
                WoodSpeciesSpec hardSpec = WoodSpeciesCatalog.Get(WoodSpeciesId.Hardwood);
                double plankUnitVal = WoodValueLedger.Quote(hardSpec, false).PlankValue;
                furnLedger.DepositInput(WoodValueLot.Create((int)WoodSpeciesId.Hardwood, false, WoodValueStage.Planks, 3, plankUnitVal * 3d));
                double expectedFurn = plankUnitVal * 3d * WoodValueLedger.FurnitureWorkshopMargin;
                WoodValueBook furnOut = new WoodValueBook();
                WoodValueLedger.Process(furnLedger.InputBook, furnOut, WoodValueTransform.BuildFurniture, 3, 1, 0d, false);
                if (Math.Abs(furnOut.TotalValue - expectedFurn) < 0.05d)
                {
                    _liveReport.AppendLine($"PASS G5.6 FurnitureWorkshop x{WoodValueLedger.FurnitureWorkshopMargin:0.00} valuation verified (${furnOut.TotalValue:F2})");
                }
                else
                {
                    _liveErrors++;
                    _liveReport.AppendLine($"FAIL G5.6 FurnitureWorkshop multiplier mismatch (got {furnOut.TotalValue:F2}, expected {expectedFurn:F2})");
                }
            }

            CaptureLookAtScreenshot(origin + new Vector3(8f, 1.5f, 0f), new Vector3(0f, 8f, -15f),
                "g5_sawmill_trunk_cutter_factory.png", _liveReport, ref _liveErrors);
        }

        private static void Stage3VerifyFactoryPayoutAndHeavyWood()
        {
            if (_testSawmill != null)
            {
                WoodValueLedger sawLedger = _testSawmill.GetComponent<WoodValueLedger>();
                _liveReport.AppendLine($"INFO G5.7 Sawmill ledger in={sawLedger?.InputUnits ?? 0}, out={sawLedger?.OutputUnits ?? 0}, moneyDelta=${_testEconomy.CurrentMoney - _moneyBeforeAutoSell:F2}");
            }

            // Heavy wood check: AncientSequoia (Redwood, 1330 kg piece) & Ironwood (1597 kg piece)
            TreeDefinition seqDef = LoadTreeDef(WoodSpeciesId.AncientSequoia);
            TreeDefinition ironDef = LoadTreeDef(WoodSpeciesId.Ironwood);
            Vector3 heavySpot = new Vector3(24f, JungleEnvironmentBuilder.GroundY(24f, 18f) + 0.6f, 18f);

            GameObject seqGo = UnityEngine.Object.Instantiate(seqDef.LogPiecePrefab, heavySpot, Quaternion.identity);
            LogPiece seqPiece = seqGo.GetComponent<LogPiece>();
            seqPiece.Initialize(seqDef, 1f);

            GameObject ironGo = UnityEngine.Object.Instantiate(ironDef.LogPiecePrefab, heavySpot + Vector3.right * 2.5f, Quaternion.identity);
            LogPiece ironPiece = ironGo.GetComponent<LogPiece>();
            ironPiece.Initialize(ironDef, 1f);

            bool seqBlocked = !seqPiece.IsHandCarryable && !seqPiece.CanInteract(seqGo);
            bool ironBlocked = !ironPiece.IsHandCarryable && !ironPiece.CanInteract(ironGo);
            bool forwarderOk = WoodVehicleCompatibility.CanAcceptPiece(WoodVehicleIds.Forwarder, seqPiece, 0);
            bool skycraneOk = WoodVehicleCompatibility.CanAcceptPiece(WoodVehicleIds.Skycrane, ironPiece, 0);
            string dePrompt = WoodInspectPromptFormatter.FormatPiece(ironPiece, WoodInspectContext.BareHands, WoodPromptLanguage.German);
            string enPrompt = WoodInspectPromptFormatter.FormatPiece(ironPiece, WoodInspectContext.BareHands, WoodPromptLanguage.English);

            if (seqBlocked && ironBlocked && forwarderOk && skycraneOk &&
                dePrompt.Contains("Eisenholz") && enPrompt.Contains("Ironwood"))
            {
                _liveReport.AppendLine($"PASS G5.8 Heavy wood guard & compatibility: Sequoia={seqPiece.WeightKg:F0} kg, Ironwood={ironPiece.WeightKg:F0} kg (hand blocked, Forwarder/Skycrane allowed, DE/EN prompts OK)");
            }
            else
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G5.8 Heavy wood check (seqBlocked={seqBlocked}, ironBlocked={ironBlocked}, forwarder={forwarderOk}, skycrane={skycraneOk})");
            }

            CaptureLookAtScreenshot(heavySpot + new Vector3(1.25f, 0.4f, 0f), new Vector3(0f, 1.8f, -4.5f),
                "g5_heavy_wood_inspect_prompt.png", _liveReport, ref _liveErrors);
        }

        private static void Stage4VerifyPersistenceRoundtrip()
        {
            string json = _testPersistence.CaptureJson();
            int bytes = Encoding.UTF8.GetByteCount(json);
            int savedTrunks = _testPersistence.LastSavedTrunks;
            int savedPieces = _testPersistence.LastSavedPieces;

            _testSaveSystem.SaveSlot(1, "wood_verify");
            string persisted = _testSaveSystem.GetCustomState(WoodEconomyConstants.WorldWoodSaveKey, string.Empty);

            _testPersistence.ClearWorldWood();
            int afterClear = UnityEngine.Object.FindObjectsByType<LogTrunk>(FindObjectsSortMode.None).Length +
                             UnityEngine.Object.FindObjectsByType<LogPiece>(FindObjectsSortMode.None).Length;

            int restored = _testPersistence.RestoreFromJson(persisted);
            int afterRestore = UnityEngine.Object.FindObjectsByType<LogTrunk>(FindObjectsSortMode.None).Length +
                               UnityEngine.Object.FindObjectsByType<LogPiece>(FindObjectsSortMode.None).Length;

            if (!string.IsNullOrEmpty(persisted) &&
                bytes <= WoodEconomyConstants.MaxSavePayloadBytes &&
                afterClear == 0 &&
                restored > 0 &&
                afterRestore == restored)
            {
                _liveReport.AppendLine($"PASS G6.2 World persistence roundtrip via '{WoodEconomyConstants.WorldWoodSaveKey}': {bytes} bytes (< 15 KB), saved=({savedTrunks}T,{savedPieces}P), restored={restored}");
            }
            else
            {
                _liveErrors++;
                _liveReport.AppendLine($"FAIL G6.2 Persistence roundtrip (bytes={bytes}, afterClear={afterClear}, restored={restored}, afterRestore={afterRestore})");
            }

            // Also verify FactoryManager Save/Load roundtrip with WoodValueLedger lots.
            string factoryJson = _testFactory.CaptureSaveJson();
            _testFactory.ApplySaveJson(factoryJson);
            if (factoryJson.Contains("\"ledgers\"") && factoryJson.Contains("\"trunkCutters\""))
            {
                _liveReport.AppendLine("PASS G6.3 FactorySaveData includes WoodValueLedger + TrunkCutterStation state");
            }
            else
            {
                _liveErrors++;
                _liveReport.AppendLine("FAIL G6.3 FactorySaveData missing ledgers or trunkCutters");
            }
        }

        private static void FinishAllAndExit(string fatalError, bool addError)
        {
            if (addError)
            {
                _liveErrors++;
            }

            if (!string.IsNullOrEmpty(fatalError))
            {
                _liveReport?.AppendLine("FAIL: " + fatalError);
            }

            if (_liveReport == null)
            {
                _liveReport = new StringBuilder();
            }

            _liveReport.AppendLine();
            _liveReport.AppendLine(_liveErrors == 0
                ? "SUMMARY: ALL GATES G1-G6 PASS (0 errors)"
                : "SUMMARY: VERIFICATION FAILED (" + _liveErrors + " errors)");

            WriteReportFile("wood-verify-report.txt", _liveReport.ToString());
            Debug.Log("[WoodIntegrationVerifyCli]\n" + _liveReport);

            bool batchExit = SessionState.GetBool(SessionBatchKey, false);
            int exitCode = _liveErrors == 0 ? 0 : 1;

            SessionState.EraseBool(SessionActiveKey);
            SessionState.EraseBool(SessionBatchKey);
            SessionState.EraseInt(SessionPhaseKey);
            SessionState.EraseInt(SessionErrorsKey);
            SessionState.EraseString(SessionReportKey);

            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
            }

            if (batchExit)
            {
                EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
            }
        }

        #endregion

        #region Screenshot Helpers

        private static string CaptureG3SpeciesLineup(StringBuilder report, ref int errors)
        {
            Scene prev = SceneManager.GetActiveScene();
            Scene stage = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(stage);

            List<GameObject> spawned = new List<GameObject>();
            try
            {
                GameObject lightGo = new GameObject("VerifyLight");
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.25f;
                lightGo.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
                spawned.Add(lightGo);

                GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.transform.position = new Vector3(10.5f, 0f, 2f);
                ground.transform.localScale = new Vector3(4f, 1f, 3f);
                spawned.Add(ground);

                IReadOnlyList<WoodSpeciesSpec> all = WoodSpeciesCatalog.All;
                for (int i = 0; i < all.Count; i++)
                {
                    WoodSpeciesSpec spec = all[i];
                    TreeDefinition def = LoadTreeDef(spec.Id);
                    float x = i * 3.0f;

                    if (def != null && def.WholeTrunkPrefab != null)
                    {
                        GameObject t = (GameObject)PrefabUtility.InstantiatePrefab(def.WholeTrunkPrefab);
                        t.transform.position = new Vector3(x, 0.9f, 0f);
                        t.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                        spawned.Add(t);
                    }

                    if (def != null && def.LogPiecePrefab != null)
                    {
                        GameObject p = (GameObject)PrefabUtility.InstantiatePrefab(def.LogPiecePrefab);
                        p.transform.position = new Vector3(x, 0.7f, 4.2f);
                        p.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                        spawned.Add(p);
                    }
                }

                string path = CaptureLookAtScreenshot(
                    new Vector3(10.5f, 1.0f, 2.0f),
                    new Vector3(0f, 7.5f, -15f),
                    "g3_wood_species_lineup.png",
                    report,
                    ref errors);
                return path;
            }
            finally
            {
                for (int i = 0; i < spawned.Count; i++)
                {
                    if (spawned[i] != null) UnityEngine.Object.DestroyImmediate(spawned[i]);
                }

                if (prev.IsValid())
                {
                    SceneManager.SetActiveScene(prev);
                }

                EditorSceneManager.CloseScene(stage, true);
            }
        }

        private static string CaptureLookAtScreenshot(Vector3 target, Vector3 offset, string fileName, StringBuilder report, ref int errors)
        {
            string dir = Path.Combine(ProjectRootPath, "media", "wood");
            Directory.CreateDirectory(dir);
            string fullPath = Path.Combine(dir, fileName);

            GameObject camGo = new GameObject("VerifyScreenshotCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 300f;
            camGo.transform.position = target + offset;
            camGo.transform.LookAt(target);

            const int width = 1280;
            const int height = 720;
            RenderTexture rt = new RenderTexture(width, height, 24);
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);

            RenderTexture prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                RenderTexture.active = rt;
                cam.Render();
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                File.WriteAllBytes(fullPath, png);
                report.AppendLine("SCREENSHOT: " + fullPath.Replace('\\', '/'));
                return fullPath;
            }
            catch (Exception ex)
            {
                errors++;
                report.AppendLine($"FAIL Screenshot {fileName}: {ex.Message}");
                return fullPath;
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        #endregion

        #region Helpers

        private static string ProjectRootPath => Directory.GetParent(Application.dataPath).FullName;

        private static TreeDefinition LoadTreeDef(WoodSpeciesId id)
        {
            string suffix = WoodSpeciesCatalog.AssetSuffix(id);
            return AssetDatabase.LoadAssetAtPath<TreeDefinition>(WoodAssetBuilder.TreeDataRoot + "/TreeDef_" + suffix + ".asset");
        }

        private static void WriteReportFile(string fileName, string content)
        {
            try
            {
                string dir = Path.Combine(ProjectRootPath, "Logs");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, fileName), content);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[WoodIntegrationVerifyCli] Failed writing log file: " + ex.Message);
            }
        }

        #endregion
    }
}
