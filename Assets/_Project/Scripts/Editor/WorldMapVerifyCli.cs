#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Map;
using DeforestTheForest.Vehicles;
using DeforestTheForest.World;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// End-to-end verification + 1920x1080 screenshot capture for WorldMapScreenUI, MinimapHudUI,
    /// MapDataProvider (both 1400m scene and 6144m baked WorldMap_4096.png), and MapMarkerRegistry.
    ///
    /// CLI entrypoints (invoke without -quit and without -nographics; exits itself):
    ///   -executeMethod DeforestTheForest.EditorTools.WorldMapVerifyCli.SetupAndRebuildScene
    ///   -executeMethod DeforestTheForest.EditorTools.WorldMapVerifyCli.RunAll
    ///   -executeMethod DeforestTheForest.EditorTools.WorldMapVerifyCli.RunTestsOnly
    /// </summary>
    public static class WorldMapVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/world-map-verify-report.txt";
        private const string WindowsStoreMediaDir =
            @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\map-ui";
        private const string LinuxStoreMediaDir =
            "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/map-ui";

        private enum Phase
        {
            Idle = 0,
            WaitIntro = 1,
            WaitPostIntro = 2,
            RunChecks = 3,
            Done = 4
        }

        private static readonly StringBuilder Report = new StringBuilder();
        private static Phase _phase;
        private static int _frames;
        private static bool _failed;
        private static bool _captureShots;
        private static string _mediaDir;
        private static float _postIntroElapsed;

        private static RainforestIntro _intro;
        private static FirstPersonController _player;
        private static EconomyManager _economy;
        private static GameplayHudController _hud;
        private static WorldMapScreenUI _worldMap;
        private static MinimapHudUI _minimap;
        private static Camera _verifyCam;

        public static void SetupAndRebuildScene()
        {
            bool batch = Application.isBatchMode;
            try
            {
                VerticalSliceBuilder.Build();
                Debug.Log("[WorldMapVerify] SetupAndRebuildScene complete.");
                if (batch) EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (batch) EditorApplication.Exit(1);
            }
        }

        [MenuItem("Tools/Deforest/Map/Verify World Map UI (PlayMode + Capture)")]
        public static void RunAll()
        {
            _captureShots = true;
            StartVerify();
        }

        [MenuItem("Tools/Deforest/Map/Verify World Map UI (Tests Only)")]
        public static void RunTestsOnly()
        {
            _captureShots = false;
            StartVerify();
        }

        private static void StartVerify()
        {
            Report.Clear();
            _failed = false;
            _mediaDir = ResolveMediaDir();
            if (_captureShots)
            {
                Directory.CreateDirectory(_mediaDir);
            }

            Report.AppendLine($"world-map-ui verify utc={DateTime.UtcNow:o}");
            Report.AppendLine($"unity={Application.unityVersion} mediaDir={_mediaDir} capture={_captureShots}");

            VerifyStaticBakedAssets();

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (Object.FindAnyObjectByType<WorldMapScreenUI>(FindObjectsInactive.Include) == null ||
                Object.FindAnyObjectByType<MinimapHudUI>(FindObjectsInactive.Include) == null)
            {
                Debug.LogWarning("[WorldMapVerify] Scene lacks Map UI components; running VerticalSliceBuilder.Build().");
                VerticalSliceBuilder.Build();
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            _phase = Phase.WaitIntro;
            _frames = 0;
            _postIntroElapsed = 0f;

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
        }

        private static void VerifyStaticBakedAssets()
        {
            TextAsset cfg = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Resources/Map/world_map_config.json");
            TextAsset reliefBytes = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Resources/Map/world_relief_257.bytes");
            TextAsset treeBytes = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Resources/Map/world_tree_clusters.bytes");
            Shader reliefShader = Shader.Find("Deforest/MapReliefVertexColor");
            Texture2D t4096 = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.Baked4096AssetPath);
            Texture2D t2048 = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.Baked2048AssetPath);
            Texture2D tMini = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.BakedMinimapAssetPath);
            Texture2D tCont = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.BakedContoursAssetPath);

            Check(cfg != null && !string.IsNullOrEmpty(cfg.text), "Static: world_map_config.json present");
            Check(reliefBytes != null && reliefBytes.bytes.Length == 257 * 257 * 2, $"Static: world_relief_257.bytes ({reliefBytes?.bytes.Length} bytes)");
            Check(treeBytes != null && treeBytes.bytes.Length > 8, $"Static: world_tree_clusters.bytes ({treeBytes?.bytes.Length} bytes)");
            Check(reliefShader != null, "Static: Deforest/MapReliefVertexColor shader compiled");
            Check(t4096 != null && t4096.width == 4096 && t4096.height == 4096, $"Static: WorldMap_4096 ({t4096?.width}x{t4096?.height})");
            Check(t2048 != null && t2048.width == 2048 && t2048.height == 2048, $"Static: WorldMap_2048 ({t2048?.width}x{t2048?.height})");
            Check(tMini != null && tMini.width == 512 && tMini.height == 512, $"Static: WorldMap_Minimap_512 ({tMini?.width}x{tMini?.height})");
            Check(tCont != null && tCont.width == 2048 && tCont.height == 2048, $"Static: WorldMap_Contours_2048 ({tCont?.width}x{tCont?.height})");

            BakedJsonMapDataProvider baked = new BakedJsonMapDataProvider(cfg, t4096, tMini, tCont);
            Check(Mathf.Approximately(baked.Transform.worldSize, 6144f), $"Baked6144 worldSize={baked.Transform.worldSize}");
            Check(baked.GetStaticLandmarks().Count >= 18, $"Baked6144 landmarks+waterfalls+peaks count={baked.GetStaticLandmarks().Count}");
        }

        private static void Check(bool ok, string msg)
        {
            Report.AppendLine((ok ? "PASS " : "FAIL ") + msg);
            if (!ok)
            {
                _failed = true;
                Debug.LogError("[WorldMapVerify] FAIL: " + msg);
            }
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;

            try
            {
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

                        _postIntroElapsed = 0f;
                        _phase = Phase.WaitPostIntro;
                        break;

                    case Phase.WaitPostIntro:
                        _postIntroElapsed += Time.unscaledDeltaTime;
                        if (_intro != null && !_intro.HandoffComplete && _postIntroElapsed < 8f)
                        {
                            return;
                        }

                        if (_postIntroElapsed >= 0.4f)
                        {
                            _phase = Phase.RunChecks;
                        }
                        break;

                    case Phase.RunChecks:
                        ExecuteRuntimeChecks();
                        _phase = Phase.Done;
                        Finish();
                        break;
                }
            }
            catch (Exception ex)
            {
                _failed = true;
                Report.AppendLine("EXCEPTION " + ex);
                Debug.LogException(ex);
                Finish();
            }
        }

        private static void ExecuteRuntimeChecks()
        {
            _player = Object.FindFirstObjectByType<FirstPersonController>();
            _economy = Object.FindFirstObjectByType<EconomyManager>();
            _hud = Object.FindFirstObjectByType<GameplayHudController>();
            _worldMap = WorldMapScreenUI.Instance ?? Object.FindAnyObjectByType<WorldMapScreenUI>(FindObjectsInactive.Include);
            _minimap = MinimapHudUI.Instance ?? Object.FindAnyObjectByType<MinimapHudUI>(FindObjectsInactive.Include);

            Check(_player != null, "Runtime: FirstPersonController found");
            Check(_economy != null, "Runtime: EconomyManager found");
            Check(_hud != null, "Runtime: GameplayHudController found");
            Check(_worldMap != null, "Runtime: WorldMapScreenUI found");
            Check(_minimap != null, "Runtime: MinimapHudUI found");

            if (_worldMap == null || _minimap == null) return;

            // Create dedicated camera for deterministic UI + scene capture
            GameObject camGo = new GameObject("WorldMapVerifyCam");
            _verifyCam = camGo.AddComponent<Camera>();
            _verifyCam.clearFlags = CameraClearFlags.Skybox;
            _verifyCam.nearClipPlane = 0.2f;
            _verifyCam.farClipPlane = 900f;
            _verifyCam.enabled = false;

            // Register a simulated placed garage via MapMarkerRegistry (testing cursor/garage-placeable hook)
            MapMarkerRegistry.RegisterPlacedGarage("test_placed_garage", new Vector3(110f, 0f, 95f), "East Logging Garage");
            Check(MapMarkerRegistry.RegisteredMarkers.Count >= 1, "MapMarkerRegistry: placed garage registered");

            // Spawn a fleet vehicle so vehicle markers show up live
            VehicleFleetManager fleet = VehicleFleetManager.Instance ?? Object.FindFirstObjectByType<VehicleFleetManager>();
            if (fleet != null && fleet.Vehicles.Count == 0 && fleet.Catalog != null && fleet.Catalog.Count > 0)
            {
                fleet.SpawnVehicle(fleet.Catalog[0], new Vector3(26f, 2f, -18f), Quaternion.identity, null);
            }

            // 1. Minimap visible & collision-free relative to CashCard
            Canvas.ForceUpdateCanvases();
            RectTransform miniFrame = _minimap.GetFrameRect();
            Check(miniFrame != null && miniFrame.gameObject.activeInHierarchy, "Minimap: active during live gameplay");

            Transform cashCardTr = _hud.transform.Find("GameplayRoot/HudStatusCluster/CashCard")
                ?? _hud.transform.Find("GameplayRoot/CashCard");
            if (cashCardTr is RectTransform cashRt && miniFrame != null)
            {
                Rect cashR = GetCanvasSpaceRect(cashRt);
                Rect miniR = GetCanvasSpaceRect(miniFrame);
                // Cluster stacks minimap above status strip — allow shared edge, flag only deep overlap.
                Rect cashInset = new Rect(cashR.x + 2f, cashR.y + 2f, Mathf.Max(0f, cashR.width - 4f), Mathf.Max(0f, cashR.height - 4f));
                Rect miniInset = new Rect(miniR.x + 2f, miniR.y + 2f, Mathf.Max(0f, miniR.width - 4f), Mathf.Max(0f, miniR.height - 4f));
                bool overlaps = cashInset.Overlaps(miniInset);
                Check(!overlaps, $"HUD Non-Overlap: CashCard({cashR}) vs Minimap({miniR})");
            }

            // Rotate player yaw to 48 deg NE so North-Up vs Heading-Up difference is unmistakable
            if (_player != null)
            {
                _player.transform.rotation = Quaternion.Euler(0f, 48f, 0f);
            }

            Canvas.ForceUpdateCanvases();
            CaptureUiShot("minimap_hud");

            // 2. Minimap Heading-Up toggle
            _minimap.SetHeadingUp(true);
            Check(_minimap.IsHeadingUp, "Minimap: Heading-Up toggled ON");
            Canvas.ForceUpdateCanvases();
            CaptureUiShot("minimap_heading_up");
            _minimap.SetHeadingUp(false);

            // 3. WorldMap open via GameplayHudController delegation + input lock + money badge
            _hud.SetWorldMapOpen(true);
            Check(_hud.IsWorldMapOpen && _worldMap.IsOpen, "WorldMap: opens via GameplayHudController.SetWorldMapOpen(true)");
            Check(_player == null || _player.IsInputLocked, "WorldMap: locks FirstPersonController input while open");
            Check(miniFrame == null || !miniFrame.gameObject.activeInHierarchy, "Minimap: hidden while WorldMap modal is open");

            if (_economy != null)
            {
                _economy.AddMoney(1250f);
            }

            Canvas.ForceUpdateCanvases();
            string badge = _worldMap.GetMoneyBadgeText();
            Check(!string.IsNullOrEmpty(badge) && badge.Contains("$"), $"WorldMap: money badge renders currency ({badge})");
            Check(_worldMap.Use3DRelief && _worldMap.ReliefRenderer != null, "WorldMap: 3D Relief renderer active by default");
            if (_worldMap.ReliefRenderer != null)
            {
                Check(_worldMap.ReliefRenderer.TargetTexture != null, "WorldMap: 3D Relief RenderTexture created");
                Check(_worldMap.ReliefRenderer.TotalMeshVertices > 10000, $"WorldMap: 3D Relief mesh built ({_worldMap.ReliefRenderer.TotalMeshVertices} verts)");
                Check(!_worldMap.IsTopDown && _worldMap.ReliefRenderer.TiltDegrees >= 45f && _worldMap.ReliefRenderer.TiltDegrees <= 68f,
                    $"WorldMap: tilted 3D diorama camera ({_worldMap.ReliefRenderer.TiltDegrees:0.0} deg)");
            }

            CaptureUiShot("world_map_screen");
            CaptureUiShot("world_map_3d_tilted");

            // 4. Pan, zoom, orbit, and top-down toggle in 3D relief mode
            float zoomBefore = _worldMap.Zoom;
            _worldMap.SetZoom(3.2f);
            _worldMap.PanByPixels(new Vector2(60f, -40f));
            Check(Mathf.Abs(_worldMap.Zoom - 3.2f) < 0.01f && _worldMap.Zoom > zoomBefore, $"WorldMap: 3D zoom updated ({_worldMap.Zoom:0.0}x)");

            if (_worldMap.ReliefRenderer != null)
            {
                float yawBefore = _worldMap.ReliefRenderer.YawDegrees;
                _worldMap.ReliefRenderer.OrbitByDelta(28f, -6f);
                Check(Mathf.Abs(_worldMap.ReliefRenderer.YawDegrees - yawBefore) > 10f,
                    $"WorldMap: 3D orbit updated (yaw={_worldMap.ReliefRenderer.YawDegrees:0.0} deg)");
            }

            _worldMap.SetTopDown(true);
            Check(_worldMap.IsTopDown, "WorldMap: Top-Down mode toggled ON");
            Canvas.ForceUpdateCanvases();
            CaptureUiShot("world_map_3d_topdown");

            _worldMap.SetTopDown(false);
            Check(!_worldMap.IsTopDown, "WorldMap: Top-Down mode toggled OFF (back to 3D tilted)");

            // 5. Fallback 2D baked mode + contour toggle
            _worldMap.SetUse3DRelief(false);
            Check(!_worldMap.Use3DRelief, "WorldMap: 2D baked fallback mode active");
            _worldMap.SetShowContours(false);
            Check(!_worldMap.ShowContours, "WorldMap: contours toggle OFF");
            _worldMap.SetShowContours(true);

            // 6. Switch to 6144m Baked Map Provider & verify real baked WorldMap_4096.png + 3D relief rebuild
            _worldMap.UseBaked6144Provider(true);
            _worldMap.SetZoom(1.4f);
            _worldMap.CenterOnWorld(0f, 0f, 1.4f);
            Check(_worldMap.ActiveProvider != null && _worldMap.ActiveProvider.ProviderId == "baked_6144",
                $"WorldMap: switched to baked_6144 ({_worldMap.ActiveProvider?.MainMapTexture?.name})");
            Canvas.ForceUpdateCanvases();
            CaptureUiShot("world_map_6144_baked");

            _worldMap.SetUse3DRelief(true);
            Check(_worldMap.Use3DRelief, "WorldMap: 3D Relief restored for baked_6144");

            // 7. Close & verify input unlock
            _hud.SetWorldMapOpen(false);
            Check(!_worldMap.IsOpen, "WorldMap: closed cleanly");
            Check(_player == null || !_player.IsInputLocked, "WorldMap: unlocked FirstPersonController input on close");

            MapMarkerRegistry.Unregister("test_placed_garage");
            Object.DestroyImmediate(camGo);
        }

        private static Rect GetCanvasSpaceRect(RectTransform rt)
        {
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            float minX = corners[0].x, maxX = corners[2].x;
            float minY = corners[0].y, maxY = corners[2].y;
            return Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        private static void CaptureUiShot(string fileName)
        {
            if (!_captureShots || _verifyCam == null || _hud == null) return;
            Canvas hudCanvas = _hud.GetComponentInParent<Canvas>();
            if (hudCanvas == null) return;

            RenderMode prevMode = hudCanvas.renderMode;
            Camera prevCam = hudCanvas.worldCamera;
            float prevPlane = hudCanvas.planeDistance;

            _verifyCam.transform.position = new Vector3(12f, 5f, -16f);
            _verifyCam.transform.LookAt(new Vector3(4f, 1.8f, 4f));
            hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            hudCanvas.worldCamera = _verifyCam;
            hudCanvas.planeDistance = 2f;
            Canvas.ForceUpdateCanvases();
            Canvas.ForceUpdateCanvases();

            RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            _verifyCam.targetTexture = rt;
            _verifyCam.Render();
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;
            _verifyCam.targetTexture = null;
            Object.DestroyImmediate(rt);

            Directory.CreateDirectory(_mediaDir);
            File.WriteAllBytes(Path.Combine(_mediaDir, fileName + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            hudCanvas.renderMode = prevMode;
            hudCanvas.worldCamera = prevCam;
            hudCanvas.planeDistance = prevPlane;
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            string dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReportPath, Report.ToString(), Encoding.UTF8);
            Debug.Log($"[WorldMapVerify] Report written to {ReportPath} (failed={_failed})");

            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(_failed ? 1 : 0);
            }
        }

        private static string ResolveMediaDir()
        {
            if (Directory.Exists("/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media"))
            {
                return LinuxStoreMediaDir;
            }

            if ((Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer) &&
                Directory.Exists(@"C:\Users\ytmad"))
            {
                return WindowsStoreMediaDir;
            }

            return Path.GetFullPath("Logs/WorldMapMedia");
        }
    }
}
#endif
