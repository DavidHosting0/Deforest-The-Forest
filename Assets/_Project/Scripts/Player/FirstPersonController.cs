using System;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.Player
{
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Child transform rotated vertically for mouse pitch.")]
        [SerializeField] private Transform cameraPivot;
        [Tooltip("Child of cameraPivot holding the Main Camera; receives chop/debark impulse feedback.")]
        [SerializeField] private Transform cameraShakeTarget;
        [SerializeField] private UpgradeManager upgradeManager;

        [Header("Movement")]
        [SerializeField] private float walkSpeed = 5f;
        [SerializeField] private float sprintSpeed = 8.2f;
        [SerializeField] private float jumpHeight = 1.25f;
        [SerializeField] private float gravity = -20f;

        [Header("Mouse Look")]
        [SerializeField] private float mouseSensitivity = 2.0f;
        [SerializeField] private float minPitch = -80f;
        [SerializeField] private float maxPitch = 80f;
        [SerializeField] private bool lockCursorOnStart = true;

        [Header("Stamina")]
        [SerializeField] private float baseMaxStamina = 100f;
        [SerializeField] private float sprintStaminaCostPerSecond = 22f;
        [SerializeField] private float staminaRegenPerSecond = 18f;
        [SerializeField] private float staminaRegenDelay = 1.1f;
        [SerializeField] private float minStaminaToStartSprint = 12f;

        [Header("Camera Impulse")]
        [SerializeField] private float impulseReturnSpeed = 14f;

        private CharacterController _controller;
        private float _pitch;
        private float _verticalVelocity;
        private Vector3 _planarVelocity;
        private float _bobPhase;
        private float _currentStamina;
        private float _staminaRegenTimer;
        private bool _isSprinting;
        private bool _isMoving;
        private bool _isInputLocked;

        private Vector3 _impulsePosOffset;
        private Vector3 _impulseRotOffset;
        private float _shakeTimer;
        private float _shakeIntensity;
        private float _externalSpeedMultiplier = 1f;
        private bool _motorSuppressed;
        private bool _boardedLook;
        private bool _externalCameraSuppressed;

        public bool IsInputLocked => _isInputLocked;
        public bool IsMotorSuppressed => _motorSuppressed;
        public bool IsBoardedLook => _boardedLook;
        public bool IsMoving => _isMoving;
        public bool IsSprinting => _isSprinting;
        public float CurrentStamina => _currentStamina;
        public float MaxStamina => baseMaxStamina + (upgradeManager != null ? upgradeManager.CurrentStats.MaxStaminaBonus : 0f);
        public float StaminaNormalized => MaxStamina > 0f ? Mathf.Clamp01(_currentStamina / MaxStamina) : 1f;
        public float ExternalSpeedMultiplier => _externalSpeedMultiplier;
        public float Pitch => _pitch;

        public void TeleportTo(Vector3 worldPosition, float yawDegrees, float pitchDegrees)
        {
            if (_controller == null)
            {
                _controller = GetComponent<CharacterController>();
            }

            bool wasEnabled = _controller != null && _controller.enabled;
            if (_controller != null)
            {
                _controller.enabled = false;
            }

            Terrain activeTerrain = Terrain.activeTerrain;
            if (activeTerrain != null)
            {
                float groundY = activeTerrain.SampleHeight(worldPosition) + activeTerrain.transform.position.y;
                if (worldPosition.y < groundY + 0.05f)
                {
                    worldPosition.y = groundY + 0.12f;
                }
            }

            transform.position = worldPosition;
            transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            _pitch = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
            if (cameraPivot != null)
            {
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }

            _verticalVelocity = 0f;
            _planarVelocity = Vector3.zero;
            Physics.SyncTransforms();

            if (_controller != null)
            {
                _controller.enabled = wasEnabled;
            }
        }

        public event Action<float> OnStaminaChanged;

        /// <summary>Used by towed carts / temporary status effects. Clamped to a sane gameplay range.</summary>
        public void SetExternalSpeedMultiplier(float multiplier)
        {
            _externalSpeedMultiplier = Mathf.Clamp(multiplier, 0.35f, 1.5f);
        }

        /// <summary>Resets FPS pitch (used when boarding so the view looks down the hood).</summary>
        public void SetLookPitch(float pitchDegrees)
        {
            _pitch = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
            if (cameraPivot != null)
            {
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        /// <summary>
        /// Suppresses walk/sprint/jump while keeping mouse look (boarded vehicles).
        /// Also toggles the CharacterController so parenting onto a seat is safe.
        /// </summary>
        public void SetMotorSuppressed(bool suppressed)
        {
            _motorSuppressed = suppressed;
            if (_controller == null)
            {
                _controller = GetComponent<CharacterController>();
            }

            if (_controller != null)
            {
                _controller.enabled = !suppressed;
            }

            if (suppressed)
            {
                _isMoving = false;
                _isSprinting = false;
                _planarVelocity = Vector3.zero;
                _verticalVelocity = 0f;
            }
            else
            {
                _boardedLook = false;
                _externalCameraSuppressed = false;
            }
        }

        /// <summary>
        /// While boarded, mouse look only pitches the camera — yaw stays locked to the seat so
        /// WASD always matches the vehicle nose instead of a free-look camera.
        /// </summary>
        public void SetBoardedLook(bool boarded)
        {
            _boardedLook = boarded;
            if (boarded)
            {
                transform.localRotation = Quaternion.identity;
            }
        }

        /// <summary>Yields mouse-look completely to an external vehicle camera rig while boarded.</summary>
        public void SetExternalCameraLook(bool suppressed)
        {
            _externalCameraSuppressed = suppressed;
            if (suppressed && cameraPivot != null)
            {
                _pitch = 0f;
                cameraPivot.localRotation = Quaternion.identity;
            }
        }

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _currentStamina = MaxStamina;
        }

        private void Start()
        {
            if (lockCursorOnStart)
            {
                SetInputLocked(false);
            }

            OnStaminaChanged?.Invoke(StaminaNormalized);
        }

        private void Update()
        {
            UpdateCameraImpulse();

            if (_isInputLocked)
            {
                _isMoving = false;
                _isSprinting = false;
                _planarVelocity = Vector3.zero;
                UpdateStaminaRegen();
                return;
            }

            if (!_externalCameraSuppressed)
            {
                HandleMouseLook();
            }

            if (!_motorSuppressed)
            {
                HandleMovement();
            }
            else
            {
                _isMoving = false;
                _isSprinting = false;
                _planarVelocity = Vector3.zero;
            }

            UpdateStaminaRegen();
        }

        public void SetInputLocked(bool locked)
        {
            _isInputLocked = locked;
            Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = locked;
        }

        public bool HasStamina(float amount)
        {
            return _currentStamina >= amount;
        }

        public bool TryConsumeStamina(float amount)
        {
            if (amount <= 0f)
            {
                return true;
            }

            if (_currentStamina < amount)
            {
                return false;
            }

            _currentStamina = Mathf.Max(0f, _currentStamina - amount);
            _staminaRegenTimer = staminaRegenDelay;
            OnStaminaChanged?.Invoke(StaminaNormalized);
            return true;
        }

        public void AddCameraImpulse(float intensity, float duration = 0.12f)
        {
            float clamped = Mathf.Max(0f, intensity);
            _impulsePosOffset += new Vector3(
                UnityEngine.Random.Range(-0.4f, 0.4f),
                -0.6f,
                -0.5f) * clamped;
            _impulseRotOffset += new Vector3(
                clamped * 22f,
                UnityEngine.Random.Range(-1f, 1f) * clamped * 14f,
                UnityEngine.Random.Range(-1f, 1f) * clamped * 12f);

            _shakeIntensity = Mathf.Max(_shakeIntensity, clamped);
            _shakeTimer = Mathf.Max(_shakeTimer, duration);
        }

        private void HandleMouseLook()
        {
            Vector2 look = GameInput.LookDelta * mouseSensitivity;
            float mouseX = look.x;
            float mouseY = look.y;

            if (_boardedLook)
            {
                // Keep body yaw glued to the seat; only pitch the camera pivot.
                transform.localRotation = Quaternion.identity;
            }
            else
            {
                transform.Rotate(Vector3.up * mouseX);
            }

            if (cameraPivot != null)
            {
                _pitch = Mathf.Clamp(_pitch - mouseY, minPitch, maxPitch);
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        private void HandleMovement()
        {
            Vector2 moveInput = GameInput.MoveAxis;
            float inputX = moveInput.x;
            float inputZ = moveInput.y;

            Vector3 moveDir = (transform.right * inputX + transform.forward * inputZ);
            if (moveDir.sqrMagnitude > 1f)
            {
                moveDir.Normalize();
            }

            _isMoving = moveDir.sqrMagnitude > 0.01f;

            bool wantsSprint = GameInput.GetKey(KeyCode.LeftShift) && _isMoving && inputZ > 0f;
            if (wantsSprint && (_isSprinting ? _currentStamina > 0.5f : _currentStamina >= minStaminaToStartSprint))
            {
                _isSprinting = true;
                _currentStamina = Mathf.Max(0f, _currentStamina - sprintStaminaCostPerSecond * Time.deltaTime);
                _staminaRegenTimer = staminaRegenDelay;
                OnStaminaChanged?.Invoke(StaminaNormalized);
            }
            else
            {
                _isSprinting = false;
            }

            float moveSpeedMult = upgradeManager != null ? upgradeManager.CurrentStats.MoveSpeedMultiplier : 1f;
            float surfaceMult = DeforestTheForest.World.WorldTerrainQuery.GetSurfaceSpeedMultiplier(transform.position, isVehicle: false);
            float targetSpeed = (_isSprinting ? sprintSpeed : walkSpeed) * moveSpeedMult * _externalSpeedMultiplier * surfaceMult;
            Vector3 targetPlanar = moveDir * targetSpeed;
            _planarVelocity = targetPlanar;

            if (_controller.isGrounded)
            {
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = -2f;
                }

                if (GameInput.GetKeyDown(KeyCode.Space))
                {
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                }
            }

            _verticalVelocity += gravity * Time.deltaTime;

            Vector3 velocity = _planarVelocity;
            velocity.y = _verticalVelocity;
            _controller.Move(velocity * Time.deltaTime);
        }

        private void UpdateStaminaRegen()
        {
            float maxStamina = MaxStamina;
            if (_currentStamina > maxStamina)
            {
                _currentStamina = maxStamina;
                OnStaminaChanged?.Invoke(StaminaNormalized);
                return;
            }

            if (_isSprinting)
            {
                return;
            }

            if (_staminaRegenTimer > 0f)
            {
                _staminaRegenTimer -= Time.deltaTime;
                return;
            }

            if (_currentStamina < maxStamina)
            {
                _currentStamina = Mathf.Min(maxStamina, _currentStamina + staminaRegenPerSecond * Time.deltaTime);
                OnStaminaChanged?.Invoke(StaminaNormalized);
            }
        }

        private void UpdateCameraImpulse()
        {
            if (cameraShakeTarget == null)
            {
                return;
            }

            float dt = Time.deltaTime;
            _impulsePosOffset = Vector3.Lerp(_impulsePosOffset, Vector3.zero, impulseReturnSpeed * dt);
            _impulseRotOffset = Vector3.Lerp(_impulseRotOffset, Vector3.zero, impulseReturnSpeed * dt);

            Vector3 microShake = Vector3.zero;
            if (_shakeTimer > 0f)
            {
                _shakeTimer -= dt;
                microShake = UnityEngine.Random.insideUnitSphere * (_shakeIntensity * 0.15f);
            }
            else
            {
                _shakeIntensity = 0f;
            }

            Vector3 bob = Vector3.zero;
            if (_isMoving && _controller != null && _controller.isGrounded)
            {
                float freq = _isSprinting ? 11.5f : 8.2f;
                _bobPhase += freq * dt;
                float amp = _isSprinting ? 0.045f : 0.03f;
                bob = new Vector3(Mathf.Cos(_bobPhase * 0.5f) * amp * 0.6f, Mathf.Abs(Mathf.Sin(_bobPhase)) * amp, 0f);
            }

            cameraShakeTarget.localPosition = _impulsePosOffset + microShake + bob;
            cameraShakeTarget.localRotation = Quaternion.Euler(_impulseRotOffset);
        }
    }
}
