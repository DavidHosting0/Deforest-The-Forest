using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 3 Mobile Chipper: runs stationary with engine active while unoccupied (<see cref="KeepsEngineRunningUnoccupied"/>).
    /// [G] toggles the chipper drum, ingesting nearby <see cref="BarkScrap"/>, brush/debris <see cref="HarvestableNode"/>s
    /// (3 wood_chips) and loose <see cref="LogPiece"/>s (4 wood_chips) within 4.5-7.9 m into a 100-200 unit (10-20 m³)
    /// bunker. [F] discharges wood chips to an adjacent <see cref="BiomassBulkModule"/>, factory machine, <see cref="SellZone"/>,
    /// or <see cref="GameManager"/> inventory.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MobileChipperModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float BaseChipInterval = 1.15f;
        private const int ChipsPerLog = 4;
        private const int ChipsPerDebris = 3;
        private const float BulkHandoffRadius = 7.0f;
        private const float FactoryRadius = 5.5f;
        private const float SellZoneRadius = 6.5f;

        [Header("Hopper")]
        [SerializeField] private Transform hopperOrigin = null;
        [SerializeField] private float defaultHopperRadius = 4.5f;

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _chipperActive;
        private int _chipUnits;
        private float _chipTimer;
        private EconomyManager _economy;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.MobileChipper;
        public override bool IsWorking => _chipperActive && CanWork;
        public override bool KeepsEngineRunningUnoccupied => _chipperActive;
        public bool IsChipperActive => _chipperActive;
        public int ChipUnits => _chipUnits;

        public int Capacity => Upgrades != null
            ? Mathf.Max(20, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(20, Definition.baseCargoCapacity) : 100);

        public float HopperRadiusMeters => Upgrades != null
            ? Mathf.Max(3f, Upgrades.HopperRadiusMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : defaultHopperRadius);

        public float ChipSpeedMultiplier => Upgrades != null
            ? Mathf.Max(0.5f, Upgrades.ChipSpeedMultiplier)
            : 1f;

        public override float CargoFill01 => Capacity > 0 ? Mathf.Clamp01((float)_chipUnits / Capacity) : 0f;

        public override float WorkProgress01
        {
            get
            {
                if (!IsWorking || _chipUnits >= Capacity)
                {
                    return 0f;
                }

                float interval = BaseChipInterval / ChipSpeedMultiplier;
                return interval > 0.01f ? Mathf.Clamp01(1f - _chipTimer / interval) : 0f;
            }
        }

        public override string HudStatusText
        {
            get
            {
                float cubicMeters = _chipUnits * 0.1f;
                float maxCubicMeters = Capacity * 0.1f;
                string state = _chipperActive ? "Häcksler EIN" : "Bereit";
                return $"{cubicMeters:0.0}/{maxCubicMeters:0.0} m³ Hackschnitzel  ·  {state}";
            }
        }

        public override bool TryPrimaryAction()
        {
            if (!_chipperActive && !CanWork)
            {
                return false;
            }

            _chipperActive = !_chipperActive;
            if (_chipperActive)
            {
                _chipTimer = 0.25f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (_chipUnits <= 0)
            {
                return false;
            }

            if (TryTransferToNearbyBiomassBulk())
            {
                return true;
            }

            if (TryFeedNearbyFactory())
            {
                return true;
            }

            if (TrySellInNearbyZone())
            {
                return true;
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                _gameManager.AddResource(FactoryItemIds.WoodChips, _chipUnits);
                _chipUnits = 0;
                return true;
            }

            return false;
        }

        /// <summary>Allows a parked <see cref="BiomassBulkModule"/> to draw wood chips from this bunker.</summary>
        public int TryDrawChips(int maxAmount)
        {
            if (maxAmount <= 0 || _chipUnits <= 0)
            {
                return 0;
            }

            int taken = Mathf.Min(maxAmount, _chipUnits);
            _chipUnits -= taken;
            return taken;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !_chipperActive)
            {
                return;
            }

            if (!CanWork)
            {
                _chipperActive = false;
                return;
            }

            if (_chipUnits >= Capacity)
            {
                return;
            }

            _chipTimer -= dt;
            if (_chipTimer > 0f)
            {
                return;
            }

            _chipTimer = BaseChipInterval / ChipSpeedMultiplier;
            IngestOneFeedstock();
        }

        private void IngestOneFeedstock()
        {
            Vector3 center = hopperOrigin != null ? hopperOrigin.position : transform.position;
            float radius = HopperRadiusMeters;
            int count = Physics.OverlapSphereNonAlloc(center, radius, _hits);

            // Priority 1: Bark scrap
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                BarkScrap bark = _hits[i].GetComponentInParent<BarkScrap>();
                if (bark != null && !bark.IsHeld && bark.CanBeSold)
                {
                    bark.OnSold();
                    AddChips(ChipsPerDebris);
                    return;
                }
            }

            // Priority 2: Undergrowth / DebrisBarkPile harvestable nodes
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                HarvestableNode node = _hits[i].GetComponentInParent<HarvestableNode>();
                if (node == null || node.IsDepleted || node.Definition == null) continue;

                ResourceNodeType nt = node.Definition.NodeType;
                if (nt == ResourceNodeType.DebrisBarkPile || nt == ResourceNodeType.UndergrowthBush)
                {
                    if (node.CanBeChopped)
                    {
                        node.ApplyChopHit(new ToolHitInfo
                        {
                            Instigator = gameObject,
                            Category = ToolCategory.Saw,
                            Power = 80f,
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

                    AddChips(ChipsPerDebris);
                    return;
                }
            }

            // Priority 3: Loose logs
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                LogPiece log = _hits[i].GetComponentInParent<LogPiece>();
                if (log != null && !log.IsHeld && !log.IsSold)
                {
                    log.OnSold();
                    AddChips(ChipsPerLog);
                    return;
                }
            }
        }

        private void AddChips(int amount)
        {
            _chipUnits = Mathf.Min(Capacity, _chipUnits + Mathf.Max(0, amount));
        }

        private bool TryTransferToNearbyBiomassBulk()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, BulkHandoffRadius, _hits);
            for (int i = 0; i < count && _chipUnits > 0; i++)
            {
                if (_hits[i] == null) continue;
                BiomassBulkModule bulk = _hits[i].GetComponentInParent<BiomassBulkModule>();
                if (bulk == null) continue;

                int accepted = bulk.TryAcceptBulk(FactoryItemIds.WoodChips, _chipUnits);
                if (accepted > 0)
                {
                    _chipUnits -= accepted;
                    return true;
                }
            }

            return false;
        }

        private bool TryFeedNearbyFactory()
        {
            ResolveWorldManagers();
            if (_factory == null) return false;

            int moved = 0;
            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;

            for (int m = 0; m < machines.Count && _chipUnits > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                while (_chipUnits > 0 && machine.TryAcceptInput(FactoryItemType.WoodChips, 1))
                {
                    _chipUnits--;
                    moved++;
                }
            }

            IReadOnlyList<ConveyorLine> belts = _factory.Belts;
            for (int b = 0; b < belts.Count && _chipUnits > 0; b++)
            {
                ConveyorLine belt = belts[b];
                if (belt == null || (belt.StartPoint - origin).sqrMagnitude > maxSqr) continue;

                while (_chipUnits > 0 && belt.CanAccept(FactoryItemType.WoodChips) && belt.TryEnqueue(FactoryItemType.WoodChips))
                {
                    _chipUnits--;
                    moved++;
                }
            }

            return moved > 0;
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
            double unitValue = _factory != null && _factory.Config != null
                ? _factory.Config.GetSaleValue(FactoryItemType.WoodChips)
                : 5d;
            if (unitValue <= 0d) unitValue = 5d;

            double earned = unitValue * _chipUnits;
            int sold = _chipUnits;
            _chipUnits = 0;

            if (_economy != null && earned > 0d)
            {
                _economy.AddMoney(earned, $"{sold}x Hackschnitzel", zone.transform.position + Vector3.up);
            }

            return true;
        }

        private void ResolveWorldManagers()
        {
            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            if (_factory == null) _factory = FindFirstObjectByType<FactoryManager>();
            if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into != null && _chipUnits > 0)
            {
                into.Add(new SavedCargoEntry
                {
                    kind = "resource",
                    resourceId = FactoryItemIds.WoodChips,
                    count = _chipUnits
                });
            }
        }

        public override void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved)
        {
            _chipUnits = 0;
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++)
            {
                if (saved[i].resourceId == FactoryItemIds.WoodChips && saved[i].count > 0)
                {
                    _chipUnits = Mathf.Min(Capacity, _chipUnits + saved[i].count);
                }
            }
        }
    }
}
