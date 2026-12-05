#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI;
using DeforestTheForest.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Audit + PlayMode confirm: dense WorldNodeCatalog props and TimberRiverBridge visible
    /// in open-world VerticalSlice. Flag: %TEMP%\deforest-run-world-prop-presence.flag
    /// Report: Temp/world-prop-presence-report.txt and %TEMP%\deforest-world-prop-presence-report.txt
    /// Leaves Unity open in Play at a prop vantage (no quit / no relaunch).
    /// </summary>
    public static class WorldPropPresenceCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private static readonly StringBuilder Report = new StringBuilder();
        private static bool _failed;
        private static bool _started;
        private static float _wait;
        private static IEnumerator _routine;

        // Named river crossings from WorldNodeScatterBuilder (C1..C4).
        private static readonly Vector2[] Crossings =
        {
            new Vector2(-100f, -188f), new Vector2(152f, -18f), new Vector2(-55f, 178f), new Vector2(-250f, 255f)
        };

        [InitializeOnLoadMethod]
        private static void Auto()
        {
            EditorApplication.delayCall += TryConsume;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        private static void Poll() => TryConsume();

        private static void TryConsume()
        {
            string flag = Path.Combine(Path.GetTempPath(), "deforest-run-world-prop-presence.flag");
            if (!File.Exists(flag) || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            File.Delete(flag);
            EditorApplication.update -= Poll;
            Run();
        }

        [MenuItem("Tools/Deforest/World/Audit World Prop Presence")]
        public static void Run()
        {
            Report.Clear();
            _failed = false;
            _started = false;
            _wait = 0f;
            Report.AppendLine("world-prop-presence begin");
            RunEditAudit();

            if (!EditorApplication.isPlaying)
            {
                if (File.Exists(ScenePath))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }

                EditorApplication.playModeStateChanged -= OnPlayMode;
                EditorApplication.playModeStateChanged += OnPlayMode;
                EditorApplication.isPlaying = true;
                return;
            }

            EditorApplication.update -= TickWait;
            EditorApplication.update += TickWait;
        }

        private static void RunEditAudit()
        {
            if (File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.GetActiveScene();
                if (!scene.path.Replace('\\', '/').EndsWith("VerticalSlice.unity"))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
            }

            int prefabOk = 0;
            int prefabMissing = 0;
            foreach (string asset in WorldPropBuilder.AssetNames)
            {
                foreach (string variant in WorldPropBuilder.VariantsOf(asset))
                {
                    string path = WorldPropBuilder.PrefabPath(asset, variant);
                    bool ok = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
                    if (ok) prefabOk++;
                    else
                    {
                        prefabMissing++;
                        Report.AppendLine("MISSING_PREFAB " + path);
                    }
                }
            }

            Report.AppendLine($"worldPropPrefabs ok={prefabOk} missing={prefabMissing}");

            GameObject undergrowth = GameObject.Find("Undergrowth");
            Report.AppendLine("legacyUndergrowthGO=" + (undergrowth != null) + " (Play Mode: DecorativeGroundClutterStreamer may spawn Undergrowth)");

            ResourceNodeStreamer streamer = Object.FindAnyObjectByType<ResourceNodeStreamer>();
            WorldNodeCatalog catalog = streamer != null ? streamer.Catalog : null;
            if (catalog == null)
            {
                catalog = AssetDatabase.LoadAssetAtPath<WorldNodeCatalog>(
                    "Assets/_Project/Data/World/WorldNodeCatalog.asset");
            }

            Report.AppendLine("ResourceNodeStreamerInScene=" + (streamer != null));
            Report.AppendLine("catalogAssigned=" + (streamer != null && streamer.Catalog != null));
            Report.AppendLine("catalogCount=" + (catalog != null ? catalog.Count : 0));

            int bridgeNodes = 0;
            if (catalog != null && catalog.Definitions != null)
            {
                for (int d = 0; d < catalog.Definitions.Length; d++)
                {
                    ResourceNodeDefinition def = catalog.Definitions[d];
                    int usage = catalog.CountDefinitionUsage(d);
                    string name = def != null ? def.name : "null";
                    int variantPrefabs = 0;
                    if (def != null && def.Variants != null)
                    {
                        for (int v = 0; v < def.Variants.Length; v++)
                        {
                            if (def.Variants[v].prefab != null) variantPrefabs++;
                        }
                    }

                    Report.AppendLine($"def[{d}]={name} catalogNodes={usage} variantPrefabsWired={variantPrefabs}");
                    if (def != null && def.name.IndexOf("Bridge", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bridgeNodes += usage;
                    }
                }
            }

            Report.AppendLine("timberRiverBridgeNodes=" + bridgeNodes);

            Terrain terrain = Terrain.activeTerrain ?? Object.FindAnyObjectByType<Terrain>();
            Report.AppendLine("terrain=" + (terrain != null) + " size=" + (terrain != null ? terrain.terrainData.size.x.ToString("0") : "?"));

            float minX = 0f, maxX = 0f, minZ = 0f, maxZ = 0f;
            int near80 = 0;
            int near200 = 0;
            int heightMismatch = 0;
            float worstDy = 0f;
            if (catalog != null && catalog.Count > 0)
            {
                minX = maxX = catalog[0].Position.x;
                minZ = maxZ = catalog[0].Position.z;
                for (int i = 0; i < catalog.Count; i++)
                {
                    Vector3 p = catalog[i].Position;
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.z < minZ) minZ = p.z;
                    if (p.z > maxZ) maxZ = p.z;
                    float dx = p.x;
                    float dz = p.z;
                    float r2 = dx * dx + dz * dz;
                    if (r2 <= 80f * 80f) near80++;
                    if (r2 <= 200f * 200f) near200++;

                    if (terrain != null)
                    {
                        float groundY = terrain.SampleHeight(p) + terrain.transform.position.y;
                        float dy = Mathf.Abs(groundY - p.y);
                        if (dy > 2.5f)
                        {
                            heightMismatch++;
                            if (dy > worstDy) worstDy = dy;
                        }
                    }
                }
            }

            Report.AppendLine($"planarExtents=({minX:0},{minZ:0})..({maxX:0},{maxZ:0})");
            Report.AppendLine($"nodesWithin80mOfOrigin={near80} within200m={near200}");
            Report.AppendLine($"nodesHeightMismatchVsTerrain_gt2_5m={heightMismatch} worstDy={worstDy:0.0}");
            Report.AppendLine($"streamerRenderDistance={ResourceNodeStreamer.RenderDistance} promoteRadius={ResourceNodeStreamer.PromoteRadius}");

            bool prefabsPresent = prefabOk > 0 && prefabMissing == 0;
            bool catalogPresent = catalog != null && catalog.Count >= 8000;
            bool streamerWired = streamer != null && streamer.Catalog != null;
            bool bridgesPresent = bridgeNodes > 0;
            bool likelyBuried = catalog != null && catalog.Count > 0 && heightMismatch > catalog.Count / 3;

            Report.AppendLine("--- edit-verdict");
            Report.AppendLine("prefabsOnDisk=" + (prefabsPresent ? "PRESENT" : "MISSING"));
            Report.AppendLine("catalogDenseFullWorld=" + (catalogPresent ? "PRESENT" : "MISSING/SPARSE"));
            Report.AppendLine("streamerInScene=" + (streamerWired ? "PRESENT" : "MISSING/UNWIRED"));
            Report.AppendLine("bridgesScattered=" + (bridgesPresent ? "PRESENT" : "ABSENT"));
            if (likelyBuried)
            {
                Fail("catalog Y vs terrain mismatch — props likely buried/floating");
            }

            if (!prefabsPresent || !catalogPresent || !streamerWired || !bridgesPresent)
            {
                Fail("edit audit missing dense catalog / streamer / bridges / prefabs");
            }
        }

        private static void OnPlayMode(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode)
            {
                return;
            }

            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.update -= TickWait;
            EditorApplication.update += TickWait;
        }

        private static void TickWait()
        {
            _wait += Time.deltaTime;
            if (_started || _wait < 1.0f)
            {
                return;
            }

            _started = true;
            EditorApplication.update -= TickWait;
            _routine = RunPlayRoutine();
            EditorApplication.update -= StepRoutine;
            EditorApplication.update += StepRoutine;
        }

        private static void StepRoutine()
        {
            if (_routine == null)
            {
                EditorApplication.update -= StepRoutine;
                return;
            }

            try
            {
                if (!_routine.MoveNext())
                {
                    EditorApplication.update -= StepRoutine;
                    _routine = null;
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
                Fail(ex.Message);
                EditorApplication.update -= StepRoutine;
                _routine = null;
                Finish(leaveInPlay: true);
            }
        }

        private static IEnumerator RunPlayRoutine()
        {
            RainforestIntro intro = Object.FindFirstObjectByType<RainforestIntro>();
            SaveSystem save = Object.FindFirstObjectByType<SaveSystem>();
            if (save != null)
            {
                save.StartNewGameInSlot(1);
            }

            if (intro != null)
            {
                intro.BeginPlay();
            }

            for (int i = 0; i < 120; i++)
            {
                yield return null;
            }

            ResourceNodeStreamer streamer = Object.FindFirstObjectByType<ResourceNodeStreamer>();
            WorldNodeCatalog catalog = streamer != null ? streamer.Catalog : null;
            Terrain terrain = Terrain.activeTerrain ?? Object.FindFirstObjectByType<Terrain>();
            FirstPersonController player = Object.FindFirstObjectByType<FirstPersonController>();

            Report.AppendLine("--- play");
            Report.AppendLine("playStreamer=" + (streamer != null) + " playCatalogCount=" + (catalog != null ? catalog.Count : 0));
            if (streamer == null || catalog == null || catalog.Count == 0)
            {
                Fail("ResourceNodeStreamer/catalog missing in Play");
                Finish(leaveInPlay: true);
                yield break;
            }

            // Dense softwood/hardwood ring south-east of hub — props should GPU-draw here.
            Vector3 denseLook = new Vector3(180f, 20f, -220f);
            denseLook = ResolveGround(terrain, denseLook);
            yield return TeleportAndSettle(player, denseLook, yaw: 40f);
            int denseInRender = CountCatalogNear(catalog, denseLook, ResourceNodeStreamer.RenderDistance);
            int denseInPromote = CountCatalogNear(catalog, denseLook, ResourceNodeStreamer.PromoteRadius);
            int denseLive = streamer.LiveCount;
            Report.AppendLine($"densePos={denseLook.x:0.0},{denseLook.y:0.0},{denseLook.z:0.0}");
            Report.AppendLine($"denseCatalogInRender={denseInRender} inPromote={denseInPromote} liveCount={denseLive}");

            // C1 TimberRiverBridge crossing.
            Vector3 bridgeLook = ResolveGround(terrain, new Vector3(Crossings[0].x, 20f, Crossings[0].y));
            yield return TeleportAndSettle(player, bridgeLook, yaw: 90f);
            int bridgeCatalogNear = CountBridgeNear(catalog, bridgeLook, 40f);
            int bridgeLive = streamer.LiveCount;
            int bridgeGo = CountBridgeGameObjects();
            Report.AppendLine($"bridgeC1Pos={bridgeLook.x:0.0},{bridgeLook.y:0.0},{bridgeLook.z:0.0}");
            Report.AppendLine($"bridgeCatalogWithin40m={bridgeCatalogNear} liveCount={bridgeLive} bridgeGameObjects={bridgeGo}");

            // Also log remaining crossings present in catalog.
            for (int c = 0; c < Crossings.Length; c++)
            {
                Vector3 at = new Vector3(Crossings[c].x, 0f, Crossings[c].y);
                int n = CountBridgeNear(catalog, at, 30f);
                Report.AppendLine($"crossingC{c + 1}=({Crossings[c].x:0},{Crossings[c].y:0}) bridgeNodesWithin30m={n}");
            }

            bool denseOk = denseInRender >= 80 && denseLive >= 5;
            bool bridgeOk = bridgeCatalogNear >= 1 && (bridgeLive >= 1 || bridgeGo >= 1);
            Report.AppendLine("densePropsVisibleOk=" + denseOk);
            Report.AppendLine("bridgesVisibleOk=" + bridgeOk);

            if (!denseOk)
            {
                Fail("dense props not streaming/visible at Softwood vantage");
            }

            if (!bridgeOk)
            {
                Fail("TimberRiverBridge not found/promoted at C1");
            }

            // Leave player near dense props so Madajo can see them in the open editor.
            yield return TeleportAndSettle(player, denseLook, yaw: 40f);
            Report.AppendLine("leftInPlayAt=denseSoftwoodVantage");
            Report.AppendLine("RESULT=" + (_failed ? "FAIL" : "OK"));
            Finish(leaveInPlay: true);
        }

        private static Vector3 ResolveGround(Terrain terrain, Vector3 desired)
        {
            if (terrain != null)
            {
                float y = terrain.SampleHeight(desired) + terrain.transform.position.y + 1.7f;
                return new Vector3(desired.x, y, desired.z);
            }

            if (Physics.Raycast(desired + Vector3.up * 120f, Vector3.down, out RaycastHit hit, 300f,
                    ~0, QueryTriggerInteraction.Ignore))
            {
                return hit.point + Vector3.up * 1.7f;
            }

            return desired;
        }

        private static IEnumerator TeleportAndSettle(FirstPersonController player, Vector3 pos, float yaw)
        {
            if (player != null)
            {
                player.TeleportTo(pos, yaw, 0f);
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.transform.position = pos;
                cam.transform.rotation = Quaternion.Euler(8f, yaw, 0f);
            }

            for (int i = 0; i < 50; i++)
            {
                yield return null;
            }
        }

        private static int CountCatalogNear(WorldNodeCatalog catalog, Vector3 worldPos, float radius)
        {
            float r2 = radius * radius;
            int count = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                Vector3 p = catalog[i].Position;
                float dx = p.x - worldPos.x;
                float dz = p.z - worldPos.z;
                if (dx * dx + dz * dz <= r2)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountBridgeNear(WorldNodeCatalog catalog, Vector3 worldPos, float radius)
        {
            if (catalog.Definitions == null)
            {
                return 0;
            }

            float r2 = radius * radius;
            int count = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                NodeRecord node = catalog[i];
                int defIndex = node.DefinitionIndex;
                if (defIndex < 0 || defIndex >= catalog.Definitions.Length)
                {
                    continue;
                }

                ResourceNodeDefinition def = catalog.Definitions[defIndex];
                if (def == null || def.name.IndexOf("Bridge", System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                Vector3 p = node.Position;
                float dx = p.x - worldPos.x;
                float dz = p.z - worldPos.z;
                if (dx * dx + dz * dz <= r2)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountBridgeGameObjects()
        {
            int n = 0;
            Transform[] all = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                string name = all[i].name;
                if (name.IndexOf("TimberRiverBridge", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || (name.IndexOf("Bridge", System.StringComparison.OrdinalIgnoreCase) >= 0
                        && name.IndexOf("Prop_", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    n++;
                }
            }

            return n;
        }

        private static void Fail(string reason)
        {
            _failed = true;
            Report.AppendLine("FAIL: " + reason);
            Debug.LogError("[WorldPropPresence] " + reason);
        }

        private static void Finish(bool leaveInPlay)
        {
            if (!Report.ToString().Contains("RESULT="))
            {
                Report.AppendLine("RESULT=" + (_failed ? "FAIL" : "OK"));
            }

            string text = Report.ToString();
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/world-prop-presence-report.txt", text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-world-prop-presence-report.txt"), text);
            Debug.Log("[WorldPropPresence]\n" + text);

            // Stay in Play so Madajo can look; do not quit the editor.
            if (!leaveInPlay && EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
            }
        }
    }
}
#endif
