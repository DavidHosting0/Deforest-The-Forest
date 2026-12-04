using System;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Machines;

namespace DeforestTheForest.Vehicles
{
    public enum VehicleCameraMode
    {
        Cockpit = 0,
        Chase = 1,
        Belly = 2
    }

    /// <summary>
    /// Boarded camera modes. [V] cycles Cockpit FPS -> Chase 3rd-person (-> Belly-Look for aircraft).
    /// Cockpit leaves the existing <c>FirstPersonController</c> rig fully in charge (seat-locked yaw, pitch look).
    /// Chase/Belly place the main camera in world space after the player rig has updated and hand the local pose back
    /// when leaving the mode, so the player hierarchy is never reparented and no scale can compound.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(300)]
    public sealed class VehicleCameraRig : MonoBehaviour
    {
        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField] private KeyCode toggleKey = KeyCode.V;
        [SerializeField] private float chaseDistance = 0f;
        [SerializeField] private float chaseHeight = 0f;
        [SerializeField] private float chasePitchDegrees = 14f;
        [SerializeField] private float lookSensitivity = 0.12f;
        [SerializeField] private float followSharpness = 8f;
        [SerializeField] private float recenterDelay = 2.5f;
        [SerializeField] private float collisionRadius = 0.35f;
        [SerializeField] private LayerMask collisionMask = ~0;
        [SerializeField] private float bellyDistance = 6f;

        private VehicleAgent _agent;
        private Camera _camera;
        private Transform _cameraTransform;
        private Vector3 _cachedLocalPos;
        private Quaternion _cachedLocalRot;
        private bool _overriding;
        private VehicleCameraMode _mode = VehicleCameraMode.Cockpit;
        private float _yawOffset;
        private float _pitch;
        private float _idleTimer;
        private float _autoDistance;
        private float _autoHeight;
        private bool _boundsComputed;
        private Vector3 _smoothedPivot;
        private float _smoothedDistance;
        private bool _hasSmoothed;

        public event Action<VehicleCameraMode> OnModeChanged;

        public VehicleCameraMode Mode => _mode;
        public bool IsExternalView => _mode != VehicleCameraMode.Cockpit;
        public bool SupportsBelly => definition != null && definition.isAircraft;

        public void Initialize(VehicleDefinitionSO def)
        {
            definition = def;
            _boundsComputed = false;
        }

        private void Awake()
        {
            _agent = GetComponent<VehicleAgent>();
            _pitch = chasePitchDegrees;
        }

        private void OnEnable()
        {
            if (_agent == null)
            {
                _agent = GetComponent<VehicleAgent>();
            }

            if (_agent != null)
            {
                _agent.OnBoardedChanged += HandleBoardedChanged;
            }
        }

        private void OnDisable()
        {
            if (_agent != null)
            {
                _agent.OnBoardedChanged -= HandleBoardedChanged;
            }

            ReleaseCamera();
        }

        private void HandleBoardedChanged(bool boarded)
        {
            if (boarded)
            {
                _camera = null;
                _cameraTransform = null;
                _yawOffset = 0f;
                _pitch = chasePitchDegrees;
                _hasSmoothed = false;
                SetMode(VehicleCameraMode.Cockpit);
            }
            else
            {
                ReleaseCamera();
                _mode = VehicleCameraMode.Cockpit;
            }
        }

        public void SetMode(VehicleCameraMode mode)
        {
            if (mode == VehicleCameraMode.Belly && !SupportsBelly)
            {
                mode = VehicleCameraMode.Cockpit;
            }

            bool changed = _mode != mode;
            _mode = mode;
            if (mode == VehicleCameraMode.Cockpit)
            {
                ReleaseCamera();
            }

            if (changed)
            {
                OnModeChanged?.Invoke(mode);
            }
        }

        public void CycleMode()
        {
            switch (_mode)
            {
                case VehicleCameraMode.Cockpit:
                    SetMode(VehicleCameraMode.Chase);
                    break;
                case VehicleCameraMode.Chase:
                    SetMode(SupportsBelly ? VehicleCameraMode.Belly : VehicleCameraMode.Cockpit);
                    break;
                default:
                    SetMode(VehicleCameraMode.Cockpit);
                    break;
            }
        }

