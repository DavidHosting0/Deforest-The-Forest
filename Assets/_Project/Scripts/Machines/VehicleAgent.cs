using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Machines
{
    /// <summary>Vehicle work-loop states for the depot hauling cycle.</summary>
    public enum VehicleWorkState
    {
        Seeking = 0,
        Working = 1,
        ReturningToDepot = 2,
        Unloading = 3,
        PlayerDriven = 4
    }

    /// <summary>
    /// Logging vehicle brain. Hand Cart: tow hitch + cargo. Garage fleet: board/drive, haul cargo,
    /// and (TreeFell) auto-chop nearby stands while boarded.
    /// </summary>
    public class VehicleAgent : MonoBehaviour, IInteractable
    {
        [Header("Definition")]
        [Tooltip("ScriptableObject that drives work/unload durations and cargo capacity.")]
        [SerializeField] private VehicleDefinition definition;

        [Header("Runtime")]
        [Tooltip("Starting state when the agent enables.")]
        [SerializeField] private VehicleWorkState initialState = VehicleWorkState.Seeking;

        [Header("Player Tow")]
        [SerializeField] private Vector3 hitchOffset = new Vector3(0f, 0f, -1.55f);
        [SerializeField] private float towFollowLerp = 14f;
        [SerializeField] private float towYawLerp = 10f;
        [SerializeField] private float loadedMoveSpeedMultiplier = 0.82f;

        [Header("Drive")]
        [SerializeField] private Transform seatPoint;
        [SerializeField] private float turnSpeedDegrees = 95f;
        [Tooltip("How quickly the vehicle reaches MoveSpeed (units/sec²).")]
        [SerializeField] private float acceleration = 14f;
        [Tooltip("Deceleration when holding reverse while rolling forward (units/sec²).")]
        [SerializeField] private float brakeDeceleration = 28f;
        [Tooltip("Natural coast when no throttle is held (units/sec²).")]
        [SerializeField] private float coastDeceleration = 8f;
        [Tooltip("Reverse top speed as a fraction of MoveSpeed.")]
        [SerializeField] [Range(0.2f, 0.8f)] private float reverseSpeedFraction = 0.4f;
        [SerializeField] private float groundProbeHeight = 2.5f;
        [SerializeField] private float groundOffset = 0.05f;
        [SerializeField] private Vector3 exitOffset = new Vector3(1.6f, 0f, 0f);

        [Header("Cargo")]
        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private Vector3 cargoSlotSpacing = new Vector3(0f, 0.28f, 0.55f);

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition attachCue;
        [SerializeField] private AudioCueDefinition loadCue;
        [SerializeField] private AudioCueDefinition unloadCue;

        private static VehicleAgent _activeTow;
        private static VehicleAgent _activeDriver;

        private readonly List<LogPiece> _cargo = new List<LogPiece>(8);
        private readonly Collider[] _fellHits = new Collider[24];
        private VehicleWorkState _state;
        private float _stateTimer;
        private int _cargoCount;
        private Transform _towTarget;
        private FirstPersonController _towController;
        private PlayerCarryController _towCarry;
        private bool _physicsReady;
        private bool _boarded;
        private FirstPersonController _driverController;
        private Transform _driverRoot;
        private Transform _driverOriginalParent;
        private Vector3 _driverLocalScale = Vector3.one;
        private float _fellTimer;
        private CharacterController _driverCc;
        private float _driveSpeed;
        private float _driveForwardSign = 1f;
        private bool _driveAxisReady;

        public static VehicleAgent ActiveTow => _activeTow;
        public static VehicleAgent ActiveDriver => _activeDriver;

        public VehicleDefinition Definition => definition;
        public VehicleWorkState State => _state;
        public int CargoCount => _cargo.Count;
        public int CargoCapacity => definition != null ? Mathf.Max(1, definition.CargoCapacity) : 2;
        public bool IsPlayerDriven => definition != null && definition.IsPlayerDriven;
        public bool IsDriveable => definition != null && definition.IsDriveable;
        public bool IsTowMode => definition != null && definition.IsTowMode;
        public bool IsTowing => _towTarget != null;
        public bool IsBoarded => _boarded;
        public bool HasCargoSpace => _cargo.Count < CargoCapacity;
        public bool HasCargo => _cargo.Count > 0;
        public bool IsTreeFell => definition != null && definition.Role == VehicleRole.TreeFell;

        public string InteractionPrompt
        {
            get
            {
                if (IsDriveable)
                {
                    if (_boarded)
                    {
                        string cargo = HasCargo
                            ? $"  |  [F] Take log ({_cargo.Count}/{CargoCapacity})"
                            : string.Empty;
                        string fell = IsTreeFell ? "  |  Auto-fell ON" : string.Empty;
                        return $"[E] Exit  |  WASD Drive{cargo}{fell}";
                    }

                    if (HasCargo)
                    {
                        return $"[E] Enter {DisplayName}  |  [F] Take log ({_cargo.Count}/{CargoCapacity})";
                    }

                    return $"[E] Enter {DisplayName}";
                }

                if (IsTowing)
                {
                    if (HasCargo)
                    {
                        return $"[E] Release cart  |  [F] Take log ({_cargo.Count}/{CargoCapacity})";
                    }

                    return "[E] Release cart";
                }

                if (HasCargo)
                {
                    return $"[E] Pull cart  |  [F] Take log ({_cargo.Count}/{CargoCapacity})";
                }

                return "[E] Pull cart";
            }
        }

        private string DisplayName => definition != null ? definition.DisplayName : "Vehicle";

        public event Action<VehicleWorkState, VehicleWorkState> OnStateChanged;
        public event Action<int> OnCargoChanged;
        public event Action<bool> OnBoardedChanged;

        private void Awake()
        {
            EnsurePhysicsSetup();
            EnsureCargoAnchor();
            EnsureSeat();
        }

        private void OnEnable()
        {
            if (IsPlayerDriven)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }
            else
            {
                SetState(initialState, force: true);
            }
        }

        private void OnDisable()
        {
            if (IsTowing)
            {
                DetachFromPlayer(restoreSpeed: true);
            }

            if (_boarded)
            {
                ExitVehicle(force: true);
            }
        }

        private void Update()
        {
            if (definition == null)
            {
                return;
            }

            if (_boarded && IsDriveable)
            {
                DriveTick();
                if (IsTreeFell)
                {
                    FellTick();
                }

                return;
            }

            if (_state == VehicleWorkState.PlayerDriven || IsPlayerDriven)
            {
                return;
            }

            switch (_state)
            {
                case VehicleWorkState.Seeking:
                    SetState(VehicleWorkState.Working);
                    break;

                case VehicleWorkState.Working:
                    _stateTimer -= Time.deltaTime;
                    if (_stateTimer <= 0f)
                    {
                        _cargoCount = definition.CargoCapacity;
                        SetState(VehicleWorkState.ReturningToDepot);
                    }
                    break;

                case VehicleWorkState.ReturningToDepot:
                    SetState(VehicleWorkState.Unloading);
                    break;

                case VehicleWorkState.Unloading:
                    _stateTimer -= Time.deltaTime;
                    if (_stateTimer <= 0f)
                    {
                        _cargoCount = 0;
                        SetState(VehicleWorkState.Seeking);
                    }
                    break;
            }
        }

        private void LateUpdate()
        {
            if (!IsTowing || _towTarget == null)
            {
                return;
            }

            Vector3 desired = _towTarget.TransformPoint(hitchOffset);
            transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-towFollowLerp * Time.deltaTime));

            Vector3 flatForward = _towTarget.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-towYawLerp * Time.deltaTime));
            }

            RefreshCargoLayout();
        }

        private void OnTriggerStay(Collider other)
        {
            if ((!IsPlayerDriven && !IsDriveable) || !HasCargo)
            {
                return;
            }

            // Dump while towing or while driving through the sell pad.
            if (!IsTowing && !_boarded)
            {
                return;
            }

            SellZone sellZone = other.GetComponentInParent<SellZone>();
            if (sellZone != null)
            {
                DumpCargoIntoWorld();
            }
        }

        public void SetDefinition(VehicleDefinition vehicleDefinition)
        {
            definition = vehicleDefinition;
            _driveAxisReady = false;
            if (IsPlayerDriven && isActiveAndEnabled)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }

            EnsurePhysicsSetup();
            EnsureCargoAnchor();
            EnsureSeat();
        }

        public bool CanInteract(GameObject interactor)
        {
            if (interactor == null)
            {
                return false;
            }

            if (IsDriveable)
            {
                return true;
            }

            return IsPlayerDriven;
        }

        public void Interact(GameObject interactor)
        {
            if (interactor == null)
            {
                return;
            }

            PlayerCarryController carry = interactor.GetComponentInParent<PlayerCarryController>();
            if (carry != null && carry.IsCarrying && carry.HeldItem is LogPiece)
            {
                TryLoadFromCarrier(carry);
                return;
            }

            if (IsDriveable)
            {
                if (_boarded)
                {
                    ExitVehicle(force: false);
                }
                else
                {
                    TryEnterVehicle(interactor);
                }

                return;
            }

            if (!IsPlayerDriven)
            {
                return;
            }

            FirstPersonController controller = interactor.GetComponentInParent<FirstPersonController>();
            if (IsTowing && controller != null && ReferenceEquals(_towController, controller))
            {
                DetachFromPlayer(restoreSpeed: true);
                return;
            }

            TryAttachToPlayer(interactor);
        }

        public bool TryLoadFromCarrier(PlayerCarryController carry)
        {
            if (carry == null || !carry.IsCarrying || !(carry.HeldItem is LogPiece log) || !HasCargoSpace)
            {
                return false;
            }

            if (!IsPlayerDriven && !IsDriveable)
            {
                return false;
            }

            carry.DropHeldItem(false);
            if (log == null || log.IsSold || log.IsHeld)
            {
                return false;
            }

            AdoptLog(log);
            PlayCue(loadCue);
            return true;
        }

        public bool TryUnloadToCarrier(PlayerCarryController carry)
        {
            if (carry == null || carry.IsCarrying || !HasCargo)
            {
                return false;
            }

            LogPiece log = _cargo[_cargo.Count - 1];
            _cargo.RemoveAt(_cargo.Count - 1);
            _cargoCount = _cargo.Count;
            OnCargoChanged?.Invoke(_cargo.Count);

            Vector3 handoff = transform.position + transform.right * 0.65f + Vector3.up * 0.55f;
            ReleaseLogToWorld(log, handoff, Vector3.zero);
            bool picked = carry.TryPickUp(log);
            if (!picked && log != null && !log.IsSold)
            {
                ReleaseLogToWorld(log, transform.position + transform.right * 0.75f + Vector3.up * 0.25f, Vector3.up * 0.4f);
            }

            PlayCue(unloadCue);
            ApplyTowSpeedModifier();
            return picked;
        }

        public bool CanAcceptLogFrom(PlayerCarryController carry)
        {
            return (IsPlayerDriven || IsDriveable) && HasCargoSpace && carry != null && carry.IsCarrying && carry.HeldItem is LogPiece;
        }

        private void TryEnterVehicle(GameObject interactor)
        {
            if (_boarded || interactor == null)
            {
                return;
            }

            FirstPersonController controller = interactor.GetComponentInParent<FirstPersonController>();
            Transform root = controller != null ? controller.transform : interactor.transform;
            if (root == null)
            {
                return;
            }

            if (_activeDriver != null && !ReferenceEquals(_activeDriver, this))
            {
                _activeDriver.ExitVehicle(force: true);
            }

            if (IsTowing)
            {
                DetachFromPlayer(restoreSpeed: true);
            }

            _boarded = true;
            _driverController = controller;
            _driverRoot = root;
            _driverOriginalParent = root.parent;
            _driverLocalScale = root.localScale;
            // Guard against a previously corrupted scale from older enter/exit bugs.
            if (_driverLocalScale.x < 0.25f || _driverLocalScale.x > 2.5f
                || Mathf.Abs(_driverLocalScale.x - _driverLocalScale.y) > 0.05f)
            {
                _driverLocalScale = Vector3.one;
            }

            _driverCc = root.GetComponent<CharacterController>();
            _activeDriver = this;
            _fellTimer = 0.15f;
            _driveSpeed = 0f;

            EnsureSeat();
            EnsureDriveAxis();
            if (_driverCc != null)
            {
                _driverCc.enabled = false;
            }

            controller?.SetMotorSuppressed(true);
            controller?.SetBoardedLook(true);
            Transform seat = seatPoint != null ? seatPoint : transform;
            // Seat marker is seated eye height facing vehicle forward. Drop the player root so
            // CameraPivot (~1.65) lands on the seat — otherwise the body sits ON TOP of the cab.
            float cameraLocalY = ResolveCameraPivotLocalY(root);
            root.SetParent(seat, false);
            root.localPosition = new Vector3(0f, -cameraLocalY, 0f);
            root.localRotation = Quaternion.identity;
            // Never inherit seat lossyScale into localScale — that grows the player every enter/exit.
            root.localScale = _driverLocalScale;
            controller?.SetLookPitch(0f);

            SetState(VehicleWorkState.PlayerDriven, force: true);
            PlayCue(attachCue);
            OnBoardedChanged?.Invoke(true);
        }

        private void ExitVehicle(bool force)
        {
            if (!_boarded && !force)
            {
                return;
            }

            Transform root = _driverRoot;
            FirstPersonController controller = _driverController;
            CharacterController cc = _driverCc;

            if (root != null)
            {
                // worldPositionStays=true would bake seat lossyScale into localScale — restore cached scale.
                root.SetParent(_driverOriginalParent, true);
                root.localScale = _driverLocalScale;
                Vector3 exitPos = transform.TransformPoint(exitOffset);
                if (Physics.Raycast(exitPos + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                {
                    exitPos.y = hit.point.y + 0.05f;
                }

                root.position = exitPos;
                Vector3 flat = DriveForwardFlat();
                if (flat.sqrMagnitude > 0.001f)
                {
                    root.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
                }
            }

            if (cc != null)
            {
                cc.enabled = true;
            }

            controller?.SetBoardedLook(false);
            controller?.SetMotorSuppressed(false);

            if (ReferenceEquals(_activeDriver, this))
            {
                _activeDriver = null;
            }

            _boarded = false;
            _driveSpeed = 0f;
            _driverController = null;
            _driverRoot = null;
            _driverOriginalParent = null;
            _driverLocalScale = Vector3.one;
            _driverCc = null;
            OnBoardedChanged?.Invoke(false);
        }

        private void DriveTick()
        {
            EnsureDriveAxis();

            Vector2 move = GameInput.MoveAxis;
            float throttle = move.y;
            float steer = move.x;

            float maxSpeed = definition.MoveSpeed * (HasCargo ? loadedMoveSpeedMultiplier : 1f);
            float reverseMax = maxSpeed * reverseSpeedFraction;
            float dt = Time.deltaTime;

            if (throttle > 0.01f)
            {
                float target = maxSpeed * throttle;
                float rate = _driveSpeed >= 0f ? acceleration : brakeDeceleration;
                _driveSpeed = Mathf.MoveTowards(_driveSpeed, target, rate * dt);
            }
            else if (throttle < -0.01f)
            {
                if (_driveSpeed > 0.35f)
                {
                    // Brake while rolling forward.
                    _driveSpeed = Mathf.MoveTowards(_driveSpeed, 0f, brakeDeceleration * dt);
                }
                else
                {
                    float target = -reverseMax * Mathf.Abs(throttle);
                    _driveSpeed = Mathf.MoveTowards(_driveSpeed, target, acceleration * 0.75f * dt);
                }
            }
            else
            {
                _driveSpeed = Mathf.MoveTowards(_driveSpeed, 0f, coastDeceleration * dt);
            }

            // Speed-sensitive steer: tighter at crawl, wider at cruise. No turn while fully stopped.
            float absSpeed = Mathf.Abs(_driveSpeed);
            if (absSpeed > 0.2f && Mathf.Abs(steer) > 0.01f)
            {
                float speed01 = Mathf.Clamp01(absSpeed / Mathf.Max(0.01f, maxSpeed));
                float turnRate = turnSpeedDegrees * Mathf.Lerp(1.2f, 0.38f, speed01);
                float moveSign = _driveSpeed >= 0f ? 1f : -1f;
                transform.Rotate(0f, steer * moveSign * turnRate * dt, 0f, Space.World);
            }

            if (absSpeed > 0.001f)
            {
                Vector3 delta = DriveForwardFlat() * (_driveSpeed * dt);
                Vector3 next = transform.position + delta;
                SnapToGround(ref next);
                transform.position = next;
            }
            else
            {
                Vector3 pos = transform.position;
                SnapToGround(ref pos);
                transform.position = pos;
            }

            RefreshCargoLayout();
        }

        /// <summary>Flat unit vector toward the vehicle nose (W direction).</summary>
        public Vector3 DriveForwardFlat()
        {
            EnsureDriveAxis();
            Vector3 fwd = transform.forward * _driveForwardSign;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f)
            {
                fwd = transform.forward;
                fwd.y = 0f;
            }

            return fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
        }

        private void SnapToGround(ref Vector3 position)
        {
            Vector3 probe = position + Vector3.up * groundProbeHeight;
            float maxDist = groundProbeHeight + 4f;
            RaycastHit[] hits = Physics.RaycastAll(probe, Vector3.down, maxDist, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null)
                {
                    continue;
                }

                // Ignore our own colliders (root + children).
                if (col.transform == transform || col.transform.IsChildOf(transform))
                {
                    continue;
                }

                if (hits[i].point.y > bestY)
                {
                    bestY = hits[i].point.y;
                    found = true;
                }
            }

            if (found)
            {
                position.y = bestY + groundOffset;
            }
        }

        private void FellTick()
        {
            if (definition == null || definition.FellPower <= 0f)
            {
                return;
            }

            _fellTimer -= Time.deltaTime;
            if (_fellTimer > 0f)
            {
                return;
            }

            _fellTimer = Mathf.Max(0.1f, definition.FellIntervalSeconds);
            PulseFell();
        }

        private void PulseFell()
        {
            float radius = Mathf.Max(0.5f, definition.FellRadius);
            Vector3 nose = DriveForwardFlat();
            int count = Physics.OverlapSphereNonAlloc(transform.position + nose * (radius * 0.35f), radius, _fellHits, ~0, QueryTriggerInteraction.Collide);
            if (count <= 0)
            {
                return;
            }

            int remaining = definition.FellTargetsPerPulse;
            float power = definition.FellPower;
            int tier = definition.FellToolTier;

            // Prefer trees in front of the vehicle.
            for (int pass = 0; pass < 2 && remaining > 0; pass++)
            {
                for (int i = 0; i < count && remaining > 0; i++)
                {
                    Collider col = _fellHits[i];
                    if (col == null)
                    {
                        continue;
                    }

                    ChopableTree tree = col.GetComponentInParent<ChopableTree>();
                    if (tree == null || !tree.CanBeChopped)
                    {
                        continue;
                    }

                    Vector3 toTree = tree.transform.position - transform.position;
                    toTree.y = 0f;
                    float forwardDot = Vector3.Dot(nose, toTree.sqrMagnitude > 0.001f ? toTree.normalized : nose);
                    bool inFront = forwardDot > 0.05f;
                    if (pass == 0 && !inFront)
                    {
                        continue;
                    }

                    if (pass == 1 && inFront)
                    {
                        continue;
                    }

                    Vector3 hitPoint = tree.transform.position + Vector3.up * 1.2f;
                    ToolHitInfo info = new ToolHitInfo
                    {
                        Instigator = gameObject,
                        Category = ToolCategory.Saw,
                        Power = power,
                        IsCritical = false,
                        HitPoint = hitPoint,
                        HitNormal = -nose,
                        HitDirection = nose,
                        ToolTier = tier
                    };
                    tree.ApplyChopHit(info);
                    remaining--;
                }
            }
        }

        private void TryAttachToPlayer(GameObject interactor)
        {
            FirstPersonController controller = interactor.GetComponentInParent<FirstPersonController>();
            Transform root = controller != null ? controller.transform : interactor.transform;
            if (root == null)
            {
                return;
            }

            if (IsTowing && _towTarget == root)
            {
                return;
            }

            if (IsTowing)
            {
                DetachFromPlayer(restoreSpeed: true);
            }

            _towTarget = root;
            _towController = controller;
            _towCarry = interactor.GetComponentInParent<PlayerCarryController>();
            _activeTow = this;
            ApplyTowSpeedModifier();
            SetState(VehicleWorkState.PlayerDriven, force: true);
            PlayCue(attachCue);
        }

        private void DetachFromPlayer(bool restoreSpeed)
        {
            if (restoreSpeed && _towController != null)
            {
                _towController.SetExternalSpeedMultiplier(1f);
            }

            if (ReferenceEquals(_activeTow, this))
            {
                _activeTow = null;
            }

            _towTarget = null;
            _towController = null;
            _towCarry = null;
        }

        private void ApplyTowSpeedModifier()
        {
            if (_towController == null)
            {
                return;
            }

            float mult = HasCargo ? loadedMoveSpeedMultiplier : 0.92f;
            _towController.SetExternalSpeedMultiplier(mult);
        }

        private void AdoptLog(LogPiece log)
        {
            if (log == null)
            {
                return;
            }

            if (log.IsHeld)
            {
                log.OnDropped(Vector3.zero);
            }

            Rigidbody body = log.Body;
            if (body != null)
            {
                body.isKinematic = true;
            }

            Collider[] cols = log.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                {
                    cols[i].enabled = false;
                }
            }

            log.transform.SetParent(cargoAnchor != null ? cargoAnchor : transform, true);
            _cargo.Add(log);
            _cargoCount = _cargo.Count;
            OnCargoChanged?.Invoke(_cargo.Count);
            RefreshCargoLayout();
            ApplyTowSpeedModifier();
        }

        private void DumpCargoIntoWorld()
        {
            if (_cargo.Count == 0)
            {
                return;
            }

            LogPiece[] dump = _cargo.ToArray();
            _cargo.Clear();
            _cargoCount = 0;
            OnCargoChanged?.Invoke(0);

            for (int i = 0; i < dump.Length; i++)
            {
                LogPiece log = dump[i];
                if (log == null)
                {
                    continue;
                }

                Vector3 dropPos = transform.position + transform.forward * 0.4f + Vector3.up * (0.35f + i * 0.15f) +
                                  transform.right * ((i % 2 == 0 ? -0.25f : 0.25f));
                ReleaseLogToWorld(log, dropPos, Vector3.zero);
            }

            PlayCue(unloadCue);
            ApplyTowSpeedModifier();
        }

        private void ReleaseLogToWorld(LogPiece log, Vector3 worldPos, Vector3 velocity)
        {
            if (log == null)
            {
                return;
            }

            log.transform.SetParent(null, true);
            log.transform.position = worldPos;

            Collider[] cols = log.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                {
                    cols[i].enabled = true;
                }
            }

            Rigidbody body = log.Body;
            if (body != null)
            {
                body.isKinematic = false;
#if UNITY_6000_0_OR_NEWER
                body.linearVelocity = velocity;
#else
                body.velocity = velocity;
#endif
            }
        }

        private void RefreshCargoLayout()
        {
            Transform anchor = cargoAnchor != null ? cargoAnchor : transform;
            float spacingY = cargoSlotSpacing.y;
            float spacingZ = cargoSlotSpacing.z;
            for (int i = 0; i < _cargo.Count; i++)
            {
                LogPiece log = _cargo[i];
                if (log == null)
                {
                    continue;
                }

                float row = i / 2;
                float col = (i % 2 == 0) ? -0.28f : 0.28f;
                Vector3 local = new Vector3(col, 0.12f + row * spacingY, 0.15f - row * spacingZ);
                log.transform.SetParent(anchor, false);
                log.transform.localPosition = local;
                log.transform.localRotation = Quaternion.Euler(0f, 90f, 90f);
                log.transform.localScale = Vector3.one;
            }
        }

        private void EnsureCargoAnchor()
        {
            if (cargoAnchor != null)
            {
                cargoAnchor.localScale = Vector3.one;
                return;
            }

            Transform existing = transform.Find("CargoAnchor");
            if (existing != null)
            {
                existing.localScale = Vector3.one;
                cargoAnchor = existing;
                return;
            }

            GameObject anchor = new GameObject("CargoAnchor");
            anchor.transform.SetParent(transform, false);
            anchor.transform.localPosition = new Vector3(0f, 0.55f, 0.1f);
            anchor.transform.localScale = Vector3.one;
            cargoAnchor = anchor.transform;
        }

        private void EnsureSeat()
        {
            if (seatPoint != null)
            {
                return;
            }

            Transform existing = transform.Find("Seat");
            if (existing == null)
            {
                // Blender FBX may nest Seat under the visual root before PromoteMarker runs.
                existing = FindChildNamed(transform, "Seat");
            }

            if (existing != null)
            {
                if (existing.parent != transform)
                {
                    existing.SetParent(transform, true);
                }

                existing.name = "Seat";
                // Keep facing vehicle nose; never keep FitHumanScale baked into localScale.
                existing.localScale = Vector3.one;
                seatPoint = existing;
                EnsureDriveAxis();
                ApplySeatFacing();
                return;
            }

            GameObject seat = new GameObject("Seat");
            seat.transform.SetParent(transform, false);
            seat.transform.localPosition = new Vector3(0f, 1.70f, 0.35f);
            seat.transform.localRotation = Quaternion.identity;
            seat.transform.localScale = Vector3.one;
            seatPoint = seat.transform;
            EnsureDriveAxis();
            ApplySeatFacing();
        }

        private void ApplySeatFacing()
        {
            if (seatPoint == null)
            {
                return;
            }

            // driveSign -1 means mesh nose is -Z; yaw the seat 180° so the FPS view faces the hood.
            seatPoint.localRotation = _driveForwardSign >= 0f
                ? Quaternion.identity
                : Quaternion.Euler(0f, 180f, 0f);
            seatPoint.localScale = Vector3.one;
        }

        private void EnsureDriveAxis()
        {
            if (_driveAxisReady)
            {
                return;
            }

            _driveForwardSign = ResolveDriveForwardSign();
            _driveAxisReady = true;
        }

        /// <summary>
        /// Blender fleet was authored nose-toward -Z. Primitive fallbacks and rebuilt FBX (yawed 180°)
        /// use +Z. Detect Hood/Bed (or cargo vs seat) so W always drives toward the nose.
        /// </summary>
        private float ResolveDriveForwardSign()
        {
            Transform hood = FindChildNamed(transform, "Hood");
            if (hood == null)
            {
                hood = FindChildNamed(transform, "Cab");
            }

            Transform bed = FindChildNamed(transform, "Bed");
            if (bed == null)
            {
                bed = FindChildNamed(transform, "Flatbed");
            }

            if (bed == null)
            {
                bed = cargoAnchor != null ? cargoAnchor : transform.Find("CargoAnchor");
            }

            if (hood != null && bed != null)
            {
                float hoodZ = transform.InverseTransformPoint(hood.position).z;
                float bedZ = transform.InverseTransformPoint(bed.position).z;
                return hoodZ >= bedZ - 0.05f ? 1f : -1f;
            }

            Transform seat = seatPoint != null ? seatPoint : transform.Find("Seat");
            Transform cargo = cargoAnchor != null ? cargoAnchor : transform.Find("CargoAnchor");
            if (seat != null && cargo != null)
            {
                float seatZ = transform.InverseTransformPoint(seat.position).z;
                float cargoZ = transform.InverseTransformPoint(cargo.position).z;
                // Cargo belongs behind the cab along +Z when the nose faces +Z.
                return cargoZ <= seatZ + 0.05f ? 1f : -1f;
            }

            return 1f;
        }

        private static float ResolveCameraPivotLocalY(Transform playerRoot)
        {
            if (playerRoot == null)
            {
                return 1.65f;
            }

            Transform pivot = playerRoot.Find("CameraPivot");
            if (pivot != null)
            {
                return Mathf.Max(0.5f, pivot.localPosition.y);
            }

            return 1.65f;
        }

        private static Transform FindChildNamed(Transform root, string exactName)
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
                    if (child.GetComponent<MeshFilter>() == null)
                    {
                        return child;
                    }
                }

                Transform nested = FindChildNamed(child, exactName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private void EnsurePhysicsSetup()
        {
            if (_physicsReady)
            {
                return;
            }

            if (GetComponent<Collider>() == null)
            {
                BoxCollider box = gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.7f, 0f);
                box.size = IsDriveable ? new Vector3(1.8f, 1.4f, 3.2f) : new Vector3(1.3f, 1.1f, 2.0f);
            }

            BoxCollider dumpTrigger = null;
            BoxCollider[] boxes = GetComponents<BoxCollider>();
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null && boxes[i].isTrigger)
                {
                    dumpTrigger = boxes[i];
                    break;
                }
            }

            if (dumpTrigger == null)
            {
                dumpTrigger = gameObject.AddComponent<BoxCollider>();
                dumpTrigger.isTrigger = true;
                dumpTrigger.center = new Vector3(0f, 0.5f, 0f);
                dumpTrigger.size = IsDriveable ? new Vector3(2.0f, 1.2f, 3.4f) : new Vector3(1.4f, 0.9f, 1.8f);
            }

            Rigidbody body = GetComponent<Rigidbody>();
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
            }

            body.isKinematic = true;
            body.useGravity = false;
            _physicsReady = true;
        }

        private void PlayCue(AudioCueDefinition cue)
        {
            if (audioChannel != null && cue != null)
            {
                audioChannel.RaisePlayAtPoint(cue, transform.position);
            }
        }

        public void SetAudio(AudioEventChannel channel, AudioCueDefinition attach, AudioCueDefinition load, AudioCueDefinition unload)
        {
            audioChannel = channel;
            attachCue = attach;
            loadCue = load;
            unloadCue = unload;
        }

        private void SetState(VehicleWorkState next, bool force = false)
        {
            if (!force && _state == next)
            {
                return;
            }

            VehicleWorkState previous = _state;
            _state = next;

            if (definition != null)
            {
                switch (next)
                {
                    case VehicleWorkState.Working:
                        _stateTimer = definition.WorkDurationSeconds;
                        break;
                    case VehicleWorkState.Unloading:
                        _stateTimer = definition.UnloadDurationSeconds;
                        break;
                    default:
                        _stateTimer = 0f;
                        break;
                }
            }
            else
            {
                _stateTimer = 0f;
            }

            OnStateChanged?.Invoke(previous, next);
        }
    }
}
