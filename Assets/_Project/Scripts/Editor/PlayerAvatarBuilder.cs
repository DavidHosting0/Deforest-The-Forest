using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Player;

namespace DeforestTheForest.EditorTools
{
    internal static class PlayerAvatarBuilder
    {
        private const string LegacyFolder = VerticalSliceBuilder.Root + "/Art/Models/Player";
        private const string ForestryFolder = VerticalSliceBuilder.Root + "/Art/Characters/ForestryWorker";
        private const string ForestryModelPath = ForestryFolder + "/ForestryWorker.fbx";
        private const string ForestryIdlePath = ForestryFolder + "/Animations/FW_Idle.fbx";
        private const string ForestryWalkPath = ForestryFolder + "/Animations/FW_Walk.fbx";
        private const string ForestryRunPath = ForestryFolder + "/Animations/FW_Run.fbx";
        private const string ForestrySprintPath = ForestryFolder + "/Animations/FW_Sprint.fbx";
        private const string ForestryControllerPath = ForestryFolder + "/ForestryWorker.controller";

        private const string LegacyModelPath = LegacyFolder + "/character-medium.fbx";
        private const string LegacySkinPath = LegacyFolder + "/adventurer.png";
        private const string LegacyIdlePath = LegacyFolder + "/idle.fbx";
        private const string LegacyWalkPath = LegacyFolder + "/walk.fbx";
        private const string LegacyRunPath = LegacyFolder + "/run.fbx";
        private const string LegacyControllerPath = LegacyFolder + "/PlayerAvatar.controller";
        private const string SkinMaterialPath = VerticalSliceBuilder.Root + "/Materials/Mat_PlayerAdventurer.mat";

        private static bool ForestryAvailable => ExistsInProject(ForestryModelPath);
        private static bool LegacyAvailable => ExistsInProject(LegacyModelPath);

        public static bool IsAvailable => ForestryAvailable || LegacyAvailable;

