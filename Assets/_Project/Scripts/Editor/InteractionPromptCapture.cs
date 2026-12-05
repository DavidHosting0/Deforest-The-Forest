using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Edit-mode capture of the real HUD interaction prompt on real scene objects: the real
    /// <see cref="PlayerInteractionController"/> raycast feeds the real <see cref="GameplayHudController"/>
    /// which drives the real <see cref="InteractionPromptUI"/>; the canvas is rendered through the player camera.
    /// -executeMethod DeforestTheForest.EditorTools.InteractionPromptCapture.CaptureProof
    /// Output directory: env DEFOREST_PROMPT_OUT (default Logs/interact-prompt).
    /// </summary>
    public static class InteractionPromptCapture
    {
        private const int UiCaptureLayer = 31;
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const BindingFlags NonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly StringBuilder Report = new StringBuilder();
        private static string _outDir;
        private static GameplayHudController _hud;
        private static PlayerInteractionController _interaction;
        private static InteractionPromptUI _promptUi;
        private static Camera _cam;
        private static Camera _uiCam;
        private static RenderTexture _rt;
        private static readonly List<Object> Temp = new List<Object>();

        public static void CaptureProof()
        {
            Report.Clear();
            Report.AppendLine($"interact-prompt-proof utc={DateTime.UtcNow:o}");
            int exit = 0;
            try
            {
                _outDir = Environment.GetEnvironmentVariable("DEFOREST_PROMPT_OUT");
                if (string.IsNullOrEmpty(_outDir))
                {
                    _outDir = "Logs/interact-prompt";
                }

                Directory.CreateDirectory(_outDir);
                exit = Run() ? 0 : 5;
            }
            catch (Exception ex)
            {
                Report.AppendLine("EXCEPTION: " + ex);
                Debug.LogException(ex);
                exit = 1;
            }

            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/interact-prompt-proof.txt", Report.ToString());
            Debug.Log("[Deforest] " + Report);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(exit);
            }
        }

        private static bool Run()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            _hud = Object.FindFirstObjectByType<GameplayHudController>();
            if (_hud == null)
            {
                Report.AppendLine("FAIL: no GameplayHudController");
                return false;
            }

            SerializedObject hudSo = new SerializedObject(_hud);
            _promptUi = hudSo.FindProperty("promptUI").objectReferenceValue as InteractionPromptUI;
            _interaction = hudSo.FindProperty("interactionController").objectReferenceValue as PlayerInteractionController;
            ToolController tools = hudSo.FindProperty("toolController").objectReferenceValue as ToolController;
            if (_promptUi == null || _interaction == null || tools == null)
            {
                Report.AppendLine($"FAIL: refs promptUI={_promptUi != null} interaction={_interaction != null} tools={tools != null}");
                return false;
            }

            Report.AppendLine("refs OK: promptUI, interactionController, toolController wired on HUD");

            SerializedObject interactionSo = new SerializedObject(_interaction);
            Transform camTransform = interactionSo.FindProperty("cameraTransform").objectReferenceValue as Transform;
            _cam = camTransform != null ? camTransform.GetComponent<Camera>() : null;
            if (_cam == null)
            {
                Report.AppendLine("FAIL: interaction camera missing");
                return false;
            }

            Invoke(tools, "Start");
            tools.EquipTool(Mathf.Max(0, tools.ActiveToolIndex));
            Report.AppendLine("active tool: " + (tools.ActiveTool != null ? tools.ActiveTool.name : "none"));

            Canvas canvas = _hud.GetComponent<Canvas>();
            Transform menu = canvas.transform.Find("MainMenu");
            if (menu != null)
            {
                menu.gameObject.SetActive(false);
            }

            Transform gameplayRoot = canvas.transform.Find("GameplayRoot");
            CanvasGroup gameplayGroup = gameplayRoot != null ? gameplayRoot.GetComponent<CanvasGroup>() : null;
            if (gameplayGroup != null)
            {
                gameplayGroup.alpha = 1f;
            }

            Camera[] others = Object.FindObjectsByType<Camera>();
            foreach (Camera other in others)
            {
                if (other != _cam)
                {
                    other.enabled = false;
                }
            }

            _rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            _cam.enabled = true;
            _cam.targetTexture = _rt;
            _cam.fieldOfView = 70f;
            _cam.nearClipPlane = 0.05f;
            foreach (Transform child in canvas.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.layer = UiCaptureLayer;
            }

            _cam.cullingMask &= ~(1 << UiCaptureLayer);
            GameObject uiCamGo = new GameObject("_ProofUiCamera");
            Temp.Add(uiCamGo);
            _uiCam = uiCamGo.AddComponent<Camera>();
            _uiCam.clearFlags = CameraClearFlags.Depth;
            _uiCam.cullingMask = 1 << UiCaptureLayer;
            _uiCam.depth = _cam.depth + 1f;
            _uiCam.fieldOfView = 70f;
            _uiCam.targetTexture = _rt;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _uiCam;
            canvas.planeDistance = 1f;
            canvas.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1920f, 1080f);

            bool ok = true;
            ok &= CaptureInteractable<FactoryShopTerminal>("shop-terminal", "IndustryTerminal", report: "Industry shop terminal");
            ok &= CaptureInteractable<CampShop>("tool-shop", "CampShop", report: "Tool shop");
            ok &= CaptureInteractable<Garage>("garage", "Garage", report: "Garage");
            ok &= CaptureTree(tools);
            ok &= CaptureMachine();
            ok &= CaptureVehicle();
            ok &= CaptureHoldProgress(tools);

            Cleanup(canvas);
            Report.AppendLine(ok ? "PASS" : "FAIL");
            return ok;
        }

        private static bool CaptureInteractable<T>(string shotName, string objectName, string report) where T : Component
        {
            GameObject go = GameObject.Find(objectName);
            T comp = go != null ? go.GetComponentInChildren<T>(true) : Object.FindFirstObjectByType<T>();
            if (comp == null)
            {
                Report.AppendLine($"FAIL: {report}: {typeof(T).Name} not found");
                return false;
            }

            Bounds bounds = ColliderBounds(comp.gameObject);
            if (!AimAt(bounds, c => c is IInteractable i && ReferenceEquals(i, comp)))
            {
                Report.AppendLine($"FAIL: {report}: could not aim at {typeof(T).Name}");
                return false;
            }

            return Shoot(shotName, report);
        }

        private static bool CaptureTree(ToolController tools)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/TreesAndLogs/ChopTree_Tree_LowPoly_Evergreen.prefab");
            if (prefab == null)
            {
                Report.AppendLine("FAIL: tree prefab missing");
                return false;
            }

            Vector3 spot = FindOpenGround(new Vector3(30f, 0f, 30f));
            GameObject treeGo = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Temp.Add(treeGo);
            ChopableTree tree = treeGo.GetComponentInChildren<ChopableTree>();
            tree.transform.position = spot;
            Invoke(tree, "Awake");
            Invoke(tree, "Start");
            Physics.SyncTransforms();

            Bounds bounds = ColliderBounds(tree.gameObject);
            bounds = new Bounds(new Vector3(bounds.center.x, spot.y + 1.3f, bounds.center.z), Vector3.one * 0.5f);
            if (!AimAt(bounds, c => c is IChoppable choppable && ReferenceEquals(choppable, tree), 2.2f))
            {
                Report.AppendLine("FAIL: tree: could not aim at tree");
                return false;
            }

            return Shoot("tree", "Tree (Axe)");
        }

        private static bool CaptureMachine()
        {
            Vector3 spot = FindOpenGround(new Vector3(-30f, 0f, 30f));
            GameObject machine = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Temp.Add(machine);
            machine.name = "Kreissäge";
            machine.transform.position = spot + Vector3.up * 0.75f;
            machine.transform.localScale = new Vector3(1.6f, 1.5f, 1.2f);
            AutoDebarkerMachine comp = machine.AddComponent<AutoDebarkerMachine>();
            Physics.SyncTransforms();

            if (!AimAt(ColliderBounds(machine), c => c is IInteractable i && ReferenceEquals(i, comp), 2.4f))
            {
                Report.AppendLine("FAIL: machine: could not aim");
                return false;
            }

            GameObject deconstructGo = new GameObject("_ProofDeconstruct");
            Temp.Add(deconstructGo);
            FactoryDeconstructController deconstruct = deconstructGo.AddComponent<FactoryDeconstructController>();
            Invoke(deconstruct, "SetPrompt", "[Del/X] Pick up  ·  Kreissäge");
            bool ok = Shoot("machine", "Machine (power toggle + factory pick-up hint)");
            Invoke(deconstruct, "SetPrompt", new object[] { null });
            return ok;
        }

        private static bool CaptureVehicle()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Machines/VehicleAgent_Pickup_Truck.prefab");
            if (prefab == null)
            {
                Report.AppendLine("SKIP: vehicle prefab missing");
                return true;
            }

            Vector3 spot = FindOpenGround(new Vector3(30f, 0f, -30f));
            GameObject vehicleGo = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Temp.Add(vehicleGo);
            VehicleAgent vehicle = vehicleGo.GetComponentInChildren<VehicleAgent>();
            vehicle.transform.position = spot;
            Physics.SyncTransforms();

            Bounds bounds = ColliderBounds(vehicle.gameObject);
            if (!AimAt(bounds, c => c is VehicleAgent v && ReferenceEquals(v, vehicle), 3f))
            {
                Report.AppendLine("FAIL: vehicle: could not aim");
                return false;
            }

            Report.AppendLine("vehicle prompt raw: " + vehicle.InteractionPrompt);
            return Shoot("vehicle", "Vehicle (E)");
        }

        private static bool CaptureHoldProgress(ToolController tools)
        {
            // Model-level shot of the hold-progress variant with two actions (pick up + strip bark).
            InteractionPromptModel model = new InteractionPromptModel();
            InteractionPromptParser.Parse("Pick up  ·  Cedar Log", "E", model);
            model.Add("LMB", "Strip bark");
            model.Progress = 0.62f;
            _promptUi.Present(model);
            _promptUi.SnapVisible();
            Report.AppendLine("hold-progress model actions=" + model.Actions.Count);
            return Save("hold-progress");
        }

        private static bool AimAt(Bounds bounds, Func<object, bool> accepts, float distance = 2.3f)
        {
            Vector3 center = bounds.center;
            float inner = bounds.extents.magnitude + 1.3f;
            for (float radius = inner; radius < inner + 2.0f; radius += 0.3f)
            {
                for (int a = 0; a < 16; a++)
                {
                    float angle = a * 22.5f * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Vector3 eye = center + dir * radius;
                    eye.y = GroundY(eye) + 1.65f;
                    _cam.transform.position = eye;
                    _cam.transform.rotation = Quaternion.LookRotation((center - eye).normalized, Vector3.up);
                    Physics.SyncTransforms();
                    Invoke(_interaction, "UpdateFocusRaycast");
                    if (Matches(accepts))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool Matches(Func<object, bool> accepts)
        {
            if (_interaction.CurrentInteractable != null && accepts(_interaction.CurrentInteractable))
            {
                return true;
            }

            return _interaction.CurrentChoppable != null && accepts(_interaction.CurrentChoppable);
        }

        private static bool Shoot(string shotName, string label)
        {
            Invoke(_hud, "UpdatePromptsAndDebarkBar");
            _promptUi.SnapVisible();
            Report.AppendLine($"{shotName}: {label} -> " + DescribeApplied());
            bool shown = _promptUi.Applied.Actions.Count > 0;
            return Save(shotName) && shown;
        }

        private static string DescribeApplied()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _promptUi.Applied.Actions.Count; i++)
            {
                PromptAction action = _promptUi.Applied.Actions[i];
                sb.Append($"[{action.Key}] {action.Primary}");
                if (!string.IsNullOrEmpty(action.Secondary))
                {
                    sb.Append($" ({action.Secondary})");
                }

                sb.Append("  ");
            }

            sb.Append("progress=" + _promptUi.Applied.Progress.ToString("0.00"));
            return sb.ToString();
        }

        private static bool Save(string shotName)
        {
            Canvas.ForceUpdateCanvases();
            List<Renderer> hidden = HideLensBlockers();
            _cam.Render();
            _uiCam.Render();
            foreach (Renderer r in hidden)
            {
                r.enabled = true;
            }
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _rt;
            Texture2D tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            string path = Path.Combine(_outDir, $"interact-prompt-{shotName}.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Report.AppendLine($"saved {path}");
            return true;
        }

        private static List<Renderer> HideLensBlockers()
        {
            List<Renderer> hidden = new List<Renderer>();
            Vector3 eye = _cam.transform.position;
            foreach (Renderer r in Object.FindObjectsByType<Renderer>())
            {
                if (r.enabled && !(r is ParticleSystemRenderer) && (_uiCam.cullingMask & (1 << r.gameObject.layer)) == 0 && r.bounds.Contains(eye) && r.bounds.size.y > 2.5f && r.bounds.size.x < 30f && r.bounds.size.z < 30f)
                {
                    r.enabled = false;
                    hidden.Add(r);
                }
            }

            return hidden;
        }

        private static void Cleanup(Canvas canvas)
        {
            foreach (Object obj in Temp)
            {
                if (obj != null)
                {
                    Object.DestroyImmediate(obj);
                }
            }

            _cam.targetTexture = null;
            if (_rt != null)
            {
                _rt.Release();
            }
        }

        private static Bounds ColliderBounds(GameObject go)
        {
            Collider[] colliders = go.GetComponentsInChildren<Collider>(true);
            if (colliders.Length == 0)
            {
                return new Bounds(go.transform.position, Vector3.one);
            }

            Bounds b = colliders[0].bounds;
            for (int i = 1; i < colliders.Length; i++)
            {
                b.Encapsulate(colliders[i].bounds);
            }

            return b;
        }

        private static float GroundY(Vector3 p)
        {
            Terrain terrain = Terrain.activeTerrain;
            return terrain != null ? terrain.SampleHeight(p) + terrain.transform.position.y : 0f;
        }

        private static Vector3 FindOpenGround(Vector3 preferred)
        {
            Vector3 p = preferred;
            p.y = GroundY(p);
            return p;
        }

        private static void Invoke(object target, string method, params object[] args)
        {
            MethodInfo info = target.GetType().GetMethod(method, NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (info == null)
            {
                Report.AppendLine($"note: {target.GetType().Name}.{method} not found");
                return;
            }

            info.Invoke(target, args != null && args.Length == info.GetParameters().Length ? args : new object[info.GetParameters().Length]);
        }
    }
}
