using System;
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
    /// Tier 1 multi-purpose bed for Tractor (6 mixed slots, 1 slot/log) and Pickup (2 logs or 4 small units,
    /// 2 small-unit slots per log). [G] toggles auto-collect of loose logs, bark, nearby harvest nodes, and factory
    /// outputs; [F] deposits into a nearby <see cref="RiverBridgeSite"/>, sells in a <see cref="SellZone"/>, feeds
    /// a <see cref="ProcessingMachine"/>/<see cref="ConveyorLine"/>, or unloads to ground/inventory.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MixedCargoModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float CollectInterval = 0.25f;
        private const float BridgeRadius = 9.0f;
        private const float SellZoneRadius = 6.5f;
        private const float FactoryRadius = 5.0f;

        private static readonly string[] DefaultAcceptedResources =
        {
            FactoryItemIds.Planks,
            FactoryItemIds.Stone,
            FactoryItemIds.WoodChips,
            FactoryItemIds.Firewood,
            FactoryItemIds.Paper,
            FactoryItemIds.Furniture,
            FactoryItemIds.BioFuel,
            FactoryItemIds.BranchesBark,
            FactoryItemIds.PeatBiomass,
            FactoryItemIds.ResinSap,
            FactoryItemIds.CharcoalWood,
            FactoryItemIds.MushroomsMoss,
            "wood_pellets",
            "chipboard"
        };

        [Header("Bed Layout")]
        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private Vector3 logSpacing = new Vector3(0.45f, 0.34f, 0f);
        [SerializeField] private float defaultCollectRadius = 4.2f;
        [SerializeField] private float unloadBackOffset = 3.0f;

        private readonly List<LogPiece> _logs = new List<LogPiece>(8);
        private readonly Dictionary<string, int> _resources = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _collectActive;
        private float _collectTimer;
        private int _virtualLogCount;
        private EconomyManager _economy;
        private UpgradeManager _playerUpgrades;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.MixedCargo;
        public override bool IsWorking => _collectActive;
        public bool IsCollectActive => _collectActive;

        /// <summary>Pickup uses 2 small-unit slots per log (capacity in small units = SecondaryCapacity).</summary>
        private bool UsesDualUnitManifest => Definition != null &&
            (string.Equals(Definition.vehicleId, "pickup", StringComparison.OrdinalIgnoreCase) ||
             Definition.secondaryCapacity > Definition.baseCargoCapacity);

        private int LogSlotWeight => UsesDualUnitManifest ? 2 : 1;

        public int UnitCapacity
        {
            get
            {
                if (UsesDualUnitManifest)
                {
                    if (Upgrades != null && Upgrades.SecondaryCapacity > 0)
                    {
                        return Upgrades.SecondaryCapacity;
                    }

                    return Definition != null && Definition.secondaryCapacity > 0
                        ? Definition.secondaryCapacity
                        : 4;
                }

                if (Upgrades != null)
                {
                    return Mathf.Max(1, Upgrades.CargoCapacity);
                }

                return Definition != null ? Mathf.Max(1, Definition.baseCargoCapacity) : 6;
            }
        }

        public int UsedUnits
        {
            get
            {
                int used = (_logs.Count + _virtualLogCount) * LogSlotWeight;
                foreach (KeyValuePair<string, int> pair in _resources)
                {
                    used += Mathf.Max(0, pair.Value);
                }

                return used;
            }
        }

        public int FreeUnits => Mathf.Max(0, UnitCapacity - UsedUnits);
        public int LogCount => _logs.Count + _virtualLogCount;
        public int ResourceUnitCount => UsedUnits - LogCount * LogSlotWeight;

        public float CollectRadius => Definition != null && Definition.workRangeMeters > 0.5f
            ? Definition.workRangeMeters
            : defaultCollectRadius;

        public override float CargoFill01 => UnitCapacity > 0 ? Mathf.Clamp01((float)UsedUnits / UnitCapacity) : 0f;

        public override string HudStatusText
        {
            get
            {
                string mode = _collectActive ? "Sammeln EIN" : "Bereit";
                return $"Ladung {UsedUnits}/{UnitCapacity} ({LogCount} Stämme, {ResourceUnitCount} Gut)  ·  {mode}";
            }
        }

        protected override void OnBound()
        {
            ResolveCargoAnchor();
        }

        public override void OnExited()
        {
            base.OnExited();
            _collectActive = false;
        }

        public override bool TryPrimaryAction()
        {
            if (!_collectActive && !CanWork)
            {
                return false;
            }

            _collectActive = !_collectActive;
            if (_collectActive)
            {
                _collectTimer = 0f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (UsedUnits <= 0)
            {
                return false;
            }

            if (TryDeliverToBridgeSite())
            {
                return true;
            }

            if (TrySellInNearbyZone())
            {
                return true;
            }

            if (TryFeedNearbyFactory())
            {
                return true;
            }

            UnloadToWorldAndInventory();
            return true;
        }

        public bool TryAcceptResource(string resourceId, int amount)
        {
            if (string.IsNullOrEmpty(resourceId) || amount <= 0 || !IsResourceAccepted(resourceId))
            {
                return false;
            }

            int take = Mathf.Min(amount, FreeUnits);
            if (take <= 0)
            {
                return false;
            }

            _resources.TryGetValue(resourceId, out int current);
            _resources[resourceId] = current + take;
            return true;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            PruneDestroyedLogs();

            if (!_collectActive)
            {
                return;
            }

            if (!CanWork || !IsBoarded)
            {
                _collectActive = false;
                return;
            }

            _collectTimer -= dt;
            if (_collectTimer > 0f)
            {
                return;
            }

            _collectTimer = CollectInterval;
            CollectNearby();
        }

        private void CollectNearby()
        {
            if (FreeUnits <= 0)
            {
                return;
            }

            int count = Physics.OverlapSphereNonAlloc(transform.position, CollectRadius, _hits);
            for (int i = 0; i < count && FreeUnits > 0; i++)
            {
                Collider col = _hits[i];
                if (col == null)
                {
                    continue;
                }

                if (FreeUnits >= LogSlotWeight)
                {
                    LogPiece log = col.GetComponentInParent<LogPiece>();
                    if (log != null && !log.IsHeld && !log.IsSold && !_logs.Contains(log))
                    {
                        LoadPhysicalLog(log);
                        continue;
                    }
                }

                BarkScrap bark = col.GetComponentInParent<BarkScrap>();
                if (bark != null && !bark.IsHeld && bark.CanBeSold && TryAcceptResource(FactoryItemIds.BranchesBark, 1))
                {
                    bark.OnSold();
                    continue;
                }

                HarvestableNode node = col.GetComponentInParent<HarvestableNode>();
                if (node != null && !node.IsDepleted && node.Definition != null)
                {
                    TryCollectFromNode(node);
                }
            }

            if (FreeUnits > 0)
            {
                PullFromNearbyMachines();
            }
        }

        private void LoadPhysicalLog(LogPiece log)
        {
            ResolveCargoAnchor();
            log.OnPickedUp(cargoAnchor);
            _logs.Add(log);
            RefreshLogLayout();
        }

        private void TryCollectFromNode(HarvestableNode node)
        {
            ResourceNodeDefinition def = node.Definition;
            if (def.NodeType == ResourceNodeType.StoneBoulder ||
                def.NodeType == ResourceNodeType.DebrisBarkPile ||
                def.NodeType == ResourceNodeType.UndergrowthBush ||
                def.NodeType == ResourceNodeType.SwampPeatMound ||
                def.NodeType == ResourceNodeType.MushroomMoss)
            {
                string resId = MapNodeTypeToResourceId(def.NodeType);
                if (!string.IsNullOrEmpty(resId) && FreeUnits > 0)
                {
                    if (node.CanBeChopped)
                    {
                        node.ApplyChopHit(new ToolHitInfo
                        {
                            Instigator = gameObject,
                            Category = ToolCategory.Axe,
                            Power = 25f,
                            ToolTier = Upgrades != null ? Upgrades.ToolTier : 2,
                            HitPoint = node.transform.position,
                            HitNormal = Vector3.up,
                            HitDirection = transform.forward
                        });
                    }
                    else
                    {
                        node.Interact(gameObject);
                    }

                    if (node.IsDepleted)
                    {
                        TryAcceptResource(resId, 1);
                    }
                }
            }
        }

        private void PullFromNearbyMachines()
        {
            ResolveWorldManagers();
            if (_factory == null)
            {
                return;
            }

            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            for (int i = 0; i < machines.Count && FreeUnits > 0; i++)
            {
                ProcessingMachine machine = machines[i];
                if (machine == null || machine.OutputCount <= 0 || machine.IsAutoSeller)
                {
                    continue;
                }

                if ((machine.transform.position - origin).sqrMagnitude > maxSqr)
                {
                    continue;
                }

                string resId = FactoryItemIds.ToResourceId(machine.OutputStoredType);
                if (!IsResourceAccepted(resId))
                {
                    continue;
                }

                int taken = machine.TryPullOutput(machine.OutputStoredType, FreeUnits);
                if (taken > 0)
                {
                    TryAcceptResource(resId, taken);
                }
            }
        }

        private bool TryDeliverToBridgeSite()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, BridgeRadius, _hits);
            RiverBridgeSite nearest = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                RiverBridgeSite site = _hits[i].GetComponentInParent<RiverBridgeSite>();
                if (site != null && !site.IsBuilt)
                {
                    float sqr = (site.transform.position - transform.position).sqrMagnitude;
                    if (sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        nearest = site;
                    }
                }
            }

            if (nearest == null)
            {
                return false;
            }

            bool hasBridgeMaterials =
                (_resources.TryGetValue(FactoryItemIds.Planks, out int planks) && planks > 0) ||
                (_resources.TryGetValue(FactoryItemIds.Stone, out int stone) && stone > 0);
            if (!hasBridgeMaterials)
            {
                return false;
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                if (_resources.TryGetValue(FactoryItemIds.Planks, out int p) && p > 0)
                {
                    _gameManager.AddResource(FactoryItemIds.Planks, p);
                    _resources.Remove(FactoryItemIds.Planks);
                }

                if (_resources.TryGetValue(FactoryItemIds.Stone, out int s) && s > 0)
                {
                    _gameManager.AddResource(FactoryItemIds.Stone, s);
                    _resources.Remove(FactoryItemIds.Stone);
                }
            }

            nearest.Interact(gameObject);
            return true;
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

            if (zone == null)
            {
                return false;
            }

            ResolveWorldManagers();
            float mult = _playerUpgrades != null ? _playerUpgrades.CurrentStats.LogValueMultiplier : 1f;
            int soldLogs = 0;
            double totalMoney = 0d;

            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _logs[i];
                _logs.RemoveAt(i);
                if (log == null || log.IsSold) continue;
                totalMoney += log.GetSaleValue(mult);
                log.OnSold();
                soldLogs++;
            }

            if (_virtualLogCount > 0)
            {
                totalMoney += Math.Ceiling(12d * Math.Max(0.01f, mult)) * _virtualLogCount;
                soldLogs += _virtualLogCount;
                _virtualLogCount = 0;
            }

            int soldUnits = 0;
            foreach (KeyValuePair<string, int> pair in _resources)
            {
                if (pair.Value <= 0) continue;
                totalMoney += GetResourceUnitSaleValue(pair.Key) * pair.Value;
                soldUnits += pair.Value;
            }
            _resources.Clear();

            if (soldLogs == 0 && soldUnits == 0)
            {
                return false;
            }

            if (_economy != null && totalMoney > 0d)
            {
                _economy.AddMoney(totalMoney, "Mischladung", zone.transform.position + Vector3.up);
            }

            if (soldLogs > 0)
            {
                zone.RegisterLogStemDeposits(soldLogs);
            }

            return true;
        }

        private bool TryFeedNearbyFactory()
        {
            ResolveWorldManagers();
            if (_factory == null)
            {
                return false;
            }

            int moved = 0;
            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;

            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            for (int m = 0; m < machines.Count && UsedUnits > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr)
                {
                    continue;
                }

                for (int i = _logs.Count - 1; i >= 0; i--)
                {
                    LogPiece log = _logs[i];
                    if (log == null)
                    {
                        _logs.RemoveAt(i);
                        continue;
                    }

                    FactoryItemType type = log.IsDebarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                    if (machine.TryAcceptInput(type, 1))
                    {
                        _logs.RemoveAt(i);
                        log.OnSold();
                        moved++;
                    }
                }

                List<string> keys = new List<string>(_resources.Keys);
                for (int k = 0; k < keys.Count; k++)
                {
                    string resId = keys[k];
                    int qty = _resources[resId];
                    FactoryItemType type = FactoryItemIds.FromResourceId(resId);
                    if (type == FactoryItemType.None || qty <= 0)
                    {
                        continue;
                    }

                    while (qty > 0 && machine.TryAcceptInput(type, 1))
                    {
                        qty--;
                        moved++;
                    }

                    if (qty <= 0) _resources.Remove(resId);
                    else _resources[resId] = qty;
                }
            }

            if (moved > 0)
            {
                RefreshLogLayout();
                return true;
            }

            return false;
        }

        private void UnloadToWorldAndInventory()
        {
            Vector3 back = -transform.forward;
            back.y = 0f;
            if (back.sqrMagnitude < 0.001f) back = Vector3.back;
            back.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, back).normalized;

            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _logs[i];
                _logs.RemoveAt(i);
                if (log == null) continue;

                float lateral = ((i % 2) - 0.5f) * 0.55f;
                Vector3 pos = transform.position + back * unloadBackOffset + side * lateral;
                float groundY = WorldTerrainQuery.GetGroundHeight(pos.x, pos.z);
                pos.y = float.IsNaN(groundY) ? transform.position.y + 0.4f : groundY + 0.35f;

                log.transform.SetParent(null, true);
                log.transform.SetPositionAndRotation(pos, transform.rotation);
                log.OnDropped(back * 0.5f);
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                if (_virtualLogCount > 0)
                {
                    _gameManager.AddResource(FactoryItemIds.RawLog, _virtualLogCount);
                }

                foreach (KeyValuePair<string, int> pair in _resources)
                {
                    if (pair.Value > 0)
                    {
                        _gameManager.AddResource(pair.Key, pair.Value);
                    }
                }
            }

            _virtualLogCount = 0;
            _resources.Clear();
        }

        private void RefreshLogLayout()
        {
            ResolveCargoAnchor();
            for (int i = 0; i < _logs.Count; i++)
            {
                LogPiece log = _logs[i];
                if (log == null) continue;

                int col = i % 2;
                int row = i / 2;
                float x = (col - 0.5f) * logSpacing.x;
                float y = row * logSpacing.y;
                log.transform.SetParent(cargoAnchor, false);
                log.transform.localPosition = new Vector3(x, y, 0f);
                log.transform.localRotation = Quaternion.identity;
            }
        }

        private bool IsResourceAccepted(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId))
            {
                return false;
            }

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

            for (int i = 0; i < DefaultAcceptedResources.Length; i++)
            {
                if (string.Equals(DefaultAcceptedResources[i], resourceId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private double GetResourceUnitSaleValue(string resourceId)
        {
            FactoryItemType type = FactoryItemIds.FromResourceId(resourceId);
            if (_factory != null && _factory.Config != null && type != FactoryItemType.None)
            {
                double configured = _factory.Config.GetSaleValue(type);
                if (configured > 0d)
                {
                    return configured;
                }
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
                case FactoryItemIds.Stone: return 8d;
                case FactoryItemIds.PeatBiomass: return 9d;
                case FactoryItemIds.BranchesBark: return 4d;
                default: return 10d;
            }
        }

        private static string MapNodeTypeToResourceId(ResourceNodeType nodeType)
        {
            switch (nodeType)
            {
                case ResourceNodeType.StoneBoulder: return FactoryItemIds.Stone;
                case ResourceNodeType.DebrisBarkPile:
                case ResourceNodeType.UndergrowthBush: return FactoryItemIds.BranchesBark;
                case ResourceNodeType.SwampPeatMound: return FactoryItemIds.PeatBiomass;
                case ResourceNodeType.MushroomMoss: return FactoryItemIds.MushroomsMoss;
                default: return string.Empty;
            }
        }

        private void ResolveCargoAnchor()
        {
            if (cargoAnchor != null) return;
            Transform found = transform.Find("CargoAnchor") ?? transform.Find("VisualRoot/CargoAnchor");
            if (found == null)
            {
                GameObject go = new GameObject("CargoAnchor");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.05f, -0.9f);
                found = go.transform;
            }

            cargoAnchor = found;
        }

        private void ResolveWorldManagers()
        {
            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            if (_playerUpgrades == null) _playerUpgrades = FindFirstObjectByType<UpgradeManager>();
            if (_factory == null) _factory = FindFirstObjectByType<FactoryManager>();
            if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        }

        private void PruneDestroyedLogs()
        {
            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                if (_logs[i] == null || _logs[i].IsSold)
                {
                    _logs.RemoveAt(i);
                }
            }
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into == null) return;
            PruneDestroyedLogs();

            int totalLogs = _logs.Count + _virtualLogCount;
            if (totalLogs > 0)
            {
                into.Add(new SavedCargoEntry
                {
                    kind = "log",
                    resourceId = FactoryItemIds.RawLog,
                    count = totalLogs
                });
            }

            foreach (KeyValuePair<string, int> pair in _resources)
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
            _resources.Clear();
            _virtualLogCount = 0;
            if (saved == null) return;

            for (int i = 0; i < saved.Count; i++)
            {
                SavedCargoEntry entry = saved[i];
                if (entry.count <= 0) continue;

                if (entry.kind == "log")
                {
                    int maxLogs = FreeUnits / LogSlotWeight;
                    _virtualLogCount += Mathf.Min(entry.count, maxLogs);
                }
                else if (entry.kind == "resource" && !string.IsNullOrEmpty(entry.resourceId))
                {
                    TryAcceptResource(entry.resourceId, entry.count);
                }
            }
        }
    }
}
