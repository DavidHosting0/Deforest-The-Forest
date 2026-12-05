using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeforestTheForest.Player
{
    /// <summary>
    /// Ensures the playable body is the Tripo ForestryWorker even when VerticalSlice.unity
    /// still has a baked PrefabInstance of the legacy Kenney <c>character-medium</c> avatar.
    /// <see cref="PlayerAvatarBuilder"/> only runs from the Vertical Slice editor menu, so
    /// asset sync alone left Madajo on the old hooded FPV mesh.
    /// </summary>
    public static class PlayerAvatarRuntime
    {
        public const string BodyName = "PlayerBody";
        public const string ForestryAssetPath = "Assets/_Project/Art/Characters/ForestryWorker/ForestryWorker.fbx";
        public const string ForestryResourcesPath = "Characters/ForestryWorker";
        public const string ForestryIdlePath = "Assets/_Project/Art/Characters/ForestryWorker/Animations/FW_Idle.fbx";
        public const string ForestryWalkPath = "Assets/_Project/Art/Characters/ForestryWorker/Animations/FW_Walk.fbx";
        public const string ForestryRunPath = "Assets/_Project/Art/Characters/ForestryWorker/Animations/FW_Run.fbx";
        public const string ForestrySprintPath = "Assets/_Project/Art/Characters/ForestryWorker/Animations/FW_Sprint.fbx";
        public const string LegacyControllerPath = "Assets/_Project/Art/Models/Player/PlayerAvatar.controller";
        public const float TargetHeight = 1.75f;

        public static void Ensure(FirstPersonController controller)
        {
            if (controller == null)
            {
                return;
            }

            Transform player = controller.transform;
            Transform body = player.Find(BodyName);
            bool alreadyForestry = body != null && body.GetComponent<ForestryWorkerMarker>() != null;

            if (!alreadyForestry)
            {
                GameObject source = LoadForestryModel();
                if (source == null)
                {
                    Debug.LogWarning("[Deforest] ForestryWorker model missing; leaving legacy PlayerBody in place.");
                    if (body != null)
                    {
                        ConfigureFirstPersonVisibility(body.gameObject, controller);
                    }

                    return;
                }

                if (body != null)
                {
                    // Immediate: avoid one FPV frame inside the legacy hood before Destroy() lands.
                    Object.DestroyImmediate(body.gameObject);
                }

                body = Object.Instantiate(source, player).transform;
                body.name = BodyName;
                body.localRotation = Quaternion.identity;
                body.localPosition = Vector3.zero;
                body.gameObject.AddComponent<ForestryWorkerMarker>();
                FitToHeight(body.gameObject, TargetHeight);
                StripColliders(body.gameObject);
                WireAnimator(body.gameObject, controller);
                Debug.Log("[Deforest] Runtime-swapped PlayerBody to Tripo ForestryWorker.");
            }

            ConfigureFirstPersonVisibility(body.gameObject, controller);
        }

        private static GameObject LoadForestryModel()
        {
#if UNITY_EDITOR
            GameObject editorAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ForestryAssetPath);
            if (editorAsset != null)
            {
                return editorAsset;
            }
#endif
            GameObject resources = Resources.Load<GameObject>(ForestryResourcesPath);
            if (resources != null)
            {
                return resources;
            }

            return null;
        }

        private static void WireAnimator(GameObject body, FirstPersonController controller)
        {
            Animator animator = body.GetComponent<Animator>();
            if (animator == null)
            {
                animator = body.AddComponent<Animator>();
            }

            RuntimeAnimatorController baseController = LoadLegacyController();
            AnimationClip idle = LoadClip(ForestryIdlePath);
            AnimationClip walk = LoadClip(ForestryWalkPath);
            AnimationClip run = LoadClip(ForestryRunPath);
            AnimationClip sprint = LoadClip(ForestrySprintPath);

            if (baseController != null)
            {
                if (idle != null || walk != null || run != null || sprint != null)
                {
                    AnimatorOverrideController ov = new AnimatorOverrideController(baseController);
                    List<KeyValuePair<AnimationClip, AnimationClip>> pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    ov.GetOverrides(pairs);
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        AnimationClip original = pairs[i].Key;
                        if (original == null)
                        {
                            continue;
                        }

                        string n = original.name.ToLowerInvariant();
                        AnimationClip replacement = null;
                        if (n.Contains("sprint") && sprint != null)
                        {
                            replacement = sprint;
                        }
                        else if (n.Contains("run") && run != null)
                        {
                            replacement = run;
                        }
                        else if (n.Contains("walk") && walk != null)
                        {
                            replacement = walk;
                        }
                        else if (n.Contains("idle") && idle != null)
                        {
                            replacement = idle;
                        }

                        if (replacement != null)
                        {
                            pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, replacement);
                        }
                    }

                    ov.ApplyOverrides(pairs);
                    animator.runtimeAnimatorController = ov;
                }
                else
                {
                    animator.runtimeAnimatorController = baseController;
                }
            }

            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            PlayerAvatar avatar = body.GetComponent<PlayerAvatar>();
            if (avatar == null)
            {
                avatar = body.AddComponent<PlayerAvatar>();
            }

            avatar.Configure(controller, animator);
        }

        private static RuntimeAnimatorController LoadLegacyController()
        {
#if UNITY_EDITOR
            RuntimeAnimatorController editor = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(LegacyControllerPath);
            if (editor != null)
            {
                return editor;
            }
#endif
            return Resources.Load<RuntimeAnimatorController>("Characters/PlayerAvatar");
        }

        private static AnimationClip LoadClip(string assetPath)
        {
#if UNITY_EDITOR
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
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
#else
            string file = Path.GetFileNameWithoutExtension(assetPath);
            return Resources.Load<AnimationClip>("Characters/Animations/" + file);
#endif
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
            body.transform.localScale = Vector3.one * (targetHeight / height);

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

        private static void StripColliders(GameObject body)
        {
            Collider[] colliders = body.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Object.Destroy(colliders[i]);
            }
        }

        /// <summary>
        /// Prevents FPV camera from sitting inside the head/hood/helmet mesh while keeping
        /// the body for third-person, shadows, and lower-body visibility.
        /// </summary>
        public static void ConfigureFirstPersonVisibility(GameObject body, FirstPersonController controller)
        {
            if (body == null)
            {
                return;
            }

            string[] hideBones =
            {
                "Head", "head", "mixamorig:Head", "HeadTop_End",
                "Helmet", "helmet", "Hat", "hat", "HardHat",
                "Neck", "neck", "mixamorig:Neck"
            };

            bool hidHead = false;
            Transform[] all = body.GetComponentsInChildren<Transform>(true);
            for (int b = 0; b < hideBones.Length; b++)
            {
                string needle = hideBones[b];
                for (int i = 0; i < all.Length; i++)
                {
                    string name = all[i].name;
                    if (name == needle ||
                        name.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        all[i].localScale = Vector3.zero;
                        hidHead = true;
                    }
                }
            }

            Camera view = controller != null ? controller.GetComponentInChildren<Camera>() : null;
            if (view != null && view.nearClipPlane < 0.15f)
            {
                view.nearClipPlane = 0.15f;
            }

            // Extra FPV clearance: nudge body slightly behind the camera pivot so a
            // single-mesh hood/helmet cannot envelope the lens even before bone hide.
            Vector3 local = body.transform.localPosition;
            if (local.z > -0.2f)
            {
                local.z = -0.25f;
                body.transform.localPosition = local;
            }

            if (!hidHead && view != null)
            {
                // Last resort for non-humanoid / missing head bones: don't draw the body in FPV.
                // Shadows remain; other cameras still see the mesh if they don't share this camera.
                SkinnedMeshRenderer[] emergency = body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < emergency.Length; i++)
                {
                    emergency[i].shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                }
            }

            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].shadowCastingMode = ShadowCastingMode.On;
                renderers[i].receiveShadows = true;
            }

            SkinnedMeshRenderer[] skinned = body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < skinned.Length; i++)
            {
                skinned[i].updateWhenOffscreen = true;
            }
        }
    }
}
