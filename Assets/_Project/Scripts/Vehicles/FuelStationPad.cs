using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Machines;

namespace DeforestTheForest.Vehicles
{
    /// <summary>Which vehicles a pad serves. Truck pumps are <see cref="GroundOnly"/>, the roof helipad pump is <see cref="AircraftOnly"/>.</summary>
    public enum FuelPadFilter
    {
        Any = 0,
        GroundOnly = 1,
        AircraftOnly = 2
    }

    /// <summary>
    /// Fuel station pad: refuels every <see cref="IFuelConsumer"/> parked on the pad (hold [R] while driving one, or toggle
    /// auto-fill) at 60 L/s; a Tankwagen's cargo tank refills at 250 L/s.
    /// <para>Bound to a <see cref="GarageDieselSilo"/> (placeable garage) the pad draws litres from that silo only, never
    /// charges money (diesel is bought at the garage laptop) and blocks with a clear message when the silo is empty.
    /// Without a silo the legacy behaviour applies: BioFuel (1 = 40 L) first, then $0.40/L from the wallet.</para>
    /// </summary>
    public sealed class FuelStationPad : MonoBehaviour
    {
        private const int OverlapBufferSize = 32;
        private const float ScanInterval = 0.25f;
        private const float PaymentBatchLiters = 10f;

        [SerializeField] private VehicleFuelConfigSO config;
        [SerializeField] private EconomyManager economy;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private Vector3 padCenterOffset = new Vector3(0f, 1.25f, 0f);
        [SerializeField] private bool overridePadSize;
        [SerializeField] private Vector3 padSizeOverride = new Vector3(5f, 2.5f, 6f);
        [SerializeField] private bool autoFill;
        [SerializeField] private KeyCode refuelKey = KeyCode.R;
        [Tooltip("Garage silo this pad draws from. Empty = legacy paid mode (BioFuel / money).")]
        [SerializeField] private GarageDieselSilo silo;
        [SerializeField] private FuelPadFilter filter = FuelPadFilter.Any;

        private const float DispenseHoldSeconds = 0.35f;
        private const float BlockedMessageIntervalSeconds = 2.5f;

        private static readonly List<FuelStationPad> Pads = new List<FuelStationPad>();

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];
        private readonly List<IFuelConsumer> _inside = new List<IFuelConsumer>(8);
        private float _scanTimer;
        private float _lookupTimer;
        private float _prepaidLiters;
        private string _status = string.Empty;
        private float _lastDispenseTime = -10f;
        private float _lastFlowLitersPerSecond;
        private float _nextBlockedMessageTime;
        private bool _blockedEmpty;
        private IFuelConsumer _lastServed;

        public static IReadOnlyList<FuelStationPad> AllPads => Pads;

        /// <summary>Raised (throttled) when a vehicle on the pad cannot be served, e.g. empty silo or wrong vehicle type.</summary>
        public static event System.Action<FuelStationPad, string> RefuelBlocked;

        public GarageDieselSilo Silo => silo;
        public FuelPadFilter Filter => filter;
        public bool IsGarageBound => silo != null;
        public bool IsBlockedEmpty => _blockedEmpty;
        public bool IsDispensing => Time.time - _lastDispenseTime < DispenseHoldSeconds;
        public float FlowLitersPerSecond => IsDispensing ? _lastFlowLitersPerSecond : 0f;
        public IFuelConsumer LastServedConsumer => _lastServed is UnityEngine.Object served && served == null ? null : _lastServed;
        public KeyCode RefuelKey => refuelKey;

        /// <summary>Binds the pad to a garage tank at runtime (prefab builder / garage placement).</summary>
        public void BindToSilo(GarageDieselSilo source, FuelPadFilter padFilter, Vector3 size, Vector3 centerOffset)
        {
            silo = source;
            filter = padFilter;
            overridePadSize = true;
            padSizeOverride = size;
            padCenterOffset = centerOffset;
        }

        /// <summary>True when <paramref name="consumer"/> may use this pad; otherwise <paramref name="reason"/> explains why not.</summary>
        public bool Accepts(IFuelConsumer consumer, out string reason)
        {
            reason = string.Empty;
            if (consumer == null)
            {
                return false;
            }

            VehicleFuelComponent fuel = consumer as VehicleFuelComponent;
            bool aircraft = fuel != null && fuel.IsAircraft;
            if (filter == FuelPadFilter.GroundOnly && aircraft)
            {
                reason = "Hubschrauber tanken am Heli-Pad auf dem Dach.";
                return false;
            }

            if (filter == FuelPadFilter.AircraftOnly && !aircraft)
            {
                reason = "Heli-Pumpe: nur für Luftfahrzeuge.";
                return false;
            }

            return true;
        }

