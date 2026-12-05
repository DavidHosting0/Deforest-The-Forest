using System;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Machines;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles
{
    public enum VehicleCameraMode
    {
        Cockpit = 0,
        Chase = 1,
        Belly = 2
    }

    /// <summary>
    /// Calibrated boarded camera system. Boards into 3rd-person Chase facing the vehicle nose.
    /// Mouse orbits freely around the vehicle (yaw/pitch clamps); optional soft return-to-follow
    /// after idle. Cockpit/ego disabled (Madajo); [V]/[C] only toggles Chase ↔ Belly on aircraft.
    /// Places Main Camera in world space without reparenting the player rig.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(300)]
    public sealed class VehicleCameraRig : MonoBehaviour
    {
        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField] private KeyCode toggleKey = KeyCode.V;
        [SerializeField] private KeyCode secondaryToggleKey = KeyCode.C;
        [SerializeField] private float chaseDistance = 0f;
        [SerializeField] private float chaseHeight = 0f;
        [SerializeField] private float chasePitchDegrees = 15f;
        [Tooltip("Mouse orbit sensitivity while boarded (matched near on-foot feel).")]
        [SerializeField] private float lookSensitivity = 1.75f;
        [SerializeField] private float followSharpness = 9f;
        [Tooltip("Seconds without mouse look before soft return-to-follow.")]
        [SerializeField] private float recenterDelay = 3.2f;
        [Tooltip("When true, chase cam gently returns behind the nose after recenterDelay with no mouse input.")]
        [SerializeField] private bool autoReturnToFollow = true;
        [SerializeField] private float chaseMinPitch = -12f;
        [SerializeField] private float chaseMaxPitch = 72f;
        [SerializeField] private float collisionRadius = 0.35f;
        [SerializeField] private LayerMask collisionMask = ~0;
        [SerializeField] private float bellyDistance = 6.5f;
        [SerializeField] private float terrainClearance = 0.55f;

        private VehicleAgent _agent;
        private Camera _camera;
        private Transform _cameraTransform;
        private Vector3 _cachedLocalPos;
        private Quaternion _cachedLocalRot;
        private bool _overriding;
        private VehicleCameraMode _mode = VehicleCameraMode.Chase;
        private float _yawOffset;
        private float _pitch;
        private float _cockpitPitch;
        private float _idleTimer;
        private bool _profileResolved;
        private VehicleCameraProfile _resolvedProfile;
        private Vector3 _smoothedPivot;
        private Vector3 _smoothedLookAhead;
        private float _smoothedDistance;
        private bool _hasSmoothed;
        private int _effectiveOcclusionMask;

        public event Action<VehicleCameraMode> OnModeChanged;

        public VehicleCameraMode Mode => _mode;
        public bool IsExternalView => _mode != VehicleCameraMode.Cockpit;
        public bool SupportsBelly => definition != null && definition.isAircraft;

        public void Initialize(VehicleDefinitionSO def)
        {
            definition = def;
            _profileResolved = false;
        }

        private void Awake()
        {
            _agent = GetComponent<VehicleAgent>();
            _pitch = chasePitchDegrees;
            _effectiveOcclusionMask = BuildEffectiveOcclusionMask(collisionMask);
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
                _profileResolved = false;
                VehicleCameraProfile profile = ResolveProfile();
                _yawOffset = 0f;
                _pitch = profile.chasePitchDegrees > 1f ? profile.chasePitchDegrees : chasePitchDegrees;
                _cockpitPitch = profile.cockpitPitchDegrees;
                _idleTimer = 0f;
                _hasSmoothed = false;
                _smoothedLookAhead = Vector3.zero;
                // Third-person only: board into chase looking at the nose (no cockpit/ego).
                SetMode(VehicleCameraMode.Chase);
            }
            else
            {
                ReleaseCamera();
                _mode = VehicleCameraMode.Chase;
            }
        }

        public void SetMode(VehicleCameraMode mode)
        {
            if (mode == VehicleCameraMode.Belly && !SupportsBelly)
            {
                mode = VehicleCameraMode.Chase;
            }

            bool changed = _mode != mode;
            _mode = mode;

            VehicleCameraProfile profile = ResolveProfile();
            _yawOffset = 0f;
            _idleTimer = 0f;
            _hasSmoothed = false;
            _smoothedLookAhead = Vector3.zero;
            if (mode == VehicleCameraMode.Chase)
            {
                _pitch = profile.chasePitchDegrees > 1f ? profile.chasePitchDegrees : chasePitchDegrees;
            }
            else if (mode == VehicleCameraMode.Cockpit)
            {
                _cockpitPitch = profile.cockpitPitchDegrees;
            }
            else if (mode == VehicleCameraMode.Belly)
            {
                _pitch = 72f;
            }

            if (changed)
            {
                OnModeChanged?.Invoke(mode);
            }
        }

        public void CycleMode()
        {
            // Cockpit/ego disabled — keep chase, or chase↔belly on aircraft winch view only.
            if (!SupportsBelly)
            {
                SetMode(VehicleCameraMode.Chase);
                return;
            }

            SetMode(_mode == VehicleCameraMode.Belly ? VehicleCameraMode.Chase : VehicleCameraMode.Belly);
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

            if (GameInput.GetKeyDown(toggleKey) || GameInput.GetKeyDown(secondaryToggleKey))
            {
                CycleMode();
            }

            if (!AcquireCamera())
            {
                return;
            }

            UpdateActiveView(Time.deltaTime);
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

        private VehicleCameraProfile ResolveProfile()
        {
            if (_profileResolved)
            {
                return _resolvedProfile;
            }

            _profileResolved = true;
            if (definition != null)
            {
                _resolvedProfile = definition.GetEffectiveCameraProfile();
            }
            else if (_agent != null && _agent.Definition != null)
            {
                _resolvedProfile = VehicleDefinitionSO.GetPresetCameraProfile(_agent.Definition.VehicleId);
            }
            else
            {
                _resolvedProfile = ComputeFallbackProfileFromLocalBounds();
            }

            if (chaseDistance > 0.1f)
            {
                _resolvedProfile.chaseDistance = chaseDistance;
            }

            if (chaseHeight > 0.1f)
            {
                _resolvedProfile.chasePivotOffset.y = chaseHeight;
            }

            if (bellyDistance > 0.1f && _resolvedProfile.bellyDistance <= 0.1f)
            {
                _resolvedProfile.bellyDistance = bellyDistance;
            }

            // Prefer real cabin seat geometry over roof-level preset anchors.
            if (TryBuildCockpitFromCabin(out Vector3 cabinAnchor, out float cabinPitch))
            {
                _resolvedProfile.cockpitAnchorOffset = cabinAnchor;
                _resolvedProfile.cockpitPitchDegrees = cabinPitch;
            }

            return _resolvedProfile;
        }

        /// <summary>
        /// Places ego cam at SeatCushion/Seat eye height inside the Führerhaus, oriented with drive nose.
        /// Returns cockpit offset in vehicle local space with +Z meaning "toward vehicle forward sign +1"
        /// (VehicleCameraRig multiplies Z by DriveForwardSign at runtime).
        /// </summary>
        private bool TryBuildCockpitFromCabin(out Vector3 localAnchor, out float pitchDegrees)
        {
            localAnchor = Vector3.zero;
            pitchDegrees = -6f;

            Transform seat = FindDescendant(transform, "SeatCushion")
                             ?? FindDescendant(transform, "Seat")
                             ?? FindDescendant(transform, "CabinFloor");
            if (seat == null)
            {
                return false;
            }

            float forwardSign = _agent != null ? _agent.DriveForwardSign : 1f;
            Vector3 seatLocal = transform.InverseTransformPoint(seat.position);

            // Eye height above cushion / floor; nudge slightly toward the nose.
            float eyeY = seat.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ? 1.15f : 0.58f;
            float towardNoseLocalZ = -0.12f * forwardSign; // seatLocal is raw; runtime multiplies profile.z by forwardSign
            // Store Z as magnitude toward nose in the profile's pre-sign space: profile.z * forwardSign ≈ seatLocal.z + towardNose
            // => profile.z ≈ seatLocal.z * forwardSign + towardNose * forwardSign = (seatLocal.z - 0.12) * forwardSign? 
            // Simpler: write absolute local eye position into profile and skip sign multiply for seat-sourced anchors
            // by encoding z already as the final local Z / forwardSign.
            float finalLocalZ = seatLocal.z + (-0.12f * forwardSign);
            float profileZ = Mathf.Abs(forwardSign) > 0.01f ? finalLocalZ / forwardSign : finalLocalZ;

            localAnchor = new Vector3(seatLocal.x * 0.35f, seatLocal.y + eyeY, profileZ);
            // Clamp into plausible cabin box so we never sit on the roof again.
            localAnchor.y = Mathf.Clamp(localAnchor.y, 1.15f, 2.45f);
            localAnchor.z = Mathf.Clamp(localAnchor.z, -2.5f, 2.5f);
            pitchDegrees = -5f;
            return true;
        }

        private static Transform FindDescendant(Transform root, string exactName)
        {
            if (root == null)
            {
                return null;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (string.Equals(child.name, exactName, StringComparison.Ordinal)
                    || child.name.StartsWith(exactName + ".", StringComparison.Ordinal))
                {
                    return child;
                }

                Transform nested = FindDescendant(child, exactName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private VehicleCameraProfile ComputeFallbackProfileFromLocalBounds()
        {
            Bounds localBounds = ComputeLocalMeshBounds();
            Vector3 size = localBounds.size;
            Vector3 center = localBounds.center;
            float span = Mathf.Max(size.z, size.x * 1.15f);
            float dist = Mathf.Clamp(span * 1.45f, 5.8f, 14.5f);
            float pivotY = Mathf.Clamp(localBounds.max.y * 0.85f, 1.6f, 3.6f);
            // Inside the cabin volume, not on the roof.
            float cockpitY = Mathf.Clamp(Mathf.Lerp(localBounds.min.y, localBounds.max.y, 0.62f), 1.2f, 2.4f);
            float cockpitZ = Mathf.Clamp(center.z - size.z * 0.08f, -1.2f, 1.2f);

            return new VehicleCameraProfile
            {
                configured = false,
                chasePivotOffset = new Vector3(0f, pivotY, center.z * 0.4f),
                chaseDistance = dist,
                chasePitchDegrees = chasePitchDegrees,
                lookAheadDistance = 1.4f,
                cockpitAnchorOffset = new Vector3(0f, cockpitY, Mathf.Abs(cockpitZ) < 0.05f ? 0.35f : Mathf.Abs(cockpitZ)),
                cockpitPitchDegrees = -6f,
                bellyAnchorOffset = new Vector3(0f, 0.35f, center.z),
                bellyDistance = bellyDistance
            };
        }

        private Bounds ComputeLocalMeshBounds()
        {
            MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
            Bounds local = new Bounds(new Vector3(0f, 1.2f, 0f), new Vector3(2f, 2f, 4f));
            bool any = false;
            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;

            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null)
                {
                    continue;
                }

                string n = mf.gameObject.name;
                if (n.IndexOf("Rotor", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 toVehicle = worldToLocal * mf.transform.localToWorldMatrix;
                Vector3 c = mb.center;
                Vector3 e = mb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 p = toVehicle.MultiplyPoint3x4(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                            if (!any)
                            {
                                local = new Bounds(p, Vector3.zero);
                                any = true;
                            }
                            else
                            {
                                local.Encapsulate(p);
                            }
                        }
                    }
                }
            }

            return local;
        }

        private void UpdateActiveView(float dt)
        {
            VehicleCameraProfile profile = ResolveProfile();
            float forwardSign = _agent != null ? _agent.DriveForwardSign : 1f;
            Vector3 flatForward = _agent != null ? _agent.DriveForwardFlat() : HorizontalForward(transform.forward);
            float baseYaw = Mathf.Atan2(flatForward.x, flatForward.z) * Mathf.Rad2Deg;

            Vector2 look = GameInput.LookDelta * lookSensitivity;
            float planarSpeed = _agent != null ? _agent.PlanarVelocity.magnitude : 0f;

            if (_mode == VehicleCameraMode.Cockpit)
            {
                if (look.sqrMagnitude > 0.0001f)
                {
                    _idleTimer = 0f;
                    _yawOffset = Mathf.Clamp(_yawOffset + look.x, -110f, 110f);
                    _cockpitPitch = Mathf.Clamp(_cockpitPitch + look.y, -35f, 40f);
                }
                else
                {
                    _idleTimer += dt;
                    if (planarSpeed > 2.0f && _idleTimer > recenterDelay)
                    {
                        float k = 1f - Mathf.Exp(-3.0f * dt);
                        _yawOffset = Mathf.Lerp(_yawOffset, 0f, k);
                        _cockpitPitch = Mathf.Lerp(_cockpitPitch, profile.cockpitPitchDegrees, k);
                    }
                }

                Vector3 camPos;
                Transform seat = FindDescendant(transform, "SeatCushion")
                                 ?? FindDescendant(transform, "Seat")
                                 ?? FindDescendant(transform, "CabinFloor");
                if (seat != null)
                {
                    // Sit in the Führerhaus: eye height above cushion, slight nudge toward nose.
                    float eye = seat.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0 ? 1.15f : 0.58f;
                    camPos = seat.position + transform.up * eye + flatForward * 0.12f;
                }
                else
                {
                    Vector3 localAnchor = new Vector3(
                        profile.cockpitAnchorOffset.x,
                        profile.cockpitAnchorOffset.y,
                        profile.cockpitAnchorOffset.z * forwardSign);
                    camPos = transform.TransformPoint(localAnchor);
                }

                float floorY = SampleFloorHeight(camPos) + terrainClearance;
                if (camPos.y < floorY)
                {
                    camPos.y = floorY;
                }

                Vector3 chassisForward = flatForward.sqrMagnitude > 0.001f
                    ? flatForward
                    : transform.TransformDirection(new Vector3(0f, 0f, forwardSign));
                if (chassisForward.sqrMagnitude < 0.001f)
                {
                    chassisForward = transform.forward;
                }

                Quaternion chassisBasis = Quaternion.LookRotation(chassisForward.normalized, transform.up);
                Quaternion lookRot = chassisBasis * Quaternion.Euler(-_cockpitPitch, _yawOffset, 0f);
                _cameraTransform.position = camPos;
                _cameraTransform.rotation = lookRot;
                return;
            }

            // Free mouse orbit around the vehicle (yaw 360°, pitched clamps). Do not hard-lock behind the nose.
            if (look.sqrMagnitude > 0.00001f)
            {
                _idleTimer = 0f;
                _yawOffset = Mathf.Repeat(_yawOffset + look.x + 180f, 360f) - 180f;
                float minP = _mode == VehicleCameraMode.Belly ? 50f : chaseMinPitch;
                float maxP = _mode == VehicleCameraMode.Belly ? 88f : chaseMaxPitch;
                _pitch = Mathf.Clamp(_pitch - look.y, minP, maxP);
            }
            else if (autoReturnToFollow)
            {
                _idleTimer += dt;
                // Soft return-to-follow only after a clear idle — never yank the cam back while the player is driving/looking.
                if (_idleTimer > recenterDelay)
                {
                    float k = 1f - Mathf.Exp(-1.6f * dt);
                    _yawOffset = Mathf.Lerp(_yawOffset, 0f, k);
                    float restPitch = _mode == VehicleCameraMode.Belly
                        ? 72f
                        : (profile.chasePitchDegrees > 1f ? profile.chasePitchDegrees : chasePitchDegrees);
                    _pitch = Mathf.Lerp(_pitch, restPitch, k);
                }
            }

            Vector3 pivotLocal = _mode == VehicleCameraMode.Belly
                ? new Vector3(profile.bellyAnchorOffset.x, profile.bellyAnchorOffset.y, profile.bellyAnchorOffset.z * forwardSign)
                : new Vector3(profile.chasePivotOffset.x, profile.chasePivotOffset.y, profile.chasePivotOffset.z * forwardSign);
            Vector3 pivotTarget = transform.TransformPoint(pivotLocal);

            float targetDistance = _mode == VehicleCameraMode.Belly
                ? (profile.bellyDistance > 0.1f ? profile.bellyDistance : bellyDistance)
                : (profile.chaseDistance > 0.1f ? profile.chaseDistance : 8.5f);

            Vector3 desiredLookAhead = Vector3.zero;
            if (_mode == VehicleCameraMode.Chase && _agent != null && profile.lookAheadDistance > 0.05f)
            {
                float maxSpd = Mathf.Max(1f, _agent.EffectiveMaxSpeedMps);
                float speed01 = Mathf.Clamp01(planarSpeed / maxSpd);
                Vector3 velDir = planarSpeed > 0.4f ? _agent.PlanarVelocity.normalized : flatForward;
                Vector3 rightFlat = Vector3.Cross(Vector3.up, flatForward).normalized;
                desiredLookAhead = velDir * (profile.lookAheadDistance * speed01)
                                 + rightFlat * (_agent.SteerNormalized * profile.lookAheadDistance * 0.4f * speed01);
            }

            if (!_hasSmoothed)
            {
                _smoothedPivot = pivotTarget;
                _smoothedDistance = targetDistance;
                _smoothedLookAhead = desiredLookAhead;
                _hasSmoothed = true;
            }
            else
            {
                float follow = 1f - Mathf.Exp(-followSharpness * dt);
                float aheadFollow = 1f - Mathf.Exp(-4.5f * dt);
                _smoothedPivot = Vector3.Lerp(_smoothedPivot, pivotTarget, follow);
                _smoothedDistance = Mathf.Lerp(_smoothedDistance, targetDistance, follow);
                _smoothedLookAhead = Vector3.Lerp(_smoothedLookAhead, desiredLookAhead, aheadFollow);
            }

            Quaternion orbit = Quaternion.Euler(_pitch, baseYaw + _yawOffset, 0f);
            Vector3 back = orbit * Vector3.back;
            float usable = _smoothedDistance;

            RaycastHit[] hits = Physics.SphereCastAll(
                _smoothedPivot,
                collisionRadius,
                back,
                _smoothedDistance,
                _effectiveOcclusionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null || col.transform.IsChildOf(transform) || IsPlayerCollider(col))
                {
                    continue;
                }

                if (hits[i].distance < usable)
                {
                    usable = Mathf.Max(1.4f, hits[i].distance);
                }
            }

            Vector3 camWorld = _smoothedPivot + back * usable;
            float minCamY = SampleFloorHeight(camWorld) + terrainClearance;
            if (camWorld.y < minCamY)
            {
                camWorld.y = minCamY;
            }

            Vector3 lookTarget = _smoothedPivot + _smoothedLookAhead;
            _cameraTransform.position = camWorld;
            _cameraTransform.rotation = Quaternion.LookRotation(lookTarget - camWorld, Vector3.up);
        }

        private float SampleFloorHeight(Vector3 worldPos)
        {
            float groundY = WorldTerrainQuery.GetGroundHeight(worldPos.x, worldPos.z);
            if (float.IsNaN(groundY) || float.IsInfinity(groundY))
            {
                groundY = transform.position.y;
            }

            if (Physics.Raycast(new Vector3(worldPos.x, worldPos.y + 4f, worldPos.z), Vector3.down, out RaycastHit hit, 12f, _effectiveOcclusionMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && !hit.collider.transform.IsChildOf(transform) && !IsPlayerCollider(hit.collider))
                {
                    groundY = Mathf.Max(groundY, hit.point.y);
                }
            }

            return groundY;
        }

        private static Vector3 HorizontalForward(Vector3 forward)
        {
            forward.y = 0f;
            return forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        }

        private static int BuildEffectiveOcclusionMask(LayerMask baseMask)
        {
            int mask = baseMask.value;
            if (mask == ~0)
            {
                ExcludeLayer(ref mask, "Player");
                ExcludeLayer(ref mask, "Tree");
                ExcludeLayer(ref mask, "Log");
                ExcludeLayer(ref mask, "SellZone");
                ExcludeLayer(ref mask, "Interactable");
            }

            return mask;
        }

        private static void ExcludeLayer(ref int mask, string layerName)
        {
            int idx = LayerMask.NameToLayer(layerName);
            if (idx >= 0)
            {
                mask &= ~(1 << idx);
            }
        }

        private static bool IsPlayerCollider(Collider c)
        {
            return c.GetComponentInParent<CharacterController>() != null;
        }
    }
}
