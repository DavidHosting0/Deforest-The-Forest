using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 1-2 log haulers (Logging Truck / Timber Truck): [G] toggles auto-load of loose <see cref="LogPiece"/>s
    /// onto a structured bed grid preserving <see cref="LogPiece.IsDebarked"/> and <see cref="TreeDefinition"/>;
    /// [F] unloads neatly behind the bed, feeds adjacent factory inputs, or sells inside a <see cref="SellZone"/>.
    /// Stamps weighted haul ruts into <see cref="TerrainWearSystem"/> while moving loaded.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LogHaulerModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float AutoCollectInterval = 0.2f;
        private const float SellZoneProbeInterval = 0.35f;
        private const float TrailStampInterval = 0.18f;

        [Header("Bed Layout")]
        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private int bedColumns = 3;
        [SerializeField] private Vector3 slotSpacing = new Vector3(0.46f, 0.36f, 0.0f);
        [SerializeField] private float unloadBackOffset = 3.6f;

        [Header("Ranges")]
        [SerializeField] private float defaultCollectRadius = 4.0f;
        [SerializeField] private float factoryFeedRadius = 4.8f;
        [SerializeField] private float sellZoneRadius = 6.5f;

        [Header("Optional Prefab For Restored Logs")]
        [SerializeField] private LogPiece fallbackLogPrefab = null;

        private struct VirtualLogStack
        {
            public string treeId;
            public bool debarked;
            public int count;
        }

        private readonly List<LogPiece> _loadedLogs = new List<LogPiece>(24);
        private readonly List<VirtualLogStack> _virtualLogs = new List<VirtualLogStack>(8);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _autoLoadActive;
        private float _collectTimer;
        private float _sellProbeTimer;
        private float _trailTimer;
        private Vector3 _lastPos;
        private bool _hasLastPos;
        private EconomyManager _economy;
        private UpgradeManager _playerUpgrades;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.LogHauler;
        public override bool IsWorking => _autoLoadActive;
        public bool IsAutoLoadActive => _autoLoadActive;
        public int LoadedLogCount => _loadedLogs.Count + CountVirtualLogs();
        public int Capacity => Upgrades != null
            ? Mathf.Max(1, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(1, Definition.baseCargoCapacity) : 10);

        public float CollectRadius => Definition != null && Definition.workRangeMeters > 0.5f
            ? Definition.workRangeMeters
            : defaultCollectRadius;

        public float LoadedSpeedMultiplier => LoadedLogCount > 0 && Upgrades != null
            ? Upgrades.GetLoadedSpeedMultiplier(0.82f)
            : 1f;

        public override float CargoFill01 => Capacity > 0 ? Mathf.Clamp01((float)LoadedLogCount / Capacity) : 0f;

        public override string HudStatusText
        {
            get
            {
                string mode = _autoLoadActive ? "Auto-Laden EIN" : "Bereit";
                return $"{LoadedLogCount}/{Capacity} Stämme  ·  {mode}";
            }
        }

        protected override void OnBound()
        {
            ResolveCargoAnchor();
        }

        public override void OnExited()
        {
            base.OnExited();
            _autoLoadActive = false;
        }

        public override bool TryPrimaryAction()
        {
            if (!_autoLoadActive && !CanWork)
            {
                return false;
            }

            _autoLoadActive = !_autoLoadActive;
            if (_autoLoadActive)
            {
                _collectTimer = 0f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (LoadedLogCount <= 0)
            {
                return false;
            }

            if (TrySellIntoNearbyZone())
            {
                return true;
            }

            if (TryFeedNearbyFactory())
            {
                return true;
            }

            UnloadLogsToGround();
            return true;
        }

        /// <summary>Attempts to accept a loose physical log directly onto the hauler bed.</summary>
        public bool TryLoadLog(LogPiece log)
        {
            if (log == null || log.IsHeld || log.IsSold || _loadedLogs.Contains(log))
            {
                return false;
            }

            if (LoadedLogCount >= Capacity)
            {
                return false;
            }

            ResolveCargoAnchor();
            log.OnPickedUp(cargoAnchor);
            _loadedLogs.Add(log);
            RefreshBedLayout();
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

            if (_autoLoadActive)
            {
                if (!CanWork || !IsBoarded)
                {
                    _autoLoadActive = false;
                }
                else
                {
                    _collectTimer -= dt;
                    if (_collectTimer <= 0f)
                    {
                        _collectTimer = AutoCollectInterval;
                        CollectNearbyLogs();
                    }
                }
            }

            if (LoadedLogCount > 0)
            {
                _sellProbeTimer -= dt;
                if (_sellProbeTimer <= 0f)
                {
                    _sellProbeTimer = SellZoneProbeInterval;
                    TrySellIntoNearbyZone();
                }

                StampWeightedHaulRuts(dt);
            }
            else
            {
                _hasLastPos = false;
            }
        }

        private void CollectNearbyLogs()
        {
            if (LoadedLogCount >= Capacity)
            {
                return;
            }

            int count = Physics.OverlapSphereNonAlloc(transform.position, CollectRadius, _hits);
            for (int i = 0; i < count && LoadedLogCount < Capacity; i++)
            {
                Collider col = _hits[i];
                if (col == null)
                {
                    continue;
                }

                LogPiece log = col.GetComponentInParent<LogPiece>();
                if (log == null || log.IsHeld || log.IsSold || _loadedLogs.Contains(log))
                {
                    continue;
                }

                TryLoadLog(log);
            }
        }

        private bool TrySellIntoNearbyZone()
        {
            SellZone zone = FindNearbySellZone();
            if (zone == null)
            {
                return false;
            }

            ResolveWorldManagers();
            float mult = _playerUpgrades != null ? _playerUpgrades.CurrentStats.LogValueMultiplier : 1f;
            int soldCount = 0;
            double totalEarned = 0d;

            for (int i = _loadedLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _loadedLogs[i];
                _loadedLogs.RemoveAt(i);
                if (log == null || log.IsSold)
                {
                    continue;
                }

                totalEarned += log.GetSaleValue(mult);
                log.OnSold();
                soldCount++;
            }

            for (int i = _virtualLogs.Count - 1; i >= 0; i--)
            {
                VirtualLogStack stack = _virtualLogs[i];
                if (stack.count <= 0)
                {
                    continue;
                }

                double unit = stack.debarked ? 18d : 12d;
                totalEarned += Math.Ceiling(unit * Math.Max(0.01f, mult)) * stack.count;
                soldCount += stack.count;
            }
            _virtualLogs.Clear();

            if (soldCount <= 0)
            {
                return false;
            }

            if (_economy != null && totalEarned > 0d)
            {
                _economy.AddMoney(totalEarned, $"{soldCount}x Stämme", zone.transform.position + Vector3.up);
            }

            zone.RegisterLogStemDeposits(soldCount);
            return true;
        }

        private bool TryFeedNearbyFactory()
        {
            ResolveWorldManagers();
            if (_factory == null)
            {
                return false;
            }

            int transferred = 0;
            float maxSqr = factoryFeedRadius * factoryFeedRadius;
            Vector3 origin = transform.position;

            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            for (int m = 0; m < machines.Count && LoadedLogCount > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr)
                {
                    continue;
                }

                transferred += FeedPhysicalLogsToMachine(machine);
                transferred += FeedVirtualLogsToMachine(machine);
            }

            IReadOnlyList<ConveyorLine> belts = _factory.Belts;
            for (int b = 0; b < belts.Count && LoadedLogCount > 0; b++)
            {
                ConveyorLine belt = belts[b];
                if (belt == null || (belt.StartPoint - origin).sqrMagnitude > maxSqr)
                {
                    continue;
                }

                transferred += FeedPhysicalLogsToBelt(belt);
                transferred += FeedVirtualLogsToBelt(belt);
            }

            if (transferred > 0)
            {
                RefreshBedLayout();
                return true;
            }

            return false;
        }

        private int FeedPhysicalLogsToMachine(ProcessingMachine machine)
        {
            int moved = 0;
            for (int i = _loadedLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _loadedLogs[i];
                if (log == null)
                {
                    _loadedLogs.RemoveAt(i);
                    continue;
                }

                FactoryItemType itemType = log.IsDebarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                if (machine.TryAcceptInput(itemType, 1))
                {
                    _loadedLogs.RemoveAt(i);
                    log.OnSold();
                    moved++;
                }
            }

            return moved;
        }

        private int FeedVirtualLogsToMachine(ProcessingMachine machine)
        {
            int moved = 0;
            for (int i = _virtualLogs.Count - 1; i >= 0; i--)
            {
                VirtualLogStack stack = _virtualLogs[i];
                FactoryItemType itemType = stack.debarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                while (stack.count > 0 && machine.TryAcceptInput(itemType, 1))
                {
                    stack.count--;
                    moved++;
                }

                if (stack.count <= 0)
                {
                    _virtualLogs.RemoveAt(i);
                }
                else
                {
                    _virtualLogs[i] = stack;
                }
            }

            return moved;
        }

        private int FeedPhysicalLogsToBelt(ConveyorLine belt)
        {
            int moved = 0;
            for (int i = _loadedLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _loadedLogs[i];
                if (log == null)
                {
                    _loadedLogs.RemoveAt(i);
                    continue;
                }

                FactoryItemType itemType = log.IsDebarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                if (belt.CanAccept(itemType) && belt.TryEnqueue(itemType))
                {
                    _loadedLogs.RemoveAt(i);
                    log.OnSold();
                    moved++;
                }
            }

            return moved;
        }

        private int FeedVirtualLogsToBelt(ConveyorLine belt)
        {
            int moved = 0;
            for (int i = _virtualLogs.Count - 1; i >= 0; i--)
            {
                VirtualLogStack stack = _virtualLogs[i];
                FactoryItemType itemType = stack.debarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                while (stack.count > 0 && belt.CanAccept(itemType) && belt.TryEnqueue(itemType))
                {
                    stack.count--;
                    moved++;
                }

                if (stack.count <= 0)
                {
                    _virtualLogs.RemoveAt(i);
                }
                else
                {
                    _virtualLogs[i] = stack;
                }
            }

            return moved;
        }

        private void UnloadLogsToGround()
        {
            Vector3 backDir = -transform.forward;
            backDir.y = 0f;
            if (backDir.sqrMagnitude < 0.001f)
            {
                backDir = Vector3.back;
            }
            backDir.Normalize();
            Vector3 sideDir = Vector3.Cross(Vector3.up, backDir).normalized;

            int idx = 0;
            for (int i = _loadedLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _loadedLogs[i];
                _loadedLogs.RemoveAt(i);
                if (log == null)
                {
                    continue;
                }

                int cols = Mathf.Max(1, bedColumns);
                int col = idx % cols;
                int row = idx / cols;
                float lateral = (col - (cols - 1) * 0.5f) * 0.55f;
                Vector3 dropPos = transform.position + backDir * (unloadBackOffset + row * 0.45f) + sideDir * lateral;
                float groundY = WorldTerrainQuery.GetGroundHeight(dropPos.x, dropPos.z);
                if (!float.IsNaN(groundY))
                {
                    dropPos.y = groundY + 0.35f + (row * 0.28f);
                }
                else
                {
                    dropPos.y = transform.position.y + 0.45f;
                }

                log.transform.SetParent(null, true);
                log.transform.SetPositionAndRotation(dropPos, transform.rotation);
                log.OnDropped(backDir * 0.6f);
                idx++;
            }

            if (_virtualLogs.Count > 0)
            {
                ResolveWorldManagers();
                for (int i = 0; i < _virtualLogs.Count; i++)
                {
                    VirtualLogStack stack = _virtualLogs[i];
                    if (stack.count <= 0)
                    {
                        continue;
                    }

                    if (_gameManager != null)
                    {
                        string resId = stack.debarked ? FactoryItemIds.DebarkedLog : FactoryItemIds.RawLog;
                        _gameManager.AddResource(resId, stack.count);
                    }
                }

                _virtualLogs.Clear();
            }
        }

        private void RefreshBedLayout()
        {
            ResolveCargoAnchor();
            int cols = Mathf.Max(1, bedColumns);
            for (int i = 0; i < _loadedLogs.Count; i++)
            {
                LogPiece log = _loadedLogs[i];
                if (log == null)
                {
                    continue;
                }

                int col = i % cols;
                int layer = i / cols;
                float x = (col - (cols - 1) * 0.5f) * slotSpacing.x;
                float y = layer * slotSpacing.y;
                float z = (layer % 2 == 0 ? 0f : slotSpacing.z);

                log.transform.SetParent(cargoAnchor, false);
                log.transform.localPosition = new Vector3(x, y, z);
                log.transform.localRotation = Quaternion.identity;
            }
        }

        private void StampWeightedHaulRuts(float dt)
        {
            Vector3 pos = transform.position;
            if (!_hasLastPos)
            {
                _lastPos = pos;
                _hasLastPos = true;
                return;
            }

            float speed = (pos - _lastPos).magnitude / Mathf.Max(0.0001f, dt);
            _lastPos = pos;
            if (speed < 0.8f)
            {
                return;
            }

            _trailTimer -= dt;
            if (_trailTimer > 0f)
            {
                return;
            }

            _trailTimer = TrailStampInterval;
            TerrainWearSystem wear = TerrainWearSystem.Instance;
            if (wear == null)
            {
                return;
            }

            float baseWeight = Definition != null ? Definition.trailWearWeight : 1.0f;
            float strength = Mathf.Clamp(baseWeight * (0.45f + 0.55f * CargoFill01) * 0.16f, 0.04f, 0.45f);
            float radius = Mathf.Clamp(1.3f + baseWeight * 0.4f, 1.2f, 2.6f);
            wear.StampTrail(pos, radius, strength);
        }

        private SellZone FindNearbySellZone()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, sellZoneRadius, _hits);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null)
                {
                    continue;
                }

                SellZone zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null)
                {
                    return zone;
                }
            }

            return null;
        }

        private void ResolveCargoAnchor()
        {
            if (cargoAnchor != null)
            {
                return;
            }

            Transform found = transform.Find("CargoAnchor");
            if (found == null)
            {
                Transform vis = transform.Find("VisualRoot");
                if (vis != null)
                {
                    found = vis.Find("CargoAnchor");
                }
            }

            if (found == null)
            {
                GameObject go = new GameObject("CargoAnchor");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.35f, -0.8f);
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
            for (int i = _loadedLogs.Count - 1; i >= 0; i--)
            {
                if (_loadedLogs[i] == null || _loadedLogs[i].IsSold)
                {
                    _loadedLogs.RemoveAt(i);
                }
            }
        }

        private int CountVirtualLogs()
        {
            int total = 0;
            for (int i = 0; i < _virtualLogs.Count; i++)
            {
                total += Mathf.Max(0, _virtualLogs[i].count);
            }

            return total;
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into == null)
            {
                return;
            }

            PruneDestroyedLogs();
            Dictionary<string, SavedCargoEntry> grouped = new Dictionary<string, SavedCargoEntry>(StringComparer.Ordinal);
            for (int i = 0; i < _loadedLogs.Count; i++)
            {
                LogPiece log = _loadedLogs[i];
                string treeId = log.Definition != null ? log.Definition.TreeId : string.Empty;
                string key = (log.IsDebarked ? "D:" : "R:") + treeId;
                if (!grouped.TryGetValue(key, out SavedCargoEntry entry))
                {
                    entry = new SavedCargoEntry
                    {
                        kind = "log",
                        resourceId = log.IsDebarked ? FactoryItemIds.DebarkedLog : FactoryItemIds.RawLog,
                        treeId = treeId,
                        debarked = log.IsDebarked,
                        count = 0
                    };
                }

                entry.count++;
                grouped[key] = entry;
            }

            for (int i = 0; i < _virtualLogs.Count; i++)
            {
                VirtualLogStack stack = _virtualLogs[i];
                if (stack.count <= 0)
                {
                    continue;
                }

                string key = (stack.debarked ? "D:" : "R:") + (stack.treeId ?? string.Empty);
                if (!grouped.TryGetValue(key, out SavedCargoEntry entry))
                {
                    entry = new SavedCargoEntry
                    {
                        kind = "log",
                        resourceId = stack.debarked ? FactoryItemIds.DebarkedLog : FactoryItemIds.RawLog,
                        treeId = stack.treeId ?? string.Empty,
                        debarked = stack.debarked,
                        count = 0
                    };
                }

                entry.count += stack.count;
                grouped[key] = entry;
            }

            foreach (KeyValuePair<string, SavedCargoEntry> pair in grouped)
            {
                if (pair.Value.count > 0)
                {
                    into.Add(pair.Value);
                }
            }
        }

        public override void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved)
        {
            _virtualLogs.Clear();
            if (saved == null)
            {
                return;
            }

            for (int i = 0; i < saved.Count; i++)
            {
                SavedCargoEntry entry = saved[i];
                if (entry.kind != "log" || entry.count <= 0)
                {
                    continue;
                }

                int remaining = Mathf.Min(entry.count, Mathf.Max(0, Capacity - LoadedLogCount));
                if (remaining <= 0)
                {
                    break;
                }

                if (fallbackLogPrefab != null)
                {
                    for (int k = 0; k < remaining; k++)
                    {
                        LogPiece spawned = Instantiate(fallbackLogPrefab);
                        if (entry.debarked)
                        {
                            spawned.CompleteDebarkInstant();
                        }

                        TryLoadLog(spawned);
                    }
                }
                else
                {
                    _virtualLogs.Add(new VirtualLogStack
                    {
                        treeId = entry.treeId ?? string.Empty,
                        debarked = entry.debarked,
                        count = remaining
                    });
                }
            }
        }
    }
}
