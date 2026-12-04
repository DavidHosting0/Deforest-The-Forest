#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Play-mode batch test for the starter house hub: log delivery zone sale, belt to sell port, fixed seller state.
    /// -executeMethod DeforestTheForest.EditorTools.StarterHousePlayTest.Run  (no -quit; it exits itself)
    /// </summary>
    public static class StarterHousePlayTest
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/starter-house-play-report.txt";

        private static readonly StringBuilder Report = new StringBuilder();
        private static int _stage;
        private static int _frames;
        private static double _stageStart;
        private static bool _failed;

        private static GameManager _gm;
        private static FactoryManager _factory;
        private static SellZone _primary;
        private static SellZone _delivery;
        private static ProcessingMachine _port;
        private static double _cashBefore;
        private static int _stemsBefore;
        private static ConveyorLine _belt1;
        private static ConveyorLine _belt2;

        public static void Run()
        {
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Report.Clear();
            _stage = 0;
            _frames = 0;
            _failed = false;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void Check(bool ok, string message)
        {
            Report.AppendLine((ok ? "PASS " : "FAIL ") + message);
            if (!ok)
            {
                _failed = true;
            }
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Directory.CreateDirectory("Logs");
            File.WriteAllText(ReportPath, Report.ToString());
            Debug.Log((_failed ? "[Deforest] Starter house play test FAIL\n" : "[Deforest] Starter house play test PASS\n") + Report);
            EditorApplication.Exit(_failed ? 4 : 0);
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            _frames++;
            try
            {
                Step();
            }
            catch (Exception ex)
            {
                Report.AppendLine("EXCEPTION: " + ex);
                _failed = true;
                Finish();
            }
        }

        private static void Step()
        {
            double now = EditorApplication.timeSinceStartup;
            switch (_stage)
            {
                case 0:
                    if (_frames < 90)
                    {
                        return;
                    }

                    _gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
                    _factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
                    GameObject house = GameObject.Find("StarterHouse");
                    GameObject deliveryObj = GameObject.Find("HouseDeliveryZone");
                    GameObject player = GameObject.FindWithTag("Player");
                    Check(_gm != null && _factory != null && house != null && deliveryObj != null && player != null,
                        "scene objects present (GameManager, FactoryManager, StarterHouse, HouseDeliveryZone, Player)");
                    if (_failed)
                    {
                        Finish();
                        return;
                    }

                    _delivery = deliveryObj.GetComponent<SellZone>();
                    foreach (SellZone z in UnityEngine.Object.FindObjectsByType<SellZone>(FindObjectsSortMode.None))
                    {
                        if (z.gameObject.name == "SellZone")
                        {
                            _primary = z;
                        }
                    }

                    Check(_primary != null && _primary != _delivery, "primary wagon SellZone found and distinct from the house delivery zone");
                    int fixedCount = _factory.FixedMachines.Count;
                    Check(fixedCount >= 1, $"FactoryManager registered {fixedCount} fixed sell port machine(s)");
                    _port = fixedCount > 0 ? _factory.FixedMachines[0] : null;
                    Check(_port != null && _port.IsAutoSeller, "port is an auto seller");

                    typeof(FactoryManager).GetField("_unlocked", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(_factory, true);
                    _gm.TryAddCurrency(10000d, "test");
                    _cashBefore = _gm.Currency;
                    _stemsBefore = _primary.LogStemsDeposited;

                    var cc = player.GetComponent<CharacterController>();
                    cc.enabled = false;
                    Transform anchor = house.transform.Find("Anchors/DeliveryZone");
                    player.transform.position = anchor.position + new Vector3(0f, -0.9f, 0f);
                    cc.enabled = true;
                    DevCheats dev = UnityEngine.Object.FindAnyObjectByType<DevCheats>();
                    Check(dev != null, "DevCheats present for log spawning");
                    dev?.SpawnLogs(3);
                    _stageStart = now;
                    _stage = 1;
                    return;

                case 1:
                    if (now - _stageStart < 4.0)
                    {
                        return;
                    }

                    double gained = _gm.Currency - _cashBefore;
                    int stemsGained = _primary.LogStemsDeposited - _stemsBefore;
                    Check(gained > 0d, $"logs dropped in house delivery zone paid out (+{gained:F1})");
                    Check(stemsGained >= 3, $"primary SellZone LogStemsDeposited advanced by {stemsGained} (unlock progress)");

                    GameObject house2 = GameObject.Find("StarterHouse");
                    Transform portT = GameObject.Find("ConveyorSellPort").transform;
                    bool bought1 = _factory.TryPurchaseBelt("belt_standard");
                    bool bought2 = _factory.TryPurchaseBelt("belt_standard");
                    Check(bought1 && bought2, "bought two standard belts");
                    Vector3 p = portT.position;
                    Quaternion rot = Quaternion.Euler(0f, 90f, 0f);
                    Check(_factory.TryPlaceBelt("belt_standard", p + new Vector3(-5.8f, 0f, 0f), rot), "placed belt 1 on the rails");
                    Check(_factory.TryPlaceBelt("belt_standard", p + new Vector3(-3.0f, 0f, 0f), rot), "placed belt 2 next to the port");
                    var belts = new List<ConveyorLine>(UnityEngine.Object.FindObjectsByType<ConveyorLine>(FindObjectsSortMode.None));
                    belts.Sort((a, b) => a.transform.position.x.CompareTo(b.transform.position.x));
                    _belt1 = belts.Count >= 2 ? belts[belts.Count - 2] : null;
                    _belt2 = belts.Count >= 1 ? belts[belts.Count - 1] : null;
                    Check(_belt1 != null && _belt2 != null, $"found placed belts ({belts.Count})");
                    Check(_belt2 != null && _belt2.OutputMachine == _port, "belt 2 auto-linked its output to the sell port");
                    Check(_belt1 != null && _belt1.NextBelt == _belt2, "belt 1 auto-chained into belt 2");
                    _cashBefore = _gm.Currency;
                    for (int i = 0; i < 3; i++)
                    {
                        _belt1?.TryEnqueue(FactoryItemType.RawLog);
                    }

                    _stageStart = now;
                    _stage = 2;
                    _ = house2;
                    return;

                case 2:
                    if (now - _stageStart < 14.0)
                    {
                        return;
                    }

                    double beltGain = _gm.Currency - _cashBefore;
                    Check(beltGain > 0d, $"raw logs carried belt -> sell port were sold (+{beltGain:F1}); belt1 items left {_belt1?.ItemCount}, belt2 {_belt2?.ItemCount}");
                    Finish();
                    return;
            }
        }
    }
}
#endif
