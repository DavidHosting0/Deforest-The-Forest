using UnityEngine;
using UnityEngine.Rendering;

namespace DeforestTheForest.Player
{
    /// <summary>
    /// Visible first-person body. The clips drive the legs; the right arm is posed so the axe stays in the hand.
    /// </summary>
    public class PlayerAvatar : MonoBehaviour
    {
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private Animator animator;

        private Transform _player;
        private Transform _upperArm;
        private Transform _foreArm;
        private Transform _hand;
        private Transform _tool;
        private bool _armed;

        public void Configure(FirstPersonController controller, Animator bodyAnimator)
        {
            playerController = controller;
            animator = bodyAnimator;
            CacheBones();
            EnableShadows();
            PlayerAvatarRuntime.ConfigureFirstPersonVisibility(gameObject, playerController);
        }

        private void Start()
        {
            CacheBones();
            EnableShadows();
            PlayerAvatarRuntime.ConfigureFirstPersonVisibility(gameObject, playerController);
        }

        private void CacheBones()
        {
            _player = playerController != null ? playerController.transform : transform.parent;
            _upperArm = FindBone("RightUpperArm", "RightArm", "mixamorig:RightArm");
            _foreArm = FindBone("RightLowerArm", "RightForeArm", "mixamorig:RightForeArm");
            _hand = FindBone("RightHand", "mixamorig:RightHand");
        }

        private void Update()
        {
            if (animator == null || playerController == null)
            {
                return;
            }

            bool moving = playerController.IsMoving && !playerController.IsInputLocked;
            animator.SetBool("Moving", moving);
            animator.SetBool("Sprinting", moving && playerController.IsSprinting);
        }

        private void LateUpdate()
        {
            if (!_armed)
            {
                PlaceToolInHand();
            }

            if (_upperArm == null || _foreArm == null || _hand == null || _player == null)
            {
                return;
            }

            Vector3 target = _tool != null
                ? _tool.TransformPoint(new Vector3(0f, -0.08f, -0.05f))
                : _player.TransformPoint(new Vector3(0.24f, 1.45f, 0.48f));
            Vector3 pole = _player.TransformPoint(new Vector3(0.55f, 1.15f, -0.05f));
            for (int i = 0; i < 8; i++)
            {
                BendToward(_foreArm, _hand, target);
                BendToward(_upperArm, _hand, target);
            }

            AimElbow(pole);
        }

        private void EnableShadows()
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].shadowCastingMode = ShadowCastingMode.On;
                renderers[i].receiveShadows = true;
            }

            SkinnedMeshRenderer[] skinned = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < skinned.Length; i++)
            {
                skinned[i].updateWhenOffscreen = true;
            }

            if (QualitySettings.shadows == ShadowQuality.Disable)
            {
                QualitySettings.shadows = ShadowQuality.All;
            }

            if (QualitySettings.shadowDistance < 40f)
            {
                QualitySettings.shadowDistance = 50f;
            }
        }

        private void PlaceToolInHand()
        {
            if (_armed || _player == null)
            {
                return;
            }

            FirstPersonToolRig rig = _player.GetComponentInChildren<FirstPersonToolRig>(true);
            Transform shake = _player.Find("CameraPivot/CameraShakeTarget");
            if (rig == null || shake == null)
            {
                return;
            }

            Transform rigTransform = rig.transform;
            rigTransform.SetParent(shake, false);
            rigTransform.localPosition = new Vector3(0.24f, -0.06f, 0.40f);
            rigTransform.localRotation = Quaternion.Euler(-12f, 18f, -34f);
            rigTransform.localScale = new Vector3(1.45f, 1.45f, 1.45f);
            rig.SetRestPose(Vector3.zero, Quaternion.identity);
            rigTransform.gameObject.layer = 0;
            Renderer[] view = rigTransform.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < view.Length; i++)
            {
                view[i].enabled = true;
                view[i].shadowCastingMode = ShadowCastingMode.Off;
                view[i].gameObject.layer = 0;
            }

            _tool = rigTransform;
            _armed = true;
        }

        private static void BendToward(Transform bone, Transform end, Vector3 target)
        {
            Vector3 toEnd = end.position - bone.position;
            Vector3 toTarget = target - bone.position;
            if (toEnd.sqrMagnitude < 0.0001f || toTarget.sqrMagnitude < 0.0001f)
            {
                return;
            }

            bone.rotation = Quaternion.FromToRotation(toEnd, toTarget) * bone.rotation;
        }

        private void AimElbow(Vector3 pole)
        {
            Vector3 axis = _hand.position - _upperArm.position;
            if (axis.sqrMagnitude < 0.0001f)
            {
                return;
            }

            axis.Normalize();
            Vector3 current = Vector3.ProjectOnPlane(_foreArm.position - _upperArm.position, axis);
            Vector3 desired = Vector3.ProjectOnPlane(pole - _upperArm.position, axis);
            if (current.sqrMagnitude < 0.0001f || desired.sqrMagnitude < 0.0001f)
            {
                return;
            }

            _upperArm.rotation = Quaternion.FromToRotation(current, desired) * _upperArm.rotation;
        }

        private Transform FindBone(params string[] boneNames)
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int n = 0; n < boneNames.Length; n++)
            {
                string boneName = boneNames[n];
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name == boneName)
                    {
                        return all[i];
                    }
                }
            }

            // Fallback: case-insensitive contains match for Tripo/Unity humanoid variants.
            for (int n = 0; n < boneNames.Length; n++)
            {
                string needle = boneNames[n].Replace("mixamorig:", string.Empty);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return all[i];
                    }
                }
            }

            return null;
        }
    }
}

