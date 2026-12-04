using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 3 Biomass Bulk Tipper (400-650 units = 40-65 m³ of wood chips, wood pellets, or peat biomass).
    /// [G] opens the top fill hatch and vacuums bulk cargo from adjacent <see cref="MobileChipperModule"/>s,
    /// swamp peat / debris <see cref="HarvestableNode"/>s, or factory outputs. [F] runs the hydraulic tipper
    /// animation (<see cref="VehicleAnimatorController.SetTipper"/>) and discharges into a <see cref="SellZone"/>,
    /// factory input, or <see cref="GameManager"/> inventory.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BiomassBulkModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float LoadInterval = 0.25f;
        private const float TipperDuration = 1.8f;
        private const float ChipperPullRadius = 7.5f;
        private const float FactoryRadius = 6.5f;
        private const float SellZoneRadius = 7.5f;

        private static readonly string[] BulkResourceIds =
        {
            FactoryItemIds.WoodChips,
            FactoryItemIds.PeatBiomass,
            "wood_pellets"
        };

        private readonly Dictionary<string, int> _bulk = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _loadingActive;
        private bool _tippingActive;
        private bool _tipDischarged;
        private float _tipTimer;
        private float _loadTimer;
        private EconomyManager _economy;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.BiomassBulk;
        public override bool IsWorking => _loadingActive || _tippingActive;
        public bool IsLoadingActive => _loadingActive;
        public bool IsTippingActive => _tippingActive;

        public int Capacity => Upgrades != null
            ? Mathf.Max(100, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(100, Definition.baseCargoCapacity) : 400);

        public int TotalUnits
        {
            get
            {
                int sum = 0;
                foreach (KeyValuePair<string, int> pair in _bulk)
                {
                    sum += Mathf.Max(0, pair.Value);
                }

                return sum;
            }
        }

        public int FreeUnits => Mathf.Max(0, Capacity - TotalUnits);

        public float LoadRadiusMeters => Upgrades != null && Upgrades.HopperRadiusMeters > 1f
            ? Upgrades.HopperRadiusMeters
            : (Definition != null && Definition.workRangeMeters > 1f ? Definition.workRangeMeters : 6.0f);

        public override float CargoFill01 => Capacity > 0 ? Mathf.Clamp01((float)TotalUnits / Capacity) : 0f;

        public override float WorkProgress01 => _tippingActive
            ? Mathf.Clamp01(_tipTimer / TipperDuration)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                float m3 = TotalUnits * 0.1f;
                float maxM3 = Capacity * 0.1f;
                if (_tippingActive)
                {
                    return $"Kippmulde entlädt ({Mathf.RoundToInt(WorkProgress01 * 100f)}%)";
                }

                string state = _loadingActive ? "Luke offen / Laden" : "Bereit";
                return $"{m3:0.0}/{maxM3:0.0} m³ Biomasse  ·  {state}";
            }
        }

        public override void OnExited()
        {
            base.OnExited();
            _loadingActive = false;
            Animator?.SetFillHatchOpen(false);
        }

        public override bool TryPrimaryAction()
        {
            if (_tippingActive)
            {
                return false;
            }

            if (!_loadingActive && !CanWork)
            {
                return false;
            }

            _loadingActive = !_loadingActive;
            Animator?.SetFillHatchOpen(_loadingActive);
            if (_loadingActive)
            {
                _loadTimer = 0f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (_tippingActive || TotalUnits <= 0 || !CanWork)
            {
                return false;
            }

            _loadingActive = false;
            Animator?.SetFillHatchOpen(false);
            _tippingActive = true;
            _tipDischarged = false;
            _tipTimer = 0f;
            Animator?.SetTipper(1f);
            return true;
        }

        /// <summary>Accepts bulk biomass transferred from a chipper or station. Returns accepted units.</summary>
        public int TryAcceptBulk(string resourceId, int amount)
        {
            if (amount <= 0 || !IsAcceptedBulk(resourceId))
            {
                return 0;
            }

            int take = Mathf.Min(amount, FreeUnits);
            if (take <= 0)
            {
                return 0;
            }

            _bulk.TryGetValue(resourceId, out int current);
            _bulk[resourceId] = current + take;
            return take;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (_tippingActive)
            {
                TickTipper(dt);
                return;
            }

            if (!_loadingActive)
            {
                return;
            }

            if (!CanWork || !IsBoarded)
            {
                _loadingActive = false;
                Animator?.SetFillHatchOpen(false);
                return;
            }

            _loadTimer -= dt;
            if (_loadTimer <= 0f)
            {
                _loadTimer = LoadInterval;
                PullNearbyBiomass();
            }
        }

        private void TickTipper(float dt)
        {
            _tipTimer += dt;

            if (!_tipDischarged && _tipTimer >= TipperDuration * 0.72f)
            {
                _tipDischarged = true;
                DischargeBulkCargo();
            }

            if (_tipTimer >= TipperDuration + 0.6f)
            {
                _tippingActive = false;
                _tipTimer = 0f;
                Animator?.SetTipper(0f);
            }
        }

        private void PullNearbyBiomass()
        {
            if (FreeUnits <= 0)
            {
                return;
            }

            float radius = Mathf.Max(LoadRadiusMeters, ChipperPullRadius);
            int count = Physics.OverlapSphereNonAlloc(transform.position, radius, _hits);

            for (int i = 0; i < count && FreeUnits > 0; i++)
            {
                if (_hits[i] == null) continue;

                MobileChipperModule chipper = _hits[i].GetComponentInParent<MobileChipperModule>();
                if (chipper != null && chipper.ChipUnits > 0)
                {
                    int drawn = chipper.TryDrawChips(Mathf.Min(15, FreeUnits));
                    if (drawn > 0)
                    {
                        TryAcceptBulk(FactoryItemIds.WoodChips, drawn);
                    }
                    continue;
                }

                HarvestableNode node = _hits[i].GetComponentInParent<HarvestableNode>();
                if (node != null && !node.IsDepleted && node.Definition != null)
                {
                    ResourceNodeType nt = node.Definition.NodeType;
                    if (nt == ResourceNodeType.SwampPeatMound || nt == ResourceNodeType.DebrisBarkPile)
                    {
                        if (node.CanBeChopped)
                        {
                            node.ApplyChopHit(new ToolHitInfo
                            {
                                Instigator = gameObject,
                                Category = ToolCategory.Axe,
                                Power = 60f,
                                ToolTier = 3,
                                HitPoint = node.transform.position,
                                HitNormal = Vector3.up,
                                HitDirection = transform.forward
                            });
                        }
                        else
                        {
                            node.Interact(gameObject);
                        }

                        string resId = nt == ResourceNodeType.SwampPeatMound
                            ? FactoryItemIds.PeatBiomass
                            : FactoryItemIds.WoodChips;
                        TryAcceptBulk(resId, 4);
                    }
                }
            }

            PullFromNearbyMachines();
        }

        private void PullFromNearbyMachines()
        {
            if (FreeUnits <= 0) return;
            ResolveWorldManagers();
            if (_factory == null) return;

            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;

            for (int i = 0; i < machines.Count && FreeUnits > 0; i++)
            {
                ProcessingMachine machine = machines[i];
                if (machine == null || machine.OutputCount <= 0 || machine.IsAutoSeller) continue;
                if ((machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                string resId = FactoryItemIds.ToResourceId(machine.OutputStoredType);
                if (!IsAcceptedBulk(resId)) continue;

                int taken = machine.TryPullOutput(machine.OutputStoredType, Mathf.Min(16, FreeUnits));
                if (taken > 0)
                {
                    TryAcceptBulk(resId, taken);
                }
            }
        }

        private void DischargeBulkCargo()
        {
            if (TotalUnits <= 0) return;

            if (TrySellInNearbyZone())
            {
                return;
            }

            if (TryFeedNearbyFactory())
            {
                if (TotalUnits <= 0) return;
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                foreach (KeyValuePair<string, int> pair in _bulk)
                {
                    if (pair.Value > 0)
                    {
                        _gameManager.AddResource(pair.Key, pair.Value);
                    }
                }
            }

            _bulk.Clear();
        }

        private bool TrySellInNearbyZone()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, SellZoneRadius, _hits);
            SellZone zone = null;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null) break;
            }

            if (zone == null) return false;

            ResolveWorldManagers();
            double totalMoney = 0d;
            int totalSold = 0;
            foreach (KeyValuePair<string, int> pair in _bulk)
            {
                if (pair.Value <= 0) continue;
                totalMoney += GetBulkUnitValue(pair.Key) * pair.Value;
                totalSold += pair.Value;
            }
            _bulk.Clear();

            if (_economy != null && totalMoney > 0d)
            {
                _economy.AddMoney(totalMoney, $"{totalSold * 0.1f:0.0} m³ Biomasse", zone.transform.position + Vector3.up);
            }

            return true;
        }

        private bool TryFeedNearbyFactory()
        {
            ResolveWorldManagers();
            if (_factory == null) return false;

            int moved = 0;
            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;

            List<string> keys = new List<string>(_bulk.Keys);
            for (int k = 0; k < keys.Count; k++)
            {
                string resId = keys[k];
                int qty = _bulk[resId];
                FactoryItemType type = FactoryItemIds.FromResourceId(resId);
                if (type == FactoryItemType.None || qty <= 0) continue;

                for (int m = 0; m < machines.Count && qty > 0; m++)
                {
                    ProcessingMachine machine = machines[m];
                    if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                    while (qty > 0 && machine.TryAcceptInput(type, 1))
                    {
                        qty--;
                        moved++;
                    }
                }

                if (qty <= 0) _bulk.Remove(resId);
                else _bulk[resId] = qty;
            }

            return moved > 0;
        }

        private double GetBulkUnitValue(string resourceId)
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
                case FactoryItemIds.PeatBiomass: return 9d;
                default: return 5d;
            }
        }

        private static bool IsAcceptedBulk(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId)) return false;
            for (int i = 0; i < BulkResourceIds.Length; i++)
            {
                if (string.Equals(BulkResourceIds[i], resourceId, StringComparison.OrdinalIgnoreCase))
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
            foreach (KeyValuePair<string, int> pair in _bulk)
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
            _bulk.Clear();
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++)
            {
                if (saved[i].count > 0 && IsAcceptedBulk(saved[i].resourceId))
                {
                    TryAcceptBulk(saved[i].resourceId, saved[i].count);
                }
            }
        }
    }
}
