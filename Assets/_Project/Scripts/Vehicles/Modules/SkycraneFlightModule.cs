using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Special Helicopter (Skycrane) 3D flight + belly-winch airlift module.
    /// Completely ignores river deep-water blocks and swamp ground slowdowns; reveals 75 m Fog-of-War radius
    /// above 10 m AGL; performs safe damped auto-rotation touchdown when drive fuel hits 0 L (cargo stays intact,
    /// liftoff blocked until refueled); and suspends 6-10 logs beneath <c>WinchHook</c> with pendulum damping.
    /// Decoupled for Stream E: check <see cref="HandlesOwnMovement"/> in <c>VehicleAgent</c> to bypass ground drive
    /// ticks, or set <see cref="ExternallyTicked"/> and call <see cref="TickFlight"/> directly.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkycraneFlightModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float RotorSpoolDuration = 2.5f;
        private const float MinLiftoffSpool = 0.75f;
        private const float BaseClimbMps = 9.0f;
        private const float BaseDescendMps = 8.0f;
        private const float MaxWorldCeilingMeters = 95f;
        private const float GroundClearanceMeters = 0.05f;
        private const float AutoRotationFlareHeight = 6.0f;
        private const float FogRevealAltitudeMeters = 10.0f;
        private const float FogRevealRadiusMeters = 75.0f;
        private const float FogRevealInterval = 0.5f;
        private const float BaseReelSpeedMps = 8.0f;
        private const float HookAttachRadius = 4.5f;
        private const float SellZoneRadius = 7.5f;

        [Header("Flight Tuning")]
        [SerializeField] private float defaultMaxSpeedMps = 41.67f; // 150 km/h — above all ground haulers
        [SerializeField] private float cyclicAccelMps2 = 24.0f;
        [SerializeField] private float airDrag = 1.6f;
        [SerializeField] private float hoverBrakeDrag = 6.5f;
        [SerializeField] private float yawTurnDegPerSec = 78.0f;
        [SerializeField] private float maxTiltDegrees = 14.0f;

        private readonly List<LogPiece> _slungLogs = new List<LogPiece>(12);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private Vector3 _planarVelocity;
        private float _verticalVelocity;
        private float _rotorSpool;
        private float _yawDegrees;
        private float _pitchTilt;
        private float _rollTilt;
        private bool _isAirborne;
        private float _altitudeAgl;
        private float _fogRevealTimer;

        private bool _winchLowered;
        private float _winchLength;
        private Vector3 _slingSwayOffset;
        private Vector3 _slingSwayVel;
        private Vector3 _prevPlanarVel;
        private EconomyManager _economy;
        private UpgradeManager _playerUpgrades;

        /// <summary>Signals Stream E VehicleAgent to bypass ground wheel/terrain drive physics.</summary>
        public bool HandlesOwnMovement => true;

        /// <summary>Set true by Stream E if VehicleAgent explicitly calls <see cref="TickFlight"/>.</summary>
        public bool ExternallyTicked { get; set; }

        public override VehicleFunctionType FunctionType => VehicleFunctionType.SkycraneAir;
        public override bool IsWorking => _isAirborne || _winchLength > 0.25f || _slungLogs.Count > 0;

        public bool IsAirborne => _isAirborne;
        public float AltitudeAboveGround => _altitudeAgl;
        public float RotorSpool01 => _rotorSpool;
        public float CurrentSpeedMps => new Vector3(_planarVelocity.x, _verticalVelocity, _planarVelocity.z).magnitude;
        public float CurrentSpeedKmh => CurrentSpeedMps * 3.6f;
        public bool IsAutoRotating => _isAirborne && Fuel != null && Fuel.ForcedAutoRotation;
        public bool IsHoverStabilized => _isAirborne && IsBoarded && GameInput.GetKey(KeyCode.LeftShift);
        public float WinchLengthMeters => _winchLength;
        public int SlingLogCount => _slungLogs.Count;

        public int MaxSlingLogs => Upgrades != null
            ? Mathf.Max(1, Upgrades.RotorLiftLogs)
            : (Definition != null ? Mathf.Max(1, Definition.baseCargoCapacity) : 6);

        public float WinchMaxLengthMeters => Upgrades != null
            ? Mathf.Max(12f, Upgrades.WinchRangeMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : 28f);

        public float ReelSpeedMultiplier => Upgrades != null
            ? Mathf.Max(0.5f, Upgrades.WinchReelSpeedMultiplier)
            : 1f;

        public float PendulumSwayMultiplier => Upgrades != null
            ? Mathf.Clamp(Upgrades.PendulumSwayMultiplier, 0.2f, 1.2f)
            : 1f;

        public float ClimbRateMultiplier => Upgrades != null
            ? Mathf.Max(0.5f, Upgrades.ClimbRateMultiplier)
            : 1f;

        public float MaxAirspeedMps => Upgrades != null && Upgrades.MaxSpeedMps > 1f
            ? Upgrades.MaxSpeedMps
            : (Definition != null && Definition.MaxSpeedMps > 1f ? Definition.MaxSpeedMps : defaultMaxSpeedMps);

        public override float CargoFill01 => MaxSlingLogs > 0
            ? Mathf.Clamp01((float)_slungLogs.Count / MaxSlingLogs)
            : 0f;

        public override float WorkProgress01 => WinchMaxLengthMeters > 0.1f
            ? Mathf.Clamp01(_winchLength / WinchMaxLengthMeters)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                if (IsAutoRotating)
                {
                    return $"AUTO-ROTATION  ·  AGL {_altitudeAgl:0} m  ·  {_slungLogs.Count}/{MaxSlingLogs} Stämme";
                }

                string state = _isAirborne
                    ? $"AGL {_altitudeAgl:0} m"
                    : (_rotorSpool < MinLiftoffSpool && IsBoarded ? $"Rotor {Mathf.RoundToInt(_rotorSpool * 100f)}%" : "Boden");
                string winch = _winchLength > 0.3f ? $"Winde {_winchLength:0} m" : "Winde eingefahren";
                return $"{state}  ·  {_slungLogs.Count}/{MaxSlingLogs} Stämme  ·  {winch}";
            }
        }

        protected override void OnBound()
        {
            _yawDegrees = transform.eulerAngles.y;
        }

        public override void OnBoarded()
        {
            base.OnBoarded();
            _yawDegrees = transform.eulerAngles.y;
        }

        private bool _useTestFlightInput;
        private Vector2 _testMoveInput;
        private bool _testClimbHeld;
        private bool _testDescendHeld;
        private bool _testHoverBrake;

        public void SetTestFlightInput(Vector2 move, bool climb, bool descend, bool hoverBrake = false)
        {
            _useTestFlightInput = true;
            _testMoveInput = move;
            _testClimbHeld = climb;
            _testDescendHeld = descend;
            _testHoverBrake = hoverBrake;
        }

        public void ClearTestFlightInput()
        {
            _useTestFlightInput = false;
            _testMoveInput = Vector2.zero;
            _testClimbHeld = false;
            _testDescendHeld = false;
            _testHoverBrake = false;
        }

        public override void OnExited()
        {
            base.OnExited();
            // Keep slung cargo safe; if left hovering, smoothly descend on autopilot.
            _winchLowered = false;
            ClearTestFlightInput();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            ReleaseSlungLogs(sellIfInZone: false);
            Animator?.ReleaseBellyWinchControl();
        }

        public override bool TryPrimaryAction()
        {
            if (!_winchLowered && !CanWork)
            {
                return false;
            }

            _winchLowered = !_winchLowered;
            return true;
        }

        public override bool TryUnloadAction()
        {
            if (_slungLogs.Count > 0)
            {
                // If winch is lowered and room remains with logs directly beneath, allow attaching more first;
                // otherwise release/drop/sell the sling cleanly.
                if (_slungLogs.Count < MaxSlingLogs && _winchLength > 1.5f && TryAttachLogsAtHook() > 0)
                {
                    return true;
                }

                ReleaseSlungLogs(sellIfInZone: true);
                return true;
            }

            return TryAttachLogsAtHook() > 0;
        }

        private void Update()
        {
            if (ExternallyTicked)
            {
                return;
            }

            TickFlight(Time.deltaTime);
        }

        /// <summary>Advances helicopter flight, auto-rotation, fog reveal, and belly winch.</summary>
        public void TickFlight(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            PruneDestroyedLogs();

            bool fuelEmpty = Fuel != null && Fuel.IsEmpty;
            bool canLift = Fuel == null || Fuel.CanLiftOff;
            bool forcedAutoRot = Fuel != null && Fuel.ForcedAutoRotation;

            // 1. Rotor spool-up / decay
            float targetSpool = (IsBoarded && !fuelEmpty) ? 1f : (_isAirborne ? 0.55f : 0f);
            float spoolRate = 1f / RotorSpoolDuration;
            _rotorSpool = Mathf.MoveTowards(_rotorSpool, targetSpool, spoolRate * dt);

            // 2. Gather flight controls
            Vector2 move = IsBoarded
                ? (_useTestFlightInput ? _testMoveInput : GameInput.MoveAxis)
                : Vector2.zero;
            bool climbHeld = IsBoarded && (_useTestFlightInput ? _testClimbHeld : GameInput.GetKey(KeyCode.Space));
            bool descendHeld = IsBoarded && (_useTestFlightInput ? _testDescendHeld : GameInput.GetKey(KeyCode.LeftControl));
            bool hoverBrake = IsBoarded && (_useTestFlightInput ? _testHoverBrake : GameInput.GetKey(KeyCode.LeftShift));

            // 3. Collective vertical speed
            float requestedVy = 0f;
            if (forcedAutoRot)
            {
                requestedVy = Fuel != null ? Fuel.AutoRotationDescentMps : -4.5f;
                if (_altitudeAgl < AutoRotationFlareHeight)
                {
                    float flare = Mathf.Clamp01(_altitudeAgl / AutoRotationFlareHeight);
                    requestedVy = Mathf.Lerp(-1.1f, requestedVy, flare);
                }
            }
            else if (!IsBoarded && _isAirborne)
            {
                requestedVy = -3.0f;
            }
            else if (_rotorSpool >= MinLiftoffSpool)
            {
                if (climbHeld && canLift)
                {
                    requestedVy = BaseClimbMps * ClimbRateMultiplier;
                }
                else if (descendHeld)
                {
                    requestedVy = -BaseDescendMps;
                }
            }

            if (Fuel != null)
            {
                requestedVy = Fuel.ConstrainVerticalSpeed(requestedVy, _isAirborne);
            }

            float vSmooth = forcedAutoRot ? 4.0f : 6.0f;
            _verticalVelocity = Mathf.Lerp(_verticalVelocity, requestedVy, 1f - Mathf.Exp(-vSmooth * dt));

            // 4. Yaw & cyclic planar movement (only while airborne)
            if (_isAirborne)
            {
                if (IsBoarded && Mathf.Abs(move.x) > 0.01f)
                {
                    _yawDegrees += move.x * yawTurnDegPerSec * dt;
                }

                Vector3 flatForward = Quaternion.Euler(0f, _yawDegrees, 0f) * Vector3.forward;
                float loadFactor = Mathf.Lerp(1f, 0.84f, CargoFill01);
                float maxSpeed = MaxAirspeedMps * loadFactor;

                if (IsBoarded && !forcedAutoRot && Mathf.Abs(move.y) > 0.01f)
                {
                    _planarVelocity += flatForward * (move.y * cyclicAccelMps2 * dt);
                }

                float activeDrag = (hoverBrake || forcedAutoRot || !IsBoarded) ? hoverBrakeDrag : airDrag;
                _planarVelocity = Vector3.Lerp(_planarVelocity, Vector3.zero, 1f - Mathf.Exp(-activeDrag * dt));

                if (_planarVelocity.magnitude > maxSpeed)
                {
                    _planarVelocity = _planarVelocity.normalized * maxSpeed;
                }
            }
            else
            {
                if (IsBoarded && !fuelEmpty && Mathf.Abs(move.x) > 0.01f)
                {
                    _yawDegrees += move.x * yawTurnDegPerSec * 0.42f * dt;
                }

                _planarVelocity = Vector3.Lerp(_planarVelocity, Vector3.zero, 1f - Mathf.Exp(-8f * dt));
            }

            // 5. Integrate position & clamp between ground and ceiling (NO river/swamp blocking!)
            Vector3 nextPos = transform.position + new Vector3(_planarVelocity.x, _verticalVelocity, _planarVelocity.z) * dt;
            float groundY = FlightSurfaceQuery.GetSurfaceHeight(nextPos);
            if (float.IsNaN(groundY))
            {
                groundY = 0f;
            }

            float minY = groundY + GroundClearanceMeters;
            float maxY = Mathf.Min(MaxWorldCeilingMeters, groundY + MaxWorldCeilingMeters);

            if (nextPos.y <= minY)
            {
                nextPos.y = minY;
                if (_verticalVelocity < 0f)
                {
                    _verticalVelocity = 0f;
                }

                _isAirborne = false;
                _planarVelocity = Vector3.zero;
            }
            else
            {
                if (nextPos.y > maxY)
                {
                    nextPos.y = maxY;
                    if (_verticalVelocity > 0f) _verticalVelocity = 0f;
                }

                _isAirborne = (nextPos.y - minY) > 0.12f;
            }

            _altitudeAgl = Mathf.Max(0f, nextPos.y - groundY);
            transform.position = nextPos;

            // 6. Visual helicopter tilt
            float targetPitch = 0f;
            float targetRoll = 0f;
            if (_isAirborne)
            {
                Vector3 localVel = Quaternion.Euler(0f, -_yawDegrees, 0f) * _planarVelocity;
                targetPitch = Mathf.Clamp((localVel.z / Mathf.Max(1f, MaxAirspeedMps)) * maxTiltDegrees, -maxTiltDegrees, maxTiltDegrees);
                targetRoll = Mathf.Clamp(-move.x * maxTiltDegrees * 0.75f, -maxTiltDegrees, maxTiltDegrees);
            }

            _pitchTilt = Mathf.Lerp(_pitchTilt, targetPitch, 1f - Mathf.Exp(-5.5f * dt));
            _rollTilt = Mathf.Lerp(_rollTilt, targetRoll, 1f - Mathf.Exp(-5.5f * dt));
            transform.rotation = Quaternion.Euler(_pitchTilt, _yawDegrees, _rollTilt);

            if (Animator != null)
            {
                Animator.SetDriveState(_planarVelocity.magnitude, move.x);
            }

            // 7. Aerial Fog-of-War reveal
            if (_altitudeAgl >= FogRevealAltitudeMeters)
            {
                _fogRevealTimer -= dt;
                if (_fogRevealTimer <= 0f)
                {
                    _fogRevealTimer = FogRevealInterval;
                    WorldFogOfWarSystem.Instance?.RevealCircle(new Vector2(nextPos.x, nextPos.z), FogRevealRadiusMeters);
                }
            }

            // 8. Belly winch reel & slung logs
            TickBellyWinch(dt);
        }

        private void TickBellyWinch(float dt)
        {
            float targetLen = _winchLowered
                ? Mathf.Min(WinchMaxLengthMeters, Mathf.Max(3f, _altitudeAgl - 1.2f))
                : 0f;

            float reelSpeed = BaseReelSpeedMps * ReelSpeedMultiplier;
            if (!CanWork)
            {
                targetLen = _winchLength;
            }

            _winchLength = Mathf.MoveTowards(_winchLength, targetLen, reelSpeed * dt);
            if (Animator != null)
            {
                Animator.SetBellyWinchLength(_winchLength);
            }

            if (_slungLogs.Count == 0)
            {
                _slingSwayOffset = Vector3.zero;
                _slingSwayVel = Vector3.zero;
                _prevPlanarVel = _planarVelocity;
                return;
            }

            // Damped pendulum sway from horizontal acceleration
            Vector3 accel = (_planarVelocity - _prevPlanarVel) / Mathf.Max(0.001f, dt);
            _prevPlanarVel = _planarVelocity;

            float swayScale = PendulumSwayMultiplier;
            Vector3 targetSway = Vector3.ClampMagnitude(-accel * (0.14f * swayScale), 2.4f * swayScale);
            _slingSwayVel += (targetSway - _slingSwayOffset) * (14f * dt);
            _slingSwayVel *= Mathf.Exp(-4.2f * dt);
            _slingSwayOffset += _slingSwayVel * dt;

            Vector3 hookPos = GetHookWorldPosition();
            Vector3 slingCenter = hookPos + Vector3.down * 0.65f + _slingSwayOffset;
            float groundY = WorldTerrainQuery.GetGroundHeight(slingCenter.x, slingCenter.z);
            if (!float.IsNaN(groundY) && slingCenter.y < groundY + 0.35f)
            {
                slingCenter.y = groundY + 0.35f;
            }

            Quaternion slingRot = Quaternion.Euler(0f, _yawDegrees, 0f);
            int cols = 3;
            for (int i = 0; i < _slungLogs.Count; i++)
            {
                LogPiece log = _slungLogs[i];
                if (log == null) continue;
                int col = i % cols;
                int row = i / cols;
                Vector3 localOff = new Vector3((col - 1) * 0.42f, -row * 0.32f, 0f);
                log.transform.position = slingCenter + slingRot * localOff;
                log.transform.rotation = slingRot;
            }
        }

        private int TryAttachLogsAtHook()
        {
            if (_slungLogs.Count >= MaxSlingLogs)
            {
                return 0;
            }

            Vector3 hookPos = GetHookWorldPosition();
            int count = Physics.OverlapSphereNonAlloc(hookPos, HookAttachRadius, _hits);
            int attached = 0;

            for (int i = 0; i < count && _slungLogs.Count < MaxSlingLogs; i++)
            {
                if (_hits[i] == null) continue;
                LogPiece log = _hits[i].GetComponentInParent<LogPiece>();
                if (log == null || log.IsHeld || log.IsSold || _slungLogs.Contains(log))
                {
                    continue;
                }

                log.OnPickedUp(null);
                log.transform.SetParent(null, true);
                _slungLogs.Add(log);
                attached++;
            }

            return attached;
        }

        public void ReleaseSlungLogs(bool sellIfInZone)
        {
            if (_slungLogs.Count == 0)
            {
                return;
            }

            Vector3 hookPos = GetHookWorldPosition();
            SellZone zone = sellIfInZone ? FindNearbySellZone(hookPos) : null;
            if (zone != null)
            {
                if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
                if (_playerUpgrades == null) _playerUpgrades = FindFirstObjectByType<UpgradeManager>();
            }

            float mult = _playerUpgrades != null ? _playerUpgrades.CurrentStats.LogValueMultiplier : 1f;
            int soldCount = 0;
            double totalEarned = 0d;

            for (int i = _slungLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _slungLogs[i];
                _slungLogs.RemoveAt(i);
                if (log == null || log.IsSold) continue;

                if (zone != null)
                {
                    totalEarned += log.GetSaleValue(mult);
                    log.OnSold();
                    soldCount++;
                }
                else
                {
                    log.OnDropped(_planarVelocity * 0.25f + Vector3.down * 1.2f);
                }
            }

            if (zone != null && soldCount > 0)
            {
                if (_economy != null && totalEarned > 0d)
                {
                    _economy.AddMoney(totalEarned, $"{soldCount}x Luftfracht-Stämme", zone.transform.position + Vector3.up);
                }

                zone.RegisterLogStemDeposits(soldCount);
            }
        }

        private Vector3 GetHookWorldPosition()
        {
            if (Animator != null && Animator.WinchHook != null)
            {
                return Animator.WinchHook.position;
            }

            if (Animator != null && Animator.BellyWinchOrigin != null)
            {
                return Animator.BellyWinchOrigin.position + Vector3.down * _winchLength;
            }

            return transform.position + Vector3.down * (1.2f + _winchLength);
        }

        private SellZone FindNearbySellZone(Vector3 point)
        {
            int count = Physics.OverlapSphereNonAlloc(point, SellZoneRadius, _hits);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                SellZone zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null) return zone;
            }

            return null;
        }

        private void PruneDestroyedLogs()
        {
            for (int i = _slungLogs.Count - 1; i >= 0; i--)
            {
                if (_slungLogs[i] == null || _slungLogs[i].IsSold)
                {
                    _slungLogs.RemoveAt(i);
                }
            }
        }
    }
}
