#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Fixes grey untextured ground + missing trees on the 6144 m Blender open world
    /// inside an already-open editor. Drop flag:
    ///   %TEMP%\deforest-run-openworld-surface-fix.flag
    /// Report: %TEMP%\deforest-openworld-surface-fix-report.txt
    /// </summary>
    public static class OpenWorldSurfaceFixCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string FlagName = "deforest-run-openworld-surface-fix.flag";
        private const string ReportName = "deforest-openworld-surface-fix-report.txt";

        [InitializeOnLoadMethod]
        private static void AutoStart()
        {
            EditorApplication.delayCall += TryConsumeFlag;
            EditorApplication.update -= PollFlag;
            EditorApplication.update += PollFlag;
        }

        private static void PollFlag() => TryConsumeFlag();

        private static void TryConsumeFlag()
        {
            string flag = Path.Combine(Path.GetTempPath(), FlagName);
            if (!File.Exists(flag) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            File.Delete(flag);
            EditorApplication.update -= PollFlag;
            EditorApplication.delayCall += () => RunFix(exitAfter: false);
        }

        [MenuItem("Tools/Deforest/World/Fix Open-World Ground + Trees")]
        public static void RunFixMenu() => RunFix(exitAfter: false);

        /// <summary>Batchmode entry: -executeMethod DeforestTheForest.EditorTools.OpenWorldSurfaceFixCli.RunFixBatch</summary>
        public static void RunFixBatch() => RunFix(exitAfter: true);

        public static void RunFix(bool exitAfter)
        {
            var report = new StringBuilder();
            report.AppendLine("OpenWorldSurfaceFixCli " + DateTime.Now.ToString("o"));
            try
            {
                string scenePath = EditorSceneManager.GetActiveScene().path.Replace('\\', '/');
                if (string.IsNullOrEmpty(scenePath) || !scenePath.EndsWith("VerticalSlice.unity", StringComparison.Ordinal))
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }

                TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(
                    VerticalSliceBuilder.Root + "/Data/Terrain/JungleTerrainData.asset");
                if (data == null)
                {
                    throw new InvalidOperationException("JungleTerrainData.asset missing");
                }

                report.AppendLine($"before_trees={data.treeInstanceCount} layers={(data.terrainLayers != null ? data.terrainLayers.Length : 0)} size={data.size.x:0}");

                // 1) Rebind green/dirt/rock textures + Blender splat alphamaps (fixes grey ground).
                BlenderOpenWorldTerrainBuilder.ApplyGroundTexturesAndSplats(data, null, showProgress: true);

                int textured = 0;
                if (data.terrainLayers != null)
                {
                    for (int i = 0; i < data.terrainLayers.Length; i++)
                    {
                        TerrainLayer layer = data.terrainLayers[i];
                        bool ok = layer != null && layer.diffuseTexture != null;
                        if (ok)
                        {
                            textured++;
                        }

                        report.AppendLine($"layer[{i}]={(layer != null ? layer.name : "null")} tex={(ok ? layer.diffuseTexture.name : "MISSING")}");
                    }
                }

                report.AppendLine("textured_layers=" + textured);

                // 2) Dense forest near Softwood Lowlands + broader canopy.
                int trees = JungleEnvironmentBuilder.ScatterDenseOpenWorldForest(data, focusRadius: 1000f);
                report.AppendLine("trees_scattered=" + trees);
                report.AppendLine("after_trees=" + data.treeInstanceCount);

                // Keep landmarks.
                GameObject landmarks = GameObject.Find(WorldLandmarkBuilder.RootName);
                report.AppendLine("landmarks_present=" + (landmarks != null));
                if (landmarks == null)
                {
                    WorldLandmarkBuilder.SpawnInActiveScene();
                    landmarks = GameObject.Find(WorldLandmarkBuilder.RootName);
                    report.AppendLine("landmarks_respawned=" + (landmarks != null));
                }

                report.AppendLine("landmarks_children=" + (landmarks != null ? landmarks.transform.childCount : 0));

                Terrain terrain = Object.FindFirstObjectByType<Terrain>();
                if (terrain != null)
                {
                    terrain.terrainData = data;
                    terrain.transform.position = BlenderOpenWorldTerrainBuilder.TerrainOrigin;
                    TerrainCollider col = terrain.GetComponent<TerrainCollider>();
                    if (col != null)
                    {
                        col.terrainData = data;
                    }

                    // Ensure lit terrain material (grey often = missing/default material).
                    Shader lit = Shader.Find("Universal Render Pipeline/Terrain/Lit")
                                 ?? Shader.Find("Nature/Terrain/Standard");
                    if (lit != null && (terrain.materialTemplate == null || terrain.materialTemplate.shader != lit))
                    {
                        var mat = new Material(lit) { name = "Mat_OpenWorldTerrainLit" };
                        string matPath = VerticalSliceBuilder.Root + "/Materials/Mat_OpenWorldTerrainLit.mat";
                        Material existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                        if (existing == null)
                        {
                            AssetDatabase.CreateAsset(mat, matPath);
                            existing = mat;
                        }

                        terrain.materialTemplate = existing;
                        report.AppendLine("terrain_material=" + existing.shader.name);
                    }
                    else if (terrain.materialTemplate != null)
                    {
                        report.AppendLine("terrain_material=" + terrain.materialTemplate.shader.name);
                    }

                    terrain.basemapDistance = 1200f;
                    // Fallback when zone GPU path is off; ForestRenderOptimizer zeros this when instancing is on.
                    terrain.treeDistance = 900f;
                    terrain.treeBillboardDistance = 420f;
                    terrain.heightmapPixelError = 5f;
                    terrain.detailObjectDistance = 120f;
                    terrain.detailObjectDensity = 1f;
                    terrain.Flush();
                    EditorUtility.SetDirty(terrain);
                    report.AppendLine("detail_distance=" + terrain.detailObjectDistance);
                    report.AppendLine("detail_density=" + terrain.detailObjectDensity);
                    report.AppendLine("detail_prototypes=" + (data.detailPrototypes != null ? data.detailPrototypes.Length : 0));

                    // Ensure DecorativeGroundClutterStreamer is on WorldSystems for Desktop play tip density.
                    GameObject worldSystems = GameObject.Find("WorldSystems");
                    if (worldSystems != null)
                    {
                        var clutter = worldSystems.GetComponent<DeforestTheForest.World.DecorativeGroundClutterStreamer>();
                        bool added = false;
                        if (clutter == null)
                        {
                            clutter = worldSystems.AddComponent<DeforestTheForest.World.DecorativeGroundClutterStreamer>();
                            added = true;
                        }

                        Transform playerTf = GameObject.FindGameObjectWithTag("Player") != null
                            ? GameObject.FindGameObjectWithTag("Player").transform
                            : null;
                        ForestRenderOptimizer opt = Object.FindFirstObjectByType<ForestRenderOptimizer>();
                        ForestRenderSettings renderSettings = AssetDatabase.LoadAssetAtPath<ForestRenderSettings>(
                            VerticalSliceBuilder.Root + "/Data/Environment/ForestRenderSettings.asset");
                        clutter.SetPlayer(playerTf);
                        clutter.SetTerrain(terrain);
                        clutter.SetSettings(renderSettings);
                        clutter.SetRenderOptimizer(opt);
                        // Re-bind prefab roots (PR #50 scene YAML used legacy fileID 100100000 — broken in Unity 6).
                        clutter.SetPrefabs(
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_grass_large"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_grass_leafsLarge"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_flatShort"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_flatTall"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bush"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bushDetailed"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bushLarge"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_mushroom_redGroup"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_mushroom_tanGroup"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_largeA"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_largeB"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_tallA"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_Rock_LowPoly"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_log_large"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_stump_round"),
                            JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_stump_oldTall"));
                        EditorUtility.SetDirty(clutter);
                        report.AppendLine(added ? "decorative_clutter_streamer=added" : "decorative_clutter_streamer=prefabs_rewired");
                    }
                    else
                    {
                        report.AppendLine("decorative_clutter_streamer=no_worldsystems");
                    }
                }

                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);

                bool groundOk = textured >= 6;
                bool treesOk = trees >= 2000;
                report.AppendLine("ground_textured_ok=" + groundOk);
                report.AppendLine("trees_visible_ok=" + treesOk);
                report.AppendLine("RESULT=" + (groundOk && treesOk ? "OK" : "PARTIAL"));
            }
            catch (Exception ex)
            {
                report.AppendLine("RESULT=FAIL");
                report.AppendLine(ex.ToString());
                Debug.LogException(ex);
            }

            string temp = Path.Combine(Path.GetTempPath(), ReportName);
            File.WriteAllText(temp, report.ToString());
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/open-world-surface-fix-report.txt", report.ToString());
            Debug.Log("[OpenWorldSurfaceFix]\n" + report);

            if (exitAfter)
            {
                EditorApplication.Exit(report.ToString().Contains("RESULT=OK") ? 0 : 1);
            }
        }
    }
}
#endif
