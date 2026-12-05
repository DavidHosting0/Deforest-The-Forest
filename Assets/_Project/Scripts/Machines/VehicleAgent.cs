using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;
using DeforestTheForest.World;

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
        [Tooltip("Legacy ScriptableObject (e.g. hand_cart) that drives work/unload durations and cargo capacity.")]
        [SerializeField] private VehicleDefinition definition;
        [Tooltip("Stream C VehicleDefinitionSO for the 14-vehicle fleet.")]
        [SerializeField] private VehicleDefinitionSO definitionSO;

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
        [SerializeField] private float turnSpeedDegrees = 68f;
        [Tooltip("How quickly the vehicle reaches MoveSpeed (units/sec²). Lower = heavier inertia.")]
        [SerializeField] private float acceleration = 6.5f;
        [Tooltip("Deceleration when holding reverse while rolling forward (units/sec²).")]
        [SerializeField] private float brakeDeceleration = 20f;
        [Tooltip("Natural coast when no throttle is held (units/sec²). Lower = longer glide.")]
        [SerializeField] private float coastDeceleration = 3.2f;
        [Tooltip("Reverse top speed as a fraction of MoveSpeed.")]
        [SerializeField] [Range(0.2f, 0.8f)] private float reverseSpeedFraction = 0.35f;
        [Tooltip("Absolute minimum |speed| before coast-steering engages (no turn-in-place without throttle).")]
        [SerializeField] private float minSteerSpeed = 1.5f;
        [Tooltip("Also require this fraction of MoveSpeed before coast-steering engages.")]
        [SerializeField] [Range(0.08f, 0.45f)] private float minSteerSpeedFraction = 0.2f;
        [Tooltip("Max mid-joint fold (degrees) for articulated forestry machines.")]
        [SerializeField] [Range(12f, 48f)] private float maxArticulationDegrees = 34f;
        [SerializeField] private float groundProbeHeight = 2.5f;
        [SerializeField] private float groundOffset = 0.05f;
        [Tooltip("How quickly the chassis pitches/rolls to match the ground normal.")]
        [SerializeField] private float groundAlignSpeed = 10f;
        [Tooltip("Extra friction when parked / coasting on shallow slopes (units/sec²).")]
        [SerializeField] private float slopeFriction = 6f;
        [Tooltip("Minimum slope grade (0-1 ≈ sin of incline) before parked vehicles start rolling.")]
        [SerializeField] [Range(0.02f, 0.35f)] private float slopeRollThreshold = 0.06f;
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
        private readonly RaycastHit[] _trunkCastHits = new RaycastHit[24];
        private readonly List<Transform> _seats = new List<Transform>(4);
        private static int _treeLayerMask = int.MinValue;
        private float _trunkPhysicsRefreshTimer;
        private readonly List<Renderer> _hiddenBoardedRenderers = new List<Renderer>(16);
        private VehicleUpgradeComponent _upgrades;
        private VehicleFuelComponent _fuel;
        private VehicleAnimatorController _animator;
        private VehicleCameraRig _cameraRig;
        private IVehicleFunctionModule[] _modules = Array.Empty<IVehicleFunctionModule>();
        private SkycraneFlightModule _skycrane;
        private SkidderWinchModule _skidder;
        private LogHaulerModule _logHauler;
        private TankerRefuelModule _tanker;
        private int _activeSeatIndex;
        private bool _useTestDriveInput;
        private Vector2 _testDriveInput;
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
        private Vector3 _planarVelXZ;
        private float _steerAngleNorm;
        private int _driveGear;
        private float _brakeHoldTimer;
        private bool _isBraking;
        private bool _isHandbraking;
        private float _lastEffectiveMaxSpeed = 8f;
        private float _driveForwardSign = 1f;
        private bool _driveAxisReady;
        private Vector3 _groundNormal = Vector3.up;
        private bool _grounded;
        private Vector3 _worldVelocity;
        private bool _articulationReady;
        private bool _usesArticulatedSteering;
        private Transform _articulationJoint;
        private Transform _frontChassis;
        private Transform _rearChassis;
        private float _articulationAngleDeg;
        private Vector3 _articulationLocalPivot;

        public static VehicleAgent ActiveTow => _activeTow;
        public static VehicleAgent ActiveDriver => _activeDriver;

        public VehicleDefinition Definition => definition;
        public VehicleDefinitionSO DefinitionSO => definitionSO;
        public VehicleWorkState State => _state;
        public float DriveForwardSign
        {
            get
            {
                EnsureDriveAxis();
                return _driveForwardSign;
            }
        }
        /// <summary>True for mid-joint forestry machines (Harvester / Forwarder / Skidder).</summary>
        public bool UsesArticulatedSteering
        {
            get
            {
                EnsureArticulationRig();
                return _usesArticulatedSteering;
            }
        }
        /// <summary>Current mid-joint fold in degrees (positive = nose left relative to rear).</summary>
        public float ArticulationAngleDegrees => _articulationAngleDeg;
        public Vector3 PlanarVelocity => _planarVelXZ;
        public float SignedDriveSpeed => _driveSpeed;
        public float SteerNormalized => _steerAngleNorm;
        public bool IsBraking => _isBraking;
        public bool IsHandbraking => _isHandbraking;
        public bool IsReversing => _driveGear < 0 && _driveSpeed < -0.15f;
        public bool ControlsCamera => _cameraRig != null && _cameraRig.enabled;
        public float EffectiveMaxSpeedMps => _lastEffectiveMaxSpeed;
        public int CargoCount
        {
            get
            {
                if (!HasFunctionModule || _modules[0] == null)
                {
                    return _cargo.Count;
                }

                if (_logHauler != null)
                {
                    return _logHauler.LoadedLogCount;
                }

                if (_modules[0] is ForwarderCraneModule forwarder)
                {
                    return forwarder.LoadedCount;
                }

                if (_modules[0] is MixedCargoModule mixed)
                {
                    return mixed.UsedUnits;
                }

                if (_modules[0] is SkycraneFlightModule skycrane)
                {
                    return skycrane.SlingLogCount;
                }

                if (_modules[0] is SkidderWinchModule skidder)
                {
                    return skidder.LatchedCount;
                }

                return Mathf.RoundToInt(_modules[0].CargoFill01 * CargoCapacity);
            }
        }

        public int CargoCapacity => _upgrades != null && _upgrades.Definition != null
            ? Mathf.Max(1, _upgrades.CargoCapacity)
            : (definitionSO != null ? Mathf.Max(1, definitionSO.baseCargoCapacity) : (definition != null ? Mathf.Max(1, definition.CargoCapacity) : 2));
        public bool IsPlayerDriven => definitionSO != null || (definition != null && definition.IsPlayerDriven);
        public bool IsDriveable => definitionSO != null || (definition != null && definition.IsDriveable);
        public bool IsTowMode => definitionSO == null && definition != null && definition.IsTowMode;
        public bool IsTowing => _towTarget != null;
        public bool IsBoarded => _boarded;
        public bool HasFunctionModule => _modules != null && _modules.Length > 0;
        public int SeatCount => _seats.Count;
        public int ActiveSeatIndex => _activeSeatIndex;
        public bool HasCargoSpace => _logHauler != null ? CargoCount < CargoCapacity : _cargo.Count < CargoCapacity;
        public bool HasCargo => CargoCount > 0;
        public bool IsTreeFell => (definitionSO != null && definitionSO.functionType == VehicleFunctionType.HarvesterFell)
                                  || (definition != null && definition.Role == VehicleRole.TreeFell);

        public string InteractionPrompt
        {
            get
            {
                if (IsDriveable)
                {
                    // Boarded help belongs on VehicleHudOverlay only — never center PromptContainer.
                    if (_boarded)
                    {
                        return string.Empty;
                    }

                    if (!HasFunctionModule && _cargo.Count > 0)
                    {
                        return $"[E] Betreten  ·  {DisplayName}  |  [F] Stamm nehmen  ·  {_cargo.Count}/{CargoCapacity}";
                    }

                    if (_fuel != null && _fuel.IsEmpty)
                    {
                        return $"[E] Betreten  ·  {DisplayName}  ·  Tank leer";
                    }

                    return $"[E] Betreten  ·  {DisplayName}";
                }

                if (IsTowing)
                {
                    if (_cargo.Count > 0)
                    {
                        return $"[E] Release  ·  Cart  |  [F] Take log  ·  {_cargo.Count}/{CargoCapacity}";
                    }

                    return "[E] Release  ·  Cart";
                }

                if (_cargo.Count > 0)
                {
                    return $"[E] Pull  ·  Cart  |  [F] Take log  ·  {_cargo.Count}/{CargoCapacity}";
                }

                return "[E] Pull  ·  Cart";
            }
        }

        private string DisplayName => definitionSO != null
            ? definitionSO.GetDisplayName(true)
            : (definition != null ? definition.DisplayName : "Vehicle");

        public event Action<VehicleWorkState, VehicleWorkState> OnStateChanged;
        public event Action<int> OnCargoChanged;
        public event Action<bool> OnBoardedChanged;

        private void Awake()
        {
            ResolveVehicleComponents();
            EnsurePhysicsSetup();
            EnsureCargoAnchor();
            EnsureSeat();
            EnsureArticulationRig();
        }

        private void OnEnable()
        {
            ResolveVehicleComponents();
            if (IsPlayerDriven)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }
            else
            {
                SetState(initialState, force: true);
            }
        }

        public void ResolveVehicleComponents()
        {
            _upgrades = GetComponent<VehicleUpgradeComponent>();
            _fuel = GetComponent<VehicleFuelComponent>();
            _animator = GetComponent<VehicleAnimatorController>();
            _cameraRig = GetComponent<VehicleCameraRig>();
            _modules = GetComponents<IVehicleFunctionModule>();
            _skycrane = GetComponent<SkycraneFlightModule>();
            _skidder = GetComponent<SkidderWinchModule>();
            _logHauler = GetComponent<LogHaulerModule>();
            _tanker = GetComponent<TankerRefuelModule>();

            // Bed cargo (baked Tripo logs / chips) must track real fill — ensure the driver exists
            // even on prefabs built before VehicleCargoBedVisual shipped.
            if (GetComponent<VehicleCargoBedVisual>() == null)
            {
                gameObject.AddComponent<VehicleCargoBedVisual>();
            }

            if (definitionSO == null && _upgrades != null)
            {
                definitionSO = _upgrades.Definition;
            }

            if (definitionSO == null && _fuel != null)
            {
                definitionSO = _fuel.Definition;
            }

            if (_cameraRig == null && IsDriveable)
            {
                _cameraRig = gameObject.AddComponent<VehicleCameraRig>();
                if (definitionSO != null)
                {
                    _cameraRig.Initialize(definitionSO);
                }
            }

            if (_skycrane != null)
            {
                _skycrane.ExternallyTicked = true;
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
            if (definition == null && definitionSO == null)
            {
                return;
            }

            if (_skycrane != null && _skycrane.HandlesOwnMovement)
            {
                _skycrane.ExternallyTicked = true;
                if (_boarded)
                {
                    HandleBoardedVehicleInput();
                }

                _skycrane.TickFlight(Time.deltaTime);
                return;
            }

            if (_boarded && IsDriveable)
            {
                HandleBoardedVehicleInput();
                DriveTick();
                if (IsTreeFell && !HasFunctionModule)
                {
                    FellTick();
                }

                return;
            }

            // Parked / unoccupied driveables still settle onto terrain and roll downhill.
            if (IsDriveable)
            {
                _animator?.ClearSteerInput();
                ParkedPhysicsTick();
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
            if ((!IsPlayerDriven && !IsDriveable) || _cargo.Count == 0)
            {
                return;
            }

            // Dump legacy cart cargo while towing or while driving through the sell pad.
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
            ResolveVehicleComponents();
            if (IsPlayerDriven && isActiveAndEnabled)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }

            EnsurePhysicsSetup();
            EnsureCargoAnchor();
            EnsureSeat();
        }

        public void SetDefinitionSO(VehicleDefinitionSO vehicleDefinitionSO)
        {
            definitionSO = vehicleDefinitionSO;
            _driveAxisReady = false;
            ResolveVehicleComponents();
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
            if (carry != null && carry.IsCarrying && carry.HeldItem is LogPiece && CanAcceptLogFrom(carry))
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
            if (carry == null || !carry.IsCarrying || !(carry.HeldItem is LogPiece log) || !CanAcceptLogFrom(carry))
            {
                return false;
            }

            carry.DropHeldItem(false);
            if (log == null || log.IsSold || log.IsHeld)
            {
                return false;
            }

            if (_logHauler != null)
            {
                if (_logHauler.TryLoadLog(log))
                {
                    PlayCue(loadCue);
                    return true;
                }

                return false;
            }

            AdoptLog(log);
            PlayCue(loadCue);
            return true;
        }

        public bool TryUnloadToCarrier(PlayerCarryController carry)
        {
            if (carry == null || carry.IsCarrying || _cargo.Count == 0)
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
            if (carry == null || !carry.IsCarrying || !(carry.HeldItem is LogPiece))
            {
                return false;
            }

            if (HasFunctionModule && _logHauler == null)
            {
                return false;
            }

            return (IsPlayerDriven || IsDriveable) && HasCargoSpace;
        }

        public bool Board(GameObject interactor)
        {
            if (_boarded || !IsDriveable || interactor == null)
            {
                return false;
            }

            TryEnterVehicle(interactor);
            return _boarded;
        }

        public void Disembark(bool force = false) => ExitVehicle(force);

        public void SetTestDriveInput(Vector2 moveAxis)
        {
            _useTestDriveInput = true;
            _testDriveInput = moveAxis;
        }

        public void ClearTestDriveInput()
        {
            _useTestDriveInput = false;
            _testDriveInput = Vector2.zero;
        }

        public bool SwitchSeat(int index)
        {
            if (!_boarded || _driverRoot == null || index < 0 || index >= _seats.Count)
            {
                return false;
            }

            Transform seat = _seats[index];
            if (seat == null)
            {
                return false;
            }

            _activeSeatIndex = index;
            seatPoint = seat;
            ApplySeatFacing();
            float cameraLocalY = ResolveCameraPivotLocalY(_driverRoot);
            _driverRoot.SetParent(seat, false);
            _driverRoot.localPosition = new Vector3(0f, -cameraLocalY, 0f);
            _driverRoot.localRotation = Quaternion.identity;
            _driverRoot.localScale = _driverLocalScale;
            _driverController?.SetLookPitch(0f);
            return true;
        }

        private void TryEnterVehicle(GameObject interactor)
        {
            if (_boarded || interactor == null)
            {
                return;
            }

            ResolveVehicleComponents();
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
            _planarVelXZ = Vector3.zero;
            _steerAngleNorm = 0f;
            _driveGear = 0;
            _brakeHoldTimer = 0f;
            _isBraking = false;
            _isHandbraking = false;
            _activeSeatIndex = 0;
            ResetArticulationPose();

            // Always re-resolve nose + seat yaw — prefab-wired seatPoint used to skip ApplySeatFacing.
            EnsureSeat();
            EnsureDriveAxis(force: true);
            EnsureArticulationRig();
            ApplySeatFacing();
            if (_driverCc != null)
            {
                _driverCc.enabled = false;
            }

            controller?.SetMotorSuppressed(true);
            controller?.SetBoardedLook(true);
            controller?.SetExternalCameraLook(ControlsCamera);
            HideBoardedPlayerVisuals(root);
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
            for (int i = 0; i < _modules.Length; i++)
            {
                _modules[i]?.OnBoarded();
            }

            OnBoardedChanged?.Invoke(true);
        }

        private void ExitVehicle(bool force)
        {
            if (!_boarded && !force)
            {
                return;
            }

            for (int i = 0; i < _modules.Length; i++)
            {
                _modules[i]?.OnExited();
            }

            _animator?.ClearSteerInput();
            ClearTestDriveInput();
            RestoreBoardedPlayerVisuals();

            Transform root = _driverRoot;
            FirstPersonController controller = _driverController;
            CharacterController cc = _driverCc;

            if (root != null)
            {
                // worldPositionStays=true would bake seat lossyScale into localScale — restore cached scale.
                root.SetParent(_driverOriginalParent, true);
                root.localScale = _driverLocalScale;
                Vector3 exitPos = ResolveExitWorldPosition();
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

            controller?.SetExternalCameraLook(false);
            controller?.SetBoardedLook(false);
            controller?.SetMotorSuppressed(false);

            if (ReferenceEquals(_activeDriver, this))
            {
                _activeDriver = null;
            }

            _boarded = false;
            _driveSpeed = 0f;
            _planarVelXZ = Vector3.zero;
            _steerAngleNorm = 0f;
            _driveGear = 0;
            _brakeHoldTimer = 0f;
            _isBraking = false;
            _isHandbraking = false;
            _activeSeatIndex = 0;
            ResetArticulationPose();
            _driverController = null;
            _driverRoot = null;
            _driverOriginalParent = null;
            _driverLocalScale = Vector3.one;
            _driverCc = null;
            OnBoardedChanged?.Invoke(false);
        }

        private void HideBoardedPlayerVisuals(Transform playerRoot)
        {
            RestoreBoardedPlayerVisuals();
            if (playerRoot == null)
            {
                return;
            }

            PlayerAvatar avatar = playerRoot.GetComponentInChildren<PlayerAvatar>(true);
            if (avatar != null)
            {
                Renderer[] avatarRenderers = avatar.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < avatarRenderers.Length; i++)
                {
                    Renderer r = avatarRenderers[i];
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        _hiddenBoardedRenderers.Add(r);
                    }
                }
            }

            FirstPersonToolRig toolRig = playerRoot.GetComponentInChildren<FirstPersonToolRig>(true);
            if (toolRig != null)
            {
                Renderer[] toolRenderers = toolRig.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < toolRenderers.Length; i++)
                {
                    Renderer r = toolRenderers[i];
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        _hiddenBoardedRenderers.Add(r);
                    }
                }
            }
        }

        private void RestoreBoardedPlayerVisuals()
        {
            for (int i = 0; i < _hiddenBoardedRenderers.Count; i++)
            {
                if (_hiddenBoardedRenderers[i] != null)
                {
                    _hiddenBoardedRenderers[i].enabled = true;
                }
            }

            _hiddenBoardedRenderers.Clear();
        }

        private Vector3 ResolveExitWorldPosition()
        {
            Transform exitL = transform.Find("ExitPoint_L");
            if (exitL != null)
            {
                Vector3 candidate = exitL.position;
                if (!Physics.CheckSphere(candidate + Vector3.up * 0.9f, 0.38f, ~0, QueryTriggerInteraction.Ignore))
                {
                    return candidate;
                }
            }

            Transform exitR = transform.Find("ExitPoint_R");
            if (exitR != null)
            {
                return exitR.position;
            }

            return exitL != null ? exitL.position : transform.TransformPoint(exitOffset);
        }

        private void HandleBoardedVehicleInput()
        {
            bool inputLocked = !_useTestDriveInput && _driverController != null && _driverController.IsInputLocked;
            if (inputLocked)
            {
                return;
            }

            if (_seats.Count > 1)
            {
                for (int i = 0; i < _seats.Count && i < 3; i++)
                {
                    if (GameInput.GetKeyDown(KeyCode.Alpha1 + i))
                    {
                        SwitchSeat(i);
                        break;
                    }
                }
            }

            if (GameInput.GetKeyDown(KeyCode.G) || GameInput.GetMouseButtonDown(0))
            {
                for (int i = 0; i < _modules.Length; i++)
                {
                    _modules[i]?.TryPrimaryAction();
                }
            }

            if (GameInput.GetKeyDown(KeyCode.F))
            {
                for (int i = 0; i < _modules.Length; i++)
                {
                    _modules[i]?.TryUnloadAction();
                }
            }

            if (GameInput.GetKeyDown(KeyCode.T) && _tanker != null)
            {
                _tanker.TryTransferCargoToDrive();
            }

            if (GameInput.GetKeyDown(KeyCode.R) && _fuel != null && _fuel.IsEmpty
                && FuelStationPad.FindNearest(transform.position, 6f) == null)
            {
                _fuel.TryEmergencyTow(FindFirstObjectByType<EconomyManager>());
            }
        }

        public VehicleHandlingProfile ResolveHandlingProfile()
        {
            if (definitionSO != null)
            {
                return definitionSO.GetEffectiveHandlingProfile();
            }

            if (definition != null)
            {
                return VehicleDefinitionSO.GetPresetHandlingProfile(definition.VehicleId);
            }

            return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.MediumTruck);
        }

        private void DriveTick()
        {
            EnsureDriveAxis();

            bool inputLocked = !_useTestDriveInput && _driverController != null && _driverController.IsInputLocked;
            Vector2 move = _useTestDriveInput ? _testDriveInput : (inputLocked ? Vector2.zero : GameInput.MoveAxis);
            float throttle = Mathf.Clamp(move.y, -1f, 1f);
            float steer = Mathf.Clamp(move.x, -1f, 1f);
            bool handbrake = !_useTestDriveInput && !inputLocked && GameInput.GetKey(KeyCode.Space);

            VehicleHandlingProfile profile = ResolveHandlingProfile();

            float baseMaxSpeed = _upgrades != null && _upgrades.Definition != null
                ? _upgrades.MaxSpeedMps
                : (definitionSO != null ? definitionSO.MaxSpeedMps : (definition != null ? definition.MoveSpeed : 8f));
            float activeAccel = _upgrades != null && _upgrades.Definition != null
                ? _upgrades.AccelerationMps2
                : (definitionSO != null ? definitionSO.accelerationMps2 : acceleration);
            float activeBrake = definitionSO != null ? definitionSO.brakeDecelMps2 : brakeDeceleration;
            float activeCoast = definitionSO != null ? definitionSO.coastDecelMps2 : coastDeceleration;
            float activeTurn = definitionSO != null ? definitionSO.turnSpeedDegPerSec : turnSpeedDegrees;
            float activeRevFrac = profile.reverseSpeedFraction > 0.05f ? profile.reverseSpeedFraction : reverseSpeedFraction;

            float surfaceSpeedMult = _upgrades != null && _upgrades.Definition != null
                ? _upgrades.SampleEffectiveSurfaceMultiplier(transform.position)
                : WorldTerrainQuery.GetSurfaceSpeedMultiplier(transform.position, true);
            float fuelMult = _fuel != null ? _fuel.SpeedLimitMultiplier : 1f;
            float cargoMult = _logHauler != null
                ? _logHauler.LoadedSpeedMultiplier
                : (_skidder != null ? _skidder.DragSpeedMultiplier : (_cargo.Count > 0 ? loadedMoveSpeedMultiplier : 1f));
            float maxSpeed = Mathf.Max(0.4f, baseMaxSpeed * cargoMult * surfaceSpeedMult * fuelMult);
            _lastEffectiveMaxSpeed = maxSpeed;
            float reverseMax = maxSpeed * activeRevFrac;
            float dt = Time.deltaTime;

            SampleGround(transform.position, out _grounded, out _groundNormal, out _);

            Vector3 fwdFlat = DriveForwardFlat();
            Vector3 rightFlat = Vector3.Cross(Vector3.up, fwdFlat).normalized;
            float forwardSpeed = Vector3.Dot(_planarVelXZ, fwdFlat);
            float lateralSpeed = Vector3.Dot(_planarVelXZ, rightFlat);

            // Steering wheel / front wheel smoothing + automatic self-centering
            if (Mathf.Abs(steer) > 0.01f)
            {
                _steerAngleNorm = Mathf.MoveTowards(_steerAngleNorm, steer, profile.steerResponseRate * dt);
            }
            else
            {
                _steerAngleNorm = Mathf.MoveTowards(_steerAngleNorm, 0f, profile.steerReturnRate * dt);
            }

            _animator?.SetSteerInput(_steerAngleNorm);

            // Longitudinal throttle, brake-hold->reverse state machine & Space handbrake
            _isHandbraking = handbrake;
            _isBraking = false;
            float speedRatio = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / Mathf.Max(0.5f, maxSpeed));
            float torqueMult = Mathf.Lerp(profile.lowSpeedTorqueBoost, 0.78f, speedRatio * speedRatio);

            if (handbrake)
            {
                _isBraking = Mathf.Abs(forwardSpeed) > 0.15f;
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, (activeBrake * 1.9f + profile.handbrakeDrag) * dt);
                _brakeHoldTimer = 0f;
            }
            else if (throttle > 0.01f)
            {
                if (forwardSpeed < -0.25f)
                {
                    _isBraking = true;
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, activeBrake * 1.15f * dt);
                }
                else
                {
                    _driveGear = 1;
                    _brakeHoldTimer = 0f;
                    float target = maxSpeed * throttle;
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, target, activeAccel * torqueMult * dt);
                }
            }
            else if (throttle < -0.01f)
            {
                if (forwardSpeed > 0.35f)
                {
                    _isBraking = true;
                    _driveGear = 1;
                    _brakeHoldTimer = 0.16f;
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, activeBrake * dt);
                }
                else if (_brakeHoldTimer > 0f && _driveGear >= 0)
                {
                    _isBraking = true;
                    forwardSpeed = 0f;
                    _brakeHoldTimer -= dt;
                    if (_brakeHoldTimer <= 0f)
                    {
                        _driveGear = -1;
                    }
                }
                else
                {
                    _driveGear = -1;
                    float target = -reverseMax * Mathf.Abs(throttle);
                    forwardSpeed = Mathf.MoveTowards(forwardSpeed, target, activeAccel * 0.72f * torqueMult * dt);
                }
            }
            else
            {
                _brakeHoldTimer = 0f;
                float cargoDrag = 1f + (HasCargo ? 0.25f : 0f);
                forwardSpeed = Mathf.MoveTowards(forwardSpeed, 0f, activeCoast * cargoDrag * dt);
                if (Mathf.Abs(forwardSpeed) < 0.08f)
                {
                    _driveGear = 0;
                }
            }

            // Slope gravity & hill-climbing torque reserve
            Vector3 fwdOnGround = DriveForwardOnGround();
            if (_grounded)
            {
                Vector3 slopeAccel = Vector3.ProjectOnPlane(Physics.gravity, _groundNormal);
                float slopeAlongNose = Vector3.Dot(slopeAccel, fwdOnGround);
                bool parkedOnMildSlope = handbrake && Mathf.Abs(forwardSpeed) < 0.2f && Mathf.Abs(slopeAlongNose) < 4.2f;
                if (!parkedOnMildSlope)
                {
                    float gravFactor = Mathf.Abs(throttle) > 0.1f ? 0.65f : 1.0f;
                    forwardSpeed += slopeAlongNose * gravFactor * dt;

                    if (Mathf.Abs(throttle) > 0.1f)
                    {
                        float desiredDir = throttle > 0f ? 1f : -1f;
                        if (slopeAlongNose * desiredDir < -0.25f)
                        {
                            float uphillSeverity = Mathf.Clamp01((-slopeAlongNose * desiredDir) / 4.5f);
                            forwardSpeed += desiredDir * profile.hillClimbTorque * Mathf.Abs(throttle) * uphillSeverity * dt;
                        }
                    }
                }
            }

            // Speed-sensitive steering (crawl/reverse steering always works, tracked crawlers can pivot)
            float absSpeed = Mathf.Abs(forwardSpeed);
            float steerAuthority;
            if (profile.handlingClass == VehicleHandlingClass.TrackedCrawler)
            {
                bool activeInput = absSpeed > 0.02f || Mathf.Abs(throttle) > 0.01f || Mathf.Abs(steer) > 0.01f;
                steerAuthority = activeInput
                    ? Mathf.Lerp(profile.crawlSteerFactor, 1f, Mathf.Clamp01(absSpeed / Mathf.Max(0.5f, maxSpeed * 0.25f)))
                    : 0f;
            }
            else if (absSpeed >= 0.08f || Mathf.Abs(throttle) > 0.01f)
            {
                steerAuthority = Mathf.Lerp(
                    profile.crawlSteerFactor,
                    1f,
                    Mathf.InverseLerp(0.08f, Mathf.Max(0.45f, maxSpeed * 0.28f), absSpeed));
            }
            else
            {
                steerAuthority = 0f;
            }

            // High-speed steer taper uses inspector minSteerSpeed / fraction as the cruise reference.
            float cruiseRef = Mathf.Max(0.5f, Mathf.Max(minSteerSpeed, maxSpeed * minSteerSpeedFraction));
            float cruiseScale = Mathf.Lerp(1f, profile.highSpeedSteerScale, Mathf.Clamp01(absSpeed / cruiseRef));
            float steerMoveSign = absSpeed > 0.18f
                ? (forwardSpeed >= 0f ? 1f : -1f)
                : (_driveGear < 0 ? -1f : 1f);

            if (steerAuthority > 0.001f && Mathf.Abs(_steerAngleNorm) > 0.005f)
            {
                float yawDelta = _steerAngleNorm * steerMoveSign * activeTurn * steerAuthority * cruiseScale * dt;
                ApplySteerYaw(yawDelta);
            }

            UpdateArticulationVisual();

            // Recompute ground-projected axes after steering & damp lateral slip
            fwdFlat = DriveForwardFlat();
            rightFlat = Vector3.Cross(Vector3.up, fwdFlat).normalized;
            fwdOnGround = DriveForwardOnGround();
            Vector3 rightOnGround = Vector3.ProjectOnPlane(rightFlat, _groundNormal);
            if (rightOnGround.sqrMagnitude < 0.0001f)
            {
                rightOnGround = rightFlat;
            }
            else
            {
                rightOnGround.Normalize();
            }

            float stability = _upgrades != null ? _upgrades.SuspensionStability : 0f;
            float surfaceGrip = Mathf.Lerp(profile.offroadLateralGrip, profile.lateralGrip, Mathf.InverseLerp(0.45f, 1f, surfaceSpeedMult));
            float effectiveGrip = surfaceGrip * (1f + stability * 0.5f) * (handbrake ? 0.52f : 1f);
            lateralSpeed *= Mathf.Exp(-effectiveGrip * dt);
            if (Mathf.Abs(lateralSpeed) < 0.01f)
            {
                lateralSpeed = 0f;
            }

            _driveSpeed = forwardSpeed;
            _planarVelXZ = fwdFlat * forwardSpeed + rightFlat * lateralSpeed;
            Vector3 moveVelocity = fwdOnGround * forwardSpeed + rightOnGround * lateralSpeed;

            Vector3 next = transform.position;
            if (moveVelocity.sqrMagnitude > 0.00001f)
            {
                next += moveVelocity * dt;
            }

            if (DeforestTheForest.World.WorldTerrainQuery.IsDeepWaterBlockedWithHint(next))
            {
                Vector3 bankPush = DeforestTheForest.World.WorldTerrainQuery.GetBankPushDirection(next);
                Vector3 pushed = transform.position + bankPush * (Mathf.Max(1.5f, absSpeed) * dt);
                next = DeforestTheForest.World.WorldTerrainQuery.IsDeepWaterBlocked(pushed) ? transform.position : pushed;
                _driveSpeed = 0f;
                _planarVelXZ = Vector3.zero;
                moveVelocity = Vector3.zero;
            }

            ResolveStandingTrunkBlock(transform.position, ref next, ref moveVelocity, ref _driveSpeed, ref _planarVelXZ);

            float alignMult = profile.antiRollStiffness * (1f + stability * 0.35f);
            ApplyGroundPose(ref next, dt, align: true, alignMultiplier: alignMult);
            transform.position = next;
            _worldVelocity = moveVelocity;
            RefreshCargoLayout();
        }

        private void ParkedPhysicsTick()
        {
            float dt = Time.deltaTime;
            SampleGround(transform.position, out _grounded, out _groundNormal, out _);

            if (!_grounded)
            {
                _worldVelocity += Physics.gravity * dt;
                Vector3 fallPos = transform.position + _worldVelocity * dt;
                transform.position = fallPos;
                return;
            }

            // Stick to surface, then accelerate downhill when the grade is steep enough.
            Vector3 slopeAccel = Vector3.ProjectOnPlane(Physics.gravity, _groundNormal);
            float grade = slopeAccel.magnitude / Mathf.Max(0.01f, Physics.gravity.magnitude);
            _worldVelocity = Vector3.ProjectOnPlane(_worldVelocity, _groundNormal);

            if (grade >= slopeRollThreshold)
            {
                _worldVelocity += slopeAccel * dt;
            }

            float friction = slopeFriction * (1f + (HasCargo ? 0.35f : 0f));
            _worldVelocity = Vector3.MoveTowards(_worldVelocity, Vector3.zero, friction * dt);
            if (_worldVelocity.sqrMagnitude < 0.0004f)
            {
                _worldVelocity = Vector3.zero;
            }

            // Keep signed drive cache in sync so re-entering mid-roll feels continuous.
            Vector3 nose = DriveForwardOnGround();
            _driveSpeed = Vector3.Dot(_worldVelocity, nose);
            _planarVelXZ = new Vector3(_worldVelocity.x, 0f, _worldVelocity.z);

            Vector3 next = transform.position + _worldVelocity * dt;
            if (DeforestTheForest.World.WorldTerrainQuery.IsDeepWaterBlocked(next))
            {
                _worldVelocity = Vector3.zero;
                _planarVelXZ = Vector3.zero;
                _driveSpeed = 0f;
                next = transform.position;
            }

            Vector3 parkedMove = _worldVelocity;
            ResolveStandingTrunkBlock(transform.position, ref next, ref parkedMove, ref _driveSpeed, ref _planarVelXZ);
            _worldVelocity = parkedMove;

            ApplyGroundPose(ref next, dt, align: true);
            transform.position = next;
            RefreshCargoLayout();
        }

        /// <summary>
        /// Kinematic drive teleports past Unity contacts — stop against standing Madajo trunk capsules only
        /// (Tree layer / <see cref="ChopableTree"/> Standing). Felled logs, bucked trunks and stumps do not block.
        /// </summary>
        private void ResolveStandingTrunkBlock(
            Vector3 from,
            ref Vector3 next,
            ref Vector3 moveVelocity,
            ref float driveSpeed,
            ref Vector3 planarVelXZ)
        {
            Vector3 delta = next - from;
            float dist = delta.magnitude;
            if (dist < 0.0005f)
            {
                return;
            }

            float enableRadius = Mathf.Max(6f, dist + 5f);
            ForestZoneStreamer.Instance?.EnsurePhysicsNear(from, enableRadius);
            _trunkPhysicsRefreshTimer -= Time.deltaTime;
            if (_trunkPhysicsRefreshTimer <= 0f)
            {
                _trunkPhysicsRefreshTimer = 0.2f;
                EnableNearbyChopableTrunkPhysics(from, enableRadius);
                Physics.SyncTransforms();
            }

            GetDriveBodyCapsule(from, out Vector3 p1, out Vector3 p2, out float radius);
            Vector3 dir = delta / dist;
            int mask = ResolveTreeLayerMask();

            // Already overlapping a standing trunk (cast from inside returns nothing).
            int overlapCount = Physics.OverlapCapsuleNonAlloc(p1, p2, radius, _fellHits, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overlapCount; i++)
            {
                if (!IsStandingTrunkCollider(_fellHits[i]))
                {
                    continue;
                }

                next = from;
                ZeroVelocityIntoHit((from - _fellHits[i].bounds.center).normalized, ref moveVelocity, ref driveSpeed, ref planarVelXZ);
                return;
            }

            int hitCount = Physics.CapsuleCastNonAlloc(p1, p2, radius, dir, _trunkCastHits, dist + 0.12f, mask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Vector3 bestNormal = -dir;
            bool blocked = false;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _trunkCastHits[i];
                if (!IsStandingTrunkCollider(hit.collider) || hit.distance >= best)
                {
                    continue;
                }

                best = hit.distance;
                bestNormal = hit.normal;
                blocked = true;
            }

            if (!blocked)
            {
                return;
            }

            float stop = Mathf.Max(0f, best - 0.22f);
            next = from + dir * stop;
            ZeroVelocityIntoHit(bestNormal, ref moveVelocity, ref driveSpeed, ref planarVelXZ);
        }

        private static void EnableNearbyChopableTrunkPhysics(Vector3 worldPos, float radius)
        {
            ChopableTree[] trees = UnityEngine.Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
            float sqr = radius * radius;
            for (int i = 0; i < trees.Length; i++)
            {
                ChopableTree tree = trees[i];
                if (tree == null || tree.CurrentState != ChopableTree.TreeState.Standing)
                {
                    continue;
                }

                Vector3 delta = tree.transform.position - worldPos;
                delta.y = 0f;
                if (delta.sqrMagnitude > sqr)
                {
                    continue;
                }

                tree.SetPhysicsEnabled(true);
            }
        }

        private void GetDriveBodyCapsule(Vector3 at, out Vector3 p1, out Vector3 p2, out float radius)
        {
            BoxCollider solid = null;
            BoxCollider[] boxes = GetComponents<BoxCollider>();
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null && boxes[i].enabled && !boxes[i].isTrigger)
                {
                    solid = boxes[i];
                    break;
                }
            }

            if (solid != null)
            {
                Vector3 worldCenter = at + (transform.TransformPoint(solid.center) - transform.position);
                Vector3 lossy = transform.lossyScale;
                float sx = Mathf.Abs(solid.size.x * lossy.x);
                float sy = Mathf.Abs(solid.size.y * lossy.y);
                float sz = Mathf.Abs(solid.size.z * lossy.z);
                radius = Mathf.Clamp(Mathf.Min(sx, sz) * 0.48f, 0.55f, 1.85f);
                float half = Mathf.Max(0.2f, sy * 0.5f - radius);
                p1 = worldCenter - Vector3.up * half;
                p2 = worldCenter + Vector3.up * half;
                return;
            }

            radius = 0.95f;
            p1 = at + Vector3.up * 0.55f;
            p2 = at + Vector3.up * 1.85f;
        }

        private static int ResolveTreeLayerMask()
        {
            if (_treeLayerMask == int.MinValue)
            {
                int tree = LayerMask.NameToLayer("Tree");
                _treeLayerMask = tree >= 0 ? (1 << tree) : ~0;
            }

            return _treeLayerMask;
        }

        private static bool IsStandingTrunkCollider(Collider col)
        {
            if (col == null || col.isTrigger)
            {
                return false;
            }

            ChopableTree tree = col.GetComponentInParent<ChopableTree>();
            if (tree == null || tree.CurrentState != ChopableTree.TreeState.Standing)
            {
                return false;
            }

            // Stumps stay under the ChopableTree but should not block driving.
            Transform t = col.transform;
            while (t != null && t != tree.transform)
            {
                if (string.Equals(t.name, "Stump", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                t = t.parent;
            }

            return true;
        }

        private static void ZeroVelocityIntoHit(
            Vector3 hitNormal,
            ref Vector3 moveVelocity,
            ref float driveSpeed,
            ref Vector3 planarVelXZ)
        {
            Vector3 n = hitNormal;
            n.y = 0f;
            if (n.sqrMagnitude < 0.0001f)
            {
                moveVelocity = Vector3.zero;
                planarVelXZ = Vector3.zero;
                driveSpeed = 0f;
                return;
            }

            n.Normalize();
            float into = Vector3.Dot(moveVelocity, -n);
            if (into > 0f)
            {
                moveVelocity += n * into;
            }

            planarVelXZ = new Vector3(moveVelocity.x, 0f, moveVelocity.z);
            Vector3 flatN = n;
            float planarInto = Vector3.Dot(planarVelXZ, -flatN);
            if (planarInto > 0f)
            {
                planarVelXZ += flatN * planarInto;
            }

            driveSpeed = Vector3.Dot(planarVelXZ, flatN) > 0.01f
                ? 0f
                : Vector3.Dot(planarVelXZ, planarVelXZ) > 0.0001f
                    ? Mathf.Sign(driveSpeed) * planarVelXZ.magnitude
                    : 0f;
            if (Mathf.Abs(driveSpeed) < 0.05f)
            {
                driveSpeed = 0f;
                planarVelXZ = Vector3.zero;
                moveVelocity = new Vector3(0f, moveVelocity.y, 0f);
            }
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

        /// <summary>Nose direction projected onto the current ground plane (drives up/down hills).</summary>
        public Vector3 DriveForwardOnGround()
        {
            EnsureDriveAxis();
            Vector3 nose = transform.forward * _driveForwardSign;
            Vector3 projected = Vector3.ProjectOnPlane(nose, _groundNormal);
            if (projected.sqrMagnitude < 0.0001f)
            {
                projected = DriveForwardFlat();
            }

            return projected.normalized;
        }

        private void ApplyGroundPose(ref Vector3 position, float dt, bool align, float alignMultiplier = 1f)
        {
            SampleGround(position, out _grounded, out _groundNormal, out Vector3 groundPoint);
            if (!_grounded)
            {
                return;
            }

            position.y = groundPoint.y + groundOffset;
            if (!align)
            {
                return;
            }

            Vector3 nose = Vector3.ProjectOnPlane(transform.forward * _driveForwardSign, _groundNormal);
            if (nose.sqrMagnitude < 0.0001f)
            {
                nose = Vector3.ProjectOnPlane(DriveForwardFlat(), _groundNormal);
            }

            if (nose.sqrMagnitude < 0.0001f)
            {
                return;
            }

            // LookRotation wants chassis forward; undo drive-sign so transform.forward stays consistent.
            Vector3 chassisForward = nose.normalized * _driveForwardSign;
            Quaternion target = Quaternion.LookRotation(chassisForward, _groundNormal);
            float alignRate = groundAlignSpeed * Mathf.Max(0.4f, alignMultiplier);
            float t = 1f - Mathf.Exp(-alignRate * Mathf.Max(dt, 0.0001f));
            transform.rotation = Quaternion.Slerp(transform.rotation, target, t);
        }

        private void SampleGround(Vector3 position, out bool grounded, out Vector3 normal, out Vector3 point)
        {
            grounded = false;
            normal = Vector3.up;
            point = position;

            Vector3 probe = position + Vector3.up * groundProbeHeight;
            float maxDist = groundProbeHeight + 5f;
            RaycastHit[] hits = Physics.RaycastAll(probe, Vector3.down, maxDist, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            int best = -1;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null)
                {
                    continue;
                }

                if (col.transform == transform || col.transform.IsChildOf(transform))
                {
                    continue;
                }

                if (hits[i].point.y > bestY)
                {
                    bestY = hits[i].point.y;
                    best = i;
                }
            }

            if (best < 0)
            {
                return;
            }

            grounded = true;
            point = hits[best].point;
            normal = hits[best].normal.sqrMagnitude > 0.001f ? hits[best].normal.normalized : Vector3.up;
        }

        private void SnapToGround(ref Vector3 position)
        {
            SampleGround(position, out bool grounded, out _, out Vector3 point);
            if (grounded)
            {
                position.y = point.y + groundOffset;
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
            _seats.Clear();
            Transform primary = transform.Find("Seat_0")
                                ?? transform.Find("Seat")
                                ?? FindChildNamed(transform, "Seat_0")
                                ?? FindChildNamed(transform, "Seat");
            if (primary != null)
            {
                if (primary.parent != transform)
                {
                    primary.SetParent(transform, true);
                }

                primary.localScale = Vector3.one;
                _seats.Add(primary);
            }

            for (int i = 1; i < 3; i++)
            {
                Transform extra = transform.Find("Seat_" + i) ?? FindChildNamed(transform, "Seat_" + i);
                if (extra != null)
                {
                    if (extra.parent != transform)
                    {
                        extra.SetParent(transform, true);
                    }

                    extra.localScale = Vector3.one;
                    _seats.Add(extra);
                }
            }

            if (_seats.Count == 0)
            {
                if (seatPoint == null)
                {
                    GameObject seat = new GameObject("Seat");
                    seat.transform.SetParent(transform, false);
                    seat.transform.localPosition = new Vector3(0f, 1.70f, 0.35f);
                    seatPoint = seat.transform;
                }

                if (seatPoint.parent != transform)
                {
                    seatPoint.SetParent(transform, true);
                }

                seatPoint.localScale = Vector3.one;
                _seats.Add(seatPoint);
            }
            else
            {
                if (_activeSeatIndex < 0 || _activeSeatIndex >= _seats.Count)
                {
                    _activeSeatIndex = 0;
                }

                seatPoint = _seats[_activeSeatIndex];
            }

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

        private void EnsureDriveAxis(bool force = false)
        {
            if (_driveAxisReady && !force)
            {
                return;
            }

            // Blender fleet: mesh authored nose-at-Z; VehicleVisualFactory yaws visual +180 so nose is +Z
            // and promoted Seat(+Z)/Cargo(-Z) match. Some prefabs lost that yaw (identity override) which
            // made Hood/Bed disagree with Seat/Cargo and flipped W/S vs the chase camera.
            AlignBlenderVisualYawIfNeeded();
            _driveForwardSign = ResolveDriveForwardSign();
            _driveAxisReady = true;
        }

        /// <summary>
        /// If promoted Seat sits on +Z while Hood is still on -Z, the FBX visual lost its yaw-180.
        /// Re-apply it so mesh nose, markers, drive sign, and chase cam all agree (+Z forward).
        /// </summary>
        private void AlignBlenderVisualYawIfNeeded()
        {
            Transform hood = FindPartNamed(transform, "Hood");
            Transform seat = seatPoint != null ? seatPoint : transform.Find("Seat");
            if (hood == null || seat == null)
            {
                return;
            }

            float hoodZ = transform.InverseTransformPoint(hood.position).z;
            float seatZ = transform.InverseTransformPoint(seat.position).z;
            if (!(seatZ > 0.05f && hoodZ < -0.05f))
            {
                return;
            }

            Transform visual = hood;
            while (visual.parent != null && visual.parent != transform)
            {
                visual = visual.parent;
            }

            if (visual.parent != transform || visual == seat || visual == transform)
            {
                return;
            }

            visual.localRotation = Quaternion.Euler(0f, 180f, 0f) * visual.localRotation;
        }

        /// <summary>
        /// Prefer explicit prefab markers (hood/bed, seat back, cargo anchor) over broad prefab-family
        /// assumptions so rebuilt vehicle prefabs can override the default forward axis when needed.
        /// </summary>
        private float ResolveDriveForwardSign()
        {
            // Harvester-class: CargoAnchor is near the boom/head (+Z), not behind the cab.
            // Seat-vs-cargo would flip W/S; resolve from boom/head or Tripo +Z contract instead.
            if (IsHarvesterDriveClass())
            {
                Transform boomNose = FindPartNamed(transform, "HarvesterHead");
                if (boomNose == null)
                {
                    boomNose = FindPartNamed(transform, "CraneBoom");
                }

                if (boomNose == null)
                {
                    boomNose = FindPartNamed(transform, "CraneBase");
                }

                Transform seatHint = seatPoint != null ? seatPoint : transform.Find("Seat");
                if (boomNose != null && seatHint != null)
                {
                    float boomZ = transform.InverseTransformPoint(boomNose.position).z;
                    float seatZ = transform.InverseTransformPoint(seatHint.position).z;
                    if (Mathf.Abs(boomZ - seatZ) > 0.05f)
                    {
                        return boomZ > seatZ ? 1f : -1f;
                    }
                }

                return 1f;
            }

            // Prefer promoted Seat vs CargoAnchor — these survive visual yaw and encode intended nose.
            Transform seat = seatPoint != null ? seatPoint : transform.Find("Seat");
            Transform cargo = cargoAnchor != null ? cargoAnchor : transform.Find("CargoAnchor");
            if (seat != null && cargo != null)
            {
                float seatZ = transform.InverseTransformPoint(seat.position).z;
                float cargoZ = transform.InverseTransformPoint(cargo.position).z;
                if (Mathf.Abs(cargoZ - seatZ) > 0.05f)
                {
                    return cargoZ > seatZ ? -1f : 1f;
                }
            }

            Transform noseHint = FindPartNamed(transform, "Hood");
            if (noseHint == null)
            {
                noseHint = FindPartNamed(transform, "Bumper");
            }

            if (noseHint == null)
            {
                noseHint = FindPartNamed(transform, "Boom");
            }

            if (noseHint == null)
            {
                noseHint = FindPartNamed(transform, "Cab");
            }

            Transform rearHint = FindPartNamed(transform, "Bed");
            if (rearHint == null)
            {
                rearHint = FindPartNamed(transform, "Flatbed");
            }

            if (rearHint == null)
            {
                rearHint = FindPartNamed(transform, "Tailgate");
            }

            if (noseHint != null && rearHint != null
                && !ReferenceEquals(noseHint, rearHint))
            {
                float noseZ = transform.InverseTransformPoint(noseHint.position).z;
                float rearZ = transform.InverseTransformPoint(rearHint.position).z;
                if (Mathf.Abs(noseZ - rearZ) > 0.05f)
                {
                    return noseZ > rearZ ? 1f : -1f;
                }
            }

            // SeatBack sits behind the driver; if it's toward +Z from the cushion, nose is -Z.
            Transform cushion = FindPartNamed(transform, "SeatCushion");
            Transform seatBack = FindPartNamed(transform, "SeatBack");
            if (cushion != null && seatBack != null)
            {
                float cushionZ = transform.InverseTransformPoint(cushion.position).z;
                float backZ = transform.InverseTransformPoint(seatBack.position).z;
                if (Mathf.Abs(backZ - cushionZ) > 0.02f)
                {
                    return backZ > cushionZ ? -1f : 1f;
                }
            }

            return 1f;
        }

        private bool IsHarvesterDriveClass()
        {
            if (definitionSO != null)
            {
                if (definitionSO.functionType == VehicleFunctionType.HarvesterFell)
                {
                    return true;
                }

                string id = definitionSO.vehicleId;
                if (string.Equals(id, "Harvester", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (definition != null)
            {
                string id = definition.VehicleId;
                if (string.Equals(id, "forest_harvester", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(id, "feller_buncher", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(id, "mega_saw_crawler", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(id, "Harvester", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private bool ResolveUsesArticulatedSteering()
        {
            string id = definitionSO != null
                ? definitionSO.vehicleId
                : (definition != null ? definition.VehicleId : null);
            if (string.IsNullOrEmpty(id))
            {
                return definitionSO != null && (
                    definitionSO.functionType == VehicleFunctionType.HarvesterFell
                    || definitionSO.functionType == VehicleFunctionType.ForwarderCrane
                    || definitionSO.functionType == VehicleFunctionType.SkidderWinch);
            }

            switch (id)
            {
                case "Harvester":
                case "Forwarder":
                case "Skidder":
                case "forest_harvester":
                case "feller_buncher":
                case "chainsaw_skidder":
                    return true;
                default:
                    return definitionSO != null && (
                        definitionSO.functionType == VehicleFunctionType.HarvesterFell
                        || definitionSO.functionType == VehicleFunctionType.ForwarderCrane
                        || definitionSO.functionType == VehicleFunctionType.SkidderWinch);
            }
        }

        private void EnsureArticulationRig()
        {
            if (_articulationReady)
            {
                return;
            }

            _articulationReady = true;
            _usesArticulatedSteering = ResolveUsesArticulatedSteering();
            if (!_usesArticulatedSteering)
            {
                return;
            }

            Transform visualRoot = transform.Find("VisualRoot");
            if (visualRoot == null)
            {
                // Nested FBX instance: VisualRoot may sit under the model root child.
                visualRoot = FindPartNamed(transform, "VisualRoot");
            }

            if (visualRoot == null)
            {
                _usesArticulatedSteering = false;
                return;
            }

            _articulationJoint = visualRoot.Find("ArticulationJoint");
            if (_articulationJoint == null)
            {
                var jointGo = new GameObject("ArticulationJoint");
                _articulationJoint = jointGo.transform;
                _articulationJoint.SetParent(visualRoot, false);
            }

            _frontChassis = _articulationJoint.Find("FrontChassis");
            if (_frontChassis == null)
            {
                var frontGo = new GameObject("FrontChassis");
                _frontChassis = frontGo.transform;
                _frontChassis.SetParent(_articulationJoint, false);
            }

            _rearChassis = _articulationJoint.Find("RearChassis");
            if (_rearChassis == null)
            {
                var rearGo = new GameObject("RearChassis");
                _rearChassis = rearGo.transform;
                _rearChassis.SetParent(_articulationJoint, false);
            }

            // Place the hinge between front and rear axle Z averages.
            float frontZ = 0f;
            float rearZ = 0f;
            int frontN = 0;
            int rearN = 0;
            CollectAxleZ(visualRoot, ref frontZ, ref frontN, ref rearZ, ref rearN);
            if (frontN > 0 && rearN > 0)
            {
                float midZ = 0.5f * (frontZ / frontN + rearZ / rearN);
                _articulationLocalPivot = new Vector3(0f, 0f, midZ);
            }
            else
            {
                _articulationLocalPivot = Vector3.zero;
            }

            _articulationJoint.localPosition = _articulationLocalPivot;
            _articulationJoint.localRotation = Quaternion.identity;
            _frontChassis.localPosition = Vector3.zero;
            _rearChassis.localPosition = Vector3.zero;
            _frontChassis.localRotation = Quaternion.identity;
            _rearChassis.localRotation = Quaternion.identity;

            // Reparent rig parts once (skip if already under chassis).
            if (_frontChassis.childCount == 0 && _rearChassis.childCount == 0)
            {
                ReparentArticulationParts(visualRoot);
            }
        }

        private static void CollectAxleZ(Transform visualRoot, ref float frontZ, ref int frontN, ref float rearZ, ref int rearN)
        {
            for (int i = 0; i < visualRoot.childCount; i++)
            {
                Transform child = visualRoot.GetChild(i);
                string n = child.name;
                if (n.StartsWith("WheelPivot_FL", StringComparison.Ordinal)
                    || n.StartsWith("WheelPivot_FR", StringComparison.Ordinal)
                    || n.Equals("Wheel_FL", StringComparison.Ordinal)
                    || n.Equals("Wheel_FR", StringComparison.Ordinal))
                {
                    frontZ += child.localPosition.z;
                    frontN++;
                }
                else if (n.StartsWith("Wheel_RL", StringComparison.Ordinal)
                         || n.StartsWith("Wheel_RR", StringComparison.Ordinal))
                {
                    rearZ += child.localPosition.z;
                    rearN++;
                }
            }
        }

        private void ReparentArticulationParts(Transform visualRoot)
        {
            // Snapshot children — reparenting mutates the list.
            var children = new List<Transform>(visualRoot.childCount);
            for (int i = 0; i < visualRoot.childCount; i++)
            {
                children.Add(visualRoot.GetChild(i));
            }

            for (int i = 0; i < children.Count; i++)
            {
                Transform child = children[i];
                if (child == null || child == _articulationJoint)
                {
                    continue;
                }

                if (IsRearArticulationPart(child.name))
                {
                    child.SetParent(_rearChassis, true);
                }
                else if (IsFrontArticulationPart(child.name))
                {
                    child.SetParent(_frontChassis, true);
                }
            }
        }

        private static bool IsFrontArticulationPart(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            return name.Equals("Body", StringComparison.Ordinal)
                   || name.Equals("Hardware", StringComparison.Ordinal)
                   || name.Equals("SteeringWheel", StringComparison.Ordinal)
                   || name.Equals("BeaconLight", StringComparison.Ordinal)
                   || name.Equals("ExhaustOrigin", StringComparison.Ordinal)
                   || name.StartsWith("WheelPivot_FL", StringComparison.Ordinal)
                   || name.StartsWith("WheelPivot_FR", StringComparison.Ordinal)
                   || name.Equals("Wheel_FL", StringComparison.Ordinal)
                   || name.Equals("Wheel_FR", StringComparison.Ordinal)
                   || name.StartsWith("Crane", StringComparison.Ordinal)
                   || name.StartsWith("Harvester", StringComparison.Ordinal)
                   || name.StartsWith("ClampArm", StringComparison.Ordinal)
                   || name.StartsWith("FeedRoller", StringComparison.Ordinal)
                   || name.StartsWith("Grapple", StringComparison.Ordinal)
                   || name.StartsWith("SawBlade", StringComparison.Ordinal);
        }

        private static bool IsRearArticulationPart(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            return name.StartsWith("Wheel_RL", StringComparison.Ordinal)
                   || name.StartsWith("Wheel_RR", StringComparison.Ordinal)
                   || name.StartsWith("Winch", StringComparison.Ordinal);
        }

        private void ApplySteerYaw(float yawDeltaDegrees)
        {
            if (Mathf.Abs(yawDeltaDegrees) < 0.00001f)
            {
                return;
            }

            EnsureArticulationRig();
            if (_usesArticulatedSteering && _articulationJoint != null)
            {
                // Yaw about the mid-joint so the machine folds instead of spinning as a rigid body.
                Vector3 pivot = _articulationJoint.position;
                transform.RotateAround(pivot, Vector3.up, yawDeltaDegrees);
            }
            else
            {
                transform.Rotate(0f, yawDeltaDegrees, 0f, Space.World);
            }
        }

        private void UpdateArticulationVisual()
        {
            EnsureArticulationRig();
            if (!_usesArticulatedSteering || _frontChassis == null || _rearChassis == null)
            {
                _articulationAngleDeg = 0f;
                return;
            }

            // Fold follows the steering wheel; reverse keeps the same visual fold direction as A/D.
            float target = _steerAngleNorm * maxArticulationDegrees;
            _articulationAngleDeg = Mathf.MoveTowards(
                _articulationAngleDeg,
                target,
                maxArticulationDegrees * 4.5f * Time.deltaTime);

            ApplyArticulationPose(_articulationAngleDeg);
        }

        private void ResetArticulationPose()
        {
            _articulationAngleDeg = 0f;
            if (_frontChassis != null && _rearChassis != null)
            {
                ApplyArticulationPose(0f);
            }
        }

        private void ApplyArticulationPose(float angleDeg)
        {
            if (_frontChassis == null || _rearChassis == null)
            {
                return;
            }

            float half = angleDeg * 0.5f;
            _frontChassis.localRotation = Quaternion.Euler(0f, half, 0f);
            _rearChassis.localRotation = Quaternion.Euler(0f, -half, 0f);
        }

        /// <summary>Like FindChildNamed but also accepts mesh parts (Hood/Bed/Boom/etc.).</summary>
        private static Transform FindPartNamed(Transform root, string exactName)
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

                Transform nested = FindPartNamed(child, exactName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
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
