using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using DeforestTheForest.Player;

namespace DeforestTheForest.EditorTools
{
    internal static class PlayerAvatarBuilder
    {
        private const string Folder = VerticalSliceBuilder.Root + "/Art/Models/Player";
        private const string ModelPath = Folder + "/character-medium.fbx";
        private const string SkinPath = Folder + "/adventurer.png";
        private const string IdlePath = Folder + "/idle.fbx";
        private const string WalkPath = Folder + "/walk.fbx";
        private const string RunPath = Folder + "/run.fbx";
        private const string ControllerPath = VerticalSliceBuilder.Root + "/Art/Models/Player/PlayerAvatar.controller";
        private const string SkinMaterialPath = VerticalSliceBuilder.Root + "/Materials/Mat_PlayerAdventurer.mat";

        public static bool IsAvailable
        {
            get
            {
                string project = Directory.GetParent(Application.dataPath).FullName;
                string absolute = Path.Combine(project, ModelPath.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(absolute);
            }
        }

        public static void Attach(Transform player, FirstPersonController controller)
        {
            if (!IsAvailable)
            {
                Debug.LogWarning("[Deforest] Player model is missing. Expected " + ModelPath);
                return;
            }

            ConfigureModel(ModelPath, importAnimation: false, sourceAvatar: null);
            Avatar avatar = FindAvatar(ModelPath);
            ConfigureModel(IdlePath, importAnimation: true, sourceAvatar: avatar);
            ConfigureModel(WalkPath, importAnimation: true, sourceAvatar: avatar);
            ConfigureModel(RunPath, importAnimation: true, sourceAvatar: avatar);

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (source == null)
            {
                Debug.LogError("[Deforest] Could not load the player model.");
                return;
            }

            GameObject body = (GameObject)PrefabUtility.InstantiatePrefab(source, player);
            body.name = "PlayerBody";
            body.transform.localRotation = Quaternion.identity;
            body.transform.localPosition = Vector3.zero;
            FitToHeight(body, 1.75f);
            ApplySkin(body);
            StripColliders(body);

            Animator animator = body.GetComponent<Animator>();
            if (animator == null)
            {
                animator = body.AddComponent<Animator>();
            }

            animator.runtimeAnimatorController = BuildController();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            PlayerAvatar avatarDriver = body.AddComponent<PlayerAvatar>();
            SerializedObject so = new SerializedObject(avatarDriver);
            so.FindProperty("playerController").objectReferenceValue = controller;
            so.FindProperty("animator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();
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
            Texture2D skin = AssetDatabase.LoadAssetAtPath<Texture2D>(SkinPath);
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

        private static RuntimeAnimatorController BuildController()
        {
            AnimationClip idle = LoadClip(IdlePath);
            AnimationClip walk = LoadClip(WalkPath);
            AnimationClip run = LoadClip(RunPath);
            if (idle == null)
            {
                return null;
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller != null)
            {
                AssetDatabase.DeleteAsset(ControllerPath);
            }

            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("Moving", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Sprinting", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState idleState = machine.AddState("Idle");
            idleState.motion = idle;
            machine.defaultState = idleState;

            AnimatorState walkState = machine.AddState("Walk");
            walkState.motion = walk != null ? walk : idle;
            AnimatorState runState = machine.AddState("Run");
            runState.motion = run != null ? run : walkState.motion;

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

        private static Avatar FindAvatar(string path)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is Avatar avatar)
                {
                    return avatar;
                }
            }

            return null;
        }

        private static void ConfigureModel(string path, bool importAnimation, Avatar sourceAvatar)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                return;
            }

            importer.globalScale = 1f;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = importAnimation;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            if (importAnimation && sourceAvatar != null)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = sourceAvatar;
                List<ModelImporterClipAnimation> clips = new List<ModelImporterClipAnimation>();
                ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
                for (int i = 0; i < defaults.Length; i++)
                {
                    ModelImporterClipAnimation clip = defaults[i];
                    clip.loopTime = true;
                    clips.Add(clip);
                }

                if (clips.Count > 0)
                {
                    importer.clipAnimations = clips.ToArray();
                }
            }
            else
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            }

            importer.SaveAndReimport();
        }
    }
}
