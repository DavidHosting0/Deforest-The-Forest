#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using DeforestTheForest.UI.Map;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Swaps the playable VerticalSlice terrain to the Blender 6144 m open-world map,
    /// removes the enclosing alpine mountain ring, and spawns lookout / ruined towers.
    /// Batchmode: -executeMethod DeforestTheForest.EditorTools.OpenWorldSwapCli.SwapMapAndReport
    /// </summary>
    public static class OpenWorldSwapCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/open-world-swap-report.txt";

        public static void SwapMapAndReport()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("OpenWorldSwapCli " + DateTime.Now.ToString("o"));
            try
            {
                ClearLocalSaveData(report);

                JungleEnvironmentBuilder.RefreshTerrainAsset();
                report.AppendLine("terrain_sha256=" + BlenderOpenWorldTerrainBuilder.HeightmapSha256());
                report.AppendLine("terrain_size_m=" + BlenderOpenWorldTerrainBuilder.MapSize);
                report.AppendLine("height_range_m=" + BlenderOpenWorldTerrainBuilder.HeightRange);

                EditorSceneManager.OpenScene(ScenePath);
                ApplyToOpenScene(report);
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
                AssetDatabase.SaveAssets();

                report.AppendLine("RESULT=OK");
            }
            catch (Exception ex)
            {
                report.AppendLine("RESULT=FAIL");
                report.AppendLine(ex.ToString());
                Debug.LogException(ex);
            }

            Directory.CreateDirectory("Logs");
            File.WriteAllText(ReportPath, report.ToString());
            string tempReport = Path.Combine(Path.GetTempPath(), "deforest-open-world-swap-report.txt");
            File.WriteAllText(tempReport, report.ToString());
            Debug.Log("[OpenWorldSwapCli]\n" + report);
            EditorApplication.Exit(report.ToString().Contains("RESULT=OK") ? 0 : 1);
        }

        /// <summary>In-editor / rebuild helper without process exit.</summary>
        public static void ApplyToOpenScene(StringBuilder report = null)
        {
            report ??= new StringBuilder();

            // Remove enclosing alpine ring if present.
            GameObject mountains = GameObject.Find("WorldMountainsAndCliffs");
            bool hadMountains = mountains != null;
            if (mountains != null)
            {
                Object.DestroyImmediate(mountains);
            }

            report.AppendLine("old_mountain_ring_removed=" + hadMountains);

            Terrain terrain = Object.FindFirstObjectByType<Terrain>();
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(
                VerticalSliceBuilder.Root + "/Data/Terrain/JungleTerrainData.asset");
            if (data == null)
            {
                throw new InvalidOperationException("JungleTerrainData.asset missing after refresh.");
            }

            if (!BlenderOpenWorldTerrainBuilder.TerrainLooksOpenWorld(data))
            {
                BlenderOpenWorldTerrainBuilder.ApplyHeightmap(data, showProgress: false);
                EditorUtility.SetDirty(data);
            }

            if (terrain == null)
            {
                JungleEnvironmentBuilder.BuildTerrain();
                terrain = JungleEnvironmentBuilder.ActiveTerrain;
            }
            else
            {
                terrain.terrainData = data;
                terrain.transform.position = BlenderOpenWorldTerrainBuilder.TerrainOrigin;
                TerrainCollider col = terrain.GetComponent<TerrainCollider>();
                if (col != null)
                {
                    col.terrainData = data;
                }

                JungleEnvironmentBuilder.TunePlacedTerrain();
            }

            report.AppendLine(
                $"scene_terrain_size={data.size.x:0}x{data.size.y:0}x{data.size.z:0} res={data.heightmapResolution}");
            report.AppendLine(
                $"scene_terrain_origin={terrain.transform.position.x:0},{terrain.transform.position.y:0},{terrain.transform.position.z:0}");
            report.AppendLine("old_1400_map_gone=" + (data.size.x >= 4000f));

            GameObject landmarks = WorldLandmarkBuilder.SpawnInActiveScene();
            int childCount = landmarks != null ? landmarks.transform.childCount : 0;
            var list = WorldLandmarkBuilder.LoadLandmarks();
            int towers = WorldLandmarkBuilder.CountLookoutAndRuined(list);
            report.AppendLine("landmarks_spawned=" + childCount);
            report.AppendLine("lookout_or_ruined_in_json=" + towers);
            report.AppendLine("towers_visible_geometry=" + (childCount > 0 && towers >= 4));

            // Ensure map UI prefers baked 6144 provider once terrain is open-world sized.
            WorldMapScreenUI worldMap = Object.FindFirstObjectByType<WorldMapScreenUI>();
            if (worldMap != null)
            {
                worldMap.UseBaked6144Provider(true);
                report.AppendLine("world_map_provider=baked_6144");
            }

            MinimapHudUI minimap = Object.FindFirstObjectByType<MinimapHudUI>();
            if (minimap != null)
            {
                minimap.UseBaked6144Provider(true);
                report.AppendLine("minimap_provider=baked_6144");
            }

            // Stamp so VerticalSlice rebuild path recognizes open-world scene.
            if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
            {
                new GameObject(JungleEnvironmentBuilder.SceneStamp);
            }
        }

        public static void ClearLocalSaveData(StringBuilder report = null)
        {
            report ??= new StringBuilder();
            string[] roots =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "Low",
                    "DefaultCompany", "Deforest-The-Forest"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "Low",
                    "DefaultCompany", "Deforest the Forest-carlo-playtest"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "Low",
                    "DefaultCompany", "Deforest the Forest-carlo-playtest-2"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "Low",
                    "DefaultCompany", "Deforest the Forest-repo"),
            };

            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                string saves = Path.Combine(root, "saves");
                if (Directory.Exists(saves))
                {
                    Directory.Delete(saves, true);
                    report.AppendLine("deleted_saves=" + saves);
                }

                // Balance / prefs sidecars if present.
                foreach (string pattern in new[] { "*balance*", "*Balance*", "playerprefs*", "*.save" })
                {
                    foreach (string file in Directory.GetFiles(root, pattern, SearchOption.AllDirectories))
                    {
                        try
                        {
                            File.Delete(file);
                            report.AppendLine("deleted_file=" + file);
                        }
                        catch (Exception ex)
                        {
                            report.AppendLine("delete_fail=" + file + " " + ex.Message);
                        }
                    }
                }
            }

            PlayerPrefs.DeleteAll();
            PlayerPrefs.Save();
            report.AppendLine("playerprefs_cleared=true");
        }
    }
}
#endif
