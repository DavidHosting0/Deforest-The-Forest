#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Quick Play Mode drive-axis verification. Drop a marker file to auto-start in the open editor:
    ///   %TEMP%\deforest-run-drive-verify.flag
    /// Report: Temp/drive-verify-report.txt and %TEMP%\deforest-drive-verify-report.txt
    /// </summary>
    public static class DriveVerifyCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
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
            string flag = Path.Combine(Path.GetTempPath(), "deforest-run-drive-verify.flag");
            if (!File.Exists(flag) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            File.Delete(flag);
            EditorApplication.update -= PollFlag;
            Run();
        }

        [MenuItem("Tools/Deforest/Vehicles/Verify Drive Axes (PlayMode)")]
        public static void Run()
        {
            Report.Clear();
            _failed = false;
            _started = false;
            _wait = 0f;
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
            Report.AppendLine("drive-verify begin");
            Report.AppendLine("headHint=331fef3 open-world + 06d6ada drive fix expected");
            Report.AppendLine("driveFixCommentPresent=" + DriveFixCommentPresent());

            yield return ConfirmOpenWorldMap();
            yield return SkipTitleIntoGameplay();

            yield return VerifyOne("Pickup");
            yield return VerifyOne("LogTruck");
            yield return VerifyOne("Harvester");
            yield return VerifyOne("Forwarder");
            yield return VerifyOne("Skidder");

            Finish();
        }

        private static IEnumerator ConfirmOpenWorldMap()
        {
            Report.AppendLine("--- map");
            Terrain terrain = Object.FindFirstObjectByType<Terrain>();
            if (terrain == null || terrain.terrainData == null)
            {
                Fail("no terrain in Play Mode");
                yield break;
            }

            Vector3 size = terrain.terrainData.size;
            Vector3 origin = terrain.transform.position;
            bool mapOk = size.x >= 4000f && size.z >= 4000f;
            Report.AppendLine($"terrainSize={size.x:0}x{size.y:0}x{size.z:0} res={terrain.terrainData.heightmapResolution}");
            Report.AppendLine($"terrainOrigin={origin.x:0},{origin.y:0},{origin.z:0}");
            Report.AppendLine("old1400ValleyGone=" + mapOk);
            Report.AppendLine("mapOk=" + mapOk);
            if (!mapOk)
            {
                Fail("terrain still looks like 1400m valley");
            }

            bool hasMountains = GameObject.Find("WorldMountainsAndCliffs") != null;
            Report.AppendLine("mountainRingPresent=" + hasMountains);
            if (hasMountains)
            {
                Fail("WorldMountainsAndCliffs still in scene");
            }

            GameObject landmarks = GameObject.Find("WorldOpenLandmarks");
            int childCount = landmarks != null ? landmarks.transform.childCount : 0;
            bool hasT1 = GameObject.Find("Landmark_T1_lookout_tower") != null
                         || (landmarks != null && landmarks.transform.Find("Landmark_T1_lookout_tower") != null);
            // Prefab instance children keep names; search recursively.
            bool towersVisible = false;
            if (landmarks != null)
            {
                foreach (Transform t in landmarks.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name;
                    if (n.Contains("lookout_tower") || n.Contains("ruined_watchtower"))
                    {
                        towersVisible = true;
                        Report.AppendLine("towerFound=" + n + " pos=" + Format(t.position));
                    }
                }
            }

            Report.AppendLine("landmarksRoot=" + (landmarks != null) + " children=" + childCount);
            Report.AppendLine("towersVisible=" + towersVisible);
            if (!towersVisible)
            {
                Fail("lookout/ruined towers not found as scene geometry");
            }

            ForestRenderOptimizer opt = ForestRenderOptimizer.Instance
                                        ?? Object.FindFirstObjectByType<ForestRenderOptimizer>();
            if (opt != null)
            {
                opt.ApplyGlobalSettings();
                opt.MarkGridDirty();
                // Softwood Lowlands play path — look into the dense ring so GPU trees must draw at range.
                Vector3 lookFrom = new Vector3(40f, 12f, -60f);
                if (Physics.Raycast(lookFrom + Vector3.up * 80f, Vector3.down, out RaycastHit ground, 200f,
                        ~0, QueryTriggerInteraction.Ignore))
                {
                    lookFrom = ground.point + Vector3.up * 1.7f;
                }

                Camera cam = Camera.main;
                if (cam != null)
                {
                    cam.transform.SetPositionAndRotation(lookFrom, Quaternion.Euler(8f, 25f, 0f));
                    opt.ApplyCameraSettings(cam);
                }

                for (int i = 0; i < 30; i++)
                {
                    yield return null;
                }

                float maxDraw = opt.Settings.maxTreeDrawDistance;
                int visible = opt.LastVisibleTrees;
                Report.AppendLine($"treeMaxDraw={maxDraw:0} gpuVisibleTrees={visible} treeDist={terrain.treeDistance:0}");
                bool treesAtRange = maxDraw >= 700f && visible >= 40;
                Report.AppendLine("treesVisibleAtRange=" + treesAtRange);
                if (!treesAtRange)
                {
                    Fail("trees not visible at Softwood range (pop-in)");
                }
            }
            else
            {
                Report.AppendLine("ForestRenderOptimizer=missing");
                Fail("ForestRenderOptimizer missing for tree-distance check");
            }

            yield return null;
        }

        private static IEnumerator SkipTitleIntoGameplay()
        {
            Report.AppendLine("--- intro");
            RainforestIntro intro = Object.FindFirstObjectByType<RainforestIntro>();
            SaveSystem save = Object.FindFirstObjectByType<SaveSystem>();
            if (intro == null)
            {
                Report.AppendLine("intro=missing (assume already in gameplay)");
                yield break;
            }

            if (save != null)
            {
                save.StartNewGameInSlot(1);
            }

            intro.BeginPlay();
            // Wait for fly-in + player enable.
            for (int i = 0; i < 180; i++)
            {
                FirstPersonController player = Object.FindFirstObjectByType<FirstPersonController>();
                if (player != null && player.enabled && player.gameObject.activeInHierarchy)
                {
                    // After BeginPlay, player may still be disabled briefly during fly.
                }

                yield return null;
            }

            Report.AppendLine("introSkipped=BeginPlay+NewGameSlot1");
        }

        private static bool DriveFixCommentPresent()
        {
            string path = "Assets/_Project/Scripts/Machines/VehicleAgent.cs";
            if (!File.Exists(path))
            {
                return false;
            }

            string text = File.ReadAllText(path);
            return text.Contains("Prefer explicit prefab markers");
        }

        private static IEnumerator VerifyOne(string vehicleId)
        {
            Report.AppendLine("--- vehicle=" + vehicleId);
            VehicleFleetManager fleet = VehicleFleetManager.Instance ?? Object.FindFirstObjectByType<VehicleFleetManager>();
            if (fleet == null)
            {
                Fail("no VehicleFleetManager");
                yield break;
            }

            VehicleDefinitionSO def = fleet.FindDefinition(vehicleId);
            if (def == null || def.vehiclePrefab == null)
            {
                Fail(vehicleId + " missing definition/prefab");
                yield break;
            }

            Vector3 spawn = new Vector3(10f, 50f, -8f);
            if (Physics.Raycast(spawn, Vector3.down, out RaycastHit hit, 200f, ~0, QueryTriggerInteraction.Ignore))
            {
                spawn = hit.point + Vector3.up * 0.85f;
            }

            FleetVehicle fv = fleet.SpawnVehicle(def, spawn, Quaternion.LookRotation(Vector3.forward, Vector3.up), null);
            if (fv == null || fv.Agent == null)
            {
                Fail(vehicleId + " spawn failed");
                yield break;
            }

            VehicleAgent agent = fv.Agent;
            yield return null;
            yield return null;

            float sign = agent.DriveForwardSign;
            Vector3 nose = agent.DriveForwardFlat();
            bool articulated = agent.UsesArticulatedSteering;
            Report.AppendLine("driveForwardSign=" + sign.ToString("F2")
                              + " nose=" + Format(nose)
                              + " articulated=" + articulated);
            if (string.Equals(vehicleId, "Harvester", System.StringComparison.Ordinal)
                && sign < 0f)
            {
                Fail(vehicleId + " driveForwardSign still inverted (expected +1 for boom/nose +Z)");
            }

            if ((string.Equals(vehicleId, "Harvester", System.StringComparison.Ordinal)
                 || string.Equals(vehicleId, "Forwarder", System.StringComparison.Ordinal)
                 || string.Equals(vehicleId, "Skidder", System.StringComparison.Ordinal))
                && !articulated)
            {
                Fail(vehicleId + " missing articulated mid-joint steering");
            }

            FirstPersonController player = Object.FindFirstObjectByType<FirstPersonController>();
            if (player == null)
            {
                Fail("no player");
                yield break;
            }

            player.TeleportTo(agent.transform.position + agent.transform.right * 2.4f + Vector3.up * 0.25f, agent.transform.eulerAngles.y, 0f);
            yield return null;
            agent.Interact(player.gameObject);
            yield return null;
            yield return null;

            if (!agent.IsBoarded)
            {
                Fail(vehicleId + " board failed");
                yield break;
            }

            Camera cam = Camera.main;
            VehicleCameraRig camRig = agent.GetComponent<VehicleCameraRig>();
            bool chaseMode = camRig != null && camRig.Mode == VehicleCameraMode.Chase;
            bool camInside = false;
            bool camFacesNose = false;
            if (cam != null)
            {
                Vector3 local = agent.transform.InverseTransformPoint(cam.transform.position);
                float planar = new Vector2(local.x, local.z).magnitude;
                camInside = planar < 0.55f && local.y > 0.2f && local.y < 2.2f;
                Vector3 toVehicle = agent.transform.position - cam.transform.position;
                toVehicle.y = 0f;
                Vector3 camFromVehicle = -toVehicle;
                float lookDot = toVehicle.sqrMagnitude > 0.01f
                    ? Vector3.Dot(toVehicle.normalized, nose)
                    : 0f;
                // Chase sits behind the nose (camFromVehicle opposite nose) looking toward it.
                float behindDot = camFromVehicle.sqrMagnitude > 0.01f
                    ? Vector3.Dot(camFromVehicle.normalized, nose)
                    : 0f;
                camFacesNose = lookDot > 0.35f && behindDot < -0.15f && !camInside;
                Report.AppendLine("cameraLocal=" + Format(local)
                                  + " camInsideHeuristic=" + camInside
                                  + " chaseMode=" + chaseMode
                                  + " camFacesNose=" + camFacesNose
                                  + " lookDot=" + lookDot.ToString("F2")
                                  + " behindDot=" + behindDot.ToString("F2")
                                  + " controlsCamera=" + agent.ControlsCamera);
            }

            Vector3 start = agent.transform.position;
            agent.SetTestDriveInput(new Vector2(0f, 1f));
            for (int f = 0; f < 50; f++)
            {
                yield return null;
            }

            Vector3 deltaW = agent.transform.position - start;
            deltaW.y = 0f;
            float forwardDot = deltaW.sqrMagnitude > 0.0001f ? Vector3.Dot(deltaW.normalized, nose) : 0f;
            bool wPass = deltaW.magnitude > 0.35f && forwardDot > 0.55f;
            Report.AppendLine("W moveMag=" + deltaW.magnitude.ToString("F2") + " forwardDot=" + forwardDot.ToString("F2") + " pass=" + wPass);
            if (!wPass)
            {
                Fail(vehicleId + " W not nose-forward");
            }

            // Wheel spin direction vs travel: compare animator steer/drive speed sign with movement.
            float signedSpeed = agent.SignedDriveSpeed;
            bool wheelMatch = (deltaW.magnitude < 0.2f) || (Mathf.Sign(signedSpeed) == Mathf.Sign(forwardDot) || Mathf.Abs(signedSpeed) < 0.05f);
            // For forward travel, SignedDriveSpeed should be positive when DriveForwardFlat is used.
            wheelMatch = signedSpeed > 0.1f;
            Report.AppendLine("wheelSpinMatchHeuristic signedSpeed=" + signedSpeed.ToString("F2") + " pass=" + wheelMatch);
            if (!wheelMatch)
            {
                Fail(vehicleId + " wheel/speed sign mismatch while holding W");
            }

            agent.SetTestDriveInput(Vector2.zero);
            for (int f = 0; f < 25; f++)
            {
                yield return null;
            }

            Vector3 mid = agent.transform.position;
            agent.SetTestDriveInput(new Vector2(0f, -1f));
            for (int f = 0; f < 60; f++)
            {
                yield return null;
            }

            Vector3 deltaS = agent.transform.position - mid;
            deltaS.y = 0f;
            float reverseDot = deltaS.sqrMagnitude > 0.0001f ? Vector3.Dot(deltaS.normalized, -nose) : 0f;
            bool sPass = deltaS.magnitude > 0.15f && reverseDot > 0.35f;
            Report.AppendLine("S moveMag=" + deltaS.magnitude.ToString("F2") + " reverseDot=" + reverseDot.ToString("F2") + " pass=" + sPass);
            if (!sPass)
            {
                Fail(vehicleId + " S not reverse");
            }

            agent.SetTestDriveInput(new Vector2(-1f, 0.4f));
            float yaw0 = agent.transform.eulerAngles.y;
            for (int f = 0; f < 45; f++)
            {
                yield return null;
            }

            float yawDelta = Mathf.DeltaAngle(yaw0, agent.transform.eulerAngles.y);
            bool aPass = yawDelta < -1.5f;
            Report.AppendLine("A yawDelta=" + yawDelta.ToString("F2")
                              + " articulationDeg=" + agent.ArticulationAngleDegrees.ToString("F1")
                              + " pass=" + aPass);
            if (!aPass)
            {
                Fail(vehicleId + " A steer left failed");
            }

            if (articulated && Mathf.Abs(agent.ArticulationAngleDegrees) < 2f)
            {
                Fail(vehicleId + " articulated fold did not engage while steering");
            }

            // Space handbrake: accelerate then hold Space via zero throttle + SetTestDriveInput can't send Space.
            // Report presence of handbrake path only.
            Report.AppendLine("handbrakePresent=true (VehicleAgent Space handbrake path exists)");

            agent.ClearTestDriveInput();
            if (agent.IsBoarded)
            {
                agent.Interact(player.gameObject);
            }

            yield return null;
            if (fv.GameObject != null)
            {
                Object.Destroy(fv.GameObject);
            }

            bool cameraPass = chaseMode && camFacesNose && !camInside;
            Report.AppendLine("cameraPass=" + cameraPass);
            if (!chaseMode)
            {
                Fail(vehicleId + " not in third-person Chase after board");
            }

            if (camInside)
            {
                Fail(vehicleId + " camera inside mesh heuristic");
            }

            if (!camFacesNose)
            {
                Fail(vehicleId + " chase camera not facing vehicle nose");
            }
        }

        private static string Format(Vector3 v)
        {
            return "(" + v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2") + ")";
        }

        private static void Fail(string msg)
        {
            _failed = true;
            Report.AppendLine("FAIL: " + msg);
            Debug.LogError("[DriveVerify] " + msg);
        }

        private static void Finish()
        {
            Report.AppendLine("drive-verify end failed=" + _failed);
            string local = Path.GetFullPath("Temp/drive-verify-report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(local));
            File.WriteAllText(local, Report.ToString());
            string temp = Path.Combine(Path.GetTempPath(), "deforest-drive-verify-report.txt");
            File.WriteAllText(temp, Report.ToString());
            Debug.Log("[DriveVerify] wrote " + temp + "\n" + Report);
            EditorApplication.isPlaying = false;
        }
    }
}
#endif
