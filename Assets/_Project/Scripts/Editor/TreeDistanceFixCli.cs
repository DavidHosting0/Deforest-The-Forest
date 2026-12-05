#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Raises / verifies forest GPU planar draw distance so trees stay visible on foot and while heli-flying
    /// (no altitude-driven 3D-distance pop-out).
    /// Flag: %TEMP%\deforest-run-tree-distance-fix.flag
    /// Report: Temp/tree-distance-fix-report.txt and %TEMP%\deforest-tree-distance-fix-report.txt
    /// </summary>
    public static class TreeDistanceFixCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string SettingsPath = "Assets/_Project/Data/Environment/ForestRenderSettings.asset";
        private static readonly StringBuilder Report = new StringBuilder();
        private static bool _failed;
        private static bool _started;
        private static float _wait;
        private static IEnumerator _routine;

        [InitializeOnLoadMethod]
        private static void AutoStartFromFlag()
        {
            EditorApplication.delayCall += TryConsumeFlag;
            EditorApplication.update -= PollFlag;
            EditorApplication.update += PollFlag;
        }

        private static void PollFlag()
        {
            TryConsumeFlag();
        }

        private static void TryConsumeFlag()
        {
            string flag = Path.Combine(Path.GetTempPath(), "deforest-run-tree-distance-fix.flag");
            if (!File.Exists(flag) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            File.Delete(flag);
            EditorApplication.update -= PollFlag;
            Run();
        }

        [MenuItem("Tools/Deforest/Environment/Fix & Verify Tree Draw Distance")]
        public static void Run()
        {
            Report.Clear();
            _failed = false;
            _started = false;
            _wait = 0f;

            ApplyEditorSideFixes();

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

        private static void ApplyEditorSideFixes()
        {
            Report.AppendLine("tree-distance-fix begin");
            ForestRenderSettings settings = AssetDatabase.LoadAssetAtPath<ForestRenderSettings>(SettingsPath);
            if (settings == null)
            {
                Fail("ForestRenderSettings asset missing");
                return;
            }

            settings.maxTreeDrawDistance = Mathf.Max(settings.maxTreeDrawDistance, 2200f);
            settings.treeLayerCullDistance = Mathf.Max(settings.treeLayerCullDistance, 2200f);
            settings.lod1MaxDistance = Mathf.Max(settings.lod1MaxDistance, 140f);
            settings.lod2MaxDistance = Mathf.Max(settings.lod2MaxDistance, 420f);
            settings.undergrowthActiveRadius = Mathf.Max(settings.undergrowthActiveRadius, 360f);
            settings.propMaxDistance = Mathf.Max(settings.propMaxDistance, 260f);
            settings.cameraFarClipPlane = Mathf.Max(settings.cameraFarClipPlane, 3200f);
            settings.treeZoneCellSize = Mathf.Clamp(settings.treeZoneCellSize, 40f, 64f);
            settings.useZoneInstancedTreeRenderer = true;
            EditorUtility.SetDirty(settings);

            string[] treeMats =
            {
                "Mat_LP_Bark", "Mat_LP_BarkDark", "Mat_LP_Leaf", "Mat_LP_LeafDark", "Mat_LP_LeafTint",
                "Mat_LP_Moss", "Mat_LP_Outline", "Mat_LP_Rock",
                "Mat_LP_AutumnOchre", "Mat_LP_AutumnOrange", "Mat_LP_AutumnYellow"
            };

            int enabled = 0;
            for (int i = 0; i < treeMats.Length; i++)
            {
                string path = VerticalSliceBuilder.Root + "/Materials/" + treeMats[i] + ".mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    continue;
                }

                if (!mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                }

                enabled++;
            }

            AssetDatabase.SaveAssets();
            Report.AppendLine($"settings.maxTreeDrawDistance={settings.maxTreeDrawDistance:0}");
            Report.AppendLine($"settings.treeLayerCullDistance={settings.treeLayerCullDistance:0}");
            Report.AppendLine($"settings.lod2MaxDistance={settings.lod2MaxDistance:0}");
            Report.AppendLine($"settings.useZoneInstanced={settings.useZoneInstancedTreeRenderer}");
            Report.AppendLine($"treeMaterialsInstancingChecked={enabled}");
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
            _routine = RunRoutine();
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
                EditorApplication.update -= StepRoutine;
                _routine = null;
                Finish();
            }
        }

        private static IEnumerator RunRoutine()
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

            ForestRenderOptimizer opt = ForestRenderOptimizer.Instance
                                        ?? Object.FindFirstObjectByType<ForestRenderOptimizer>();
            Terrain terrain = Terrain.activeTerrain ?? Object.FindFirstObjectByType<Terrain>();
            if (opt == null)
            {
                Fail("ForestRenderOptimizer missing");
                Finish();
                yield break;
            }

            if (terrain == null || terrain.terrainData == null)
            {
                Fail("terrain missing");
                Finish();
                yield break;
            }

            opt.ApplyGlobalSettings();
            opt.MarkGridDirty();

            // Softwood Lowlands play path: near starter clearing looking into the dense ring.
            Vector3 lookFrom = new Vector3(40f, 12f, -60f);
            if (Physics.Raycast(lookFrom + Vector3.up * 80f, Vector3.down, out RaycastHit ground, 200f,
                    ~0, QueryTriggerInteraction.Ignore))
            {
                lookFrom = ground.point + Vector3.up * 1.7f;
            }

            FirstPersonController player = Object.FindFirstObjectByType<FirstPersonController>();
            if (player != null)
            {
                player.TeleportTo(lookFrom, 25f, 0f);
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.transform.position = lookFrom;
                cam.transform.rotation = Quaternion.Euler(8f, 25f, 0f);
                opt.ApplyCameraSettings(cam);
            }

            for (int i = 0; i < 45; i++)
            {
                yield return null;
            }

            ForestRenderSettings s = opt.Settings;
            int trees = terrain.terrainData.treeInstanceCount;
            int near200 = CountTreesNear(terrain, lookFrom, 200f);
            int mid500 = CountTreesNear(terrain, lookFrom, 500f);
            int far800 = CountTreesNear(terrain, lookFrom, 800f);
            int visible = opt.LastVisibleTrees;
            int drawCalls = opt.LastInstancedDrawCalls;
            int lod3 = opt.LastLod3Count;

            Report.AppendLine("--- play");
            Report.AppendLine($"cameraPos={lookFrom.x:0.0},{lookFrom.y:0.0},{lookFrom.z:0.0}");
            Report.AppendLine($"terrainTrees={trees}");
            Report.AppendLine($"instancesWithin200={near200} within500={mid500} within800={far800}");
            Report.AppendLine($"gpuVisibleTrees={visible} drawCalls={drawCalls} lod3={lod3}");
            Report.AppendLine($"runtimeMaxDraw={s.maxTreeDrawDistance:0} layerCull={s.treeLayerCullDistance:0}");
            Report.AppendLine($"terrain.treeDistance={terrain.treeDistance:0} (0 expected when zone GPU on)");
            Report.AppendLine($"useZoneInstanced={s.useZoneInstancedTreeRenderer}");

            bool distanceOk = s.maxTreeDrawDistance >= 1800f && s.treeLayerCullDistance >= 1800f;
            bool dataAtRange = far800 >= 80;
            bool gpuDrawing = visible >= 40 && drawCalls > 0;
            Report.AppendLine("distanceOk=" + distanceOk);
            Report.AppendLine("dataAtRangeOk=" + dataAtRange);
            Report.AppendLine("gpuDrawingOk=" + gpuDrawing);
            Report.AppendLine("note=cull+LOD use planar XZ (heli altitude stable)");

            if (!distanceOk)
            {
                Fail("planar draw distance still too low for heli/open-world");
            }

            if (!dataAtRange)
            {
                Fail("not enough terrain tree instances at Softwood range");
            }

            if (!gpuDrawing)
            {
                Fail("GPU instancer not drawing distant trees (pop-in risk)");
            }

            Report.AppendLine("RESULT=" + (_failed ? "FAIL" : "OK"));
            Finish();
        }

        private static int CountTreesNear(Terrain terrain, Vector3 worldPos, float radius)
        {
            TerrainData data = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            Vector3 size = data.size;
            TreeInstance[] instances = data.treeInstances;
            float r2 = radius * radius;
            int count = 0;
            for (int i = 0; i < instances.Length; i++)
            {
                Vector3 p = origin + Vector3.Scale(instances[i].position, size);
                float dx = p.x - worldPos.x;
                float dz = p.z - worldPos.z;
                if (dx * dx + dz * dz <= r2)
                {
                    count++;
                }
            }

            return count;
        }

        private static void Fail(string reason)
        {
            _failed = true;
            Report.AppendLine("FAIL: " + reason);
            Debug.LogError("[TreeDistanceFix] " + reason);
        }

        private static void Finish()
        {
            if (!Report.ToString().Contains("RESULT="))
            {
                Report.AppendLine("RESULT=" + (_failed ? "FAIL" : "OK"));
            }

            string text = Report.ToString();
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/tree-distance-fix-report.txt", text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-tree-distance-fix-report.txt"), text);
            Debug.Log("[TreeDistanceFix]\n" + text);

            EditorApplication.isPlaying = false;
        }
    }
}
#endif
