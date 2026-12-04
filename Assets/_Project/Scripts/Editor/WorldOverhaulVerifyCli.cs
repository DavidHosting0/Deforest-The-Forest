#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// End-to-end verification + screenshot capture for the World &amp; Map Overhaul.
    /// -executeMethod DeforestTheForest.EditorTools.WorldOverhaulVerifyCli.RunAll  (no -quit, no -nographics; exits itself)
    /// </summary>
    public static class WorldOverhaulVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/world-overhaul-verify-report.txt";
        private const string MediaDir = @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\world";

        private static readonly StringBuilder Report = new StringBuilder();
        private static int _stage;
        private static int _frames;
        private static bool _failed;
        private static bool _captureShots;

        private static Terrain _terrain;
        private static ForestZoneStreamer _forest;
        private static ForestRenderOptimizer _optimizer;
        private static ResourceNodeStreamer _nodes;
        private static TerrainWearSystem _wear;
        private static WorldFogOfWarSystem _fog;
        private static SaveSystem _save;
        private static GameplayHudController _hud;
        private static FirstPersonController _player;
        private static RainforestIntro _intro;

        public static void RunAll()
        {
            _captureShots = true;
            StartVerify();
        }

        public static void RunTestsOnly()
        {
            _captureShots = false;
            StartVerify();
        }

        private static void StartVerify()
        {
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Report.Clear();
            Report.AppendLine($"world-overhaul verify utc={DateTime.UtcNow:o}");
            _stage = 0;
            _frames = 0;
            _failed = false;
            EditorApplication.update -= Tick;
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

        private static void Tick()
        {
            _frames++;
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            if (_stage == 0)
            {
                if (_frames < 8)
                {
                    return;
                }

                _intro = Object.FindAnyObjectByType<RainforestIntro>();
                if (_intro != null)
                {
                    _intro.BeginPlay();
                }

                _stage = 1;
                _frames = 0;
                return;
            }

            if (_stage == 1)
            {
                if (_frames < 12)
                {
                    return;
                }

                BindRefs();
                RunStaticAndQueryChecks();
                RunPersistenceRoundTripCheck();
                if (_captureShots)
                {
                    // Build C1 bridge so bridge screenshot shows built TimberRiverBridge
                    RiverBridgeSite c1 = RiverBridgeSite.Find("C1");
                    if (c1 != null && !c1.IsBuilt)
                    {
                        c1.Build();
                    }

                    // Reveal fog around showcase landmarks for readable aerial overview
                    if (_fog != null)
                    {
                        _fog.RevealCircle(WorldBiomeMap.ClearingCenter, 160f);
                        _fog.RevealCircle(new Vector2(270f, 25f), 140f);
                        _fog.RevealCircle(new Vector2(70f, 395f), 120f);
                        _fog.RevealCircle(new Vector2(-40f, -415f), 115f);
                        _fog.RevealCircle(new Vector2(-105f, -150f), 90f);
                        _fog.RevealCircle(new Vector2(220f, -180f), 90f);
                        _fog.RevealCircle(new Vector2(-280f, 160f), 90f);
                    }
                }

                _stage = 2;
                _frames = 0;
                return;
            }

            if (_stage == 2)
            {
                if (_frames < 10)
                {
                    return;
                }

                if (_captureShots)
                {
                    CaptureAllScreenshots();
                }

                Finish();
            }
        }

        private static void BindRefs()
        {
            _terrain = Object.FindAnyObjectByType<Terrain>();
            _forest = Object.FindAnyObjectByType<ForestZoneStreamer>();
            _optimizer = Object.FindAnyObjectByType<ForestRenderOptimizer>();
            _nodes = Object.FindAnyObjectByType<ResourceNodeStreamer>();
            _wear = Object.FindAnyObjectByType<TerrainWearSystem>();
            _fog = Object.FindAnyObjectByType<WorldFogOfWarSystem>();
            _save = Object.FindAnyObjectByType<SaveSystem>();
            _hud = Object.FindAnyObjectByType<GameplayHudController>();
            _player = Object.FindAnyObjectByType<FirstPersonController>();
        }

        private static void RunStaticAndQueryChecks()
        {
            Check(_terrain != null && _terrain.terrainData != null, "terrain present");
            Check(_forest != null, "ForestZoneStreamer present");
            Check(_optimizer != null, "ForestRenderOptimizer present");
            Check(_nodes != null, "ResourceNodeStreamer present");
            Check(_wear != null, "TerrainWearSystem present");
            Check(_fog != null, "WorldFogOfWarSystem present");
            Check(GameObject.Find("WorldWaterAndCrossings") != null, "WorldWaterAndCrossings present");
            Check(GameObject.Find("WorldMountainsAndCliffs") != null, "WorldMountainsAndCliffs present");

            if (_player != null)
            {
                Transform body = _player.transform.Find("PlayerBody");
                SkinnedMeshRenderer smr = body != null ? body.GetComponentInChildren<SkinnedMeshRenderer>() : null;
                bool upright = body != null && Mathf.Abs(Mathf.DeltaAngle(body.eulerAngles.x, 0f)) < 10f && Mathf.Abs(Mathf.DeltaAngle(body.eulerAngles.z, 0f)) < 10f;
                bool normalScale = smr != null && smr.bounds.size.y > 1.0f && smr.bounds.size.magnitude < 4.0f;
                Check(upright && normalScale,
                    $"PlayerBody upright & bounded rot={(body != null ? body.eulerAngles.ToString("F1") : "null")} boundsSize={(smr != null ? smr.bounds.size.ToString("F2") : "null")}");
            }

            int treeCount = _terrain != null && _terrain.terrainData != null ? _terrain.terrainData.treeInstanceCount : 0;
            Check(treeCount >= 55000 && treeCount <= 65000, $"finite tree count={treeCount} (expect 55k..65k)");
            Check(ForestZoneStreamer.ClearGoal == treeCount, $"ForestZoneStreamer.ClearGoal={ForestZoneStreamer.ClearGoal} matches treeCount");
            Check(_terrain != null && _terrain.terrainData.treePrototypes.Length == TreeVariantCatalog.TotalPrototypeCount,
                $"terrain prototypes={(_terrain != null ? _terrain.terrainData.treePrototypes.Length : 0)} (expect {TreeVariantCatalog.TotalPrototypeCount})");

            // StarterHouse / Clearing / Road clearance
            int houseTreeViolations = 0;
            int roadTreeViolations = 0;
            if (_terrain != null && _terrain.terrainData != null)
            {
                TreeInstance[] trees = _terrain.terrainData.treeInstances;
                Vector3 origin = _terrain.transform.position;
                Vector3 size = _terrain.terrainData.size;
                for (int i = 0; i < trees.Length; i++)
                {
                    if (trees[i].widthScale <= 0f) continue;
                    float wx = origin.x + trees[i].position.x * size.x;
                    float wz = origin.z + trees[i].position.z * size.z;
                    if (WorldBiomeMap.InStarterHouseArea(wx, wz, 2f)) houseTreeViolations++;
                    if (WorldBiomeMap.ForestRoadDistance(wx, wz) < 4.0f) roadTreeViolations++;
                }
            }

            Check(houseTreeViolations == 0, $"StarterHouse tree clearance violations={houseTreeViolations}");
            Check(roadTreeViolations == 0, $"ForestRoad tree clearance violations={roadTreeViolations}");
            Check(!WorldBiomeMap.TrySampleWaterSurface(WorldBiomeMap.StarterHouseXz.x, WorldBiomeMap.StarterHouseXz.y, out _), "StarterHouse is dry");
            Check(!WorldBiomeMap.TrySampleWaterSurface(WorldBiomeMap.ClearingCenter.x, WorldBiomeMap.ClearingCenter.y, out _), "StarterClearing is dry");

            // Check bridges & water spots
            Check(RiverBridgeSite.Find("C1") != null && RiverBridgeSite.Find("C2") != null && RiverBridgeSite.Find("C3") != null && RiverBridgeSite.Find("C4") != null,
                "RiverBridgeSites C1..C4 present");
            Check(Object.FindObjectsByType<WaterSpotAnchor>().Length == 3, "3 WaterSpotAnchors present");

            // Swamp slow check
            Vector2 swampPt = FindBiomeSamplePoint(BiomeType.SwampMoor);
            Vector3 swampPos = new Vector3(swampPt.x, WorldTerrainQuery.GetGroundHeight(swampPt.x, swampPt.y), swampPt.y);
            Vector3 clearPos = new Vector3(WorldBiomeMap.ClearingCenter.x, WorldTerrainQuery.GetGroundHeight(WorldBiomeMap.ClearingCenter.x, WorldBiomeMap.ClearingCenter.y), WorldBiomeMap.ClearingCenter.y);
            float swampPlayerMult = WorldTerrainQuery.GetSurfaceSpeedMultiplier(swampPos, false);
            float swampVehMult = WorldTerrainQuery.GetSurfaceSpeedMultiplier(swampPos, true);
            float clearVehMult = WorldTerrainQuery.GetSurfaceSpeedMultiplier(clearPos, true);
            Check(swampPlayerMult < 0.85f && swampVehMult < 0.85f && clearVehMult >= 0.99f,
                $"Swamp speed mults player={swampPlayerMult:F2} vehicle={swampVehMult:F2} clearing={clearVehMult:F2}");

            // Deep water block + bridge crossing check
            Vector2 deepWaterPt = FindDeepWaterPoint();
            Vector3 waterPos = new Vector3(deepWaterPt.x, WorldBiomeMap.WaterY - 1f, deepWaterPt.y);
            Check(WorldTerrainQuery.IsDeepWaterBlocked(waterPos), $"IsDeepWaterBlocked true at deep river ({deepWaterPt.x:0.0},{deepWaterPt.y:0.0})");

            RiverBridgeSite c1 = RiverBridgeSite.Find("C1");
            if (c1 != null)
            {
                Vector3 c1Pos = new Vector3(c1.Crossing.Position.x, c1.Crossing.DeckY, c1.Crossing.Position.y);
                c1.Build();
                Check(c1.IsBuilt && !WorldTerrainQuery.IsDeepWaterBlocked(c1Pos), "Built C1 bridge unblocks river crossing");
            }
        }

        private static void RunPersistenceRoundTripCheck()
        {
            if (_save == null || _forest == null)
            {
                Check(false, "SaveSystem or ForestZoneStreamer missing for persistence test");
                return;
            }

            _save.StartNewGameInSlot(3);
            Check(_forest.TreesFelled == 0, "New game resets felled count to 0");

            // Stamp trail, reveal fog, build C1, fell 1 nearby live tree (if promoted) or test felling persistence
            if (_wear != null)
            {
                _wear.StampTrailSegment(new Vector3(0f, 0f, -6f), new Vector3(12f, 0f, -6f), 1.8f, 0.7f);
            }

            if (_fog != null)
            {
                _fog.RevealCircle(new Vector2(200f, 200f), 45f);
            }

            RiverBridgeSite c1 = RiverBridgeSite.Find("C1");
            if (c1 != null)
            {
                c1.Build();
            }

            // Promote & fell a real tree at a forest probe point
            Vector2 forestPt = FindBiomeSamplePoint(BiomeType.SoftwoodLowlands);
            if (_player != null)
            {
                float py = WorldTerrainQuery.GetGroundHeight(forestPt.x, forestPt.y);
                _player.TeleportTo(new Vector3(forestPt.x, py + 0.5f, forestPt.y), 0f, 0f);
            }

            _forest.SmokeMeasurePromoteHitch(6, out _, out _, out _);
            ChopableTree chop = Object.FindAnyObjectByType<ChopableTree>();
            int expectedFelled = 0;
            if (chop != null)
            {
                chop.ApplyChopHit(new ToolHitInfo
                {
                    Instigator = _player != null ? _player.gameObject : null,
                    Category = ToolCategory.Axe,
                    Power = 9999f,
                    ToolTier = 3,
                    HitPoint = chop.transform.position + Vector3.up,
                    HitNormal = Vector3.back,
                    HitDirection = Vector3.forward
                });
                expectedFelled = _forest.TreesFelled;
            }

            Check(expectedFelled >= 1, $"Felled test tree count={expectedFelled}");

            bool saved = _save.SaveSlot(3, "verify");
            Check(saved, "Saved slot 3");

            // Reset to clean state on slot 2
            _save.StartNewGameInSlot(2);
            Check(_forest.TreesFelled == 0 && (c1 == null || !c1.IsBuilt), "Slot 2 reset cleared felled trees and bridge");

            // Reload slot 3 -> verify finite state & zero regrowth
            bool loaded = _save.LoadGameFromSlot(3);
            Check(loaded, "Reloaded slot 3");
            Check(_forest.TreesFelled == expectedFelled && _forest.GetFelledTerrainIndices().Length == expectedFelled,
                $"Felled persistence matches (felled={_forest.TreesFelled}, indices={_forest.GetFelledTerrainIndices().Length})");
            Check(c1 != null && c1.IsBuilt, "Bridge C1 persisted after reload");
            Check(_fog != null && _fog.IsExplored(200f, 200f), "Fog of War explored state persisted after reload");

            // Restore clean slot 1 & delete test slots
            _save.DeleteSlot(2);
            _save.DeleteSlot(3);
            _save.StartNewGameInSlot(1);
            _save.DeleteSlot(1);
        }

        private static void CaptureAllScreenshots()
        {
            Directory.CreateDirectory(MediaDir);

            // 1. Aerial overview
            Shot("world-overhaul-overview.png", new Vector3(-220f, 240f, -260f), new Vector3(20f, 25f, 10f), 58f);

            // 1b. Mountains fixed verification views (clear ground-level skyline across clearing/P1 + high alpine overview)
            float gY = WorldTerrainQuery.GetGroundHeight(-14f, -34f);
            Shot("world-mountains-fixed-ground.png", new Vector3(-14f, gY + 6.5f, -34f), new Vector3(270f, 44f, 45f), 60f);
            Shot("world-mountains-fixed-overview.png", new Vector3(-430f, 325f, -450f), new Vector3(80f, 28f, 90f), 64f);

            // 2. Starter Clearing + StarterHouse + Road
            Shot("world-overhaul-clearing.png", new Vector3(28f, 18f, -38f), new Vector3(-2f, 4f, 4f), 56f);

            // 3. River crossing C1 with built bridge
            CrossingInfo c1 = WorldBiomeMap.FindCrossing("C1");
            Vector3 c1Pos = new Vector3(c1.Position.x, c1.DeckY, c1.Position.y);
            Shot("world-overhaul-river-bridge.png", c1Pos + new Vector3(24f, 14f, -22f), c1Pos + new Vector3(0f, 1f, 0f), 55f);

            // 4. Swamp & Moor
            Vector2 swamp = FindBiomeSamplePoint(BiomeType.SwampMoor);
            Vector3 swampPos = new Vector3(swamp.x, WorldTerrainQuery.GetGroundHeight(swamp.x, swamp.y), swamp.y);
            Shot("world-overhaul-swamp.png", swampPos + new Vector3(22f, 12f, -22f), swampPos + new Vector3(0f, 2f, 0f), 58f);

            // 5. Burnt Forest
            Vector2 burnt = FindBiomeSamplePoint(BiomeType.BurntForest);
            Vector3 burntPos = new Vector3(burnt.x, WorldTerrainQuery.GetGroundHeight(burnt.x, burnt.y), burnt.y);
            Shot("world-overhaul-burnt-forest.png", burntPos + new Vector3(24f, 11f, -20f), burntPos + new Vector3(0f, 3f, 0f), 58f);

            // 6. Elevated Plateau P1
            Shot("world-overhaul-plateau.png", new Vector3(170f, 38f, -50f), new Vector3(270f, 15f, 25f), 56f);

            // 7. M-key World Map & Fog of War overlay
            if (_hud != null)
            {
                _hud.SetWorldMapOpen(true);
                Canvas hudCanvas = _hud.GetComponentInParent<Canvas>();
                RenderMode prevMode = hudCanvas != null ? hudCanvas.renderMode : RenderMode.ScreenSpaceOverlay;
                Camera prevCam = hudCanvas != null ? hudCanvas.worldCamera : null;
                float prevPlane = hudCanvas != null ? hudCanvas.planeDistance : 100f;

                var go = new GameObject("MapShotCam");
                Camera cam = go.AddComponent<Camera>();
                cam.fieldOfView = 56f;
                cam.nearClipPlane = 0.15f;
                cam.farClipPlane = 1800f;
                cam.clearFlags = CameraClearFlags.Skybox;
                go.transform.position = new Vector3(28f, 18f, -38f);
                go.transform.LookAt(new Vector3(-2f, 4f, 4f));

                if (hudCanvas != null)
                {
                    hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                    hudCanvas.worldCamera = cam;
                    hudCanvas.planeDistance = 2f;
                }

                RenderCameraToPng(cam, Path.Combine(MediaDir, "world-overhaul-map-overlay.png"));

                if (hudCanvas != null)
                {
                    hudCanvas.renderMode = prevMode;
                    hudCanvas.worldCamera = prevCam;
                    hudCanvas.planeDistance = prevPlane;
                }

                Object.DestroyImmediate(go);
                _hud.SetWorldMapOpen(false);
            }
        }

        private static void Shot(string filename, Vector3 from, Vector3 lookAt, float fov)
        {
            var go = new GameObject("WorldOverhaulShotCam");
            Camera cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = 2650f;
            cam.clearFlags = CameraClearFlags.Skybox;
            go.transform.position = from;
            go.transform.LookAt(lookAt);

            RenderCameraToPng(cam, Path.Combine(MediaDir, filename));
            Object.DestroyImmediate(go);
        }

        private static void RenderCameraToPng(Camera cam, string outPath)
        {
            const int w = 1600;
            const int h = 900;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }

        private static Vector2 FindBiomeSamplePoint(BiomeType target)
        {
            for (int r = 60; r <= 560; r += 40)
            {
                for (int a = 0; a < 16; a++)
                {
                    float rad = a * Mathf.PI * 2f / 16f;
                    float wx = Mathf.Cos(rad) * r;
                    float wz = Mathf.Sin(rad) * r;
                    if (WorldBiomeMap.SamplePrimaryBiome(wx, wz) == target
                        && !WorldBiomeMap.TrySampleWaterSurface(wx, wz, out _))
                    {
                        return new Vector2(wx, wz);
                    }
                }
            }

            return new Vector2(120f, 120f);
        }

        private static Vector2 FindDeepWaterPoint()
        {
            for (int z = -500; z <= 500; z += 15)
            {
                for (int x = -500; x <= 500; x += 15)
                {
                    if (WorldBiomeMap.DistanceToNearestCrossing(x, z, out _) < 25f) continue;
                    if (WorldBiomeMap.SampleWaterDepth(x, z) > 1.8f)
                    {
                        return new Vector2(x, z);
                    }
                }
            }

            return new Vector2(-120f, -150f);
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Report.AppendLine(_failed ? "RESULT: FAIL" : "RESULT: PASS");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, Report.ToString(), Encoding.UTF8);
            Debug.Log("[WorldOverhaulVerify]\n" + Report);
            EditorApplication.Exit(_failed ? 1 : 0);
        }
    }
}
#endif
