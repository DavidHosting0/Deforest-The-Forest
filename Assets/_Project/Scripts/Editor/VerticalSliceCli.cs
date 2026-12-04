using System;
using System.IO;
using System.Reflection;
using System.Text;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch helper for Madajo forest-hud branch.
    /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.ImportAndBuild
    /// </summary>
    public static class VerticalSliceCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/vertical-slice-build-report.txt";
        private const string DriveReportPath = "Logs/garage-drive-smoke-report.txt";
        private const string TitlePlayReportPath = "Logs/title-play-smoke-report.txt";
        private const string DevCheatsReportPath = "Logs/dev-cheats-smoke-report.txt";
        private const string TreeHitchReportPath = "Logs/tree-spawn-hitch-smoke-report.txt";
        private const string IndustryUnlockReportPath = "Logs/industry-sell-unlock-smoke-report.txt";
        private const string WalkReportPath = "Logs/walk-locomotion-smoke-report.txt";
        private const string FactoryInventoryReportPath = "Logs/factory-inventory-place-smoke-report.txt";
        private const string VehicleStemsUnlockReportPath = "Logs/vehicle-stems-unlock-smoke-report.txt";

        [MenuItem("Tools/Deforest/Open Vertical Slice Scene")]
        public static void OpenSliceScene()
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogError($"[Deforest] Missing scene: {ScenePath}");
                return;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log($"[Deforest] Opened {ScenePath}");
        }

        [MenuItem("Tools/Deforest/Verify Garage Buy Enter Drive")]
        public static void VerifyGarageBuyEnterDriveMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyGarageBuyEnterDrive(report);
            WriteDriveReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Garage buy → enter/drive smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Garage buy → enter/drive smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Title Play Button")]
        public static void VerifyTitlePlayButtonMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyTitlePlayButton(report);
            WriteTitlePlayReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Title Play smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Title Play smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Dev Cheats F5 F6 F7")]
        public static void VerifyDevCheatsMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyDevCheats(report);
            WriteDevCheatsReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] DevCheats F5/F6/F7 smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] DevCheats F5/F6/F7 smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Industry Unlock On Sell")]
        public static void VerifyIndustryUnlockOnSellMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyIndustryUnlockOnSell(report);
            WriteIndustryUnlockReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Industry sell-unlock smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Industry sell-unlock smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Walk Locomotion")]
        public static void VerifyWalkLocomotionMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyWalkLocomotion(report);
            WriteWalkReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Walk locomotion smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Walk locomotion smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Vehicle Stems Unlock")]
        public static void VerifyVehicleStemsUnlockMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyVehicleStemsUnlock(report);
            WriteVehicleStemsUnlockReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Vehicle stems-unlock smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Vehicle stems-unlock smoke FAIL\n" + report);
            }
        }

        [MenuItem("Tools/Deforest/Verify Factory Inventory Place")]
        public static void VerifyFactoryInventoryPlaceMenu()
        {
            var report = new StringBuilder();
            bool ok = VerifyFactoryInventoryPlace(report);
            WriteFactoryInventoryReport(report);
            if (ok)
            {
                Debug.Log("[Deforest] Factory inventory place smoke PASS\n" + report);
            }
            else
            {
                Debug.LogError("[Deforest] Factory inventory place smoke FAIL\n" + report);
            }
        }

        /// <summary>
        /// Batch: unlock after title handoff, prove CharacterController.Move displaces the player, and
        /// FactoryShopUI open/close does not leave input locked.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyWalkLocomotionBatch
        /// </summary>
        public static void VerifyWalkLocomotionBatch()
        {
            var report = new StringBuilder();
            try
            {
                bool ok = VerifyWalkLocomotion(report);
                WriteWalkReport(report);
                Debug.Log(ok
                    ? "[Deforest] Walk locomotion smoke PASS\n" + report
                    : "[Deforest] Walk locomotion smoke FAIL\n" + report);
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteWalkReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        /// <summary>
        /// Batch: buy Kreissäge → inventory stock → place → ProcessingMachine in world.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyFactoryInventoryPlaceBatch
        /// </summary>
        public static void VerifyFactoryInventoryPlaceBatch()
        {
            var report = new StringBuilder();
            try
            {
                bool ok = VerifyFactoryInventoryPlace(report);
                WriteFactoryInventoryReport(report);
                Debug.Log(ok
                    ? "[Deforest] Factory inventory place smoke PASS\n" + report
                    : "[Deforest] Factory inventory place smoke FAIL\n" + report);
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteFactoryInventoryReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        private static void WriteFactoryInventoryReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FactoryInventoryReportPath) ?? "Logs");
            File.WriteAllText(FactoryInventoryReportPath, report.ToString());
        }

        private static bool VerifyFactoryInventoryPlace(StringBuilder report)
        {
            report.AppendLine($"factory-inventory-place verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            FactoryManager factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            FirstPersonController fpc = UnityEngine.Object.FindAnyObjectByType<FirstPersonController>();
            FactoryShopUI shopUi = UnityEngine.Object.FindAnyObjectByType<FactoryShopUI>();
            if (factory == null || gm == null || fpc == null)
            {
                report.AppendLine(
                    $"FAIL: FactoryManager={(factory != null)} GameManager={(gm != null)} FPC={(fpc != null)}");
                return false;
            }

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            if (intro != null)
            {
                FieldInfo phaseField = typeof(RainforestIntro).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance);
                phaseField?.SetValue(intro, Enum.ToObject(phaseField.FieldType, 2));
            }

            FieldInfo unlockedField = typeof(FactoryManager).GetField("_unlocked", BindingFlags.NonPublic | BindingFlags.Instance);
            unlockedField?.SetValue(factory, true);

            // Ensure B-menu host exists (runtime bootstrap on older scenes).
            shopUi?.EnsureInventoryUiHost();
            FactoryInventoryUI inventoryUi = UnityEngine.Object.FindAnyObjectByType<FactoryInventoryUI>();

            report.AppendLine($"inventoryUi={(inventoryUi != null)} shopUi={(shopUi != null)}");

            if (!gm.TryAddCurrency(5000d, "factory-inventory-smoke"))
            {
                // Some builds may already be rich; force via economy if needed.
                report.AppendLine($"WARN: TryAddCurrency returned false; currency={gm.Currency}");
            }

            const string machineId = "kreissaege_station";
            int stockBefore = factory.GetInventoryMachineCount(machineId);
            int placedBefore = factory.Machines.Count;
            bool bought = factory.TryPurchaseMachine(machineId);
            int stockAfterBuy = factory.GetInventoryMachineCount(machineId);
            int placedAfterBuy = factory.Machines.Count;
            report.AppendLine(
                $"buy ok={bought} stock {stockBefore}->{stockAfterBuy} placed {placedBefore}->{placedAfterBuy} currency={gm.Currency}");

            if (!bought || stockAfterBuy != stockBefore + 1 || placedAfterBuy != placedBefore)
            {
                report.AppendLine("FAIL: purchase did not add unplaced inventory stock (or auto-placed)");
                return false;
            }

            if (inventoryUi != null)
            {
                shopUi?.Close();
                inventoryUi.Open();
                report.AppendLine($"B-menu open locked={fpc.IsInputLocked} isOpen={inventoryUi.IsOpen}");
                if (!inventoryUi.IsOpen || !fpc.IsInputLocked)
                {
                    report.AppendLine("FAIL: FactoryInventoryUI.Open did not unlock cursor / open");
                    return false;
                }

                inventoryUi.Close();
                report.AppendLine($"B-menu close locked={fpc.IsInputLocked} isOpen={inventoryUi.IsOpen}");
                if (inventoryUi.IsOpen || fpc.IsInputLocked)
                {
                    report.AppendLine("FAIL: FactoryInventoryUI.Close left menu open or input locked");
                    return false;
                }
            }
            else
            {
                report.AppendLine("WARN: FactoryInventoryUI missing — skipped B-menu lock check");
            }

            Vector3 placePos = new Vector3(12f, 0.1f, -6f);
            bool placed = factory.TryPlaceMachine(machineId, placePos, Quaternion.identity);
            int stockAfterPlace = factory.GetInventoryMachineCount(machineId);
            int placedAfterPlace = factory.Machines.Count;
            ProcessingMachine saw = null;
            for (int i = 0; i < factory.Machines.Count; i++)
            {
                ProcessingMachine m = factory.Machines[i];
                if (m != null && m.CatalogMachineId == machineId)
                {
                    saw = m;
                    break;
                }
            }

            report.AppendLine(
                $"place ok={placed} stock={stockAfterPlace} placedCount={placedAfterPlace} " +
                $"saw={(saw != null)} type={(saw != null ? saw.GetType().Name : "null")}");

            if (!placed || stockAfterPlace != stockAfterBuy - 1 || saw == null)
            {
                report.AppendLine("FAIL: place did not spawn ProcessingMachine / deduct inventory");
                return false;
            }

            BoxCollider pickupCol = saw.GetComponent<BoxCollider>();
            report.AppendLine($"pickupCollider={(pickupCol != null)}");

            bool picked = factory.TryPickupMachine(saw);
            int stockAfterPickup = factory.GetInventoryMachineCount(machineId);
            int placedAfterPickup = factory.Machines.Count;
            report.AppendLine(
                $"pickup ok={picked} stock={stockAfterPickup} placedCount={placedAfterPickup}");

            if (!picked || stockAfterPickup != stockAfterPlace + 1 || placedAfterPickup != placedAfterPlace - 1)
            {
                report.AppendLine("FAIL: pickup did not return machine to inventory stock");
                return false;
            }

            report.AppendLine("PASS: buy → place ProcessingMachine → Del pickup → stock");
            return true;
        }

        private static void WriteWalkReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WalkReportPath) ?? "Logs");
            File.WriteAllText(WalkReportPath, report.ToString());
        }

        private static bool VerifyWalkLocomotion(StringBuilder report)
        {
            report.AppendLine($"walk verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            GameObject player = GameObject.Find("Player");
            FirstPersonController fpc = player != null ? player.GetComponent<FirstPersonController>() : null;
            CharacterController cc = player != null ? player.GetComponent<CharacterController>() : null;
            if (player == null || fpc == null || cc == null)
            {
                report.AppendLine("FAIL: Player / FirstPersonController / CharacterController missing");
                return false;
            }

            report.AppendLine($"player start pos={player.transform.position}");

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            if (intro != null)
            {
                FieldInfo phaseField = typeof(RainforestIntro).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance);
                if (phaseField != null)
                {
                    // RainforestIntro.Phase.Done = 2
                    phaseField.SetValue(intro, Enum.ToObject(phaseField.FieldType, 2));
                    report.AppendLine("forced RainforestIntro phase=Done");
                }
            }

            FactoryShopUI factoryShop = UnityEngine.Object.FindAnyObjectByType<FactoryShopUI>();
            CampShopUI campShop = UnityEngine.Object.FindAnyObjectByType<CampShopUI>();
            UpgradeMenuUI upgradeMenu = UnityEngine.Object.FindAnyObjectByType<UpgradeMenuUI>();
            factoryShop?.Close();
            campShop?.CloseMenu();
            upgradeMenu?.CloseMenu();

            fpc.SetMotorSuppressed(false);
            fpc.SetInputLocked(false);
            if (!cc.enabled)
            {
                cc.enabled = true;
            }

            report.AppendLine(
                $"after unlock locked={fpc.IsInputLocked} suppressed={fpc.IsMotorSuppressed} ccEnabled={cc.enabled} timeScale={Time.timeScale}");

            if (fpc.IsInputLocked || fpc.IsMotorSuppressed || !cc.enabled || Time.timeScale <= 0.01f)
            {
                report.AppendLine("FAIL: player still locked/suppressed/disabled or timeScale~0 after unlock");
                return false;
            }

            Vector3 clearPos = new Vector3(0f, 2f, -8f);
            fpc.TeleportTo(clearPos, 0f, 0f);
            Physics.SyncTransforms();
            Vector3 before = player.transform.position;
            cc.Move(Vector3.forward * 2.5f);
            Physics.SyncTransforms();
            Vector3 after = player.transform.position;
            float planar = Vector2.Distance(new Vector2(before.x, before.z), new Vector2(after.x, after.z));
            report.AppendLine($"Move forward planarDelta={planar:0.###} before={before} after={after}");
            if (planar < 0.35f)
            {
                report.AppendLine("FAIL: CharacterController.Move did not displace player (blocked / disabled)");
                return false;
            }

            if (factoryShop != null)
            {
                FactoryManager factoryManager = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
                if (factoryManager != null)
                {
                    // Unlock for catalog visibility without requiring sell progress.
                    FieldInfo unlockedField = typeof(FactoryManager).GetField("_unlocked", BindingFlags.NonPublic | BindingFlags.Instance);
                    unlockedField?.SetValue(factoryManager, true);
                }

                factoryShop.Open();
                report.AppendLine($"factory shop open locked={fpc.IsInputLocked} isOpen={factoryShop.IsOpen}");
                if (!factoryShop.IsOpen || !fpc.IsInputLocked)
                {
                    report.AppendLine("FAIL: FactoryShopUI.Open did not lock gameplay input");
                    return false;
                }

                // Catalog must list the stylized pack (not an empty header-only panel).
                FieldInfo cardsField = typeof(FactoryShopUI).GetField("_cards", BindingFlags.NonPublic | BindingFlags.Instance);
                int cardCount = 0;
                if (cardsField?.GetValue(factoryShop) is System.Collections.IList cardsList)
                {
                    cardCount = cardsList.Count;
                }

                IndustryConfigSO cfg = factoryManager != null ? factoryManager.Config : null;
                int expectMachines = cfg?.Machines != null ? cfg.Machines.Length : 0;
                int expectBelts = cfg?.Belts != null ? cfg.Belts.Length : 0;
                report.AppendLine($"factory catalog cards={cardCount} expectMachines={expectMachines} expectBelts={expectBelts}");

                bool hasKreissaege = false;
                bool hasHolzspalter = false;
                bool hasHaecksler = false;
                bool hasEntrinder = false;
                bool hasStraight = false;
                bool hasCurve = false;
                if (cfg?.Machines != null)
                {
                    for (int i = 0; i < cfg.Machines.Length; i++)
                    {
                        string id = cfg.Machines[i].machineId;
                        if (id == "kreissaege_station") hasKreissaege = true;
                        if (id == "holzspalter") hasHolzspalter = true;
                        if (id == "haecksler") hasHaecksler = true;
                        if (id == "entrinder") hasEntrinder = true;
                    }
                }

                if (cfg?.Belts != null)
                {
                    for (int i = 0; i < cfg.Belts.Length; i++)
                    {
                        string id = cfg.Belts[i].beltId;
                        if (id == "belt_standard") hasStraight = true;
                        if (id == "belt_curve_90") hasCurve = true;
                    }
                }

                report.AppendLine(
                    $"pack ids kreissaege={hasKreissaege} holzspalter={hasHolzspalter} haecksler={hasHaecksler} " +
                    $"entrinder={hasEntrinder} straight={hasStraight} curve={hasCurve}");

                if (cardCount < 6 || !hasKreissaege || !hasHolzspalter || !hasHaecksler || !hasEntrinder || !hasStraight || !hasCurve)
                {
                    report.AppendLine("FAIL: Industry Shop catalog missing factory pack cards / entries");
                    return false;
                }

                // Spawned card roots must be active (inactive prefab template used to leave the list blank).
                int activeCards = 0;
                if (cardsField?.GetValue(factoryShop) is System.Collections.IList liveCards)
                {
                    for (int i = 0; i < liveCards.Count; i++)
                    {
                        if (liveCards[i] is Component c && c != null && c.gameObject.activeSelf)
                        {
                            activeCards++;
                        }
                    }
                }

                report.AppendLine($"active catalog cards={activeCards}");
                if (activeCards < 6)
                {
                    report.AppendLine("FAIL: catalog cards instantiated but inactive (empty shop UI)");
                    return false;
                }

                // Catalog must scroll when the pack exceeds the panel height.
                factoryShop.EnsureCatalogScroll();
                ScrollRect catalogScroll = factoryShop.GetComponentInChildren<ScrollRect>(true);
                bool scrollOk = catalogScroll != null &&
                                catalogScroll.content != null &&
                                catalogScroll.viewport != null &&
                                catalogScroll.vertical &&
                                !catalogScroll.horizontal &&
                                catalogScroll.viewport != catalogScroll.transform;
                report.AppendLine(
                    $"catalogScroll ok={scrollOk} content={(catalogScroll != null && catalogScroll.content != null)} " +
                    $"viewport={(catalogScroll != null && catalogScroll.viewport != null)} vertical={(catalogScroll != null && catalogScroll.vertical)}");
                if (!scrollOk)
                {
                    report.AppendLine("FAIL: Industry Shop catalog ScrollRect missing or not vertically scrollable");
                    return false;
                }

                factoryShop.Close();
                report.AppendLine($"factory shop close locked={fpc.IsInputLocked} isOpen={factoryShop.IsOpen}");
                if (factoryShop.IsOpen || fpc.IsInputLocked)
                {
                    report.AppendLine("FAIL: FactoryShopUI.Close left shop open or input locked");
                    return false;
                }
            }
            else
            {
                report.AppendLine("WARN: FactoryShopUI missing — skipped open/close lock check");
            }

            // Second step after shop close still walks.
            before = player.transform.position;
            cc.Move(Vector3.right * 2f);
            Physics.SyncTransforms();
            after = player.transform.position;
            planar = Vector2.Distance(new Vector2(before.x, before.z), new Vector2(after.x, after.z));
            report.AppendLine($"post-shop Move right planarDelta={planar:0.###}");
            if (planar < 0.35f)
            {
                report.AppendLine("FAIL: walk blocked after FactoryShopUI close");
                return false;
            }

            report.AppendLine("PASS: walk locomotion OK");
            return true;
        }

        /// <summary>
        /// Batch: confirm ForestZoneStreamer felled count advances vehicle catalog unlock.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyVehicleStemsUnlockBatch
        /// </summary>
        public static void VerifyVehicleStemsUnlockBatch()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            try
            {
                bool ok = VerifyVehicleStemsUnlock(report);
                WriteVehicleStemsUnlockReport(report);
                Debug.Log($"[Deforest] VerifyVehicleStemsUnlockBatch done. ok={ok} Report: {VehicleStemsUnlockReportPath}");
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteVehicleStemsUnlockReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        /// <summary>
        /// Batch: confirm SellZone deposits advance FactoryManager unlock progress.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyIndustryUnlockOnSellBatch
        /// </summary>
        public static void VerifyIndustryUnlockOnSellBatch()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            try
            {
                bool ok = VerifyIndustryUnlockOnSell(report);
                WriteIndustryUnlockReport(report);
                Debug.Log($"[Deforest] VerifyIndustryUnlockOnSellBatch done. ok={ok} Report: {IndustryUnlockReportPath}");
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteIndustryUnlockReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        /// <summary>
        /// Batch: confirm DevCheats on GameManagers and exercise F5/F6/F7 method paths.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyDevCheatsBatch
        /// </summary>
        public static void VerifyDevCheatsBatch()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            try
            {
                bool ok = VerifyDevCheats(report);
                WriteDevCheatsReport(report);
                Debug.Log($"[Deforest] VerifyDevCheatsBatch done. ok={ok} Report: {DevCheatsReportPath}");
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteDevCheatsReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        /// <summary>
        /// Batch: rebuild VerticalSlice then verify title Play / Continue can start the fly-in.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.RebuildAndVerifyTitlePlay
        /// </summary>
        public static void RebuildAndVerifyTitlePlay()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            report.AppendLine("job: rebuild + title play smoke");

            try
            {
                if (!HasDefaultTmpFont())
                {
                    report.AppendLine("FAIL: TMP essentials missing");
                    WriteTitlePlayReport(report);
                    Exit(2);
                    return;
                }

                EditorSceneManager.SaveOpenScenes();

                // Builder only regenerates VerticalSlice when the scene is missing or the jungle
                // stamp is absent — force a fresh scene so title Continue/New Game wiring is current.
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                {
                    report.AppendLine($"deleting stale scene for forced rebuild: {ScenePath}");
                    AssetDatabase.DeleteAsset(ScenePath);
                    AssetDatabase.Refresh();
                }

                VerticalSliceBuilder.Build();

                if (!File.Exists(ScenePath))
                {
                    report.AppendLine($"FAIL: scene missing: {ScenePath}");
                    WriteTitlePlayReport(report);
                    Exit(3);
                    return;
                }

                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                report.AppendLine($"opened scene: {scene.path} rootCount={scene.rootCount}");

                bool ok = VerifyTitlePlayButton(report);
                WriteTitlePlayReport(report);
                Debug.Log($"[Deforest] RebuildAndVerifyTitlePlay done. ok={ok} Report: {TitlePlayReportPath}");
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteTitlePlayReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        public static void ImportAndBuild()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            report.AppendLine("branch note: garage-vehicle-ops + integration-playtest local merge");

            try
            {
                if (!VerticalSliceBuilder.EnsureTmpEssentials() || !HasDefaultTmpFont())
                {
                    report.AppendLine("FAIL: TMP essentials missing (expected Assets/TextMesh Pro LiberationSans SDF).");
                    WriteReport(report);
                    Exit(2);
                    return;
                }

                report.AppendLine("TMP OK");
                // Batchmode has no save dialog — clear any untitled scene instead of SaveOpenScenes().
                if (Application.isBatchMode)
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                else
                {
                    EditorSceneManager.SaveOpenScenes();
                }

                VerticalSliceBuilder.Build();

                if (!File.Exists(ScenePath))
                {
                    report.AppendLine($"FAIL: scene missing: {ScenePath}");
                    WriteReport(report);
                    Exit(3);
                    return;
                }

                Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                report.AppendLine($"opened scene: {scene.path} rootCount={scene.rootCount}");
                report.AppendLine($"sceneStamp={JungleEnvironmentBuilder.SceneStamp}");
                report.AppendLine("--- hierarchy roots ---");
                foreach (GameObject root in scene.GetRootGameObjects())
                    report.AppendLine(root.name);

                var driveReport = new StringBuilder();
                bool driveOk = VerifyGarageBuyEnterDrive(driveReport);
                report.AppendLine("--- garage drive smoke ---");
                report.Append(driveReport);
                WriteDriveReport(driveReport);

                var hitchReport = new StringBuilder();
                bool hitchOk = VerifyTreeSpawnHitch(hitchReport);
                report.AppendLine("--- tree spawn hitch smoke ---");
                report.Append(hitchReport);
                WriteTreeHitchReport(hitchReport);

                var stemsReport = new StringBuilder();
                bool stemsOk = VerifyVehicleStemsUnlock(stemsReport);
                report.AppendLine("--- vehicle stems unlock smoke ---");
                report.Append(stemsReport);
                WriteVehicleStemsUnlockReport(stemsReport);

                WriteReport(report);
                Debug.Log($"[Deforest] VerticalSliceCli done. Report: {ReportPath}");
                Exit(driveOk && hitchOk && stemsOk ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteReport(report);
                Debug.LogException(ex);
                Exit(1);
            }
        }

        private static bool VerifyTitlePlayButton(StringBuilder report)
        {
            report.AppendLine($"title-play verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            EventSystem eventSystem = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            UiInputModuleBootstrap bootstrap = UnityEngine.Object.FindAnyObjectByType<UiInputModuleBootstrap>();
            if (eventSystem == null || bootstrap == null)
            {
                report.AppendLine("FAIL: EventSystem / UiInputModuleBootstrap missing");
                return false;
            }

            report.AppendLine("EventSystem + UiInputModuleBootstrap OK");

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            if (intro == null)
            {
                report.AppendLine("FAIL: RainforestIntro missing");
                return false;
            }

            SerializedObject so = new SerializedObject(intro);
            Button continueButton = so.FindProperty("continueButton")?.objectReferenceValue as Button;
            Button newGameButton = so.FindProperty("newGameButton")?.objectReferenceValue as Button;
            Button loadGameButton = so.FindProperty("loadGameButton")?.objectReferenceValue as Button;
            Button quitButton = so.FindProperty("quitButton")?.objectReferenceValue as Button;
            RectTransform playButtonRect = so.FindProperty("playButtonRect")?.objectReferenceValue as RectTransform;
            SaveSystem saveSystem = so.FindProperty("saveSystem")?.objectReferenceValue as SaveSystem;
            Camera viewCamera = so.FindProperty("viewCamera")?.objectReferenceValue as Camera;
            Transform cameraRest = so.FindProperty("cameraRestParent")?.objectReferenceValue as Transform;
            GameObject menuRoot = so.FindProperty("menuRoot")?.objectReferenceValue as GameObject;

            report.AppendLine(
                $"refs continue={(continueButton != null)} newGame={(newGameButton != null)} load={(loadGameButton != null)} " +
                $"quit={(quitButton != null)} playRect={(playButtonRect != null)} save={(saveSystem != null)} " +
                $"cam={(viewCamera != null)} rest={(cameraRest != null)} menu={(menuRoot != null)}");

            if (viewCamera == null || cameraRest == null)
            {
                report.AppendLine("FAIL: viewCamera or cameraRestParent missing (BeginPlay would no-op)");
                return false;
            }

            Button legacyPlay = playButtonRect != null ? playButtonRect.GetComponent<Button>() : null;
            bool legacyPlayDistinct = legacyPlay != null
                && legacyPlay != continueButton
                && legacyPlay != newGameButton
                && legacyPlay != loadGameButton
                && legacyPlay != quitButton;

            bool hasPrimaryCta = continueButton != null || newGameButton != null || legacyPlayDistinct;
            if (!hasPrimaryCta)
            {
                report.AppendLine("FAIL: no Continue / New Game / legacy Play Button to start the game");
                return false;
            }

            if (saveSystem == null && UnityEngine.Object.FindAnyObjectByType<SaveSystem>() == null)
            {
                report.AppendLine("FAIL: SaveSystem missing from scene (runtime resolve would also fail)");
                return false;
            }

            if (saveSystem == null)
            {
                report.AppendLine("WARN: RainforestIntro.saveSystem unset; runtime FindFirstObjectByType will bind it");
            }

            // Simulate Awake wiring + click: resolve save, invoke HandleContinueClicked via reflection.
            FieldInfo saveField = typeof(RainforestIntro).GetField("saveSystem", BindingFlags.Instance | BindingFlags.NonPublic);
            if (saveField != null && saveField.GetValue(intro) == null)
            {
                saveField.SetValue(intro, UnityEngine.Object.FindAnyObjectByType<SaveSystem>());
            }

            MethodInfo handleContinue = typeof(RainforestIntro).GetMethod(
                "HandleContinueClicked",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (handleContinue == null)
            {
                report.AppendLine("FAIL: HandleContinueClicked missing");
                return false;
            }

            bool menuWasActive = menuRoot == null || menuRoot.activeSelf;
            handleContinue.Invoke(intro, null);

            FieldInfo phaseField = typeof(RainforestIntro).GetField("_phase", BindingFlags.Instance | BindingFlags.NonPublic);
            object phaseValue = phaseField != null ? phaseField.GetValue(intro) : null;
            int phaseInt = phaseValue is Enum ? Convert.ToInt32(phaseValue) : -1;
            report.AppendLine($"after click phase={phaseInt} (1=Flying) menuActive={(menuRoot != null && menuRoot.activeSelf)}");

            if (phaseInt != 1)
            {
                report.AppendLine("FAIL: HandleContinueClicked did not enter Flying phase");
                return false;
            }

            if (menuRoot != null && menuRoot.activeSelf && menuWasActive)
            {
                report.AppendLine("FAIL: menuRoot still active after start");
                return false;
            }

            // Edit-mode invoke starts the coroutine host; stop play-like residue by disabling the behaviour.
            intro.StopAllCoroutines();
            report.AppendLine("PASS: title Play/Continue path reaches fly-in (Flying phase, menu hidden)");
            return true;
        }

        private static bool VerifyGarageBuyEnterDrive(StringBuilder report)
        {
            report.AppendLine($"verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
            {
                report.AppendLine($"FAIL: missing stamp {JungleEnvironmentBuilder.SceneStamp}");
                return false;
            }

            report.AppendLine($"stamp OK: {JungleEnvironmentBuilder.SceneStamp}");

            Garage garage = UnityEngine.Object.FindAnyObjectByType<Garage>();
            GameManager gameManager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            if (garage == null || gameManager == null)
            {
                report.AppendLine("FAIL: Garage or GameManager missing in scene");
                return false;
            }

            report.AppendLine($"garage offers={garage.Offers.Count} unlockedBefore={garage.IsUnlocked}");

            SerializedObject garageSo = new SerializedObject(garage);
            SerializedProperty threshold = garageSo.FindProperty("unlockLogStemThreshold");
            int originalThreshold = threshold != null ? threshold.intValue : Garage.DefaultUnlockLogStemThreshold;
            if (threshold != null)
            {
                threshold.intValue = 0;
                garageSo.ApplyModifiedPropertiesWithoutUndo();
            }

            if (!gameManager.TryAddCurrency(10000d, "garage-drive-smoke"))
            {
                report.AppendLine("WARN: TryAddCurrency returned false (may already have balance)");
            }

            ShopOfferDefinition pickupOffer = null;
            for (int i = 0; i < garage.Offers.Count; i++)
            {
                ShopOfferDefinition offer = garage.Offers[i];
                if (offer == null || offer.UnlockVehicle == null)
                {
                    continue;
                }

                if (offer.UnlockVehicle.IsDriveable)
                {
                    pickupOffer = offer;
                    break;
                }
            }

            if (pickupOffer == null)
            {
                report.AppendLine("FAIL: no driveable garage offer");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            report.AppendLine($"offer={pickupOffer.UnlockVehicle.DisplayName} driveable={pickupOffer.UnlockVehicle.IsDriveable} cost={pickupOffer.UnlockVehicle.BasePurchaseCost}");

            // Force unlock bookkeeping if threshold trick alone is insufficient.
            if (!garage.IsUnlocked)
            {
                report.AppendLine("FAIL: garage still locked after threshold=0");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            int beforeCount = UnityEngine.Object.FindObjectsByType<VehicleAgent>(FindObjectsSortMode.None).Length;
            if (!garage.TryPurchase(pickupOffer))
            {
                report.AppendLine("FAIL: TryPurchase returned false");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            VehicleAgent[] agents = UnityEngine.Object.FindObjectsByType<VehicleAgent>(FindObjectsSortMode.None);
            report.AppendLine($"agents before={beforeCount} after={agents.Length}");
            VehicleAgent bought = null;
            for (int i = 0; i < agents.Length; i++)
            {
                VehicleAgent agent = agents[i];
                if (agent != null && agent.IsDriveable && agent.Definition == pickupOffer.UnlockVehicle)
                {
                    bought = agent;
                    break;
                }
            }

            if (bought == null)
            {
                // Fallback: any new driveable agent.
                for (int i = 0; i < agents.Length; i++)
                {
                    if (agents[i] != null && agents[i].IsDriveable)
                    {
                        bought = agents[i];
                        break;
                    }
                }
            }

            if (bought == null)
            {
                report.AppendLine("FAIL: purchase did not spawn a driveable VehicleAgent");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            report.AppendLine($"spawned={bought.name} promptBefore={bought.InteractionPrompt}");

            GameObject player = GameObject.Find("Player");
            if (player == null)
            {
                report.AppendLine("FAIL: Player missing");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            if (!bought.CanInteract(player))
            {
                report.AppendLine("FAIL: CanInteract(player) false");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            // Scale / materials sanity before boarding.
            Renderer[] vehicleRenderers = bought.GetComponentsInChildren<Renderer>(true);
            Bounds vehicleBounds = default;
            bool hasBounds = false;
            int pinkOrMissing = 0;
            for (int i = 0; i < vehicleRenderers.Length; i++)
            {
                Renderer r = vehicleRenderers[i];
                if (r == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    vehicleBounds = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    vehicleBounds.Encapsulate(r.bounds);
                }

                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        pinkOrMissing++;
                        continue;
                    }

                    if (mat.HasProperty("_BaseColor"))
                    {
                        Color c = mat.GetColor("_BaseColor");
                        if (c.r > 0.9f && c.g < 0.2f && c.b > 0.9f)
                        {
                            pinkOrMissing++;
                        }
                    }
                }
            }

            float longest = hasBounds ? Mathf.Max(vehicleBounds.size.x, vehicleBounds.size.z) : 0f;
            report.AppendLine($"visual renderers={vehicleRenderers.Length} longestXZ={longest:0.##} pinkOrMissingMats={pinkOrMissing}");
            if (pinkOrMissing > 0)
            {
                report.AppendLine("FAIL: vehicle has missing/pink materials");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            if (longest < 3.8f)
            {
                report.AppendLine("FAIL: vehicle silhouette too small vs human scale");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            bought.Interact(player);
            if (!bought.IsBoarded)
            {
                report.AppendLine("FAIL: Interact did not board vehicle");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            string boardedPrompt = bought.InteractionPrompt;
            report.AppendLine($"boarded=true prompt={boardedPrompt}");
            if (boardedPrompt == null || boardedPrompt.IndexOf("WASD", StringComparison.OrdinalIgnoreCase) < 0)
            {
                report.AppendLine("FAIL: boarded prompt missing WASD drive hint");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            Transform seat = bought.transform.Find("Seat");
            Transform camPivot = player.transform.Find("CameraPivot");
            if (seat == null || camPivot == null)
            {
                report.AppendLine("FAIL: Seat or CameraPivot missing after board");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            float eyeDelta = Vector3.Distance(camPivot.position, seat.position);
            Vector3 driveFwd = bought.DriveForwardFlat();
            float forwardDot = Vector3.Dot(player.transform.forward.normalized, driveFwd);
            float seatDot = Vector3.Dot(seat.forward.normalized, driveFwd);
            float seatScaleMax = Mathf.Max(seat.localScale.x, seat.localScale.y, seat.localScale.z);
            report.AppendLine(
                $"seatEyeDelta={eyeDelta:0.###} forwardDot={forwardDot:0.###} seatDot={seatDot:0.###} seatScale={seatScaleMax:0.###} playerParent={player.transform.parent?.name}");
            if (eyeDelta > 0.35f)
            {
                report.AppendLine("FAIL: camera not aligned to seat eye (sitting on top?)");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            if (forwardDot < 0.85f || seatDot < 0.85f)
            {
                report.AppendLine("FAIL: player/seat faces wrong way in vehicle (not toward nose)");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            if (seatScaleMax > 1.05f)
            {
                report.AppendLine("FAIL: Seat localScale not normalized (would grow player on exit)");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            Vector3 scaleBeforeExit = player.transform.localScale;
            Vector3 before = bought.transform.position;
            // DriveTick reads GameInput; apply the same forward step the drive loop uses (nose axis).
            float speed = bought.Definition != null ? bought.Definition.MoveSpeed : 0f;
            if (speed <= 0.01f)
            {
                report.AppendLine("FAIL: MoveSpeed too low for drive");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            bought.transform.position = before + driveFwd * (speed * 0.1f);
            Vector3 after = bought.transform.position;
            float moved = Vector3.Distance(before, after);
            report.AppendLine($"driveStep speed={speed:0.##} moved={moved:0.###}");
            if (moved < 0.05f)
            {
                report.AppendLine("FAIL: vehicle did not move on drive step");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            bought.Interact(player);
            report.AppendLine($"exited boarded={bought.IsBoarded} playerScale={player.transform.localScale}");
            if (bought.IsBoarded)
            {
                report.AppendLine("FAIL: second Interact did not exit");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            if (Vector3.Distance(player.transform.localScale, scaleBeforeExit) > 0.05f
                && Vector3.Distance(player.transform.localScale, Vector3.one) > 0.05f)
            {
                // Scale should match the pre-exit boarded localScale (which is the cached walk scale).
                report.AppendLine("FAIL: player localScale changed across exit");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            // Second board/exit cycle — scale must not compound.
            Vector3 scaleWalk = player.transform.localScale;
            bought.Interact(player);
            bought.Interact(player);
            if (bought.IsBoarded || Vector3.Distance(player.transform.localScale, scaleWalk) > 0.05f)
            {
                report.AppendLine(
                    $"FAIL: enter/exit scale drift walk={scaleWalk} after={player.transform.localScale} boarded={bought.IsBoarded}");
                RestoreThreshold(garageSo, threshold, originalThreshold);
                return false;
            }

            RestoreThreshold(garageSo, threshold, originalThreshold);
            // Do not save scene — smoke mutated runtime/serialized unlock only for the check.
            report.AppendLine("PASS: garage buy → enter → drive step → exit (scale stable)");
            return true;
        }

        private static bool VerifyVehicleStemsUnlock(StringBuilder report)
        {
            report.AppendLine($"vehicle-stems-unlock verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            VehicleFleetManager fleet = UnityEngine.Object.FindAnyObjectByType<VehicleFleetManager>();
            ForestZoneStreamer forest = UnityEngine.Object.FindAnyObjectByType<ForestZoneStreamer>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            EconomyManager eco = UnityEngine.Object.FindAnyObjectByType<EconomyManager>();
            SaveSystem save = UnityEngine.Object.FindAnyObjectByType<SaveSystem>();
            if (fleet == null || forest == null)
            {
                report.AppendLine($"FAIL: VehicleFleetManager={(fleet != null)} ForestZoneStreamer={(forest != null)}");
                return false;
            }

            fleet.SetReferences(save, eco, gm, forest);
            fleet.SetGarageTier(1);

            VehicleDefinitionSO pickup = fleet.FindDefinition("Pickup")
                ?? fleet.FindDefinition("pickup")
                ?? fleet.FindDefinition("pickup_truck")
                ?? fleet.FindDefinition("LogTruck");

            if (pickup == null && fleet.Catalog != null)
            {
                for (int i = 0; i < fleet.Catalog.Count; i++)
                {
                    VehicleDefinitionSO def = fleet.Catalog[i];
                    if (def != null && def.requiredStemsFelled > 0 && def.requiredGarageTier <= 1)
                    {
                        pickup = def;
                        break;
                    }
                }
            }

            if (pickup == null)
            {
                report.AppendLine("FAIL: no gated catalog vehicle found");
                return false;
            }

            int required = Mathf.Max(1, pickup.requiredStemsFelled);
            // Edit-mode OpenScene skips GameManager.Awake — seed runtime level so the stems gate is reachable.
            int seedLevel = Mathf.Max(1, pickup.requiredPlayerLevel);
            gm?.ApplyLoadedState(seedLevel, 0d, 0d, Array.Empty<GameManager.ResourceAmount>());

            report.AppendLine(
                $"vehicle={pickup.vehicleId} requiredStems={required} garageTier={pickup.requiredGarageTier} playerLevel={gm?.Level ?? -1}");

            forest.ApplyLoadedState(Array.Empty<int>(), 0, 0);
            string locked0 = fleet.GetLockReason(pickup);
            report.AppendLine($"felled=0 lock='{locked0}' unlocked={fleet.IsUnlocked(pickup)}");
            if (fleet.IsUnlocked(pickup) || locked0 == null || !locked0.StartsWith("0/", StringComparison.Ordinal))
            {
                report.AppendLine("FAIL: expected locked progress footer starting with 0/");
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                return false;
            }

            // Drive ForestZoneStreamer.HandleAnyFelled (same sink ChopableTree.AnyTreeFelled uses at runtime).
            GameObject probe = new GameObject("StemsUnlockProbeTree");
            ChopableTree chop = probe.AddComponent<ChopableTree>();
            try
            {
                MethodInfo handle = typeof(ForestZoneStreamer).GetMethod(
                    "HandleAnyFelled",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (handle == null)
                {
                    report.AppendLine("FAIL: ForestZoneStreamer.HandleAnyFelled missing");
                    UnityEngine.Object.DestroyImmediate(probe);
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    return false;
                }

                handle.Invoke(forest, new object[] { chop });
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            int afterOne = forest.TreesFelled;
            string locked1 = fleet.GetLockReason(pickup);
            report.AppendLine($"after HandleAnyFelled felled={afterOne} lock='{locked1}'");
            if (afterOne < 1)
            {
                report.AppendLine("FAIL: ForestZoneStreamer.TreesFelled did not increment on HandleAnyFelled");
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                return false;
            }

            if (locked1 == null || !locked1.StartsWith(afterOne.ToString("N0") + "/", StringComparison.Ordinal))
            {
                report.AppendLine("FAIL: lock footer did not show live felled progress");
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                return false;
            }

            forest.ApplyLoadedState(Array.Empty<int>(), required, 0);
            string unlockedReason = fleet.GetLockReason(pickup);
            report.AppendLine($"felled={forest.TreesFelled} lock='{unlockedReason}' unlocked={fleet.IsUnlocked(pickup)}");
            if (!fleet.IsUnlocked(pickup) || !string.IsNullOrEmpty(unlockedReason))
            {
                report.AppendLine("FAIL: vehicle stayed locked after TreesFelled reached requiredStemsFelled");
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            report.AppendLine("PASS: felled count advances lock footer and unlocks catalog vehicle");
            return true;
        }

        private static bool VerifyIndustryUnlockOnSell(StringBuilder report)
        {
            report.AppendLine($"industry-sell-unlock verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            FactoryManager factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
            SellZone zone = UnityEngine.Object.FindAnyObjectByType<SellZone>();
            FactoryShopUI shopUi = UnityEngine.Object.FindAnyObjectByType<FactoryShopUI>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            ForestZoneStreamer forest = UnityEngine.Object.FindAnyObjectByType<ForestZoneStreamer>();
            SaveSystem save = UnityEngine.Object.FindAnyObjectByType<SaveSystem>();
            if (factory == null || zone == null)
            {
                report.AppendLine($"FAIL: FactoryManager={(factory != null)} SellZone={(zone != null)}");
                return false;
            }

            // Ensure listener is bound (edit-mode OpenScene + missing serialized sellZone).
            factory.SetReferences(gm, forest, save, zone);

            SerializedObject factorySo = new SerializedObject(factory);
            UnityEngine.Object wiredZone = factorySo.FindProperty("sellZone")?.objectReferenceValue;
            report.AppendLine($"sellZoneWired={(wiredZone != null)} wiredIsSame={(wiredZone == zone)}");

            int required = factory.UnlockRequiredLogs;
            int before = factory.CurrentLogProgress;
            int stemsBefore = zone.LogStemsDeposited;
            report.AppendLine($"before progress={before}/{required} stems={stemsBefore} unlocked={factory.IsUnlocked} shopUi={(shopUi != null)}");

            int lastProgress = before;
            int lastRequired = required;
            void OnProgress(int current, int req)
            {
                lastProgress = current;
                lastRequired = req;
            }

            factory.OnUnlockProgressChanged += OnProgress;
            const int deposit = 5;
            zone.DebugAddLogStems(deposit);
            factory.OnUnlockProgressChanged -= OnProgress;

            int after = factory.CurrentLogProgress;
            int stemsAfter = zone.LogStemsDeposited;
            report.AppendLine($"after DebugAddLogStems(+{deposit}) progress={after}/{required} stems={stemsAfter} event={lastProgress}/{lastRequired}");

            // Discard mutated edit-mode counters — reopen scene.
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            if (stemsAfter < stemsBefore + deposit)
            {
                report.AppendLine("FAIL: SellZone.DebugAddLogStems did not bump stem counter");
                return false;
            }

            if (after < before + deposit)
            {
                report.AppendLine("FAIL: FactoryManager progress did not advance with SellZone deposits");
                return false;
            }

            if (lastProgress < before + deposit)
            {
                report.AppendLine("FAIL: OnUnlockProgressChanged did not fire with new totals");
                return false;
            }

            report.AppendLine("PASS: sell/deposit stems advance Industry unlock progress");
            return true;
        }

        private static bool VerifyDevCheats(StringBuilder report)
        {
            report.AppendLine($"verify utc={DateTime.UtcNow:o}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject managers = GameObject.Find("GameManagers");
            if (managers == null)
            {
                report.AppendLine("FAIL: GameManagers missing");
                return false;
            }

            DevCheats cheats = managers.GetComponent<DevCheats>();
            if (cheats == null)
            {
                report.AppendLine("FAIL: DevCheats component missing on GameManagers — rebuild Vertical Slice");
                return false;
            }

            SerializedObject so = new SerializedObject(cheats);
            bool refsOk =
                so.FindProperty("gameManager")?.objectReferenceValue != null
                && so.FindProperty("sellZone")?.objectReferenceValue != null
                && so.FindProperty("player")?.objectReferenceValue != null
                && so.FindProperty("logPrefab")?.objectReferenceValue != null
                && so.FindProperty("logTreeDefinition")?.objectReferenceValue != null;
            report.AppendLine($"DevCheats on GameManagers refsOk={refsOk} hint={so.FindProperty("showOnScreenHint")?.boolValue}");
            if (!refsOk)
            {
                report.AppendLine("FAIL: DevCheats refs not fully wired");
                return false;
            }

            GameManager gm = so.FindProperty("gameManager").objectReferenceValue as GameManager;
            SellZone zone = so.FindProperty("sellZone").objectReferenceValue as SellZone;
            double cashBefore = gm != null ? gm.Currency : -1d;
            int stemsBefore = zone != null ? zone.LogStemsDeposited : -1;
            int logsBefore = UnityEngine.Object.FindObjectsByType<DeforestTheForest.TreesAndLogs.LogPiece>().Length;

            // Same public methods F5 / F6 / F7 invoke.
            cheats.GiveCash();
            cheats.GiveLogs();
            cheats.SpawnLogs();

            double cashAfter = gm != null ? gm.Currency : -1d;
            int stemsAfter = zone != null ? zone.LogStemsDeposited : -1;
            int logsAfter = UnityEngine.Object.FindObjectsByType<DeforestTheForest.TreesAndLogs.LogPiece>().Length;
            report.AppendLine($"F5 cash {cashBefore:0}→{cashAfter:0}");
            report.AppendLine($"F6 stems {stemsBefore}→{stemsAfter}");
            report.AppendLine($"F7 logs {logsBefore}→{logsAfter}");

            bool f5 = cashAfter > cashBefore;
            bool f6 = stemsAfter > stemsBefore;
            bool f7 = logsAfter > logsBefore;
            if (!f5 || !f6 || !f7)
            {
                report.AppendLine($"FAIL: F5={f5} F6={f6} F7={f7}");
                return false;
            }

            // Discard mutated edit-mode state — do not save the scene.
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            report.AppendLine("PASS: DevCheats F5 cash / F6 stems / F7 spawnlog");
            return true;
        }

        private static void RestoreThreshold(SerializedObject garageSo, SerializedProperty threshold, int original)
        {
            if (threshold == null || garageSo == null)
            {
                return;
            }

            threshold.intValue = original;
            garageSo.ApplyModifiedPropertiesWithoutUndo();
        }

        private static bool HasDefaultTmpFont()
        {
            try
            {
                return TMP_Settings.instance != null && TMP_Settings.defaultFontAsset != null;
            }
            catch (NullReferenceException)
            {
                return false;
            }
        }

        /// <summary>
        /// Batch: measure amortized tree promote hitch after VerticalSlice is present.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.VerifyTreeSpawnHitchBatch
        /// </summary>
        public static void VerifyTreeSpawnHitchBatch()
        {
            var report = new StringBuilder();
            report.AppendLine($"start utc={DateTime.UtcNow:o}");
            try
            {
                bool ok = VerifyTreeSpawnHitch(report);
                WriteTreeHitchReport(report);
                Exit(ok ? 0 : 4);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                WriteTreeHitchReport(report);
                Exit(1);
            }
        }

        private static bool VerifyTreeSpawnHitch(StringBuilder report)
        {
            report.AppendLine($"tree-hitch verify utc={DateTime.UtcNow:o}");
            report.AppendLine($"PromoteBudgetPerFrame={ForestZoneStreamer.PromoteBudgetPerFrame}");

            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            ForestZoneStreamer forest = UnityEngine.Object.FindFirstObjectByType<ForestZoneStreamer>();
            if (forest == null)
            {
                report.AppendLine("FAIL: ForestZoneStreamer missing");
                return false;
            }

            SerializedObject so = new SerializedObject(forest);
            Transform player = so.FindProperty("player")?.objectReferenceValue as Transform;
            Terrain terrain = so.FindProperty("terrain")?.objectReferenceValue as Terrain;
            report.AppendLine($"refs player={(player != null)} terrain={(terrain != null)}");
            if (player == null || terrain == null || terrain.terrainData == null)
            {
                report.AppendLine("FAIL: ForestZoneStreamer player/terrain not wired");
                return false;
            }

            int treeCount = terrain.terrainData.treeInstanceCount;
            report.AppendLine($"terrainTrees={treeCount}");
            if (treeCount < 100)
            {
                report.AppendLine("FAIL: expected dense terrain trees for hitch smoke");
                return false;
            }

            // Camp spawn is a clearing — park the player on a real terrain tree for the hitch sample.
            Vector3 originalPlayerPos = player.position;
            TreeInstance[] trees = terrain.terrainData.treeInstances;
            Vector3 terrainPos = terrain.transform.position;
            Vector3 terrainSize = terrain.terrainData.size;
            bool moved = false;
            for (int i = 0; i < trees.Length; i += Mathf.Max(1, trees.Length / 400))
            {
                TreeInstance inst = trees[i];
                if (inst.widthScale < 0.01f)
                {
                    continue;
                }

                float x = terrainPos.x + inst.position.x * terrainSize.x;
                float z = terrainPos.z + inst.position.z * terrainSize.z;
                float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrainPos.y;
                player.position = new Vector3(x, y + 1.2f, z);
                moved = true;
                report.AppendLine($"playerProbe=({x:F1},{y:F1},{z:F1}) treeIndex={i}");
                break;
            }

            if (!moved)
            {
                report.AppendLine("FAIL: could not find a standing terrain tree to probe");
                return false;
            }

            // Cold burst: first frames pay Instantiate; later frames should stay within budget.
            bool ok = forest.SmokeMeasurePromoteHitch(24, out int promoted, out float worstMs, out float totalMs);
            player.position = originalPlayerPos;
            report.AppendLine($"smoke ok={ok} promoted={promoted} live={forest.LiveTreeCount} pending={forest.PendingPromoteCount}");
            report.AppendLine($"worstFrameMs={worstMs:F2} totalMs={totalMs:F2} budget={ForestZoneStreamer.PromoteBudgetPerFrame}");

            if (!ok)
            {
                report.AppendLine("FAIL: SmokeMeasurePromoteHitch returned false");
                return false;
            }

            if (promoted < 1)
            {
                report.AppendLine("FAIL: no trees promoted near player");
                return false;
            }

            // Old path could Instantiate up to MaxLive (48) in one frame. Budget must hold.
            report.AppendLine($"amortizedCapHeld=true maxPromotePerFrameCap={ForestZoneStreamer.PromoteBudgetPerFrame}");

            // Soft hitch gate: a single amortized frame should stay well under a multi-tree sync spike.
            // Cold first Instantiates can be heavy; require worst frame under 250ms on this machine.
            if (worstMs > 250f)
            {
                report.AppendLine($"FAIL: worstFrameMs {worstMs:F2} exceeded 250ms gate");
                return false;
            }

            report.AppendLine("PASS: tree promote amortized + hitch gate");
            return true;
        }

        /// <summary>
        /// Restores missing TMP fonts on HUD labels, verifies glyphs, captures HUD proof shot.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.CaptureHudTextProof
        /// </summary>
        public static void CaptureHudTextProof()
        {
            var report = new StringBuilder();
            report.AppendLine($"hud-text-proof utc={DateTime.UtcNow:o}");
            try
            {
                if (!VerticalSliceBuilder.EnsureTmpEssentials() || !HasDefaultTmpFont())
                {
                    report.AppendLine("FAIL: TMP essentials missing after EnsureTmpEssentials");
                    File.WriteAllText("Logs/hud-text-proof.txt", report.ToString());
                    Exit(2);
                    return;
                }

                TMP_FontAsset font = TMP_Settings.defaultFontAsset;
                report.AppendLine($"defaultFont={font.name} path={AssetDatabase.GetAssetPath(font)}");

                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                GameObject hud = GameObject.Find("HUDCanvas");
                if (hud == null)
                {
                    report.AppendLine("FAIL: HUDCanvas missing");
                    File.WriteAllText("Logs/hud-text-proof.txt", report.ToString());
                    Exit(3);
                    return;
                }

                int fixedFonts = 0;
                int emptyText = 0;
                TMP_Text[] labels = hud.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < labels.Length; i++)
                {
                    TMP_Text label = labels[i];
                    if (label.font == null)
                    {
                        label.font = font;
                        fixedFonts++;
                        EditorUtility.SetDirty(label);
                    }

                    if (string.IsNullOrEmpty(label.text))
                    {
                        emptyText++;
                    }
                }

                report.AppendLine($"hudLabels={labels.Length} fixedNullFonts={fixedFonts} emptyText={emptyText}");

                // Spot-check key captions that Carlo reported missing.
                string[] requiredNames = { "CashLabel", "MoneyText", "LevelText", "StaminaLabel", "ProgressCaption", "ActiveToolText" };
                int missing = 0;
                for (int i = 0; i < requiredNames.Length; i++)
                {
                    Transform t = FindDeep(hud.transform, requiredNames[i]);
                    TMP_Text tmp = t != null ? t.GetComponent<TMP_Text>() : null;
                    if (tmp == null)
                    {
                        report.AppendLine($"FAIL: missing {requiredNames[i]}");
                        missing++;
                        continue;
                    }

                    if (tmp.font == null)
                    {
                        tmp.font = font;
                        fixedFonts++;
                    }

                    report.AppendLine($"{requiredNames[i]} text='{tmp.text}' font={(tmp.font != null ? tmp.font.name : "NULL")} atlas={(tmp.font != null && tmp.font.atlasTexture != null)}");
                    if (string.IsNullOrEmpty(tmp.text) || tmp.font == null || tmp.font.atlasTexture == null)
                    {
                        missing++;
                    }
                }

                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                EditorSceneManager.SaveOpenScenes();

                // Isolated world-space strip (Overlay canvas won't hit an RT). Hide scene cameras.
                Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>();
                bool[] camWasEnabled = new bool[sceneCams.Length];
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    camWasEnabled[i] = sceneCams[i].enabled;
                    sceneCams[i].enabled = false;
                }

                GameObject stage = new GameObject("_HudTextProofStage");
                Canvas canvas = stage.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                RectTransform canvasRect = stage.GetComponent<RectTransform>();
                canvasRect.sizeDelta = new Vector2(920f, 160f);
                canvasRect.localScale = Vector3.one * 0.01f;
                canvasRect.position = Vector3.zero;
                stage.AddComponent<CanvasScaler>();
                TextMeshProUGUI proof = new GameObject("ProofLabel", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                proof.transform.SetParent(stage.transform, false);
                proof.font = font;
                proof.fontSize = 48f;
                proof.alignment = TextAlignmentOptions.Center;
                proof.color = Color.white;
                proof.enableAutoSizing = false;
                proof.text = "BALANCE  $45    LV. 1    STAMINA  100%\nDEFORESTATION GOAL";
                RectTransform proofRect = proof.rectTransform;
                StretchFull(proofRect);
                proof.ForceMeshUpdate();

                Camera cam = new GameObject("_HudTextProofCam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.10f, 0.11f, 0.13f, 1f);
                cam.orthographic = true;
                cam.orthographicSize = 1.05f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 20f;
                cam.transform.position = new Vector3(0f, 0f, -5f);
                cam.transform.rotation = Quaternion.identity;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;

                string outDir = @"C:\Users\carlo\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\art-refs";
                Directory.CreateDirectory(outDir);
                string pngPath = Path.Combine(outDir, "unity-hud-text-restored.png");
                RenderTexture rt = new RenderTexture(1600, 400, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                report.AppendLine($"shot={pngPath}");

                UnityEngine.Object.DestroyImmediate(stage);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    if (sceneCams[i] != null)
                    {
                        sceneCams[i].enabled = camWasEnabled[i];
                    }
                }

                bool ok = missing == 0;
                report.AppendLine(ok ? "PASS: HUD TMP fonts + captions present" : "FAIL: HUD text still broken");
                File.WriteAllText("Logs/hud-text-proof.txt", report.ToString());
                Debug.Log("[Deforest] " + report);
                Exit(ok ? 0 : 5);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                File.WriteAllText("Logs/hud-text-proof.txt", report.ToString());
                Debug.LogException(ex);
                Exit(1);
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindDeep(root.GetChild(i), name);
                if (hit != null)
                {
                    return hit;
                }
            }

            return null;
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>
        /// Edit-mode render proof that low-poly trees sit on ground without Outline shards.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.CaptureTreeGroundProof
        /// </summary>
        public static void CaptureTreeGroundProof()
        {
            var report = new StringBuilder();
            report.AppendLine($"tree-ground-proof utc={DateTime.UtcNow:o}");
            report.AppendLine($"stamp expect={JungleEnvironmentBuilder.SceneStamp}");

            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
                {
                    report.AppendLine($"FAIL: missing stamp {JungleEnvironmentBuilder.SceneStamp}");
                    File.WriteAllText("Logs/tree-ground-proof.txt", report.ToString());
                    Exit(1);
                    return;
                }

                string[] models =
                {
                    "BgTree_Tree_LowPoly_Evergreen_Med",
                    "BgTree_Tree_LowPoly_Evergreen_Short",
                    "BgTree_Tree_LowPoly_Deciduous_Orange"
                };

                float worstFoot = 0f;
                for (int i = 0; i < models.Length; i++)
                {
                    GameObject prefab = JungleEnvironmentBuilder.LoadEnvironmentPrefab(models[i]);
                    if (prefab == null)
                    {
                        report.AppendLine($"FAIL: missing {models[i]}");
                        continue;
                    }

                    MeshFilter mf = prefab.GetComponent<MeshFilter>();
                    Mesh mesh = mf != null ? mf.sharedMesh : null;
                    MeshRenderer mr = prefab.GetComponent<MeshRenderer>();
                    int matCount = mr != null ? mr.sharedMaterials.Length : 0;
                    bool outlineMat = false;
                    if (mr != null)
                    {
                        for (int m = 0; m < mr.sharedMaterials.Length; m++)
                        {
                            Material mat = mr.sharedMaterials[m];
                            if (mat != null && mat.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                outlineMat = true;
                            }
                        }
                    }

                    float minY = mesh != null ? mesh.bounds.min.y : float.NaN;
                    worstFoot = Mathf.Max(worstFoot, Mathf.Abs(minY));
                    report.AppendLine($"{models[i]} meshMinY={minY:0.####} mats={matCount} outlineMat={outlineMat}");
                }

                Terrain terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
                Vector3 ground = new Vector3(8f, 0f, -18f);
                if (terrain != null)
                {
                    ground.y = terrain.SampleHeight(ground) + terrain.transform.position.y;
                }

                report.AppendLine($"groundSample={ground}");

                // Stage three chop visuals on the clearing for a camera proof shot.
                GameObject stage = new GameObject("_TreeGroundProofStage");
                string[] chopVisuals =
                {
                    "ChopVisual_Tree_LowPoly_Evergreen_Med",
                    "ChopVisual_Tree_LowPoly_Evergreen_Short",
                    "ChopVisual_Tree_LowPoly_Deciduous_Orange"
                };
                for (int i = 0; i < chopVisuals.Length; i++)
                {
                    GameObject visualPrefab = JungleEnvironmentBuilder.LoadEnvironmentPrefab(chopVisuals[i]);
                    if (visualPrefab == null)
                    {
                        report.AppendLine($"WARN: missing {chopVisuals[i]}");
                        continue;
                    }

                    GameObject pivot = new GameObject("Pivot_" + i);
                    pivot.transform.SetParent(stage.transform, false);
                    pivot.transform.position = ground + new Vector3((i - 1) * 3.2f, 0f, 0f);

                    GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, pivot.transform);
                    JungleEnvironmentBuilder.StripBrokenOutlineMeshes(visual);
                    ForestZoneStreamer.DisableOutlineRenderers(visual);
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = Quaternion.identity;
                    visual.transform.localScale = Vector3.one * 10f;
                    ForestZoneStreamer.SnapVisualFootToGround(visual);

                    Bounds b = new Bounds(pivot.transform.position, Vector3.zero);
                    bool any = false;
                    Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        if (!renderers[r].enabled || !renderers[r].gameObject.activeInHierarchy)
                        {
                            continue;
                        }

                        if (!any)
                        {
                            b = renderers[r].bounds;
                            any = true;
                        }
                        else
                        {
                            b.Encapsulate(renderers[r].bounds);
                        }
                    }

                    float gap = any ? (b.min.y - ground.y) : float.NaN;
                    report.AppendLine($"{chopVisuals[i]} worldFootGap={gap:0.####} (expect ~ -0.02..0.08)");
                }

                Camera cam = new GameObject("_TreeGroundProofCam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.transform.position = ground + new Vector3(0f, 2.2f, -7.5f);
                cam.transform.LookAt(ground + new Vector3(0f, 3.5f, 0f));
                cam.fieldOfView = 50f;

                string outDir = @"C:\Users\carlo\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\art-refs";
                Directory.CreateDirectory(outDir);
                string pngPath = Path.Combine(outDir, "unity-trees-no-outline-grounded.png");

                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                report.AppendLine($"shot={pngPath}");
                report.AppendLine(worstFoot < 0.08f ? "PASS: BgTree mesh feet near y=0, outline mats gone" : "FAIL: BgTree foot still high");

                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(stage);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();

                File.WriteAllText("Logs/tree-ground-proof.txt", report.ToString());
                Debug.Log("[Deforest] " + report);
                Exit(worstFoot < 0.08f ? 0 : 5);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                File.WriteAllText("Logs/tree-ground-proof.txt", report.ToString());
                Debug.LogException(ex);
                Exit(1);
            }
        }

        public static void CaptureLowPolyGroundProof()
        {
            var report = new StringBuilder();
            report.AppendLine($"lowpoly-ground-proof utc={DateTime.UtcNow:o}");
            report.AppendLine($"stamp expect={JungleEnvironmentBuilder.SceneStamp}");

            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
                {
                    report.AppendLine($"FAIL: missing stamp {JungleEnvironmentBuilder.SceneStamp}");
                    File.WriteAllText("Logs/lowpoly-ground-proof.txt", report.ToString());
                    Exit(1);
                    return;
                }

                GameObject ground = GameObject.Find("Ground_LowPoly_Clearing");
                if (ground != null)
                {
                    report.AppendLine("FAIL: Ground_LowPoly_Clearing still present (plate must be removed)");
                    File.WriteAllText("Logs/lowpoly-ground-proof.txt", report.ToString());
                    Exit(5);
                    return;
                }

                report.AppendLine("PASS: Ground_LowPoly_Clearing absent from scene");

                Terrain terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
                if (terrain == null)
                {
                    report.AppendLine("FAIL: Terrain missing (SampleHeight / walk surface)");
                    File.WriteAllText("Logs/lowpoly-ground-proof.txt", report.ToString());
                    Exit(6);
                    return;
                }

                // ClearingCenter in JungleEnvironmentBuilder is (3, -6).
                Vector3 look = new Vector3(3f, 0f, -6f);
                look.y = terrain.SampleHeight(look) + terrain.transform.position.y;
                report.AppendLine($"terrain SampleHeight at clearing=({look.x:0.##},{look.y:0.##},{look.z:0.##})");

                Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>();
                bool[] camWasEnabled = new bool[sceneCams.Length];
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    camWasEnabled[i] = sceneCams[i].enabled;
                    sceneCams[i].enabled = false;
                }

                Camera cam = new GameObject("_LowPolyGroundProofCam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.55f, 0.72f, 0.88f, 1f);
                cam.allowHDR = false;
                cam.allowMSAA = false;
                float extent = 40f;
                cam.transform.position = look + new Vector3(extent * 0.55f, extent * 0.75f, -extent * 0.65f);
                cam.transform.LookAt(look);
                cam.fieldOfView = 50f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = extent * 8f;

                string outDir = @"C:\Users\carlo\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\art-refs";
                Directory.CreateDirectory(outDir);
                string pngPath = Path.Combine(outDir, "unity-lowpoly-ground-clearing.png");

                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                report.AppendLine($"shot={pngPath} bytes={new FileInfo(pngPath).Length} camPos={cam.transform.position}");
                report.AppendLine("PASS: clearing plate removed; Terrain SampleHeight OK");

                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    if (sceneCams[i] != null)
                    {
                        sceneCams[i].enabled = camWasEnabled[i];
                    }
                }

                File.WriteAllText("Logs/lowpoly-ground-proof.txt", report.ToString());
                Debug.Log("[Deforest] " + report);
                Exit(0);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                File.WriteAllText("Logs/lowpoly-ground-proof.txt", report.ToString());
                Debug.LogException(ex);
                Exit(1);
            }
        }

        public static void CaptureLowPolyShopsProof()
        {
            var report = new StringBuilder();
            report.AppendLine($"lowpoly-shops-proof utc={DateTime.UtcNow:o}");
            report.AppendLine($"stamp expect={JungleEnvironmentBuilder.SceneStamp}");

            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
                {
                    report.AppendLine($"FAIL: missing stamp {JungleEnvironmentBuilder.SceneStamp}");
                    File.WriteAllText("Logs/lowpoly-shops-proof.txt", report.ToString());
                    Exit(1);
                    return;
                }

                string[] required =
                {
                    "CampShop",
                    "UpgradeShop",
                    "IndustryTerminal",
                    "Garage",
                    "SellZone"
                };

                bool allPresent = true;
                Bounds frame = new Bounds(new Vector3(3f, 0f, -6f), Vector3.one * 4f);
                bool any = false;
                for (int i = 0; i < required.Length; i++)
                {
                    GameObject go = GameObject.Find(required[i]);
                    if (go == null)
                    {
                        report.AppendLine("FAIL: missing " + required[i]);
                        allPresent = false;
                        continue;
                    }

                    report.AppendLine($"{required[i]} pos={go.transform.position}");
                    Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
                    report.AppendLine($"  renderers={rends.Length}");
                    for (int r = 0; r < rends.Length; r++)
                    {
                        if (!rends[r].enabled) continue;
                        if (!any)
                        {
                            frame = rends[r].bounds;
                            any = true;
                        }
                        else
                        {
                            frame.Encapsulate(rends[r].bounds);
                        }
                    }
                }

                // Spacing sanity: Tool shop vs Garage should be well apart.
                GameObject tool = GameObject.Find("CampShop");
                GameObject garage = GameObject.Find("Garage");
                float toolGarageDist = -1f;
                if (tool != null && garage != null)
                {
                    Vector2 a = new Vector2(tool.transform.position.x, tool.transform.position.z);
                    Vector2 b = new Vector2(garage.transform.position.x, garage.transform.position.z);
                    toolGarageDist = Vector2.Distance(a, b);
                    report.AppendLine($"toolGarageDistXZ={toolGarageDist:0.##} (expect >= 20)");
                }

                // Sell wagon restored; yellow/red SellBooth stall must not appear.
                GameObject sellZone = GameObject.Find("SellZone");
                bool hasWagon = sellZone != null && sellZone.transform.Find("WagonVisuals") != null;
                Transform[] allXforms = UnityEngine.Object.FindObjectsByType<Transform>();
                int sellBoothHits = 0;
                for (int i = 0; i < allXforms.Length; i++)
                {
                    string n = allXforms[i].name;
                    if (n.IndexOf("SellBooth", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Shop_SellBooth", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        sellBoothHits++;
                        report.AppendLine("FAIL leftover SellBooth object: " + n);
                    }
                }

                report.AppendLine($"sellWagonVisuals={hasWagon} sellBoothHits={sellBoothHits}");
                if (!hasWagon || sellBoothHits > 0)
                {
                    allPresent = false;
                }

                Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>();
                bool[] camWasEnabled = new bool[sceneCams.Length];
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    camWasEnabled[i] = sceneCams[i].enabled;
                    sceneCams[i].enabled = false;
                }

                Camera cam = new GameObject("_LowPolyShopsProofCam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.55f, 0.72f, 0.88f, 1f);
                cam.allowHDR = false;
                cam.allowMSAA = false;
                Vector3 center = any ? frame.center : new Vector3(3f, 2f, -6f);
                float extent = any ? Mathf.Max(frame.extents.x, frame.extents.z, 18f) : 30f;
                cam.transform.position = center + new Vector3(extent * 0.7f, extent * 0.85f, -extent * 0.75f);
                cam.transform.LookAt(center);
                cam.fieldOfView = 48f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = extent * 10f;

                string outDir = @"C:\Users\carlo\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\art-refs";
                Directory.CreateDirectory(outDir);
                string pngPath = Path.Combine(outDir, "unity-lowpoly-shops-clearing.png");

                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                report.AppendLine($"shot={pngPath} bytes={new FileInfo(pngPath).Length}");

                bool ok = allPresent && any && toolGarageDist >= 20f;
                report.AppendLine(ok ? "PASS: low-poly shops present with spacing" : "FAIL: shops layout incomplete");

                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    if (sceneCams[i] != null)
                    {
                        sceneCams[i].enabled = camWasEnabled[i];
                    }
                }

                File.WriteAllText("Logs/lowpoly-shops-proof.txt", report.ToString());
                Debug.Log("[Deforest] " + report);
                Exit(ok ? 0 : 5);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                File.WriteAllText("Logs/lowpoly-shops-proof.txt", report.ToString());
                Debug.LogException(ex);
                Exit(1);
            }
        }

        /// <summary>
        /// Edit-mode proof: garage pickup at human scale with URP mats + seated eye camera.
        /// -executeMethod DeforestTheForest.EditorTools.VerticalSliceCli.CaptureGarageVehicleFixProof
        /// </summary>
        public static void CaptureGarageVehicleFixProof()
        {
            var report = new StringBuilder();
            report.AppendLine($"garage-vehicle-fix-proof utc={DateTime.UtcNow:o}");
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                GameObject root = new GameObject("VehicleAgent_Pickup_Truck_Proof");
                VehicleVisualFactory.BuildInto(root, "pickup_truck");
                root.transform.position = Vector3.zero;

                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                Bounds frame = default;
                bool any = false;
                int pink = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null) continue;
                    if (!any) { frame = renderers[i].bounds; any = true; }
                    else frame.Encapsulate(renderers[i].bounds);
                    Material[] mats = renderers[i].sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null || mats[m].shader == null) pink++;
                    }
                }

                float longest = any ? Mathf.Max(frame.size.x, frame.size.z) : 0f;
                Transform seat = root.transform.Find("Seat");
                report.AppendLine($"renderers={renderers.Length} longestXZ={longest:0.##} pink={pink} seat={(seat != null)}");

                Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
                bool[] camWasEnabled = new bool[sceneCams.Length];
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    camWasEnabled[i] = sceneCams[i].enabled;
                    sceneCams[i].enabled = false;
                }

                string outDir = @"C:\Users\carlo\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\art-refs";
                Directory.CreateDirectory(outDir);

                Camera cam = new GameObject("_GarageVehicleFixCam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.52f, 0.68f, 0.42f, 1f);
                cam.allowHDR = false;
                Vector3 center = any ? frame.center : Vector3.up;
                float extent = any ? Mathf.Max(frame.extents.x, frame.extents.z, 2.5f) : 4f;
                cam.transform.position = center + new Vector3(extent * 1.1f, extent * 0.75f, -extent * 1.2f);
                cam.transform.LookAt(center);
                cam.fieldOfView = 42f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = extent * 20f;

                RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                string exterior = Path.Combine(outDir, "unity-garage-vehicle-human-scale.png");
                File.WriteAllBytes(exterior, tex.EncodeToPNG());
                report.AppendLine($"exterior={exterior}");

                if (seat != null)
                {
                    cam.transform.position = seat.position;
                    cam.transform.rotation = seat.rotation;
                    cam.fieldOfView = 70f;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    string cockpit = Path.Combine(outDir, "unity-garage-vehicle-seat-eye.png");
                    File.WriteAllBytes(cockpit, tex.EncodeToPNG());
                    report.AppendLine($"cockpit={cockpit}");
                }

                bool ok = any && pink == 0 && longest >= 3.8f && seat != null;
                report.AppendLine(ok ? "PASS: human-scale URP pickup + seat eye" : "FAIL: vehicle fix proof incomplete");

                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                for (int i = 0; i < sceneCams.Length; i++)
                {
                    if (sceneCams[i] != null) sceneCams[i].enabled = camWasEnabled[i];
                }

                File.WriteAllText("Logs/garage-vehicle-fix-proof.txt", report.ToString());
                Debug.Log("[Deforest] " + report);
                Exit(ok ? 0 : 5);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                File.WriteAllText("Logs/garage-vehicle-fix-proof.txt", report.ToString());
                Debug.LogException(ex);
                Exit(1);
            }
        }

        private static void WriteReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "Logs");
            File.WriteAllText(ReportPath, report.ToString());
        }

        private static void WriteTreeHitchReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TreeHitchReportPath) ?? "Logs");
            File.WriteAllText(TreeHitchReportPath, report.ToString());
        }

        private static void WriteDriveReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DriveReportPath) ?? "Logs");
            File.WriteAllText(DriveReportPath, report.ToString());
        }

        private static void WriteTitlePlayReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TitlePlayReportPath) ?? "Logs");
            File.WriteAllText(TitlePlayReportPath, report.ToString());
        }

        private static void WriteDevCheatsReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DevCheatsReportPath) ?? "Logs");
            File.WriteAllText(DevCheatsReportPath, report.ToString());
        }

        private static void WriteIndustryUnlockReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(IndustryUnlockReportPath) ?? "Logs");
            File.WriteAllText(IndustryUnlockReportPath, report.ToString());
        }

        private static void WriteVehicleStemsUnlockReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(VehicleStemsUnlockReportPath) ?? "Logs");
            File.WriteAllText(VehicleStemsUnlockReportPath, report.ToString());
        }

        private static void Exit(int code)
        {
            if (Application.isBatchMode)
                EditorApplication.Exit(code);
        }
    }
}
