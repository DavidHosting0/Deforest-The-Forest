using System;
using System.IO;
using System.Reflection;
using System.Text;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.UI;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch verification for the sawmill station: belt auto-link, port snapping, belt-fed processing,
    /// blade animation only while running, plus in-game screenshots in VerticalSlice (needs a GPU, so no -nographics).
    /// -executeMethod DeforestTheForest.EditorTools.SawmillVerify.RunBatch -shotDir &lt;folder&gt;
    /// </summary>
    public static class SawmillVerify
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string ReportPath = "Logs/sawmill-verify-report.txt";
        private const string MachineId = "kreissaege_station";
        private const string BeltId = "belt_standard";

        private sealed class FakeCarrier : ICarryHandler
        {
            public IHoldable Held;
            public bool IsCarrying => Held != null;
            public IHoldable HeldItem => Held;
            public bool TryPickUp(IHoldable holdable) => false;
        }

        public static void RunBatch()
        {
            var report = new StringBuilder();
            int failures = 0;
            try
            {
                string shotDir = GetArg("-shotDir");
                Run(report, shotDir, ref failures);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                failures++;
                Debug.LogException(ex);
            }

            report.AppendLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            Directory.CreateDirectory("Logs");
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[Deforest] Sawmill verify\n" + report);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(failures == 0 ? 0 : 3);
            }
        }

        private static string GetArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static void Check(StringBuilder report, ref int failures, bool condition, string label)
        {
            report.AppendLine((condition ? "ok   " : "FAIL ") + label);
            if (!condition)
            {
                failures++;
            }
        }

        private static float GroundY(Vector3 p)
        {
            Vector3 from = new Vector3(p.x, p.y + 60f, p.z);
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider.GetComponentInParent<ProcessingMachine>() != null ||
                    hits[i].collider.GetComponentInParent<ConveyorLine>() != null)
                {
                    continue;
                }

                best = Mathf.Max(best, hits[i].point.y);
            }

            return float.IsNegativeInfinity(best) ? p.y : best;
        }

        private static void Run(StringBuilder report, string shotDir, ref int failures)
        {
            report.AppendLine($"sawmill verify utc={DateTime.UtcNow:o}");
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            FactoryManager factory = UnityEngine.Object.FindAnyObjectByType<FactoryManager>();
            GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            FirstPersonController fpc = UnityEngine.Object.FindAnyObjectByType<FirstPersonController>();
            Check(report, ref failures, factory != null && gm != null && fpc != null, "scene has FactoryManager, GameManager, player");
            if (factory == null || gm == null || fpc == null)
            {
                return;
            }

            RainforestIntro intro = UnityEngine.Object.FindAnyObjectByType<RainforestIntro>();
            if (intro != null)
            {
                FieldInfo phase = typeof(RainforestIntro).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance);
                phase?.SetValue(intro, Enum.ToObject(phase.FieldType, 2));
            }

            typeof(FactoryManager).GetField("_unlocked", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(factory, true);
            MethodInfo tick = typeof(FactoryManager).GetMethod("TickSimulation", BindingFlags.NonPublic | BindingFlags.Instance);
            Check(report, ref failures, tick != null, "FactoryManager.TickSimulation reachable");

            gm.TryAddCurrency(5000d, "sawmill-verify");
            Check(report, ref failures, factory.TryPurchaseMachine(MachineId), "buy sawmill");
            Check(report, ref failures, factory.TryPurchaseBelt(BeltId) && factory.TryPurchaseBelt(BeltId), "buy two belts");

            Transform playerTf = fpc.transform;
            Vector3 fwd = playerTf.forward;
            fwd.y = 0f;
            fwd.Normalize();
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            Vector3 sawPos = playerTf.position + fwd * 11f;
            sawPos.y = GroundY(sawPos);
            Quaternion sawRot = Quaternion.Euler(0f, yaw, 0f);

            Check(report, ref failures, factory.TryPlaceMachine(MachineId, sawPos, sawRot), "place sawmill");
            ProcessingMachine saw = null;
            for (int i = 0; i < factory.Machines.Count; i++)
            {
                if (factory.Machines[i] != null && factory.Machines[i].CatalogMachineId == MachineId)
                {
                    saw = factory.Machines[i];
                }
            }

            Check(report, ref failures, saw != null, "sawmill machine spawned");
            if (saw == null)
            {
                return;
            }

            BoxCollider box = saw.GetComponent<BoxCollider>();
            FactoryMachineVisualFactory.MachineFootprint foot = FactoryMachineVisualFactory.FootprintFor(MachineId);
            report.AppendLine($"footprint size={foot.size} portHalfSpan={foot.portHalfSpan:0.00} colliderSize={(box != null ? box.size.ToString() : "none")}");
            Check(report, ref failures, foot.size.x >= 3.2f && foot.size.x <= 3.7f, "footprint width within 3.2-3.7 m");
            Check(report, ref failures, box != null && Mathf.Abs(box.size.x - foot.size.x) < 0.05f, "pickup collider matches the footprint");

            SawmillAnimator anim = saw.GetComponentInChildren<SawmillAnimator>();
            FactoryMachineStation station = saw.GetComponent<FactoryMachineStation>();
            Check(report, ref failures, anim != null, "SawmillAnimator present on the placed visual");
            Check(report, ref failures, station != null, "FactoryMachineStation present");
            Check(report, ref failures, TryPort(saw, true, out Vector3 inPort) & TryPort(saw, false, out Vector3 outPort2), "InputPort and OutputPort exist");
            TryPort(saw, true, out inPort);
            TryPort(saw, false, out Vector3 outPort);
            Vector3 dir = FactoryPorts.FlowDirection(saw.transform);
            report.AppendLine($"inPort={inPort} outPort={outPort} flowDir={dir}");

            // Belt ghosts snap onto both ports.
            GameObject ghost = new GameObject("VerifyBeltGhost");
            FactoryBeltVisualFactory.BuildInto(ghost, BeltId, ConveyorBeltTier.Standard);
            ghost.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            float half = 1.4f;

            Vector3 aimIn = inPort - dir * 3.6f + Vector3.Cross(Vector3.up, dir) * 0.9f;
            Vector3 posIn = aimIn;
            float yawIn = yaw;
            bool snappedIn = FactoryPorts.TrySnapBelt(ghost.transform, factory.Machines, factory.Belts, aimIn, ref posIn, ref yawIn);
            Vector3 expectedIn = inPort - dir * half;
            report.AppendLine($"snap in-belt: ok={snappedIn} pos={posIn} expected={expectedIn} yaw={yawIn:0.0}");
            Check(report, ref failures, snappedIn && FactoryPorts.HorizontalDistance(posIn, expectedIn) < 0.05f, "belt ghost snaps to the INPUT port");

            Vector3 aimOut = outPort + dir * 3.6f - Vector3.Cross(Vector3.up, dir) * 0.9f;
            Vector3 posOut = aimOut;
            float yawOut = yaw;
            bool snappedOut = FactoryPorts.TrySnapBelt(ghost.transform, factory.Machines, factory.Belts, aimOut, ref posOut, ref yawOut);
            Vector3 expectedOut = outPort + dir * half;
            report.AppendLine($"snap out-belt: ok={snappedOut} pos={posOut} expected={expectedOut} yaw={yawOut:0.0}");
            Check(report, ref failures, snappedOut && FactoryPorts.HorizontalDistance(posOut, expectedOut) < 0.05f, "belt ghost snaps to the OUTPUT port");
            UnityEngine.Object.DestroyImmediate(ghost);

            posIn.y = GroundY(posIn) + 0.02f;
            posOut.y = GroundY(posOut) + 0.02f;
            Check(report, ref failures, factory.TryPlaceBelt(BeltId, posIn, Quaternion.Euler(0f, yawIn, 0f)), "place input belt at the snapped pose");
            Check(report, ref failures, factory.TryPlaceBelt(BeltId, posOut, Quaternion.Euler(0f, yawOut, 0f)), "place output belt at the snapped pose");

            ConveyorLine beltIn = null;
            ConveyorLine beltOut = null;
            for (int i = 0; i < factory.Belts.Count; i++)
            {
                ConveyorLine b = factory.Belts[i];
                if (b == null)
                {
                    continue;
                }

                if (b.OutputMachine == saw)
                {
                    beltIn = b;
                }

                if (b.InputMachine == saw)
                {
                    beltOut = b;
                }
            }

            Check(report, ref failures, beltIn != null, "input belt auto-linked: its end feeds the sawmill");
            Check(report, ref failures, beltOut != null, "output belt auto-linked: it starts at the sawmill output");
            if (beltIn == null || beltOut == null || tick == null || anim == null || station == null)
            {
                return;
            }

            // Machine ghost snaps onto the free start of the input belt.
            Vector3 mPos = beltIn.PathStart - dir * 6f;
            float mYaw = yaw;
            bool mSnap = FactoryPorts.TrySnapMachine(MachineId, factory.Belts, beltIn.PathStart - dir * 5f, ref mPos, ref mYaw);
            Vector3 mExpected = beltIn.PathStart - dir * foot.portHalfSpan;
            report.AppendLine($"snap machine: ok={mSnap} pos={mPos} expected={mExpected} yaw={mYaw:0.0}");
            Check(report, ref failures, mSnap && FactoryPorts.HorizontalDistance(mPos, mExpected) < 0.05f && Mathf.Abs(Mathf.DeltaAngle(mYaw, yaw)) < 1f,
                "machine ghost snaps so its OUTPUT meets a free belt start");

            // Idle: nothing moves.
            float angle0 = anim.BladeAngle;
            Step(tick, factory, saw, anim, station, 0.1f, 20);
            Check(report, ref failures, !saw.IsRunning && !anim.IsSpinning && Mathf.Approximately(angle0, anim.BladeAngle), "idle: blade still");
            Check(report, ref failures, anim.LightState == SawmillLightState.Waiting, "idle: lamp amber (waiting for logs)");
            Check(report, ref failures, anim.VibrationOffsetMagnitude < 1e-5f && !anim.IsSawdustEmitting, "idle: no vibration, no sawdust");
            station.RefreshStatusBoard();
            report.AppendLine("idle status: " + station.StatusText(out _));

            // Belt-fed run.
            bool sawRunning = false;
            bool bladeMoved = false;
            bool lampGreen = false;
            bool vibrating = false;
            bool dust = false;
            bool shotRunning = false;
            float lastAngle = anim.BladeAngle;
            int fed = 0;
            float feedTimer = 0f;
            for (int step = 0; step < 400; step++)
            {
                feedTimer -= 0.05f;
                if (feedTimer <= 0f && fed < 8 && beltIn.TryEnqueue(FactoryItemType.RawLog))
                {
                    fed++;
                    feedTimer = 0.8f;
                }

                Step(tick, factory, saw, anim, station, 0.05f, 1);
                if (saw.IsRunning)
                {
                    sawRunning = true;
                    bladeMoved |= Mathf.Abs(Mathf.DeltaAngle(lastAngle, anim.BladeAngle)) > 0.01f;
                    lampGreen |= anim.LightState == SawmillLightState.Running;
                    vibrating |= anim.VibrationOffsetMagnitude > 0.0005f;
                    dust |= anim.IsSawdustEmitting;
                }

                lastAngle = anim.BladeAngle;

                if (!shotRunning && shotDir != null && saw.IsRunning && anim.SpinSpeedDegreesPerSecond > 400f &&
                    beltIn.ItemCount >= 2 && beltOut.ItemCount >= 1)
                {
                    shotRunning = true;
                    station.RefreshStatusBoard();
                    anim.SimulateSawdust(1.6f);
                    CaptureShots(shotDir, saw, station, fpc, playerTf, yaw, running: true);
                }
            }

            Check(report, ref failures, sawRunning, "belt logs reached the sawmill and it started processing");
            Check(report, ref failures, bladeMoved, "blade angle advances while running");
            Check(report, ref failures, lampGreen, "lamp is green while running");
            Check(report, ref failures, vibrating, "body vibrates while running");
            Check(report, ref failures, dust, "sawdust emits while running");
            Check(report, ref failures, beltOut.ItemCount > 0, $"planks arrived on the output belt (count={beltOut.ItemCount})");
            Check(report, ref failures, shotDir == null || shotRunning, "running screenshot captured");

            // Back to idle once the logs are gone.
            Step(tick, factory, saw, anim, station, 0.1f, 80);
            float angle1 = anim.BladeAngle;
            Step(tick, factory, saw, anim, station, 0.1f, 5);
            Check(report, ref failures, !saw.IsRunning && !anim.IsSpinning && Mathf.Approximately(angle1, anim.BladeAngle), "after the run: blade stops again");
            report.AppendLine($"after run: state={saw.State} lamp={anim.LightState} in={saw.InputCount} out={saw.OutputCount}");

            // Power switch.
            station.SecondaryInteract(null);
            Check(report, ref failures, !saw.PoweredOn, "F switches power off");
            saw.TryAcceptInput(FactoryItemType.RawLog, 2);
            Step(tick, factory, saw, anim, station, 0.1f, 30);
            Check(report, ref failures, !saw.IsRunning && !anim.IsSpinning && anim.LightState == SawmillLightState.Off, "power off: no processing, blade still, lamp off");
            station.RefreshStatusBoard();
            report.AppendLine("off status: " + station.StatusText(out _) + " | prompt: " + station.InteractionPrompt);
            station.SecondaryInteract(null);
            Check(report, ref failures, saw.PoweredOn, "F switches power on again");
            Step(tick, factory, saw, anim, station, 0.1f, 8);
            Check(report, ref failures, saw.IsRunning && anim.SpinSpeedDegreesPerSecond > 0f, "power on: the buffered logs get processed and the blade spins");
            Step(tick, factory, saw, anim, station, 0.1f, 80);

            // Hand feeding paths.
            gm.AddResource("raw_log", 3);
            int before = saw.InputCount;
            station.Interact(playerTf.gameObject);
            Check(report, ref failures, saw.InputCount > before, $"E with logs in the inventory inserts them (in {before} -> {saw.InputCount})");

            GameObject logGo = new GameObject("VerifyLog");
            LogPiece log = logGo.AddComponent<LogPiece>();
            var carrier = new FakeCarrier { Held = log };
            Step(tick, factory, saw, anim, station, 0.1f, 80);
            bool canCarry = station.CanAcceptCarried(carrier);
            bool carried = canCarry && station.TryAcceptCarried(carrier);
            Check(report, ref failures, carried, "carried log + E feeds the sawmill");

            FactoryBeltStation beltStation = beltIn.GetComponent<FactoryBeltStation>();
            Check(report, ref failures, beltStation != null, "input belt has an interaction station");
            if (beltStation != null)
            {
                gm.AddResource("raw_log", 1);
                int itemsBefore = beltIn.ItemCount;
                beltStation.Interact(playerTf.gameObject);
                Check(report, ref failures, beltIn.ItemCount > itemsBefore, "E on the belt puts an inventory log on it");
            }

            // Final shots: idle and scale reference.
            if (shotDir != null)
            {
                Step(tick, factory, saw, anim, station, 0.1f, 200);
                station.RefreshStatusBoard();
                CaptureShots(shotDir, saw, station, fpc, playerTf, yaw, running: false);
            }
        }

        private static bool TryPort(ProcessingMachine m, bool input, out Vector3 pos)
        {
            return FactoryPorts.TryGetPort(m.transform, input, out pos);
        }

        private static void Step(MethodInfo tick, FactoryManager factory, ProcessingMachine saw, SawmillAnimator anim,
            FactoryMachineStation station, float dt, int count)
        {
            for (int i = 0; i < count; i++)
            {
                tick.Invoke(factory, new object[] { dt });
                anim.Tick(dt);
            }
        }

        private static void CaptureShots(string dir, ProcessingMachine saw, FactoryMachineStation station,
            FirstPersonController fpc, Transform player, float yaw, bool running)
        {
            Directory.CreateDirectory(dir);
            Camera cam = Camera.main != null ? Camera.main : fpc.GetComponentInChildren<Camera>();
            if (cam == null)
            {
                cam = new GameObject("VerifyCam").AddComponent<Camera>();
                cam.tag = "MainCamera";
            }

            cam.enabled = true;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            string tag = running ? "running" : "idle";
            Vector3 center = saw.transform.position + Vector3.up * 1.4f;
            Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

            // Player eye view, belts left and right of the machine.
            Vector3 eye = player.position + Vector3.up * 1.7f;
            ShotAt(cam, eye, center, 68f, Path.Combine(dir, $"sawmill-ingame-firstperson-{tag}.png"));

            // Three-quarter view with a 1.8 m reference figure next to the machine.
            GameObject figure = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            figure.name = "VerifyHuman180";
            UnityEngine.Object.DestroyImmediate(figure.GetComponent<Collider>());
            Vector3 figPos = saw.transform.position - fwd * 2.6f - right * 3.0f;
            figPos.y = GroundY(figPos) + 0.9f;
            figure.transform.position = figPos;
            figure.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
            Renderer figRenderer = figure.GetComponent<Renderer>();
            figRenderer.sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.9f, 0.35f, 0.3f) };

            Vector3 threeQuarter = saw.transform.position - fwd * 7.5f + right * 4.5f + Vector3.up * 2.4f;
            ShotAt(cam, threeQuarter, center, 52f, Path.Combine(dir, $"sawmill-ingame-scale-{tag}.png"));

            Vector3 closeUp = saw.transform.position - fwd * 5.2f - right * 1.2f + Vector3.up * 2.0f;
            ShotAt(cam, closeUp, center + Vector3.up * 0.2f, 55f, Path.Combine(dir, $"sawmill-ingame-closeup-{tag}.png"));
            UnityEngine.Object.DestroyImmediate(figure);
        }

        private static void ShotAt(Camera cam, Vector3 pos, Vector3 lookAt, float fov, string path)
        {
            cam.transform.position = pos;
            cam.transform.LookAt(lookAt);
            cam.fieldOfView = fov;

            foreach (FactoryBillboard bb in UnityEngine.Object.FindObjectsByType<FactoryBillboard>(FindObjectsSortMode.None))
            {
                typeof(FactoryBillboard).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(bb, null);
            }

            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            cam.targetTexture = previous;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log("[Deforest] screenshot " + path);
        }
    }
}
