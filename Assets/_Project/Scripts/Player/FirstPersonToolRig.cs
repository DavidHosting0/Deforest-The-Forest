using System.Collections;
using UnityEngine;

namespace DeforestTheForest.Player
{
    public class FirstPersonToolRig : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Parent transform where the equipped tool view-model prefab is instantiated.")]
        [SerializeField] private Transform toolSocket;
        [Tooltip("Optional Animator on the rig or view model. Procedural swing is used if omitted.")]
        [SerializeField] private Animator toolAnimator;
        [SerializeField] private FirstPersonController playerController;

        [Header("Animator Parameters")]
        [SerializeField] private string swingTriggerName = "Swing";
        [SerializeField] private string swingSpeedParam = "SwingSpeed";

        [Header("Procedural Swing Fallback")]
        [SerializeField] private bool useProceduralSwingFallback = true;
        [SerializeField] private float baseSwingDuration = 0.28f;
        [SerializeField] private Vector3 swingRotationEuler = new Vector3(58f, -18f, 12f);
        [SerializeField] private Vector3 swingPositionOffset = new Vector3(-0.04f, -0.06f, 0.14f);

        [Header("Idle & Walk Bob")]
        [SerializeField] private float idleBobAmplitude = 0.006f;
        [SerializeField] private float idleBobFrequency = 1.8f;
        [SerializeField] private float walkBobAmplitude = 0.022f;
        [SerializeField] private float walkBobFrequency = 9f;

        [Header("Carry Hide Offset")]
        [SerializeField] private Vector3 hiddenLocalOffset = new Vector3(0f, -0.45f, -0.12f);
        [SerializeField] private float hideLerpSpeed = 12f;

        private GameObject _activeViewModel;
        private Vector3 _baseSocketLocalPos;
        private Quaternion _baseSocketLocalRot;
        private Vector3 _swingPosOffset;
        private Quaternion _swingRotOffset = Quaternion.identity;
        private float _bobTimer;
        private float _hideBlend;
        private bool _isHidden;
        private Coroutine _swingCoroutine;

        private void Awake()
        {
            if (toolSocket == null)
            {
                toolSocket = transform;
            }

            _baseSocketLocalPos = toolSocket.localPosition;
            _baseSocketLocalRot = toolSocket.localRotation;
        }

        public void SetRestPose(Vector3 localPosition, Quaternion localRotation)
        {
            _baseSocketLocalPos = localPosition;
            _baseSocketLocalRot = localRotation;
            if (toolSocket != null)
            {
                toolSocket.localPosition = localPosition;
                toolSocket.localRotation = localRotation;
            }
        }

        private void Update()
        {
            float targetHide = _isHidden ? 1f : 0f;
            _hideBlend = Mathf.MoveTowards(_hideBlend, targetHide, hideLerpSpeed * Time.deltaTime);

            bool moving = playerController != null && playerController.IsMoving && !playerController.IsInputLocked;
            float speedScale = playerController != null && playerController.IsSprinting ? 1.35f : 1f;
            float freq = moving ? walkBobFrequency * speedScale : idleBobFrequency;
            float amp = moving ? walkBobAmplitude : idleBobAmplitude;

            _bobTimer += Time.deltaTime * freq;
            Vector3 bobOffset = new Vector3(
                Mathf.Cos(_bobTimer * 0.5f) * amp,
                Mathf.Sin(_bobTimer) * amp,
                0f);

            Vector3 hiddenOffset = Vector3.Lerp(Vector3.zero, hiddenLocalOffset, _hideBlend);
            toolSocket.localPosition = _baseSocketLocalPos + bobOffset + _swingPosOffset + hiddenOffset;
            toolSocket.localRotation = _baseSocketLocalRot * _swingRotOffset;
        }

        public void EquipViewModel(GameObject viewModelPrefab)
        {
            ClearActiveViewModel();

            if (viewModelPrefab == null || toolSocket == null)
            {
                return;
            }

            _activeViewModel = Instantiate(viewModelPrefab, toolSocket, false);
            BindActiveViewModelTransform();
        }

        /// <summary>
        /// Parents an already-built view model into the tool socket (e.g. Bauhammer while placing).
        /// Takes ownership — destroyed on next equip/clear.
        /// </summary>
        public void EquipRuntimeViewModel(GameObject viewModelInstance)
        {
            ClearActiveViewModel();

            if (viewModelInstance == null || toolSocket == null)
            {
                return;
            }

            _activeViewModel = viewModelInstance;
            BindActiveViewModelTransform();
        }

        public void ClearActiveViewModel()
        {
            if (_activeViewModel != null)
            {
                Destroy(_activeViewModel);
                _activeViewModel = null;
            }
        }

        private void BindActiveViewModelTransform()
        {
            if (_activeViewModel == null || toolSocket == null)
            {
                return;
            }

            _activeViewModel.transform.SetParent(toolSocket, false);
            _activeViewModel.transform.localPosition = Vector3.zero;
            _activeViewModel.transform.localRotation = Quaternion.identity;
            _activeViewModel.transform.localScale = Vector3.one;
            _activeViewModel.SetActive(true);

            Animator childAnimator = _activeViewModel.GetComponentInChildren<Animator>();
            if (childAnimator != null)
            {
                toolAnimator = childAnimator;
            }
        }

        public void SetHidden(bool hidden)
        {
            _isHidden = hidden;
        }

        public void PlaySwing(float speedMultiplier = 1f)
        {
            float safeSpeed = Mathf.Max(0.25f, speedMultiplier);

            if (toolAnimator != null && toolAnimator.isActiveAndEnabled && toolAnimator.runtimeAnimatorController != null)
            {
                if (!string.IsNullOrEmpty(swingSpeedParam))
                {
                    toolAnimator.SetFloat(swingSpeedParam, safeSpeed);
                }

                if (!string.IsNullOrEmpty(swingTriggerName))
                {
                    toolAnimator.SetTrigger(swingTriggerName);
                }

                if (!useProceduralSwingFallback)
                {
                    return;
                }
            }

            if (_swingCoroutine != null)
            {
                StopCoroutine(_swingCoroutine);
            }

            _swingCoroutine = StartCoroutine(ProceduralSwingRoutine(safeSpeed));
        }

        private IEnumerator ProceduralSwingRoutine(float speedMultiplier)
        {
            float duration = baseSwingDuration / speedMultiplier;
            float elapsed = 0f;
            Quaternion targetRot = Quaternion.Euler(swingRotationEuler);

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                // Fast forward strike (first 35%), smooth recovery (remaining 65%)
                float curve = t < 0.35f
                    ? Mathf.Sin((t / 0.35f) * Mathf.PI * 0.5f)
                    : Mathf.Cos(((t - 0.35f) / 0.65f) * Mathf.PI * 0.5f);

                _swingPosOffset = swingPositionOffset * curve;
                _swingRotOffset = Quaternion.Slerp(Quaternion.identity, targetRot, curve);
                yield return null;
            }

            _swingPosOffset = Vector3.zero;
            _swingRotOffset = Quaternion.identity;
            _swingCoroutine = null;
        }
    }
}
