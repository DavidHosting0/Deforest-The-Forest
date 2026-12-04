using System;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles
{
    public enum VehicleFuelState
    {
        Nominal = 0,
        Low = 1,
        Critical = 2,
        Empty = 3
    }

    /// <summary>
    /// Diesel tank for one vehicle: L/100km (driven distance, load and terrain scaled) and L/hr (work, aircraft, idle)
    /// consumption, low/critical/empty states, ground limp mode, aircraft safe auto-rotation, refueling
    /// (<see cref="IFuelConsumer"/>), the Tankwagen cargo diesel tank and the emergency tow.
    /// Self-contained: motion is measured from the transform and occupancy from a sibling <see cref="VehicleAgent"/>,
    /// so no shared script has to call into it.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(50)]
    public sealed class VehicleFuelComponent : MonoBehaviour, IFuelConsumer
    {
        private const float TeleportGuardMeters = 40f;
        private const float MovingMetersPerSecond = 0.15f;
        private const float AirborneHeightMeters = 1.0f;
        private const float SurfaceSampleInterval = 0.2f;

        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField] private VehicleFuelConfigSO config;
        [SerializeField] private Transform fuelCapAnchor;
        [Tooltip("Where the emergency tow drops the vehicle (garage pad). Optional.")]
        [SerializeField] private Transform towDestination;
        [SerializeField] private float currentFuelLiters = -1f;
        [SerializeField] private float cargoDieselLiters;

        private VehicleUpgradeComponent _upgrades;
        private VehicleDamageComponent _damage;
        private VehicleAgent _agent;
        private IVehicleFunctionModule[] _modules = Array.Empty<IVehicleFunctionModule>();
        private bool _occupiedOverride;
        private bool _subscribed;
        private float _unoccupiedTimer;
        private bool _engineRunning;
        private bool _hasLastPos;
        private Vector3 _lastPos;
        private float _surfaceMult = 1f;
        private float _surfaceTimer;
        private float _burnRateLitersPerSecond;
        private float _smoothedBurn;
        private VehicleFuelState _state = VehicleFuelState.Nominal;
        private float _lastBroadcastFuel = -1f;

        public event Action<float, float> OnFuelChanged;
        public event Action<VehicleFuelState> OnFuelStateChanged;
        public event Action<VehicleFuelState, string> OnFuelWarning;
        public event Action<float> OnCargoDieselChanged;
        public event Action OnEmergencyTow;

        public VehicleDefinitionSO Definition => definition;
        public VehicleFuelConfigSO Config => config != null ? config : VehicleFuelConfigSO.Active;
        public VehicleFuelState State => _state;
        public bool IsEmpty => _state == VehicleFuelState.Empty;
        public bool IsLow => _state >= VehicleFuelState.Low;
        public bool IsCritical => _state >= VehicleFuelState.Critical;
        public bool IsEngineRunning => _engineRunning;
        public bool IsOccupied => _occupiedOverride || (_agent != null && _agent.IsBoarded);
        public bool IsAircraft => definition != null && definition.isAircraft;

        /// <summary>Tank fill 0..1.</summary>
        public float Fill01 => MaxFuelLiters > 0.01f ? Mathf.Clamp01(currentFuelLiters / MaxFuelLiters) : 0f;

        /// <summary>Smoothed burn in liters per real second (HUD burn-rate indicator).</summary>
        public float BurnRateLitersPerSecond => _smoothedBurn;

        /// <summary>1 normally; <c>limpSpeedFraction</c> (0.15) for ground vehicles with an empty tank.</summary>
        public float SpeedLimitMultiplier
        {
            get
            {
                float fuelLimit = (IsEmpty && !IsAircraft) ? Config.limpSpeedFraction : 1f;
                return _damage != null ? fuelLimit * _damage.SpeedMultiplier : fuelLimit;
            }
        }

        /// <summary>False when empty: active functions (winch, crane, harvester, pumps...) are disabled.</summary>
        public bool AllowsActiveWork => !IsEmpty;

        /// <summary>True for an empty aircraft: collective climb is disabled and the helicopter must descend at <see cref="AutoRotationDescentMps"/>.</summary>
        public bool ForcedAutoRotation => IsEmpty && IsAircraft;
        public bool CanLiftOff => !IsEmpty;
        public float AutoRotationDescentMps => Config.autoRotationDescentMps;

        public string StateMessage
        {
            get
            {
                switch (_state)
                {
                    case VehicleFuelState.Empty: return Config.emptyFuelMessage;
                    case VehicleFuelState.Low:
                    case VehicleFuelState.Critical: return Config.lowFuelMessage;
                    default: return string.Empty;
                }
            }
        }

        // IFuelConsumer
        public string ConsumerDisplayName => definition != null ? definition.GetDisplayName(true) : name;
        public Transform FuelCapAnchor => fuelCapAnchor != null ? fuelCapAnchor : transform;
        public float CurrentFuelLiters => currentFuelLiters;
        public float MaxFuelLiters => _upgrades != null && _upgrades.Definition == definition
            ? _upgrades.FuelTankLiters
            : (definition != null ? definition.driveTankCapacityLiters : 0f);
        public float MissingFuelLiters => Mathf.Max(0f, MaxFuelLiters - currentFuelLiters);
        public bool NeedsFuel => MissingFuelLiters > 0.5f;

        // Tankwagen cargo tank
        public bool HasCargoTank => definition != null && definition.functionType == VehicleFunctionType.TankerRefuel;
        public float CargoDieselLiters => cargoDieselLiters;
        public float CargoDieselCapacity
        {
            get
            {
                if (!HasCargoTank)
                {
                    return 0f;
                }

                return _upgrades != null && _upgrades.Definition == definition ? _upgrades.TankerCargoLiters : definition.secondaryCapacity;
            }
        }

        public void Initialize(VehicleDefinitionSO def, VehicleFuelConfigSO fuelConfig = null, float startFuelLiters = -1f, float startCargoDiesel = -1f)
        {
            definition = def;
            if (fuelConfig != null)
            {
                config = fuelConfig;
            }

            ResolveSiblings();
            currentFuelLiters = startFuelLiters >= 0f ? Mathf.Min(startFuelLiters, MaxFuelLiters) : MaxFuelLiters;
            cargoDieselLiters = HasCargoTank
                ? (startCargoDiesel >= 0f ? Mathf.Min(startCargoDiesel, CargoDieselCapacity) : CargoDieselCapacity)
                : 0f;
            RefreshState(announce: false);
            BroadcastFuel();
        }

        private void Awake()
        {
            ResolveSiblings();
            if (definition != null && currentFuelLiters < 0f)
            {
                currentFuelLiters = MaxFuelLiters;
                if (HasCargoTank && cargoDieselLiters <= 0f)
                {
                    cargoDieselLiters = CargoDieselCapacity;
                }
            }

            RefreshState(announce: false);
        }

        private void OnEnable()
        {
            ResolveSiblings();
            _hasLastPos = false;
        }

        private void OnDisable()
        {
            if (_subscribed && _agent != null)
            {
                _agent.OnBoardedChanged -= HandleBoardedChanged;
            }

            _subscribed = false;
        }

        private void ResolveSiblings()
        {
            _upgrades = GetComponent<VehicleUpgradeComponent>();
            _damage = GetComponent<VehicleDamageComponent>();
            _agent = GetComponent<VehicleAgent>();
            _modules = GetComponents<IVehicleFunctionModule>();
            if (fuelCapAnchor == null)
            {
                fuelCapAnchor = FindDeep(transform, "FuelCapAnchor");
            }

            if (_agent != null && !_subscribed)
            {
                _agent.OnBoardedChanged += HandleBoardedChanged;
                _subscribed = true;
            }
        }

        /// <summary>Re-reads module components (call after adding a function module at runtime).</summary>
        public void RefreshModules()
        {
            _modules = GetComponents<IVehicleFunctionModule>();
        }

        private void HandleBoardedChanged(bool boarded)
        {
            if (boarded)
            {
                _unoccupiedTimer = 0f;
                if (_state >= VehicleFuelState.Low)
                {
                    OnFuelWarning?.Invoke(_state, StateMessage);
                }
            }
        }

        /// <summary>Manual occupancy override (used when no VehicleAgent drives boarding, e.g. tests or AI haulers).</summary>
        public void SetOccupied(bool occupied)
        {
            _occupiedOverride = occupied;
            if (occupied)
            {
                _unoccupiedTimer = 0f;
            }
        }

        // ------------------------------------------------------------------ simulation

        private void Update()
        {
            if (definition == null)
            {
                return;
            }

            float dt = Time.deltaTime;
            Vector3 pos = transform.position;
            float distance = 0f;
            if (_hasLastPos)
            {
                distance = Vector3.Distance(pos, _lastPos);
                if (distance > TeleportGuardMeters)
                {
                    distance = 0f;
                }
            }

            _lastPos = pos;
            _hasLastPos = true;
            if (dt <= 0f)
            {
                return;
            }

            bool occupied = IsOccupied;
            bool working = false;
            bool keepsRunning = false;
            float cargoFill = 0f;
            for (int i = 0; i < _modules.Length; i++)
            {
                IVehicleFunctionModule module = _modules[i];
                if (module == null)
                {
                    continue;
                }

                if (module.IsWorking)
                {
                    working = true;
                    keepsRunning |= module.KeepsEngineRunningUnoccupied;
                }

                cargoFill = Mathf.Max(cargoFill, module.CargoFill01);
            }

            if (working && IsEmpty)
            {
                working = false;
            }

            bool holdsEngine = occupied || (working && keepsRunning);
            if (holdsEngine)
            {
                _unoccupiedTimer = 0f;
            }
            else
            {
                _unoccupiedTimer += dt;
            }

            _engineRunning = holdsEngine || _unoccupiedTimer < Config.unoccupiedShutoffSeconds;
            if (!_engineRunning || IsEmpty)
            {
                _smoothedBurn = Mathf.Lerp(_smoothedBurn, 0f, 6f * dt);
                if (IsEmpty)
                {
                    _engineRunning = occupied;
                }

                return;
            }

            float speed = distance / dt;
            bool moving = speed > MovingMetersPerSecond;
            if (IsAircraft)
            {
                float ground = FlightSurfaceQuery.GetSurfaceHeight(pos);
                moving |= pos.y - ground > AirborneHeightMeters;
            }

            float consumptionMult = _upgrades != null && _upgrades.Definition == definition ? _upgrades.FuelConsumptionMultiplier : 1f;
            float burn = 0f;

            if (working)
            {
                float workRate = definition.workFuelLitersPerHour > 0f ? definition.workFuelLitersPerHour : definition.baseFuelConsumption;
                burn += Config.ComputeTimeBurn(dt, workRate * consumptionMult);
            }
            else if (!moving && occupied)
            {
                burn += Config.ComputeTimeBurn(dt, definition.idleFuelLitersPerHour * consumptionMult);
            }

            if (moving)
            {
                if (definition.UsesLitersPerHour)
                {
                    if (!working)
                    {
                        burn += Config.ComputeTimeBurn(dt, definition.baseFuelConsumption * consumptionMult);
                    }
                }
                else
                {
                    _surfaceTimer -= dt;
                    if (_surfaceTimer <= 0f)
                    {
                        _surfaceTimer = SurfaceSampleInterval;
                        _surfaceMult = IsAircraft ? 1f : WorldTerrainQuery.GetSurfaceSpeedMultiplier(pos, true);
                    }

                    burn += Config.ComputeDistanceBurn(distance, definition.baseFuelConsumption * consumptionMult, cargoFill, _surfaceMult);
                }
            }

            _smoothedBurn = Mathf.Lerp(_smoothedBurn, burn / dt, 4f * dt);
            if (burn > 0f)
            {
                ConsumeFuel(burn);
            }
        }

        private void ConsumeFuel(float liters)
        {
            float before = currentFuelLiters;
            currentFuelLiters = Mathf.Max(0f, currentFuelLiters - liters);
            if (!Mathf.Approximately(before, currentFuelLiters))
            {
                RefreshState(announce: true);
                BroadcastFuelThrottled();
            }
        }

        private void RefreshState(bool announce)
        {
            float max = Mathf.Max(0.01f, MaxFuelLiters);
            float fill = currentFuelLiters / max;
            VehicleFuelState next;
            if (currentFuelLiters <= 0.0001f)
            {
                next = VehicleFuelState.Empty;
            }
            else if (fill <= Config.criticalFuelFraction)
            {
                next = VehicleFuelState.Critical;
            }
            else if (fill <= Config.lowFuelFraction)
            {
                next = VehicleFuelState.Low;
            }
            else
            {
                next = VehicleFuelState.Nominal;
            }

            if (next == _state)
            {
                return;
            }

            VehicleFuelState previous = _state;
            _state = next;
            OnFuelStateChanged?.Invoke(next);
            if (announce && next > previous && IsOccupied)
            {
                OnFuelWarning?.Invoke(next, StateMessage);
            }
        }

        private void BroadcastFuel()
        {
            _lastBroadcastFuel = currentFuelLiters;
            OnFuelChanged?.Invoke(currentFuelLiters, MaxFuelLiters);
        }

        private void BroadcastFuelThrottled()
        {
            if (Mathf.Abs(currentFuelLiters - _lastBroadcastFuel) >= 0.05f || currentFuelLiters <= 0f)
            {
                BroadcastFuel();
            }
        }

        // ------------------------------------------------------------------ refueling

        /// <inheritdoc />
        public float ReceiveFuel(float liters)
        {
            if (liters <= 0f || definition == null)
            {
                return 0f;
            }

            float accepted = Mathf.Min(liters, MissingFuelLiters);
            if (accepted <= 0f)
            {
                return 0f;
            }

            currentFuelLiters += accepted;
            RefreshState(announce: false);
            BroadcastFuel();
            return accepted;
        }

        public void SetFuelLiters(float liters)
        {
            currentFuelLiters = Mathf.Clamp(liters, 0f, MaxFuelLiters);
            RefreshState(announce: false);
            BroadcastFuel();
        }

        public void SetFuelToFull() => SetFuelLiters(MaxFuelLiters);

        /// <summary>Emergency Jerrycan (25 L).</summary>
        public float UseJerrycan() => ReceiveFuel(Config.jerrycanLiters);

        /// <summary>Garage tow: charges the tow fee, refills a quarter tank and moves the vehicle to <see cref="towDestination"/> when set.</summary>
        public bool TryEmergencyTow(EconomyManager economy)
        {
            if (!IsEmpty)
            {
                return false;
            }

            double cost = Config.emergencyTowCost;
            if (economy != null && !economy.TrySpend(cost))
            {
                return false;
            }

            ReceiveFuel(MaxFuelLiters * 0.25f);
            if (towDestination != null)
            {
                transform.SetPositionAndRotation(towDestination.position, towDestination.rotation);
                _hasLastPos = false;
            }

            OnEmergencyTow?.Invoke();
            return true;
        }

        public void SetTowDestination(Transform destination) => towDestination = destination;

        // ------------------------------------------------------------------ Tankwagen cargo tank

        public float ReceiveCargoDiesel(float liters)
        {
            if (!HasCargoTank || liters <= 0f)
            {
                return 0f;
            }

            float accepted = Mathf.Min(liters, Mathf.Max(0f, CargoDieselCapacity - cargoDieselLiters));
            if (accepted > 0f)
            {
                cargoDieselLiters += accepted;
                OnCargoDieselChanged?.Invoke(cargoDieselLiters);
            }

            return accepted;
        }

        public float DrawCargoDiesel(float liters)
        {
            if (!HasCargoTank || liters <= 0f)
            {
                return 0f;
            }

            float taken = Mathf.Min(liters, cargoDieselLiters);
            if (taken > 0f)
            {
                cargoDieselLiters -= taken;
                OnCargoDieselChanged?.Invoke(cargoDieselLiters);
            }

            return taken;
        }

        public void SetCargoDieselLiters(float liters)
        {
            if (!HasCargoTank)
            {
                return;
            }

            cargoDieselLiters = Mathf.Clamp(liters, 0f, CargoDieselCapacity);
            OnCargoDieselChanged?.Invoke(cargoDieselLiters);
        }

        /// <summary>[T] inside the Tankwagen: moves up to 50 L from the cargo tank into its own drive tank.</summary>
        public float TransferCargoToDrive(float liters = -1f)
        {
            if (!HasCargoTank)
            {
                return 0f;
            }

            float request = liters > 0f ? liters : Config.tankerDriveTransferLiters;
            request = Mathf.Min(request, MissingFuelLiters, cargoDieselLiters);
            if (request <= 0f)
            {
                return 0f;
            }

            float accepted = ReceiveFuel(request);
            DrawCargoDiesel(accepted);
            return accepted;
        }

        /// <summary>Transfers diesel from this Tankwagen's cargo tank into any consumer; returns liters moved.</summary>
        public float PumpTo(IFuelConsumer target, float liters)
        {
            if (!HasCargoTank || target == null || ReferenceEquals(target, this) || liters <= 0f)
            {
                return 0f;
            }

            float amount = Mathf.Min(liters, cargoDieselLiters, target.MissingFuelLiters);
            if (amount <= 0f)
            {
                return 0f;
            }

            float accepted = target.ReceiveFuel(amount);
            DrawCargoDiesel(accepted);
            return accepted;
        }

        /// <summary>Aircraft helper: constrains requested vertical speed (empty = forced descent, no liftoff).</summary>
        public float ConstrainVerticalSpeed(float requestedMps, bool airborne)
        {
            if (!IsEmpty || !IsAircraft)
            {
                return requestedMps;
            }

            return airborne ? Config.autoRotationDescentMps : Mathf.Min(0f, requestedMps);
        }

        private static Transform FindDeep(Transform root, string childName)
        {
            if (root == null)
            {
                return null;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.name == childName)
                {
                    return child;
                }

                Transform nested = FindDeep(child, childName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }
    }
}