        private static bool ExistsInProject(string assetPath)
        {
            string project = Directory.GetParent(Application.dataPath).FullName;
            string absolute = Path.Combine(project, assetPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(absolute);
        }

        public static void Attach(Transform player, FirstPersonController controller)
        {
            if (!IsAvailable)
            {
                Debug.LogWarning("[Deforest] Player model is missing. Expected " + ForestryModelPath);
                return;
            }

            bool useForestry = ForestryAvailable;
            string modelPath = useForestry ? ForestryModelPath : LegacyModelPath;
            string idlePath = useForestry ? ForestryIdlePath : LegacyIdlePath;
            string walkPath = useForestry ? ForestryWalkPath : LegacyWalkPath;
            string runPath = useForestry ? ForestryRunPath : LegacyRunPath;
            string controllerPath = useForestry ? ForestryControllerPath : LegacyControllerPath;

            ConfigureModel(modelPath, importAnimation: false);
            ConfigureModel(idlePath, importAnimation: true);
            ConfigureModel(walkPath, importAnimation: true);
            ConfigureModel(runPath, importAnimation: true);
            if (useForestry && ExistsInProject(ForestrySprintPath))
            {
                ConfigureModel(ForestrySprintPath, importAnimation: true);
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (source == null)
            {
                Debug.LogError("[Deforest] Could not load the player model at " + modelPath);
                return;
            }

            Transform existingBody = player.Find("PlayerBody");
            if (existingBody != null)
            {
                Object.DestroyImmediate(existingBody.gameObject);
            }

            GameObject body = (GameObject)PrefabUtility.InstantiatePrefab(source, player);
            body.name = "PlayerBody";
            body.transform.localRotation = Quaternion.identity;
            body.transform.localPosition = Vector3.zero;
            FitToHeight(body, 1.75f);
            if (!useForestry)
            {
                ApplySkin(body);
            }
            else if (body.GetComponent<ForestryWorkerMarker>() == null)
            {
                body.AddComponent<ForestryWorkerMarker>();
            }

            StripColliders(body);

            Animator animator = body.GetComponent<Animator>();
            if (animator == null)
            {
                animator = body.AddComponent<Animator>();
            }

            animator.runtimeAnimatorController = BuildController(
                controllerPath,
                idlePath,
                walkPath,
                runPath,
                useForestry ? ForestrySprintPath : null);
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            PlayerAvatar avatarDriver = body.AddComponent<PlayerAvatar>();
            SerializedObject so = new SerializedObject(avatarDriver);
            so.FindProperty("playerController").objectReferenceValue = controller;
            so.FindProperty("animator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();

            if (useForestry)
            {
                PlayerAvatarRuntime.ConfigureFirstPersonVisibility(body, controller);
            }

            Debug.Log(useForestry
                ? "[Deforest] Attached Tripo ForestryWorker player body."
                : "[Deforest] Attached legacy Kenney player body.");
        }

        [MenuItem("Tools/Deforest/Player/Swap Scene Player To ForestryWorker")]
        public static void SwapScenePlayerMenu()
        {
            GameObject player = GameObject.Find("Player");
            FirstPersonController controller = player != null
                ? player.GetComponent<FirstPersonController>()
                : Object.FindFirstObjectByType<FirstPersonController>();
            if (controller == null)
            {
                Debug.LogError("[Deforest] No FirstPersonController in the open scene.");
                return;
            }

            Attach(controller.transform, controller);
            EditorSceneManager.MarkSceneDirty(controller.gameObject.scene);
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[Deforest] Scene PlayerBody swapped to ForestryWorker and scene saved.");
        }

        /// <summary>
        /// Batchmode: -executeMethod DeforestTheForest.EditorTools.PlayerAvatarBuilder.SwapScenePlayerCli
        /// </summary>
        public static void SwapScenePlayerCli()
        {
            string scenePath = VerticalSliceBuilder.Root + "/Scenes/VerticalSlice.unity";
            EditorSceneManager.OpenScene(scenePath);
            SwapScenePlayerMenu();
        }

        private static void FitToHeight(GameObject body, float targetHeight)
        {
            Renderer[] renderers = body.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            float height = Mathf.Max(0.01f, bounds.size.y);
            float scale = targetHeight / height;
            body.transform.localScale = Vector3.one * scale;

            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            Vector3 pos = body.transform.position;
            Vector3 anchor = body.transform.parent != null ? body.transform.parent.position : Vector3.zero;
            pos.x += anchor.x - bounds.center.x;
            pos.z += anchor.z - bounds.center.z;
            pos.y += anchor.y - bounds.min.y;
            body.transform.position = pos;
        }

        private static void ApplySkin(GameObject body)
        {
            Texture2D skin = AssetDatabase.LoadAssetAtPath<Texture2D>(LegacySkinPath);
            if (skin == null)
            {
                return;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(SkinMaterialPath);
            if (material == null)
            {
                material = new Material(VerticalSliceBuilder.LitShader()) { name = "Mat_PlayerAdventurer" };
                AssetDatabase.CreateAsset(material, SkinMaterialPath);
            }

            material.color = Color.white;
            material.mainTexture = skin;
            material.SetFloat("_Glossiness", 0.08f);
            material.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(material);

            Renderer[] renderers = body.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] slots = renderers[i].sharedMaterials;
                for (int s = 0; s < slots.Length; s++)
                {
                    slots[s] = material;
                }

                renderers[i].sharedMaterials = slots;
            }
        }

        private static void StripColliders(GameObject body)
        {
            Collider[] colliders = body.GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
            {
                Object.DestroyImmediate(colliders[i]);
            }
        }

        private static RuntimeAnimatorController BuildController(
            string controllerPath,
            string idlePath,
            string walkPath,
            string runPath,
            string sprintPath)
        {
            AnimationClip idle = LoadClip(idlePath);
            AnimationClip walk = LoadClip(walkPath);
            AnimationClip run = LoadClip(runPath);
            AnimationClip sprint = string.IsNullOrEmpty(sprintPath) ? null : LoadClip(sprintPath);
            if (idle == null)
            {
                return null;
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller != null)
            {
                AssetDatabase.DeleteAsset(controllerPath);
            }

            controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            controller.AddParameter("Moving", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Sprinting", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState idleState = machine.AddState("Idle");
            idleState.motion = idle;
            machine.defaultState = idleState;

            AnimatorState walkState = machine.AddState("Walk");
            walkState.motion = walk != null ? walk : idle;
            AnimatorState runState = machine.AddState("Run");
            runState.motion = sprint != null ? sprint : (run != null ? run : walkState.motion);

            Link(idleState, walkState, "Moving", ifTrue: true);
            Link(walkState, idleState, "Moving", ifTrue: false);
            Link(walkState, runState, "Sprinting", ifTrue: true);
            Link(idleState, runState, "Sprinting", ifTrue: true);
            Link(runState, walkState, "Sprinting", ifTrue: false);
            Link(runState, idleState, "Moving", ifTrue: false);
            return controller;
        }

        private static void Link(AnimatorState from, AnimatorState to, string parameter, bool ifTrue)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = 0.12f;
            transition.AddCondition(ifTrue ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
        }

        private static AnimationClip LoadClip(string path)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
            AnimationClip best = null;
            for (int i = 0; i < assets.Length; i++)
            {
                AnimationClip clip = assets[i] as AnimationClip;
                if (clip == null || clip.name.StartsWith("__"))
                {
                    continue;
                }

                best = clip;
            }

            return best;
        }

        private static void ConfigureModel(string path, bool importAnimation)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                return;
            }

            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = importAnimation;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            if (importAnimation)
            {
                List<ModelImporterClipAnimation> clips = new List<ModelImporterClipAnimation>();
                ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
                for (int i = 0; i < defaults.Length; i++)
                {
                    ModelImporterClipAnimation clip = defaults[i];
                    clip.loopTime = true;
                    clip.lockRootRotation = true;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = true;
                    clips.Add(clip);
                }

                if (clips.Count > 0)
                {
                    importer.clipAnimations = clips.ToArray();
                }
            }

            importer.SaveAndReimport();
        }
    }
}
