#if UNITY_EDITOR
using System.IO;
using System.Text;
using DeforestTheForest.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Quick audit: are WorldPropBuilder prefabs + WorldNodeCatalog actually present/streaming
    /// in the open-world VerticalSlice? Flag: %TEMP%\deforest-run-world-prop-presence.flag
    /// </summary>
    public static class WorldPropPresenceCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";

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
            StringBuilder report = new StringBuilder();
            report.AppendLine("world-prop-presence begin");

            if (File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.GetActiveScene();
                if (!scene.path.Replace('\\', '/').EndsWith("VerticalSlice.unity"))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
            }

            // Prefabs from WorldPropBuilder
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
                        report.AppendLine("MISSING_PREFAB " + path);
                    }
                }
            }

            report.AppendLine($"worldPropPrefabs ok={prefabOk} missing={prefabMissing}");

            GameObject undergrowth = GameObject.Find("Undergrowth");
            report.AppendLine("legacyUndergrowthGO=" + (undergrowth != null) + " (expected false; replaced by ResourceNodeStreamer)");

            ResourceNodeStreamer streamer = Object.FindAnyObjectByType<ResourceNodeStreamer>();
            WorldNodeCatalog catalog = streamer != null ? streamer.Catalog : null;
            if (catalog == null)
            {
                catalog = AssetDatabase.LoadAssetAtPath<WorldNodeCatalog>(
                    "Assets/_Project/Data/World/WorldNodeCatalog.asset");
            }

            report.AppendLine("ResourceNodeStreamerInScene=" + (streamer != null));
            report.AppendLine("catalogAssigned=" + (streamer != null && streamer.Catalog != null));
            report.AppendLine("catalogCount=" + (catalog != null ? catalog.Count : 0));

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

                    report.AppendLine($"def[{d}]={name} catalogNodes={usage} variantPrefabsWired={variantPrefabs}");
                }
            }

            bool hasBridgeDef = false;
            if (catalog != null && catalog.Definitions != null)
            {
                for (int d = 0; d < catalog.Definitions.Length; d++)
                {
                    if (catalog.Definitions[d] != null && catalog.Definitions[d].name.IndexOf("Bridge") >= 0)
                    {
                        hasBridgeDef = true;
                    }
                }
            }

            report.AppendLine("timberRiverBridgeInCatalog=" + hasBridgeDef + " (WorldPropBuilder has bridge prefabs; scatter seeds do not place bridges)");

            Terrain terrain = Terrain.activeTerrain ?? Object.FindAnyObjectByType<Terrain>();
            report.AppendLine("terrain=" + (terrain != null) + " size=" + (terrain != null ? terrain.terrainData.size.x.ToString("0") : "?"));

            int near80 = 0;
            int near200 = 0;
            int heightMismatch = 0;
            float worstDy = 0f;
            if (catalog != null && catalog.Count > 0)
            {
                Vector3 origin = Vector3.zero;
                for (int i = 0; i < catalog.Count; i++)
                {
                    Vector3 p = catalog[i].Position;
                    float dx = p.x - origin.x;
                    float dz = p.z - origin.z;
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

            report.AppendLine($"nodesWithin80mOfOrigin={near80} within200m={near200}");
            report.AppendLine($"nodesHeightMismatchVsTerrain_gt2_5m={heightMismatch} worstDy={worstDy:0.0}");
            report.AppendLine($"streamerRenderDistance={ResourceNodeStreamer.RenderDistance} promoteRadius={ResourceNodeStreamer.PromoteRadius}");

            // Verdict
            bool prefabsPresent = prefabOk > 0 && prefabMissing == 0;
            bool catalogPresent = catalog != null && catalog.Count > 0;
            bool streamerWired = streamer != null && streamer.Catalog != null;
            bool likelyBuried = heightMismatch > catalog.Count / 3;
            bool sparseNearSpawn = near80 < 5;

            report.AppendLine("--- verdict");
            report.AppendLine("prefabsOnDisk=" + (prefabsPresent ? "PRESENT" : "MISSING"));
            report.AppendLine("catalogBaked=" + (catalogPresent ? "PRESENT" : "MISSING"));
            report.AppendLine("streamerInScene=" + (streamerWired ? "PRESENT" : "MISSING/UNWIRED"));
            report.AppendLine("legacyUndergrowthScatter=" + (undergrowth != null ? "PRESENT" : "ABSENT (by design)"));
            report.AppendLine("bridgesScattered=" + (hasBridgeDef ? "PRESENT" : "ABSENT (not in scatter seeds)"));

            if (!catalogPresent)
            {
                report.AppendLine("WHY=WorldNodeCatalog empty/missing — ResourceNodeStreamer has nothing to draw.");
            }
            else if (!streamerWired)
            {
                report.AppendLine("WHY=ResourceNodeStreamer missing or catalog not assigned on WorldSystems.");
            }
            else if (likelyBuried)
            {
                report.AppendLine("WHY=Catalog Y positions disagree with current Blender open-world heightmap (open-world swap/surface fix did not rebake WorldNodeScatterBuilder.BakeCatalog). Props are mostly underground/floating → Madajo sees none.");
            }
            else if (sparseNearSpawn)
            {
                report.AppendLine("WHY=Very few catalog nodes near origin; GPU draw only within 120m — Softwood path may be outside dense clusters.");
            }
            else
            {
                report.AppendLine("WHY=Data is present near spawn. If Madajo still sees none in Play, distant GPU instanced draw may be failing (materials/camera) and only 18m promote shows props — check Play Mode LiveCount/drawDistant.");
            }

            report.AppendLine("RESULT=" + (prefabsPresent && catalogPresent && streamerWired ? (likelyBuried ? "PRESENT_BUT_MISPLACED" : "PRESENT") : "MISSING"));

            string text = report.ToString();
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/world-prop-presence-report.txt", text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-world-prop-presence-report.txt"), text);
            Debug.Log("[WorldPropPresence]\n" + text);
        }
    }
}
#endif
