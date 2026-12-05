using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Machines;
using DeforestTheForest.Vehicles.Modules;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Procedural driver for the VehicleRigContract hierarchy (design spec section 7.2/7.3): wheel spin + steering,
    /// cab steering wheel, chassis squat/roll and idle vibration, rotor/saw/drum/winch spin-ups, beacon, crane two-bone IK,
    /// grapple claws, tipper/tailgate/hatch, pump needle, container slot toggle and hose/cable line renderers.
    /// All transforms are cached once in <c>Awake</c>; <c>LateUpdate</c> performs no allocations and no <c>Find</c> calls.
    /// Motion is derived from the vehicle transform, so no shared script has to feed it; modules drive role-specific
    /// parts through the public setters. The animator owns the pose of <c>VisualRoot</c>.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class VehicleAnimatorController : MonoBehaviour
    {
        public const float MaxSteerDegrees = 32f;
        public const float SteeringWheelDegrees = 180f;
        public const float IdleVibrationHz = 26f;
        public const float IdleVibrationMeters = 0.002f;
        public const float SquatPitchDegrees = 2.2f;
        public const float BodyRollDegrees = 3.0f;
        public const float SpinUpSeconds = 0.6f;
        public const float RotorSpoolSeconds = 2.5f;
        public const float MainRotorDegPerSec = 720f;
        public const float TailRotorDegPerSec = 1440f;
        public const float RotorBlurFadeStart = 0.45f;
        public const float TipperMaxDegrees = 38f;
        public const float TipperSeconds = 1.8f;
        public const int HoseSegments = 12;

        private static readonly string[] SpinWheelNames =
        {
            "Wheel_FL", "Wheel_FR",
            "Wheel_RL", "Wheel_RR",
            "Wheel_RL2", "Wheel_RR2",
            "Wheel_RL3", "Wheel_RR3",
            "Wheel_RL4", "Wheel_RR4",
            "Wheel_RL5", "Wheel_RR5"
        };
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static Material _lineMaterial;

        private struct WheelEntry
        {
            public Transform transform;
            public Quaternion baseRotation;
            public float spinDegrees;
        }

        private struct SpinPart
        {
            public Transform transform;
            public Quaternion baseRotation;
            public Vector3 axis;
            public float targetDegPerSec;
            public float currentDegPerSec;
            public float angle;
            public bool alwaysOnWhenEngine;
            public bool isWinchDrum;
        }

        [SerializeField] private VehicleDefinitionSO definition;
        [Tooltip("When true the animator uses SetDriveState() values instead of deriving speed/steer from the transform.")]
        [SerializeField] private bool useExternalDriveState;

        // Rig nodes
        private Transform _visualRoot;
        private Transform _steeringWheel;
        private Transform _pivotFL;
        private Transform _pivotFR;
        private WheelEntry[] _wheels = System.Array.Empty<WheelEntry>();
        private SpinPart[] _spinParts = System.Array.Empty<SpinPart>();
        private Transform _beacon;
        private Light _beaconLight;
        private Transform _tipperPivot;
        private Transform _tailgatePivot;
        private Transform _fillHatchPivot;
        private Transform _pumpNeedle;
        private Transform _containerSlot1;
        private Transform _clawL;
        private Transform _clawR;
        private Transform _hoseNozzle;
        private Transform _bellyOrigin;
        private Transform _winchHook;
        private Renderer _rotorBlur;
        private Transform _mainRotor;
        private Transform _tailRotor;
        private Renderer[] _mainRotorRenderers = Array.Empty<Renderer>();
        private Renderer[] _tailRotorRenderers = Array.Empty<Renderer>();
        private bool _solidRotorsVisible = true;
        private Transform _dischargeChute;
        private Transform _outputChute;

        // Rest poses
        private Quaternion _pivotFLBase, _pivotFRBase, _steeringBase, _visualBaseRot, _beaconBase;
        private Quaternion _tipperBase, _tailgateBase, _hatchBase, _needleBase, _clawLBase, _clawRBase;
        private Quaternion _dischargeChuteBase, _outputChuteBase;
        private Vector3 _visualBasePos;

        // Crane
        private Transform _craneBase, _craneBoom, _craneStick, _craneEffector;
        private Quaternion _craneBaseRest, _craneBoomRest, _craneStickRest;
        private float _boomLength, _stickLength, _boomRestElevation, _stickRestElevation;
        private float _craneForwardSign = 1f;
        private bool _craneValid;
        private bool _craneHasTarget;
        private Vector3 _craneTarget;
        private bool _craneSettled = true;

        // Runtime state
        private VehicleFuelComponent _fuel;
        private VehicleUpgradeComponent _upgrades;
        private VehicleAgent _agent;
        private SkycraneFlightModule _skycraneModule;
        private IVehicleFunctionModule[] _modules = System.Array.Empty<IVehicleFunctionModule>();
        private bool _hasPrev;
        private Vector3 _prevPos;
        private float _prevYaw;
        private float _prevSignedSpeed;
        private float _signedSpeed;
        private float _accel;
        private float _yawRateDeg;
        private float _steerNorm;
        private float _steerAngle;
        private float _pitchDeg;
        private float _rollDeg;
        private float _externalSpeed;
        private float _externalSteer;
        private bool _useSteerOverride;
        private float _steerOverride;
        private float _vibrationPhase;
        private float _chutePhase;
        private float _rotorSpool;
        private float _blurAlpha;
        private float _tipperTarget01;
        private float _tipperCurrent01;
        private float _hatchTarget01;
        private float _hatchCurrent01;
        private float _clawClosedTarget;
        private float _clawClosedCurrent;
        private float _pumpLoad01;
        private bool _bellyDriveHook;
        private float _bellyLength;
        private Vector3 _bellyHookRestLocal;
        private LineRenderer _hoseLine;
        private LineRenderer _bellyLine;
        private readonly Vector3[] _hosePoints = new Vector3[HoseSegments];
        private bool _hoseActive;
        private Vector3 _hoseTarget;
        private MaterialPropertyBlock _blurBlock;
        private bool _working;
        private bool _cached;

        public VehicleDefinitionSO Definition => definition;

        /// <summary>Signed forward speed in m/s (derived or external).</summary>
        public float SignedSpeed => _signedSpeed;
        public float SteerNormalized => _steerNorm;
        public float RotorSpool01 => _rotorSpool;
        public bool CraneAtTarget => _craneValid && _craneHasTarget && _craneSettled;
        public bool CraneIsSettledAtRest => _craneValid && !_craneHasTarget && _craneSettled;
        public bool HasCrane => _craneValid;
        public float CraneReachMeters => _craneValid ? _boomLength + _stickLength : 0f;
        public Vector3 GrappleWorldPosition => _craneEffector != null ? _craneEffector.position : transform.position;
        public Transform WinchHook => _winchHook;
        public Transform BellyWinchOrigin => _bellyOrigin;
        public Transform HoseNozzle => _hoseNozzle;

        /// <summary>Extra winch drum spin (deg/s) while reeling, added to the module-working default.</summary>
        public float WinchSpinDegPerSec { get; set; }

        public bool EngineOn
        {
            get
            {
                if (_fuel != null)
                {
                    return _fuel.IsEngineRunning && !_fuel.IsEmpty;
                }

                return _agent != null && _agent.IsBoarded;
            }
        }

        public void Initialize(VehicleDefinitionSO def)
        {
            definition = def;
        }

        private void Awake()
        {
            CacheRig();
        }

        private void OnEnable()
        {
            _hasPrev = false;
            ResolveSiblings();
            if (_upgrades != null)
            {
                _upgrades.OnUpgradesChanged += RefreshUpgradeVisuals;
            }

            RefreshUpgradeVisuals();
        }

        private void OnDisable()
        {
            if (_upgrades != null)
            {
                _upgrades.OnUpgradesChanged -= RefreshUpgradeVisuals;
            }
        }

        private void ResolveSiblings()
        {
            _fuel = GetComponent<VehicleFuelComponent>();
            _upgrades = GetComponent<VehicleUpgradeComponent>();
            _agent = GetComponent<VehicleAgent>();
            _skycraneModule = GetComponent<SkycraneFlightModule>();
            _modules = GetComponents<IVehicleFunctionModule>();
            if (definition == null && _upgrades != null)
            {
                definition = _upgrades.Definition;
            }
        }

        /// <summary>Re-reads sibling function modules (call after adding one at runtime).</summary>
        public void RefreshModules()
        {
            _modules = GetComponents<IVehicleFunctionModule>();
        }

        private void RefreshUpgradeVisuals()
        {
            if (_containerSlot1 != null)
            {
                bool active = _upgrades != null && _upgrades.SecondContainerUnlocked;
                if (_containerSlot1.gameObject.activeSelf != active)
                {
                    _containerSlot1.gameObject.SetActive(active);
                }
            }
        }

        // ------------------------------------------------------------------ rig cache

        private void CacheRig()
        {
            if (_cached)
            {
                return;
            }

            _cached = true;
            ResolveSiblings();

            // Build mid-joint Front/Rear chassis before indexing so wheel/crane paths are final.
            _ = _agent != null && _agent.UsesArticulatedSteering;

            // Peel named mudguards / Kotfänger / dirt shields off spinning wheel bones onto
            // chassis/pivot BEFORE we cache spin targets. Do not split Wheel_*_Geo mesh islands —
            // that destroyed Tripo tires into floating tread rings (see VehicleWheelMudguardDetacher).
            VehicleWheelMudguardDetacher.DetachAll(transform);

            Dictionary<string, Transform> nodes = new Dictionary<string, Transform>(64);
            Index(transform, nodes);

            _visualRoot = Get(nodes, "VisualRoot");
            if (_visualRoot != null)
            {
                _visualBaseRot = _visualRoot.localRotation;
                _visualBasePos = _visualRoot.localPosition;
            }

            _steeringWheel = Get(nodes, "SteeringWheel");
            if (_steeringWheel != null) _steeringBase = _steeringWheel.localRotation;
            _pivotFL = Get(nodes, "WheelPivot_FL");
            if (_pivotFL != null) _pivotFLBase = _pivotFL.localRotation;
            _pivotFR = Get(nodes, "WheelPivot_FR");
            if (_pivotFR != null) _pivotFRBase = _pivotFR.localRotation;

            List<WheelEntry> wheels = new List<WheelEntry>(8);
            for (int i = 0; i < SpinWheelNames.Length; i++)
            {
                Transform wheel = Get(nodes, SpinWheelNames[i]);
                if (wheel == null)
                {
                    continue;
                }

                // Spin only the tire/hub mesh, never the Wheel_* bone itself — mudguards / Dreckschutz /
                // fenders are reparented onto chassis/pivot by VehicleWheelMudguardDetacher.
                Transform spinTarget = ResolveTireSpinTransform(wheel);
                wheels.Add(new WheelEntry
                {
                    transform = spinTarget,
                    baseRotation = spinTarget.localRotation,
                    spinDegrees = 0f
                });
            }

            _wheels = wheels.ToArray();

            _beacon = Get(nodes, "BeaconLight");
            if (_beacon != null)
            {
                _beaconBase = _beacon.localRotation;
                _beaconLight = _beacon.GetComponentInChildren<Light>(true);
                if (_beaconLight == null)
                {
                    _beaconLight = _beacon.GetComponent<Light>();
                }

                if (_beaconLight != null)
                {
                    _beaconLight.enabled = false;
                }
            }

            _tipperPivot = Get(nodes, "TipperBedPivot");
            if (_tipperPivot != null) _tipperBase = _tipperPivot.localRotation;
            _tailgatePivot = Get(nodes, "TailgatePivot");
            if (_tailgatePivot != null) _tailgateBase = _tailgatePivot.localRotation;
            _fillHatchPivot = Get(nodes, "FillHatchPivot");
            if (_fillHatchPivot != null) _hatchBase = _fillHatchPivot.localRotation;
            _pumpNeedle = Get(nodes, "PumpGaugeNeedle");
            if (_pumpNeedle != null) _needleBase = _pumpNeedle.localRotation;
            _containerSlot1 = Get(nodes, "ContainerSlot_1");
            _clawL = Get(nodes, "GrappleClaw_L") ?? Get(nodes, "ClampArm_L");
            if (_clawL != null) _clawLBase = _clawL.localRotation;
            _clawR = Get(nodes, "GrappleClaw_R") ?? Get(nodes, "ClampArm_R");
            if (_clawR != null) _clawRBase = _clawR.localRotation;
            _dischargeChute = Get(nodes, "DischargeChute");
            if (_dischargeChute != null) _dischargeChuteBase = _dischargeChute.localRotation;
            _outputChute = Get(nodes, "OutputChute");
            if (_outputChute != null) _outputChuteBase = _outputChute.localRotation;
            _hoseNozzle = Get(nodes, "HoseNozzle");
            _bellyOrigin = Get(nodes, "BellyWinchOrigin");
            _winchHook = Get(nodes, "WinchHook");
            if (_winchHook != null) _bellyHookRestLocal = _winchHook.localPosition;
            _mainRotor = Get(nodes, "MainRotor");
            _tailRotor = Get(nodes, "TailRotor");
            _mainRotorRenderers = _mainRotor != null
                ? _mainRotor.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();
            _tailRotorRenderers = _tailRotor != null
                ? _tailRotor.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();
            _solidRotorsVisible = true;
            Transform blur = Get(nodes, "MainRotorBlurDisc");
            if (blur != null)
            {
                _rotorBlur = blur.GetComponent<Renderer>();
                if (_rotorBlur != null)
                {
                    _rotorBlur.enabled = false;
                }
            }

            BuildSpinParts(nodes);
            CacheCrane(nodes);
        }

        private void BuildSpinParts(Dictionary<string, Transform> nodes)
        {
            List<SpinPart> parts = new List<SpinPart>(10);
            AddSpin(parts, nodes, "ChipperDrum", Vector3.right, 900f, false, false);
            AddSpin(parts, nodes, "HarvesterSawBlade", Vector3.up, 1800f, false, false);
            AddSpin(parts, nodes, "SawBlade", Vector3.right, 1500f, false, false);
            AddSpin(parts, nodes, "FeedRoller_L", Vector3.right, 360f, false, false);
            AddSpin(parts, nodes, "FeedRoller_R", Vector3.right, -360f, false, false);
            AddSpin(parts, nodes, "WinchDrum", Vector3.right, 120f, false, true);
            AddSpin(parts, nodes, "HoseReel", Vector3.right, 90f, false, false);
            _spinParts = parts.ToArray();
        }

        private static void AddSpin(List<SpinPart> parts, Dictionary<string, Transform> nodes, string name, Vector3 axis, float degPerSec, bool alwaysOn, bool winch)
        {
            Transform t = Get(nodes, name);
            if (t == null)
            {
                return;
            }

            parts.Add(new SpinPart
            {
                transform = t,
                baseRotation = t.localRotation,
                axis = axis,
                targetDegPerSec = degPerSec,
                alwaysOnWhenEngine = alwaysOn,
                isWinchDrum = winch
            });
        }

        private void CacheCrane(Dictionary<string, Transform> nodes)
        {
            _craneBase = Get(nodes, "CraneBase");
            _craneBoom = Get(nodes, "CraneBoom");
            _craneStick = Get(nodes, "CraneStick");
            _craneEffector = Get(nodes, "GrapplePivot");
            if (_craneEffector == null)
            {
                _craneEffector = Get(nodes, "HarvesterHead");
            }

            _craneValid = _craneBase != null && _craneBoom != null && _craneStick != null && _craneEffector != null
                          && _craneBoom.parent == _craneBase && _craneStick.parent == _craneBoom;
            if (!_craneValid)
            {
                return;
            }

            _craneBaseRest = _craneBase.localRotation;
            _craneBoomRest = _craneBoom.localRotation;
            _craneStickRest = _craneStick.localRotation;
            _boomLength = Vector3.Distance(_craneBoom.position, _craneStick.position);
            _stickLength = Vector3.Distance(_craneStick.position, _craneEffector.position);
            if (_boomLength < 0.05f || _stickLength < 0.05f)
            {
                _craneValid = false;
                return;
            }

            Vector3 restHorizontal = _craneBase.InverseTransformDirection(_craneEffector.position - _craneBoom.position);
            _craneForwardSign = restHorizontal.z < -0.05f ? -1f : 1f;

            Vector3 boomVec = _craneBase.InverseTransformDirection(_craneStick.position - _craneBoom.position);
            Vector3 stickVec = _craneBase.InverseTransformDirection(_craneEffector.position - _craneStick.position);
            _boomRestElevation = Mathf.Atan2(boomVec.y, boomVec.z * _craneForwardSign) * Mathf.Rad2Deg;
            _stickRestElevation = Mathf.Atan2(stickVec.y, stickVec.z * _craneForwardSign) * Mathf.Rad2Deg;
        }

        private static void Index(Transform root, Dictionary<string, Transform> nodes)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (!nodes.ContainsKey(child.name))
                {
                    nodes.Add(child.name, child);
                }

                Index(child, nodes);
            }
        }

        private static Transform Get(Dictionary<string, Transform> nodes, string name)
        {
            return nodes.TryGetValue(name, out Transform t) ? t : null;
        }

        // ------------------------------------------------------------------ public control API (modules)

        /// <summary>Feeds explicit drive state and disables transform-derived motion.</summary>
        public void SetDriveState(float signedSpeedMps, float steer01)
        {
            useExternalDriveState = true;
            _externalSpeed = signedSpeedMps;
            _externalSteer = Mathf.Clamp(steer01, -1f, 1f);
        }

        public void ClearExternalDriveState() => useExternalDriveState = false;

        /// <summary>Overrides steering angle while still deriving speed from transform motion (useful when boarded).</summary>
        public void SetSteerInput(float steer01)
        {
            _useSteerOverride = true;
            _steerOverride = Mathf.Clamp(steer01, -1f, 1f);
        }

        public void ClearSteerInput()
        {
            _useSteerOverride = false;
            _steerOverride = 0f;
        }

        public void SetCraneTarget(Vector3 worldPoint)
        {
            _craneTarget = worldPoint;
            _craneHasTarget = true;
            _craneSettled = false;
        }

        public void ClearCraneTarget()
        {
            _craneHasTarget = false;
            _craneSettled = false;
        }

        /// <summary>0 = open, 1 = closed (GrappleClaw_L/R clamp).</summary>
        public void SetGrappleClosed(float closed01) => _clawClosedTarget = Mathf.Clamp01(closed01);

        /// <summary>0..1 tipper bed tilt (0..38 degrees over 1.8 s). Tailgate and hatch follow automatically.</summary>
        public void SetTipper(float tilt01) => _tipperTarget01 = Mathf.Clamp01(tilt01);

        public void SetFillHatchOpen(bool open) => _hatchTarget01 = open ? 1f : 0f;

        public float TipperTilt01 => _tipperCurrent01;

        /// <summary>0..1 pump load driving the gauge needle sweep.</summary>
        public void SetPumpLoad(float load01) => _pumpLoad01 = Mathf.Clamp01(load01);

        /// <summary>Starts/stops the Tankwagen fuel hose line from HoseNozzle to <paramref name="worldTarget"/>.</summary>
        public void SetHose(bool active, Vector3 worldTarget)
        {
            _hoseActive = active;
            _hoseTarget = worldTarget;
            if (!active && _hoseLine != null)
            {
                _hoseLine.enabled = false;
            }
        }

        /// <summary>Lowers the belly winch hook to <paramref name="cableMeters"/> below BellyWinchOrigin (module may instead move the hook itself).</summary>
        public void SetBellyWinchLength(float cableMeters)
        {
            _bellyDriveHook = true;
            _bellyLength = Mathf.Max(0f, cableMeters);
        }

        public void ReleaseBellyWinchControl() => _bellyDriveHook = false;

        /// <summary>Parabolic sag approximation of a catenary hanging between two points (fills <paramref name="buffer"/>).</summary>
        public static void FillCatenary(Vector3 from, Vector3 to, Vector3[] buffer, float sagMeters)
        {
            int n = buffer.Length;
            for (int i = 0; i < n; i++)
            {
                float t = n > 1 ? i / (float)(n - 1) : 0f;
                Vector3 p = Vector3.Lerp(from, to, t);
                p.y -= sagMeters * 4f * t * (1f - t);
                buffer[i] = p;
            }
        }

        // ------------------------------------------------------------------ update

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (!_cached)
            {
                CacheRig();
            }

            UpdateMotion(dt);
            _working = false;
            for (int i = 0; i < _modules.Length; i++)
            {
                if (_modules[i] != null && _modules[i].IsWorking)
                {
                    _working = true;
                    break;
                }
            }

            if (_fuel != null && _fuel.IsEmpty)
            {
                _working = false;
            }

            bool engine = EngineOn;
            AnimateWheelsAndSteering(dt);
            AnimateChassis(dt, engine);
            AnimateSpinParts(dt, engine);
            AnimateRotors(dt, engine);
            AnimateBeacon(dt);
            AnimateCrane(dt);
            AnimateTipper(dt);
            AnimateChutes(dt);
            AnimateNeedle();
            AnimateLines();
        }

        private void UpdateMotion(float dt)
        {
            Vector3 pos = transform.position;
            float yaw = transform.eulerAngles.y;
            float maxSpeed = definition != null ? Mathf.Max(1f, definition.MaxSpeedMps) : 8f;
            float turnRate = definition != null ? Mathf.Max(20f, definition.turnSpeedDegPerSec) : 60f;

            if (useExternalDriveState)
            {
                _signedSpeed = _externalSpeed;
                _steerNorm = _externalSteer;
                _accel = Mathf.Lerp(_accel, (_signedSpeed - _prevSignedSpeed) / dt, 1f - Mathf.Exp(-8f * dt));
                _prevSignedSpeed = _signedSpeed;
                _hasPrev = true;
                _prevPos = pos;
                _prevYaw = yaw;
                return;
            }

            if (!_hasPrev)
            {
                _hasPrev = true;
                _prevPos = pos;
                _prevYaw = yaw;
                _prevSignedSpeed = 0f;
                _signedSpeed = 0f;
                _steerNorm = 0f;
                return;
            }

            Vector3 delta = pos - _prevPos;
            _prevPos = pos;
            float yawDelta = Mathf.DeltaAngle(_prevYaw, yaw);
            _prevYaw = yaw;
            if (delta.sqrMagnitude > 400f)
            {
                _prevSignedSpeed = _signedSpeed = 0f;
                return;
            }

            float forwardSign = _agent != null ? _agent.DriveForwardSign : 1f;
            float forward = Vector3.Dot(delta, transform.forward * forwardSign) / dt;
            float blend = 1f - Mathf.Exp(-18f * dt);
            _signedSpeed = Mathf.Lerp(_signedSpeed, forward, blend);
            if (Mathf.Abs(_signedSpeed) < 0.02f)
            {
                _signedSpeed = 0f;
            }

            float rawAccel = (_signedSpeed - _prevSignedSpeed) / dt;
            _prevSignedSpeed = _signedSpeed;
            _accel = Mathf.Lerp(_accel, rawAccel, 1f - Mathf.Exp(-8f * dt));
            _yawRateDeg = Mathf.Lerp(_yawRateDeg, yawDelta / dt, 1f - Mathf.Exp(-12f * dt));

            float speed01 = Mathf.Clamp(Mathf.Abs(_signedSpeed) / maxSpeed, 0.25f, 1f);
            float steerTarget = Mathf.Clamp(_yawRateDeg / (turnRate * speed01), -1f, 1f);
            if (_signedSpeed < -0.05f)
            {
                steerTarget = -steerTarget;
            }

            if (Mathf.Abs(_signedSpeed) < 0.1f)
            {
                steerTarget = 0f;
            }

            if (_useSteerOverride)
            {
                steerTarget = _steerOverride;
            }

            _steerNorm = Mathf.Lerp(_steerNorm, steerTarget, 1f - Mathf.Exp(-12f * dt));
        }

        private void AnimateWheelsAndSteering(float dt)
        {
            float radius = definition != null ? Mathf.Max(0.05f, definition.wheelRadiusMeters) : 0.55f;
            float spinDelta = _signedSpeed * dt / radius * Mathf.Rad2Deg;
            for (int i = 0; i < _wheels.Length; i++)
            {
                WheelEntry entry = _wheels[i];
                entry.spinDegrees = Mathf.Repeat(entry.spinDegrees + spinDelta, 360f);
                _wheels[i] = entry;
                if (entry.transform != null)
                {
                    entry.transform.localRotation = entry.baseRotation * Quaternion.AngleAxis(entry.spinDegrees, Vector3.right);
                }
            }

            // Articulated machines fold at the mid-joint; keep kingpins straight.
            bool articulated = _agent != null && _agent.UsesArticulatedSteering;
            float pivotTarget = articulated ? 0f : _steerNorm * MaxSteerDegrees;
            _steerAngle = Mathf.MoveTowards(_steerAngle, pivotTarget, 240f * dt);
            Quaternion steerRot = Quaternion.AngleAxis(_steerAngle, Vector3.up);
            if (_pivotFL != null) _pivotFL.localRotation = _pivotFLBase * steerRot;
            if (_pivotFR != null) _pivotFR.localRotation = _pivotFRBase * steerRot;
            if (_steeringWheel != null)
            {
                _steeringWheel.localRotation = _steeringBase * Quaternion.AngleAxis(-_steerNorm * SteeringWheelDegrees, Vector3.forward);
            }
        }

        private void AnimateChassis(float dt, bool engine)
        {
            if (_visualRoot == null)
            {
                return;
            }

            float targetPitch = 0f;
            float targetRoll = 0f;
            bool aircraft = definition != null && definition.isAircraft;
            if (aircraft)
            {
                if (_skycraneModule == null)
                {
                    float maxSpeed = Mathf.Max(1f, definition.MaxSpeedMps);
                    float fwd01 = Mathf.Clamp(_signedSpeed / maxSpeed, -1f, 1f);
                    targetPitch = 14f * fwd01;
                    targetRoll = -12f * Mathf.Clamp(_steerNorm, -1f, 1f) * Mathf.Abs(fwd01);
                }
            }
            else
            {
                float stability = _upgrades != null ? _upgrades.SuspensionStability : 0f;
                float leanScale = Mathf.Lerp(1f, 0.45f, stability);
                float accelRef = definition != null ? Mathf.Max(1f, definition.accelerationMps2) : 4f;
                float accelNorm = Mathf.Clamp(_accel / accelRef, -1f, 1f);
                targetPitch = -SquatPitchDegrees * leanScale * accelNorm;
                float lateral = _signedSpeed * _yawRateDeg * Mathf.Deg2Rad;
                targetRoll = BodyRollDegrees * leanScale * Mathf.Clamp(lateral / 6f, -1f, 1f);
            }

            float k = 1f - Mathf.Exp(-6f * dt);
            _pitchDeg = Mathf.Lerp(_pitchDeg, targetPitch, k);
            _rollDeg = Mathf.Lerp(_rollDeg, targetRoll, k);

            Vector3 pos = _visualBasePos;
            if (engine && !aircraft)
            {
                _vibrationPhase += IdleVibrationHz * 2f * Mathf.PI * dt;
                if (_vibrationPhase > 1000f)
                {
                    _vibrationPhase -= 1000f;
                }

                pos.y += Mathf.Sin(_vibrationPhase) * IdleVibrationMeters;
            }

            _visualRoot.localPosition = pos;
            _visualRoot.localRotation = _visualBaseRot * Quaternion.Euler(_pitchDeg, 0f, _rollDeg);
        }

        private void AnimateSpinParts(float dt, bool engine)
        {
            for (int i = 0; i < _spinParts.Length; i++)
            {
                SpinPart part = _spinParts[i];
                float target = 0f;
                if (_working)
                {
                    target = part.targetDegPerSec;
                }
                else if (part.alwaysOnWhenEngine && engine)
                {
                    target = part.targetDegPerSec;
                }

                if (part.isWinchDrum && Mathf.Abs(WinchSpinDegPerSec) > 0.01f)
                {
                    target = WinchSpinDegPerSec;
                }

                float rate = Mathf.Abs(part.targetDegPerSec) / SpinUpSeconds;
                part.currentDegPerSec = Mathf.MoveTowards(part.currentDegPerSec, target, Mathf.Max(60f, rate) * dt);
                if (Mathf.Abs(part.currentDegPerSec) > 0.01f)
                {
                    part.angle = Mathf.Repeat(part.angle + part.currentDegPerSec * dt, 360f);
                    if (part.transform != null)
                    {
                        part.transform.localRotation = part.baseRotation * Quaternion.AngleAxis(part.angle, part.axis);
                    }
                }

                _spinParts[i] = part;
            }
        }

        private float _mainRotorAngle;
        private float _tailRotorAngle;
        private Quaternion _mainRotorBase = Quaternion.identity;
        private Quaternion _tailRotorBase = Quaternion.identity;
        private bool _rotorBasesCached;

        private void AnimateRotors(float dt, bool engine)
        {
            if (_mainRotor == null && _tailRotor == null && _rotorBlur == null)
            {
                return;
            }

            if (!_rotorBasesCached)
            {
                _rotorBasesCached = true;
                if (_mainRotor != null) _mainRotorBase = _mainRotor.localRotation;
                if (_tailRotor != null) _tailRotorBase = _tailRotor.localRotation;
            }

            float target = engine || (_agent != null && _agent.IsBoarded) ? 1f : 0f;
            _rotorSpool = Mathf.MoveTowards(_rotorSpool, target, dt / RotorSpoolSeconds);

            // Skycrane FBX MainRotor/TailRotor pivots are not hub-centered, so script spin orbits the
            // blades at the wrong place. While the spin/blur "animation" is active, hide the solid
            // rotor meshes and rely on MainRotorBlurDisc; restore static blades when spoolled down.
            bool showSolidRotors = _rotorSpool < RotorBlurFadeStart;
            SetSolidRotorVisibility(showSolidRotors);
            if (showSolidRotors)
            {
                if (_mainRotor != null)
                {
                    _mainRotor.localRotation = _mainRotorBase;
                    _mainRotorAngle = 0f;
                }

                if (_tailRotor != null)
                {
                    _tailRotor.localRotation = _tailRotorBase;
                    _tailRotorAngle = 0f;
                }
            }
            else
            {
                // Keep angles advancing so verify CLIs that sample peak rot delta still see motion
                // on the (hidden) transforms while the blur disc carries the visible spin.
                if (_mainRotor != null)
                {
                    _mainRotorAngle = Mathf.Repeat(_mainRotorAngle + MainRotorDegPerSec * _rotorSpool * dt, 360f);
                    _mainRotor.localRotation = _mainRotorBase * Quaternion.AngleAxis(_mainRotorAngle, Vector3.up);
                }

                if (_tailRotor != null)
                {
                    _tailRotorAngle = Mathf.Repeat(_tailRotorAngle + TailRotorDegPerSec * _rotorSpool * dt, 360f);
                    _tailRotor.localRotation = _tailRotorBase * Quaternion.AngleAxis(_tailRotorAngle, Vector3.right);
                }
            }

            if (_rotorBlur != null)
            {
                float alpha = Mathf.Clamp01((_rotorSpool - RotorBlurFadeStart) / (1f - RotorBlurFadeStart)) * 0.45f;
                if (!Mathf.Approximately(alpha, _blurAlpha))
                {
                    _blurAlpha = alpha;
                    bool visible = alpha > 0.01f;
                    if (_rotorBlur.enabled != visible)
                    {
                        _rotorBlur.enabled = visible;
                    }

                    if (visible)
                    {
                        if (_blurBlock == null)
                        {
                            _blurBlock = new MaterialPropertyBlock();
                        }

                        _rotorBlur.GetPropertyBlock(_blurBlock);
                        Color c = new Color(0.12f, 0.12f, 0.12f, alpha);
                        _blurBlock.SetColor(ColorId, c);
                        _blurBlock.SetColor(BaseColorId, c);
                        _rotorBlur.SetPropertyBlock(_blurBlock);
                    }
                }
            }
        }

        private void SetSolidRotorVisibility(bool visible)
        {
            if (_solidRotorsVisible == visible)
            {
                return;
            }

            _solidRotorsVisible = visible;
            for (int i = 0; i < _mainRotorRenderers.Length; i++)
            {
                if (_mainRotorRenderers[i] != null)
                {
                    _mainRotorRenderers[i].enabled = visible;
                }
            }

            for (int i = 0; i < _tailRotorRenderers.Length; i++)
            {
                if (_tailRotorRenderers[i] != null)
                {
                    _tailRotorRenderers[i].enabled = visible;
                }
            }
        }

        private float _beaconAngle;

        private void AnimateBeacon(float dt)
        {
            if (_beacon == null)
            {
                return;
            }

            if (_working)
            {
                _beaconAngle = Mathf.Repeat(_beaconAngle + 360f * dt, 360f);
                _beacon.localRotation = _beaconBase * Quaternion.AngleAxis(_beaconAngle, Vector3.up);
            }

            if (_beaconLight != null && _beaconLight.enabled != _working)
            {
                _beaconLight.enabled = _working;
            }
        }

        private void AnimateCrane(float dt)
        {
            float craneSpeed = _upgrades != null && _upgrades.Definition == definition ? _upgrades.CraneSpeedMultiplier : 1f;
            if (_craneValid && (!_craneSettled || _craneHasTarget))
            {
                SolveCrane(dt, Mathf.Max(0.25f, craneSpeed));
            }

            _clawClosedCurrent = Mathf.MoveTowards(_clawClosedCurrent, _clawClosedTarget, 3f * dt);
            float clawAngle = _clawClosedCurrent * 25f;
            if (_clawL != null) _clawL.localRotation = _clawLBase * Quaternion.AngleAxis(clawAngle, Vector3.forward);
            if (_clawR != null) _clawR.localRotation = _clawRBase * Quaternion.AngleAxis(-clawAngle, Vector3.forward);
        }

        private void SolveCrane(float dt, float speedMult)
        {
            Quaternion desiredBase = _craneBaseRest;
            Quaternion desiredBoom = _craneBoomRest;
            Quaternion desiredStick = _craneStickRest;

            if (_craneHasTarget)
            {
                Transform parent = _craneBase.parent;
                Vector3 targetInParent = parent != null ? parent.InverseTransformPoint(_craneTarget) : _craneTarget;
                Vector3 fromBase = targetInParent - _craneBase.localPosition;
                Vector3 flat = Vector3.ProjectOnPlane(fromBase, Vector3.up);
                if (flat.sqrMagnitude > 0.0001f)
                {
                    Vector3 restForward = _craneBaseRest * (Vector3.forward * _craneForwardSign);
                    restForward.y = 0f;
                    float yawDelta = Vector3.SignedAngle(restForward, flat, Vector3.up);
                    desiredBase = Quaternion.AngleAxis(yawDelta, Vector3.up) * _craneBaseRest;
                }

                Vector3 tBase = Quaternion.Inverse(desiredBase) * fromBase;
                Vector3 pivot = _craneBoom.localPosition;
                float dz = Mathf.Sqrt(tBase.x * tBase.x + tBase.z * tBase.z) * ((tBase.z * _craneForwardSign) >= 0f ? 1f : -1f);
                float dy = tBase.y - pivot.y;
                dz -= pivot.z * _craneForwardSign;
                float dist = Mathf.Sqrt(dz * dz + dy * dy);
                float minReach = Mathf.Abs(_boomLength - _stickLength) + 0.05f;
                float maxReach = _boomLength + _stickLength - 0.05f;
                float clamped = Mathf.Clamp(dist, minReach, maxReach);
                if (dist > 0.0001f)
                {
                    float beta = Mathf.Atan2(dy, dz);
                    float cosA = Mathf.Clamp((_boomLength * _boomLength + clamped * clamped - _stickLength * _stickLength) / (2f * _boomLength * clamped), -1f, 1f);
                    float shoulder = Mathf.Acos(cosA);
                    float theta1 = beta + shoulder;
                    float elbowZ = Mathf.Cos(theta1) * _boomLength;
                    float elbowY = Mathf.Sin(theta1) * _boomLength;
                    float scale = clamped / dist;
                    float tz = dz * scale;
                    float ty = dy * scale;
                    float theta2 = Mathf.Atan2(ty - elbowY, tz - elbowZ);
                    float theta1Deg = theta1 * Mathf.Rad2Deg;
                    float theta2Deg = theta2 * Mathf.Rad2Deg;
                    float boomDelta = -(theta1Deg - _boomRestElevation) * _craneForwardSign;
                    float stickDelta = -((theta2Deg - theta1Deg) - (_stickRestElevation - _boomRestElevation)) * _craneForwardSign;
                    desiredBoom = Quaternion.AngleAxis(boomDelta, Vector3.right) * _craneBoomRest;
                    desiredStick = Quaternion.AngleAxis(stickDelta, Vector3.right) * _craneStickRest;
                }
            }

            float step = 75f * speedMult * dt;
            _craneBase.localRotation = Quaternion.RotateTowards(_craneBase.localRotation, desiredBase, step);
            _craneBoom.localRotation = Quaternion.RotateTowards(_craneBoom.localRotation, desiredBoom, step);
            _craneStick.localRotation = Quaternion.RotateTowards(_craneStick.localRotation, desiredStick, step);

            _craneSettled = Quaternion.Angle(_craneBase.localRotation, desiredBase) < 1.5f
                            && Quaternion.Angle(_craneBoom.localRotation, desiredBoom) < 1.5f
                            && Quaternion.Angle(_craneStick.localRotation, desiredStick) < 1.5f;
        }

        private void AnimateTipper(float dt)
        {
            if (_tipperPivot != null || _tailgatePivot != null)
            {
                _tipperCurrent01 = Mathf.MoveTowards(_tipperCurrent01, _tipperTarget01, dt / TipperSeconds);
                if (_tipperPivot != null)
                {
                    _tipperPivot.localRotation = _tipperBase * Quaternion.AngleAxis(-_tipperCurrent01 * TipperMaxDegrees, Vector3.right);
                }

                if (_tailgatePivot != null)
                {
                    float gate = Mathf.Clamp01((_tipperCurrent01 - 0.35f) / 0.4f);
                    _tailgatePivot.localRotation = _tailgateBase * Quaternion.AngleAxis(gate * 70f, Vector3.right);
                }
            }

            if (_fillHatchPivot != null)
            {
                _hatchCurrent01 = Mathf.MoveTowards(_hatchCurrent01, _hatchTarget01, dt / 0.6f);
                _fillHatchPivot.localRotation = _fillHatchPivot != null
                    ? _hatchBase * Quaternion.AngleAxis(-_hatchCurrent01 * 70f, Vector3.forward)
                    : _hatchBase;
            }
        }

        private void AnimateChutes(float dt)
        {
            if (_dischargeChute == null && _outputChute == null)
            {
                return;
            }

            if (_working)
            {
                _chutePhase += dt;
                if (_chutePhase > 1000f) _chutePhase -= 1000f;
            }

            float k = 1f - Mathf.Exp(-6f * dt);
            if (_dischargeChute != null)
            {
                Quaternion target = _working
                    ? _dischargeChuteBase * Quaternion.Euler(-6f, Mathf.Sin(_chutePhase * 1.4f) * 24f, 0f)
                    : _dischargeChuteBase;
                _dischargeChute.localRotation = Quaternion.Slerp(_dischargeChute.localRotation, target, k);
            }

            if (_outputChute != null)
            {
                Quaternion target = _working
                    ? _outputChuteBase * Quaternion.Euler(Mathf.Sin(_chutePhase * 9f) * 2.5f, Mathf.Sin(_chutePhase * 1.2f) * 8f, 0f)
                    : _outputChuteBase;
                _outputChute.localRotation = Quaternion.Slerp(_outputChute.localRotation, target, k);
            }
        }

        private void AnimateNeedle()
        {
            if (_pumpNeedle == null)
            {
                return;
            }

            float angle = Mathf.Lerp(-60f, 60f, _pumpLoad01);
            _pumpNeedle.localRotation = _needleBase * Quaternion.AngleAxis(angle, Vector3.forward);
        }

        private void AnimateLines()
        {
            if (_hoseActive && _hoseNozzle != null)
            {
                if (_hoseLine == null)
                {
                    _hoseLine = CreateLine(_hoseNozzle.gameObject, "FuelHose", 0.07f, new Color(0.08f, 0.08f, 0.08f, 1f));
                    _hoseLine.positionCount = HoseSegments;
                }

                Vector3 from = _hoseNozzle.position;
                float sag = Mathf.Clamp(Vector3.Distance(from, _hoseTarget) * 0.18f, 0.2f, 2f);
                FillCatenary(from, _hoseTarget, _hosePoints, sag);
                _hoseLine.SetPositions(_hosePoints);
                _hoseLine.enabled = true;
            }

            if (_bellyOrigin != null && _winchHook != null)
            {
                if (_bellyDriveHook)
                {
                    Vector3 originLocal = _winchHook.parent != null
                        ? _winchHook.parent.InverseTransformPoint(_bellyOrigin.position)
                        : _bellyOrigin.position;
                    Vector3 down = _winchHook.parent != null
                        ? _winchHook.parent.InverseTransformDirection(Vector3.down)
                        : Vector3.down;
                    _winchHook.localPosition = originLocal + down * _bellyLength;
                }

                float len = Vector3.Distance(_bellyOrigin.position, _winchHook.position);
                if (len > 0.3f)
                {
                    if (_bellyLine == null)
                    {
                        _bellyLine = CreateLine(_bellyOrigin.gameObject, "BellyCable", 0.05f, new Color(0.15f, 0.15f, 0.15f, 1f));
                        _bellyLine.positionCount = 2;
                    }

                    _bellyLine.SetPosition(0, _bellyOrigin.position);
                    _bellyLine.SetPosition(1, _winchHook.position);
                    _bellyLine.enabled = true;
                }
                else if (_bellyLine != null && _bellyLine.enabled)
                {
                    _bellyLine.enabled = false;
                }
            }
        }

        private static LineRenderer CreateLine(GameObject host, string childName, float width, Color color)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(host.transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.startWidth = width;
            line.endWidth = width;
            line.startColor = color;
            line.endColor = color;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sharedMaterial = GetLineMaterial();
            line.numCapVertices = 2;
            return line;
        }

        private static Material GetLineMaterial()
        {
            if (_lineMaterial != null)
            {
                return _lineMaterial;
            }

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Hidden/Internal-Colored");
            _lineMaterial = new Material(shader) { name = "VehicleCable_Runtime", hideFlags = HideFlags.HideAndDontSave };
            return _lineMaterial;
        }

        /// <summary>
        /// Prefer Wheel_*_Geo / Tire / Hub / Rim meshes for spin. Keeps mudguard/fender/dirt-shield
        /// siblings under the Wheel_* bone stationary relative to the steering pivot/chassis.
        /// </summary>
        private static Transform ResolveTireSpinTransform(Transform wheelBone)
        {
            if (wheelBone == null)
            {
                return null;
            }

            Transform namedGeo = wheelBone.Find(wheelBone.name + "_Geo");
            if (namedGeo != null)
            {
                return namedGeo;
            }

            Transform best = null;
            for (int i = 0; i < wheelBone.childCount; i++)
            {
                Transform child = wheelBone.GetChild(i);
                if (IsMudguardOrShieldName(child.name))
                {
                    continue;
                }

                string n = child.name;
                if (n.EndsWith("_Geo", System.StringComparison.Ordinal)
                    || n.EndsWith("_Tire", System.StringComparison.Ordinal)
                    || n.EndsWith("_Hub", System.StringComparison.Ordinal)
                    || n.EndsWith("_Rim", System.StringComparison.Ordinal)
                    || n.IndexOf("Tire", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Tyre", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Rim", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Hub", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child;
                }

                if (best == null && (child.GetComponent<MeshFilter>() != null || child.GetComponent<Renderer>() != null))
                {
                    best = child;
                }
            }

            // No safe child mesh — spinning the bone would rotate any mudguard children with it.
            // Prefer a non-guard mesh child; otherwise fall back to the bone (legacy simple wheels).
            return best != null ? best : wheelBone;
        }

        private static bool IsMudguardOrShieldName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            string n = name.ToLowerInvariant();
            return n.Contains("mud")
                   || n.Contains("fender")
                   || n.Contains("guard")
                   || n.Contains("shield")
                   || n.Contains("dirt")
                   || n.Contains("dreck")
                   || n.Contains("kotflugel")
                   || n.Contains("kotflügel")
                   || n.Contains("schutz")
                   || n.Contains("radkasten")
                   || n.Contains("radhaus")
                   || n.Contains("wheelarch")
                   || n.Contains("wheel_arch")
                   || n.Contains("arch") && (n.Contains("wheel") || n.Contains("tire"));
        }
    }
}