        public bool AutoFill
        {
            get => autoFill;
            set => autoFill = value;
        }

        public string StatusText => _status;
        public IReadOnlyList<IFuelConsumer> ConsumersInside => _inside;
        public Vector3 PadSize => overridePadSize ? padSizeOverride : Cfg.stationPadSize;
        private VehicleFuelConfigSO Cfg => config != null ? config : VehicleFuelConfigSO.Active;

        public static FuelStationPad FindNearest(Vector3 position, float maxDistance = float.MaxValue)
        {
            FuelStationPad best = null;
            float bestSqr = maxDistance * maxDistance;
            for (int i = 0; i < Pads.Count; i++)
            {
                if (Pads[i] == null)
                {
                    continue;
                }

                float sqr = (Pads[i].transform.position - position).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = Pads[i];
                }
            }

            return best;
        }

        private void OnEnable()
        {
            if (!Pads.Contains(this))
            {
                Pads.Add(this);
            }
        }

        private void OnDisable()
        {
            Pads.Remove(this);
            _inside.Clear();
        }

        public bool IsInside(IFuelConsumer consumer)
        {
            return consumer != null && _inside.Contains(consumer);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = ScanInterval;
                ScanPad();
            }

            if (_inside.Count == 0)
            {
                return;
            }

            bool manual = GameInput.GetKey(refuelKey) && VehicleAgent.ActiveDriver != null;
            if (!autoFill && !manual)
            {
                return;
            }

            if (silo == null)
            {
                ResolveManagers(dt);
            }

            IFuelConsumer driverConsumer = manual ? VehicleAgent.ActiveDriver.GetComponent<VehicleFuelComponent>() : null;
            for (int i = 0; i < _inside.Count; i++)
            {
                IFuelConsumer consumer = _inside[i];
                if (consumer == null || (!autoFill && !ReferenceEquals(consumer, driverConsumer)))
                {
                    continue;
                }

                Refuel(consumer, dt);
            }
        }

        private void ScanPad()
        {
            _inside.Clear();
            Vector3 size = PadSize;
            Vector3 center = transform.TransformPoint(padCenterOffset);
            int count = Physics.OverlapBoxNonAlloc(center, size * 0.5f, _hits, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = _hits[i];
                if (hit == null)
                {
                    continue;
                }

                IFuelConsumer consumer = hit.GetComponentInParent<IFuelConsumer>();
                if (consumer != null && !_inside.Contains(consumer))
                {
                    _inside.Add(consumer);
                }
            }
        }

        private void ResolveManagers(float dt)
        {
            if ((economy != null && gameManager != null) || (_lookupTimer -= dt) > 0f)
            {
                return;
            }

            _lookupTimer = 2f;
            if (economy == null)
            {
                economy = FindFirstObjectByType<EconomyManager>();
            }

            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
            }
        }

        /// <summary>Delivers up to rate*dt liters to <paramref name="consumer"/>; returns liters delivered.</summary>
        public float Refuel(IFuelConsumer consumer, float dt)
        {
            if (consumer == null || dt <= 0f)
            {
                return 0f;
            }

            if (silo != null)
            {
                return RefuelFromSilo(consumer, dt);
            }

            float delivered = 0f;
            float driveWant = Mathf.Min(consumer.MissingFuelLiters, Cfg.stationRefuelLitersPerSecond * dt);
            if (driveWant > 0.0001f)
            {
                float paid = ReservePaidLiters(driveWant);
                if (paid > 0f)
                {
                    float accepted = consumer.ReceiveFuel(paid);
                    _prepaidLiters += paid - accepted;
                    delivered += accepted;
                }
            }

            VehicleFuelComponent fuel = consumer as VehicleFuelComponent;
            if (fuel != null && fuel.HasCargoTank)
            {
                float cargoWant = Mathf.Min(fuel.CargoDieselCapacity - fuel.CargoDieselLiters, Cfg.stationTankerFillLitersPerSecond * dt);
                if (cargoWant > 0.0001f)
                {
                    float paid = ReservePaidLiters(cargoWant);
                    if (paid > 0f)
                    {
                        float accepted = fuel.ReceiveCargoDiesel(paid);
                        _prepaidLiters += paid - accepted;
                        delivered += accepted;
                    }
                }
            }

            if (delivered > 0f)
            {
                _status = consumer.ConsumerDisplayName + ": " + consumer.CurrentFuelLiters.ToString("0") + " / " + consumer.MaxFuelLiters.ToString("0") + " L";
            }

            return delivered;
        }

        private float RefuelFromSilo(IFuelConsumer consumer, float dt)
        {
            if (!Accepts(consumer, out string reason))
            {
                ReportBlocked(reason, silo.IsEmpty);
                return 0f;
            }

            float delivered = 0f;
            bool blocked = false;
            float driveWant = Mathf.Min(consumer.MissingFuelLiters, Cfg.stationRefuelLitersPerSecond * dt);
            if (driveWant > 0.0001f)
            {
                float drawn = silo.TryDraw(driveWant);
                if (drawn <= 0.0001f)
                {
                    blocked = true;
                }
                else
                {
                    float accepted = consumer.ReceiveFuel(drawn);
                    silo.Refund(drawn - accepted);
                    delivered += accepted;
                }
            }

            VehicleFuelComponent fuel = consumer as VehicleFuelComponent;
            if (!blocked && fuel != null && fuel.HasCargoTank)
            {
                float cargoWant = Mathf.Min(fuel.CargoDieselCapacity - fuel.CargoDieselLiters, Cfg.stationTankerFillLitersPerSecond * dt);
                if (cargoWant > 0.0001f)
                {
                    float drawn = silo.TryDraw(cargoWant);
                    if (drawn <= 0.0001f)
                    {
                        blocked = true;
                    }
                    else
                    {
                        float accepted = fuel.ReceiveCargoDiesel(drawn);
                        silo.Refund(drawn - accepted);
                        delivered += accepted;
                    }
                }
            }

            if (blocked && delivered <= 0.0001f)
            {
                ReportBlocked(silo.EmptyMessage, true);
                return 0f;
            }

            _blockedEmpty = false;
            if (delivered > 0f)
            {
                _lastDispenseTime = Time.time;
                _lastFlowLitersPerSecond = delivered / dt;
                _lastServed = consumer;
                GarageLedger.RecordDispensed(delivered);
                _status = consumer.ConsumerDisplayName + ": " + consumer.CurrentFuelLiters.ToString("0") + " / " + consumer.MaxFuelLiters.ToString("0") + " L";
            }

            return delivered;
        }

        private void ReportBlocked(string message, bool emptySilo)
        {
            _blockedEmpty = emptySilo;
            _status = message;
            if (Time.unscaledTime < _nextBlockedMessageTime)
            {
                return;
            }

            _nextBlockedMessageTime = Time.unscaledTime + BlockedMessageIntervalSeconds;
            RefuelBlocked?.Invoke(this, message);
        }

        /// <summary>Returns liters (<= wanted) that are paid for, buying BioFuel units or money batches as needed.</summary>
        private float ReservePaidLiters(float wanted)
        {
            if (_prepaidLiters < wanted)
            {
                TryBuyBatch(wanted - _prepaidLiters);
            }

            float use = Mathf.Min(wanted, _prepaidLiters);
            _prepaidLiters -= use;
            return use;
        }

        private void TryBuyBatch(float neededLiters)
        {
            VehicleFuelConfigSO cfg = Cfg;
            if (gameManager != null && !string.IsNullOrEmpty(cfg.bioFuelResourceId)
                && gameManager.TryConsumeResource(cfg.bioFuelResourceId, 1d))
            {
                _prepaidLiters += cfg.litersPerBioFuel;
                _status = "BioFuel: +" + cfg.litersPerBioFuel.ToString("0") + " L";
                return;
            }

            float batch = Mathf.Max(neededLiters, Mathf.Min(PaymentBatchLiters, 1000f));
            double cost = batch * cfg.stationPricePerLiter;
            if (economy != null && economy.TrySpend(cost))
            {
                _prepaidLiters += batch;
                return;
            }

            if (economy != null && economy.CurrentMoney > 0d && cfg.stationPricePerLiter > 0d)
            {
                float affordable = (float)(economy.CurrentMoney / cfg.stationPricePerLiter);
                if (affordable >= 0.5f && economy.TrySpend(affordable * cfg.stationPricePerLiter))
                {
                    _prepaidLiters += affordable;
                    return;
                }
            }

            _status = "Nicht genug Geld zum Tanken";
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.7f, 0.1f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(padCenterOffset, PadSize);
        }
#endif
    }
}