        private void LateUpdate()
        {
            if (_agent == null || !_agent.IsBoarded)
            {
                if (_overriding)
                {
                    ReleaseCamera();
                }

                return;
            }

            if (VehicleAgent.ActiveDriver != _agent)
            {
                return;
            }

            if (GameInput.GetKeyDown(toggleKey))
            {
                CycleMode();
            }

            if (_mode == VehicleCameraMode.Cockpit)
            {
                return;
            }

            if (!AcquireCamera())
            {
                return;
            }

            UpdateExternalView(Time.deltaTime);
        }

        private bool AcquireCamera()
        {
            if (_cameraTransform != null)
            {
                return true;
            }

            _camera = Camera.main;
            if (_camera == null)
            {
                return false;
            }

            _cameraTransform = _camera.transform;
            _cachedLocalPos = _cameraTransform.localPosition;
            _cachedLocalRot = _cameraTransform.localRotation;
            _overriding = true;
            return true;
        }

        private void ReleaseCamera()
        {
            if (_overriding && _cameraTransform != null)
            {
                _cameraTransform.localPosition = _cachedLocalPos;
                _cameraTransform.localRotation = _cachedLocalRot;
            }

            _overriding = false;
            _cameraTransform = null;
            _camera = null;
            _hasSmoothed = false;
        }

        private void ComputeAutoBounds()
        {
            _boundsComputed = true;
            Renderer[] renderers = GetComponentsInChildren<Renderer>();
            Bounds bounds = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r is LineRenderer || r is ParticleSystemRenderer)
                {
                    continue;
                }

                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }

            float radius = any ? bounds.extents.magnitude : 3f;
            _autoDistance = Mathf.Clamp(radius * 2.2f, 7f, 22f);
            float topY = any ? bounds.max.y - transform.position.y : 3f;
            _autoHeight = Mathf.Clamp(topY * 0.8f, 1.8f, 7f);
        }

        private void UpdateExternalView(float dt)
        {
            if (!_boundsComputed)
            {
                ComputeAutoBounds();
            }

            Vector2 look = GameInput.LookDelta * lookSensitivity;
            if (look.sqrMagnitude > 0.0001f)
            {
                _idleTimer = 0f;
                _yawOffset = Mathf.Repeat(_yawOffset + look.x + 180f, 360f) - 180f;
                _pitch = Mathf.Clamp(_pitch - look.y, -5f, 70f);
            }
            else
            {
                _idleTimer += dt;
                if (_idleTimer > recenterDelay)
                {
                    float k = 1f - Mathf.Exp(-2.5f * dt);
                    _yawOffset = Mathf.Lerp(_yawOffset, 0f, k);
                    _pitch = Mathf.Lerp(_pitch, _mode == VehicleCameraMode.Belly ? 70f : chasePitchDegrees, k);
                }
            }

            float distance = chaseDistance > 0f ? chaseDistance : _autoDistance;
            float height = chaseHeight > 0f ? chaseHeight : _autoHeight;
            Vector3 pivotTarget = transform.position + Vector3.up * height;
            Quaternion orbit;
            if (_mode == VehicleCameraMode.Belly)
            {
                distance = bellyDistance;
                pivotTarget = transform.position + Vector3.up * 0.5f;
                orbit = Quaternion.Euler(Mathf.Clamp(_pitch, 55f, 88f), transform.eulerAngles.y + _yawOffset, 0f);
            }
            else
            {
                orbit = Quaternion.Euler(_pitch, transform.eulerAngles.y + _yawOffset, 0f);
            }

            if (!_hasSmoothed)
            {
                _smoothedPivot = pivotTarget;
                _smoothedDistance = distance;
                _hasSmoothed = true;
            }
            else
            {
                float follow = 1f - Mathf.Exp(-followSharpness * dt);
                _smoothedPivot = Vector3.Lerp(_smoothedPivot, pivotTarget, follow);
                _smoothedDistance = Mathf.Lerp(_smoothedDistance, distance, follow);
            }

            Vector3 back = orbit * Vector3.back;
            float usable = _smoothedDistance;
            if (Physics.SphereCast(_smoothedPivot, collisionRadius, back, out RaycastHit hit, _smoothedDistance, collisionMask, QueryTriggerInteraction.Ignore)
                && !hit.collider.transform.IsChildOf(transform) && !IsPlayerCollider(hit.collider))
            {
                usable = Mathf.Max(1.2f, hit.distance);
            }

            _cameraTransform.position = _smoothedPivot + back * usable;
            _cameraTransform.rotation = Quaternion.LookRotation(_smoothedPivot - _cameraTransform.position, Vector3.up);
        }

        private static bool IsPlayerCollider(Collider c)
        {
            return c.GetComponentInParent<CharacterController>() != null;
        }
    }
}
