using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Special Container Truck (Container-LKW) logistics module: stores 40-120 units of finished goods across
    /// 1-2 container slots (<see cref="VehicleUpgradeComponent.ContainerSlots"/>). [G] sweeps finished outputs
    /// from adjacent <see cref="ProcessingMachine"/>s and <see cref="MobileSawmillModule"/>s; [F] sells at a
    /// <see cref="SellZone"/> or Auto-Seller with a +10% base bulk logistics bonus (up to +20% with Suspension
    /// upgrades, +2%/lv), feeds matching factory inputs, or deposits safely to <see cref="GameManager"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ContainerLogisticsModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float LoadSweepInterval = 0.28f;
        private const float MachineSweepRadius = 6.5f;
        private const float SellZoneRadius = 7.5f;
        private const float BaseBulkBonus = 0.10f;
        private const float BonusPerSuspensionLevel = 0.02f;
        private const float MaxBulkBonus = 0.20f;

        private static readonly string[] AcceptedGoods =
        {
            FactoryItemIds.Planks,
            FactoryItemIds.Paper,
            FactoryItemIds.Furniture,
            FactoryItemIds.BioFuel,
            FactoryItemIds.WoodChips,
            FactoryItemIds.Firewood,
            "wood_pellets",
            "chipboard"
        };

        private readonly Dictionary<string, int> _manifest = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _loadingActive;
        private float _sweepTimer;
        private EconomyManager _economy;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.ContainerLogistics;
        public override bool IsWorking => _loadingActive;
        public bool IsLoadingActive => _loadingActive;

        public int ContainerSlots => Upgrades != null ? Mathf.Max(1, Upgrades.ContainerSlots) : 1;

        public int Capacity => Upgrades != null
            ? Mathf.Max(20, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(20, Definition.baseCargoCapacity) : 40);

        public int TotalUnits
        {
            get
            {
                int sum = 0;
                foreach (KeyValuePair<string, int> pair in _manifest)
                {
                    sum += Mathf.Max(0, pair.Value);
                }

                return sum;
            }
        }

        public int FreeUnits => Mathf.Max(0, Capacity - TotalUnits);

        /// <summary>Bulk logistics sale bonus (+10% base, +2% per suspension slot level, capped at +20%).</summary>
        public float BulkSaleBonusFraction
        {
            get
            {
                int suspLevel = Upgrades != null ? Upgrades.GetLevel(2) : 0;
                return Mathf.Min(MaxBulkBonus, BaseBulkBonus + suspLevel * BonusPerSuspensionLevel);
            }
        }

        public override float CargoFill01 => Capacity > 0 ? Mathf.Clamp01((float)TotalUnits / Capacity) : 0f;

        public override string HudStatusText
        {
            get
            {
                int bonusPct = Mathf.RoundToInt(BulkSaleBonusFraction * 100f);
                string mode = _loadingActive ? "Beladen EIN" : "Bereit";
                return $"Container ({ContainerSlots}x): {TotalUnits}/{Capacity} (+{bonusPct}% Bonus)  ·  {mode}";
            }
        }

        public override void OnExited()
        {
            base.OnExited();
            _loadingActive = false;
        }

        public override bool TryPrimaryAction()
        {
            if (!_loadingActive && !CanWork)
            {
                return false;
            }

            _loadingActive = !_loadingActive;
            if (_loadingActive)
            {
                _sweepTimer = 0f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (TotalUnits <= 0)
            {
                return false;
            }

            if (TrySellWithBulkBonus())
            {
                return true;
            }

            if (TryFeedNearbyMachines())
            {
                return true;
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                foreach (KeyValuePair<string, int> pair in _manifest)
                {
                    if (pair.Value > 0)
                    {
                        _gameManager.AddResource(pair.Key, pair.Value);
                    }
                }

                _manifest.Clear();
                return true;
            }

            return false;
        }

        /// <summary>Accepts finished goods into the container manifest. Returns accepted unit count.</summary>
        public int TryAcceptCargo(string resourceId, int amount)
        {
            if (amount <= 0 || !IsAcceptedGood(resourceId))
            {
                return 0;
            }

            int take = Mathf.Min(amount, FreeUnits);
            if (take <= 0)
            {
                return 0;
            }

            _manifest.TryGetValue(resourceId, out int current);
            _manifest[resourceId] = current + take;
            return take;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !_loadingActive)
            {
                return;
            }

            if (!CanWork || !IsBoarded)
            {
                _loadingActive = false;
                return;
            }

            _sweepTimer -= dt;
            if (_sweepTimer <= 0f)
            {
                _sweepTimer = LoadSweepInterval;
                SweepNearbyOutputs();
            }
        }

        private void SweepNearbyOutputs()
        {
            if (FreeUnits <= 0)
            {
                return;
            }

            ResolveWorldManagers();
            Vector3 origin = transform.position;

            // 1. Pull from adjacent MobileSawmillModule racks
            int hitCount = Physics.OverlapSphereNonAlloc(origin, MachineSweepRadius, _hits);
            for (int i = 0; i < hitCount && FreeUnits > 0; i++)
            {
                if (_hits[i] == null) continue;
                MobileSawmillModule sawmill = _hits[i].GetComponentInParent<MobileSawmillModule>();
                if (sawmill != null && sawmill.PlankRackCount > 0)
                {
                    int pulled = sawmill.TryPullPlanks(Mathf.Min(8, FreeUnits));
                    if (pulled > 0)
                    {
                        TryAcceptCargo(FactoryItemIds.Planks, pulled);
                    }
                }
            }

            // 2. Pull finished outputs from placed factory machines
            if (_factory == null || FreeUnits <= 0)
            {
                return;
            }

            float maxSqr = MachineSweepRadius * MachineSweepRadius;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            for (int m = 0; m < machines.Count && FreeUnits > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || machine.OutputCount <= 0 || machine.IsAutoSeller) continue;
                if ((machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                string resId = FactoryItemIds.ToResourceId(machine.OutputStoredType);
                if (!IsAcceptedGood(resId)) continue;

                int taken = machine.TryPullOutput(machine.OutputStoredType, Mathf.Min(10, FreeUnits));
                if (taken > 0)
                {
                    TryAcceptCargo(resId, taken);
                }
            }
        }

        private bool TrySellWithBulkBonus()
        {
            Vector3 salePoint = transform.position;
            bool canSellHere = false;

            int count = Physics.OverlapSphereNonAlloc(transform.position, SellZoneRadius, _hits);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                SellZone zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null)
                {
                    canSellHere = true;
                    salePoint = zone.transform.position + Vector3.up;
                    break;
                }
            }

            ResolveWorldManagers();
            if (!canSellHere && _factory != null)
            {
                float maxSqr = MachineSweepRadius * MachineSweepRadius;
                IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
                for (int m = 0; m < machines.Count; m++)
                {
                    ProcessingMachine machine = machines[m];
                    if (machine != null && machine.IsAutoSeller && (machine.transform.position - transform.position).sqrMagnitude <= maxSqr)
                    {
                        canSellHere = true;
                        salePoint = machine.transform.position + Vector3.up;
                        break;
                    }
                }
            }

            if (!canSellHere)
            {
                return false;
            }

            double bonusMult = 1d + BulkSaleBonusFraction;
            double totalEarned = 0d;
            int totalSold = 0;

            foreach (KeyValuePair<string, int> pair in _manifest)
            {
                if (pair.Value <= 0) continue;
                totalEarned += Math.Ceiling(GetUnitSaleValue(pair.Key) * bonusMult) * pair.Value;
                totalSold += pair.Value;
            }

            _manifest.Clear();
            if (totalSold <= 0)
            {
                return false;
            }

            if (_economy != null && totalEarned > 0d)
            {
                int bonusPct = Mathf.RoundToInt(BulkSaleBonusFraction * 100f);
                _economy.AddMoney(totalEarned, $"Container-Verkauf ({totalSold}x, +{bonusPct}%)", salePoint);
            }

            return true;
        }

        private bool TryFeedNearbyMachines()
        {
            ResolveWorldManagers();
            if (_factory == null) return false;

            int moved = 0;
            float maxSqr = MachineSweepRadius * MachineSweepRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            List<string> keys = new List<string>(_manifest.Keys);

            for (int k = 0; k < keys.Count; k++)
            {
                string resId = keys[k];
                int qty = _manifest[resId];
                FactoryItemType type = FactoryItemIds.FromResourceId(resId);
                if (type == FactoryItemType.None || qty <= 0) continue;

                for (int m = 0; m < machines.Count && qty > 0; m++)
                {
                    ProcessingMachine machine = machines[m];
                    if (machine == null || machine.IsAutoSeller) continue;
                    if ((machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                    while (qty > 0 && machine.TryAcceptInput(type, 1))
                    {
                        qty--;
                        moved++;
                    }
                }

                if (qty <= 0) _manifest.Remove(resId);
                else _manifest[resId] = qty;
            }

            return moved > 0;
        }

        private double GetUnitSaleValue(string resourceId)
        {
            FactoryItemType type = FactoryItemIds.FromResourceId(resourceId);
            if (_factory != null && _factory.Config != null && type != FactoryItemType.None)
            {
                double val = _factory.Config.GetSaleValue(type);
                if (val > 0d) return val;
            }

            switch (resourceId)
            {
                case "wood_pellets": return 22d;
                case "chipboard": return 28d;
                case FactoryItemIds.Planks: return 14d;
                case FactoryItemIds.Paper: return 24d;
                case FactoryItemIds.Furniture: return 55d;
                case FactoryItemIds.BioFuel: return 32d;
                case FactoryItemIds.WoodChips: return 5d;
                case FactoryItemIds.Firewood: return 9d;
                default: return 15d;
            }
        }

        private bool IsAcceptedGood(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId)) return false;

            if (Definition != null && Definition.acceptedItems != null && Definition.acceptedItems.Length > 0)
            {
                FactoryItemType parsed = FactoryItemIds.FromResourceId(resourceId);
                for (int i = 0; i < Definition.acceptedItems.Length; i++)
                {
                    FactoryItemType accepted = Definition.acceptedItems[i];
                    if (accepted == FactoryItemType.None) continue;
                    if ((parsed != FactoryItemType.None && accepted == parsed) ||
                        string.Equals(FactoryItemIds.ToResourceId(accepted), resourceId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            for (int i = 0; i < AcceptedGoods.Length; i++)
            {
                if (string.Equals(AcceptedGoods[i], resourceId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void ResolveWorldManagers()
        {
            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            if (_factory == null) _factory = FindFirstObjectByType<FactoryManager>();
            if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into == null) return;
            foreach (KeyValuePair<string, int> pair in _manifest)
            {
                if (pair.Value > 0)
                {
                    into.Add(new SavedCargoEntry
                    {
                        kind = "resource",
                        resourceId = pair.Key,
                        count = pair.Value
                    });
                }
            }
        }

        public override void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved)
        {
            _manifest.Clear();
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++)
            {
                if (saved[i].count > 0 && IsAcceptedGood(saved[i].resourceId))
                {
                    TryAcceptCargo(saved[i].resourceId, saved[i].count);
                }
            }
        }
    }
}
