using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Base fuel station: refuels every <see cref="IFuelConsumer"/> parked on a 5 m x 6 m pad (hold [R] while driving one,
    /// or toggle auto-fill) at 60 L/s, paying with BioFuel (1 = 40 L) first and then $0.40/L. A Tankwagen's cargo tank
    /// refills at 250 L/s. Place at (24, 0, -10) beside the Garage.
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

        private static readonly List<FuelStationPad> Pads = new List<FuelStationPad>();

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];
        private readonly List<IFuelConsumer> _inside = new List<IFuelConsumer>(8);
        private float _scanTimer;
        private float _lookupTimer;
        private float _prepaidLiters;
        private string _status = string.Empty;

        public static IReadOnlyList<FuelStationPad> AllPads => Pads;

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

            ResolveManagers(dt);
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
