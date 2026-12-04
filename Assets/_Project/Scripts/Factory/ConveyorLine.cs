using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Segmented conveyor path with spacing/jam rules and split / merge / sorter / overflow links.
    /// Items are logical slots; optional <see cref="ConveyorItemMover"/> visuals come from a pool.
    /// </summary>
    public class ConveyorLine : MonoBehaviour
    {
        private struct BeltItem
        {
            public FactoryItemType Type;
            public float Progress;
            public ConveyorItemMover Visual;
            public WoodValueLot ValueLot;
        }

        [Header("Identity")]
        [SerializeField] private string instanceId;
        [SerializeField] private string catalogBeltId = "belt_standard";
        [SerializeField] private string displayName = "Standard Belt";
        [SerializeField] private ConveyorBeltTier tier = ConveyorBeltTier.Standard;

        [Header("Path")]
        [Tooltip("World-space waypoints. If empty, uses this transform → forward * pathLength.")]
        [SerializeField] private Transform[] waypoints = Array.Empty<Transform>();
        [SerializeField] private float fallbackPathLength = 4f;

        [Header("Motion")]
        [SerializeField] private float speedUnitsPerSecond = 1.5f;
        [SerializeField] private float itemSpacing = 0.75f;
        [SerializeField] private int maxItemsOnBelt = 8;

        [Header("Tier Behavior")]
        [Tooltip("Sorter: only this type advances; others route to rejectOutput.")]
        [SerializeField] private FactoryItemType filterType = FactoryItemType.None;
        [SerializeField] private ConveyorLine splitOutputA;
        [SerializeField] private ConveyorLine splitOutputB;
        [SerializeField] private ConveyorLine mergeInputA;
        [SerializeField] private ConveyorLine mergeInputB;
        [SerializeField] private ConveyorLine rejectOutput;
        [SerializeField] private ConveyorLine overflowOutput;
        [SerializeField] private ProcessingMachine outputMachine;
        [SerializeField] private ProcessingMachine inputMachine;

        [Header("Visual Pool")]
        [SerializeField] private ConveyorItemMover itemVisualPrefab;
        [SerializeField] private Transform poolRoot;
        [SerializeField] private int visualPrewarm = 8;

        private readonly List<BeltItem> _items = new List<BeltItem>(16);
        private FactoryObjectPool<ConveyorItemMover> _visualPool;
        private float _pathLength = 1f;
        private int _splitToggle;
        private bool _jammed;

        // Cached path samples to avoid per-tick allocations.
        private Vector3[] _pathPoints = Array.Empty<Vector3>();
        private float[] _cumulativeLengths = Array.Empty<float>();

        public string InstanceId => string.IsNullOrEmpty(instanceId) ? name : instanceId;
        public string CatalogBeltId => catalogBeltId;
        public string DisplayName => displayName;
        public ConveyorBeltTier Tier => tier;
        public int ItemCount => _items.Count;
        public int MaxItems => Mathf.Max(1, maxItemsOnBelt);
        public bool IsJammed => _jammed;
        public bool IsBottleneck => _jammed || _items.Count >= MaxItems;
        public float SpeedUnitsPerSecond => speedUnitsPerSecond;
        public FactoryItemType FilterType => filterType;
        public ProcessingMachine OutputMachine => outputMachine;
        public ProcessingMachine InputMachine => inputMachine;

        public event Action<ConveyorLine, bool> OnJamChanged;

        public void ConfigureFromCatalog(FactoryBeltCatalogEntry entry)
        {
            catalogBeltId = entry.beltId;
            displayName = entry.displayName;
            tier = entry.tier;
            speedUnitsPerSecond = Mathf.Max(0.1f, entry.speedUnitsPerSecond);
            itemSpacing = Mathf.Max(0.1f, entry.itemSpacing);
            maxItemsOnBelt = Mathf.Max(1, entry.maxItemsOnBelt);
            if (string.IsNullOrEmpty(instanceId))
            {
                instanceId = Guid.NewGuid().ToString("N");
            }

            RebuildPathCache();
        }

        public void SetLinks(
            ConveyorLine splitA,
            ConveyorLine splitB,
            ConveyorLine reject,
            ConveyorLine overflow,
            ProcessingMachine inMachine,
            ProcessingMachine outMachine)
        {
            splitOutputA = splitA;
            splitOutputB = splitB;
            rejectOutput = reject;
            overflowOutput = overflow;
            inputMachine = inMachine;
            outputMachine = outMachine;
        }

        public void SetFilterType(FactoryItemType type) => filterType = type;

        public ConveyorLine NextBelt => splitOutputA;

        /// <summary>Belt end delivers into this machine's input buffer.</summary>
        public void LinkOutputMachine(ProcessingMachine machine) => outputMachine = machine;

        /// <summary>Belt start pulls finished goods from this machine's output buffer.</summary>
        public void LinkInputMachine(ProcessingMachine machine) => inputMachine = machine;

        /// <summary>Belt end hands items over to the start of another belt.</summary>
        public void LinkNextBelt(ConveyorLine next) => splitOutputA = next;

        public Vector3 PathStart
        {
            get
            {
                EvaluatePath(0f, out Vector3 p, out _);
                return p;
            }
        }

        public Vector3 PathEnd
        {
            get
            {
                EvaluatePath(1f, out Vector3 p, out _);
                return p;
            }
        }

        public Vector3 StartPoint
        {
            get
            {
                if (_pathPoints.Length == 0) RebuildPathCache();
                return _pathPoints[0];
            }
        }

        public Vector3 EndPoint
        {
            get
            {
                if (_pathPoints.Length == 0) RebuildPathCache();
                return _pathPoints[_pathPoints.Length - 1];
            }
        }


        /// <summary>Fills empty links only (used by placement auto-link); never overwrites an existing link.</summary>
        public void AutoLink(ProcessingMachine inMachine, ProcessingMachine outMachine, ConveyorLine next)
        {
            if (inputMachine == null && inMachine != null) inputMachine = inMachine;
            if (outputMachine == null && outMachine != null) outputMachine = outMachine;
            if (splitOutputA == null && next != null && next != this) splitOutputA = next;
        }

        public void ClearMachineLink(ProcessingMachine machine)
        {
            if (machine == null)
            {
                return;
            }

            if (inputMachine == machine)
            {
                inputMachine = null;
            }

            if (outputMachine == machine)
            {
                outputMachine = null;
            }
        }

        public void ClearBeltLink(ConveyorLine other)
        {
            if (other == null)
            {
                return;
            }

            if (splitOutputA == other) splitOutputA = null;
            if (splitOutputB == other) splitOutputB = null;
            if (mergeInputA == other) mergeInputA = null;
            if (mergeInputB == other) mergeInputB = null;
            if (rejectOutput == other) rejectOutput = null;
            if (overflowOutput == other) overflowOutput = null;
        }

        /// <summary>Assigns path waypoints used by EvaluatePath (straight = 2, curve = 3+).</summary>
        public void SetWaypointsRuntime(Transform[] points)
        {
            waypoints = points ?? Array.Empty<Transform>();
            RebuildPathCache();
        }

        private void Awake()
        {
            if (string.IsNullOrEmpty(instanceId))
            {
                instanceId = Guid.NewGuid().ToString("N");
            }

            EnsurePool();
            RebuildPathCache();
        }

        private void OnValidate()
        {
            if (speedUnitsPerSecond < 0.1f) speedUnitsPerSecond = 0.1f;
            if (itemSpacing < 0.1f) itemSpacing = 0.1f;
            if (maxItemsOnBelt < 1) maxItemsOnBelt = 1;
            if (fallbackPathLength < 0.5f) fallbackPathLength = 0.5f;
        }

        private void EnsurePool()
        {
            if (_visualPool != null)
            {
                return;
            }

            Transform root = poolRoot != null ? poolRoot : transform;
            if (itemVisualPrefab != null)
            {
                _visualPool = new FactoryObjectPool<ConveyorItemMover>(itemVisualPrefab, root, visualPrewarm);
            }
            else
            {
                _visualPool = new FactoryObjectPool<ConveyorItemMover>(CreateFallbackVisual, root, visualPrewarm);
            }
        }

        private ConveyorItemMover CreateFallbackVisual()
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "ConveyorItemVisual";
            go.transform.localScale = new Vector3(0.35f, 0.2f, 0.55f);
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            return go.AddComponent<ConveyorItemMover>();
        }

        public void RebuildPathCache()
        {
            int count = 0;
            if (waypoints != null)
            {
                for (int i = 0; i < waypoints.Length; i++)
                {
                    if (waypoints[i] != null) count++;
                }
            }

            if (count < 2)
            {
                _pathPoints = new[]
                {
                    transform.position,
                    transform.position + transform.forward * fallbackPathLength
                };
            }
            else
            {
                _pathPoints = new Vector3[count];
                int w = 0;
                for (int i = 0; i < waypoints.Length; i++)
                {
                    if (waypoints[i] == null) continue;
                    _pathPoints[w++] = waypoints[i].position;
                }
            }

            _cumulativeLengths = new float[_pathPoints.Length];
            _cumulativeLengths[0] = 0f;
            float total = 0f;
            for (int i = 1; i < _pathPoints.Length; i++)
            {
                total += Vector3.Distance(_pathPoints[i - 1], _pathPoints[i]);
                _cumulativeLengths[i] = total;
            }

            _pathLength = Mathf.Max(0.01f, total);
        }

        public void EvaluatePath(float normalizedProgress, out Vector3 position, out Vector3 tangent)
        {
            float t = Mathf.Clamp01(normalizedProgress);
            float distance = t * _pathLength;

            for (int i = 1; i < _pathPoints.Length; i++)
            {
                if (distance <= _cumulativeLengths[i] || i == _pathPoints.Length - 1)
                {
                    float segStart = _cumulativeLengths[i - 1];
                    float segLen = Mathf.Max(0.0001f, _cumulativeLengths[i] - segStart);
                    float localT = Mathf.Clamp01((distance - segStart) / segLen);
                    position = Vector3.Lerp(_pathPoints[i - 1], _pathPoints[i], localT);
                    tangent = _pathPoints[i] - _pathPoints[i - 1];
                    return;
                }
            }

            position = _pathPoints[_pathPoints.Length - 1];
            tangent = transform.forward;
        }

        public bool CanAccept(FactoryItemType type)
        {
            if (type == FactoryItemType.None || _items.Count >= MaxItems)
            {
                return false;
            }

            if (tier == ConveyorBeltTier.Sorter && filterType != FactoryItemType.None && type != filterType)
            {
                // Sorter still "accepts" rejects if reject line can take them — handled in TryEnqueue.
                return rejectOutput != null && rejectOutput.CanAccept(type);
            }

            return HasEntrySpacing();
        }

        public bool TryEnqueue(FactoryItemType type)
        {
            return TryEnqueue(type, default);
        }

        public bool TryEnqueue(FactoryItemType type, WoodValueLot lot)
        {
            if (type == FactoryItemType.None)
            {
                return false;
            }

            if (tier == ConveyorBeltTier.Sorter && filterType != FactoryItemType.None && type != filterType)
            {
                return rejectOutput != null && rejectOutput.TryEnqueue(type, lot);
            }

            if (_items.Count >= MaxItems)
            {
                if (overflowOutput != null && overflowOutput.TryEnqueue(type, lot))
                {
                    SetJammed(false);
                    return true;
                }

                SetJammed(true);
                return false;
            }

            if (!HasEntrySpacing())
            {
                if (overflowOutput != null && overflowOutput.TryEnqueue(type, lot))
                {
                    return true;
                }

                SetJammed(true);
                return false;
            }

            EnsurePool();
            ConveyorItemMover visual = _visualPool.Get();
            visual.Bind(this, type, 0f, _items.Count);
            _items.Add(new BeltItem { Type = type, Progress = 0f, Visual = visual, ValueLot = lot });
            SetJammed(false);
            return true;
        }

        /// <summary>Pull from a linked input machine hopper onto the belt start.</summary>
        public void TryFeedFromInputMachine(int maxPull = 1)
        {
            if (inputMachine == null || maxPull <= 0)
            {
                return;
            }

            if (!inputMachine.TryPeekOutput(out FactoryItemType type, out int count) || count <= 0)
            {
                return;
            }

            WoodValueLedger inLedger = inputMachine.GetComponent<WoodValueLedger>();
            int pulled = 0;
            while (pulled < maxPull && inputMachine.OutputCount > 0 && CanAcceptDirect(type))
            {
                WoodValueLot lot = default;
                if (inLedger != null && inLedger.OutputUnits > 0)
                {
                    IReadOnlyList<WoodValueLot> lots = inLedger.OutputBook.Lots;
                    if (lots.Count > 0 && lots[0].units > 0)
                    {
                        WoodValueLot head = lots[0];
                        double unitValue = head.totalValue / head.units;
                        lot = WoodValueLot.Create(head.speciesIndex, head.debarked, head.stage, 1, unitValue);
                    }
                }

                if (!TryEnqueue(type, lot))
                {
                    break;
                }

                if (lot.units > 0 && inLedger != null)
                {
                    inLedger.TakeOutputValue(1, out _);
                }

                inputMachine.TryPullOutput(type, 1);
                pulled++;
                if (!inputMachine.TryPeekOutput(out type, out count) || count <= 0)
                {
                    break;
                }
            }
        }

        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f || _items.Count == 0)
            {
                if (_items.Count == 0)
                {
                    SetJammed(false);
                }

                // Merger: try to pull from linked merge inputs when we have room.
                if (tier == ConveyorBeltTier.Merger)
                {
                    TryPullMergeInputs();
                }

                TryFeedFromInputMachine();
                return;
            }

            float deltaProgress = (speedUnitsPerSecond * deltaTime) / _pathLength;
            float spacingProgress = itemSpacing / _pathLength;
            bool jammed = false;

            // Advance back-to-front so leaders resolve delivery first.
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                BeltItem item = _items[i];
                float desired = item.Progress + deltaProgress;

                if (i < _items.Count - 1)
                {
                    float leaderProgress = _items[i + 1].Progress;
                    float maxAllowed = leaderProgress - spacingProgress;
                    if (desired > maxAllowed)
                    {
                        desired = maxAllowed;
                        if (desired <= item.Progress + 0.0001f)
                        {
                            jammed = true;
                        }
                    }
                }

                if (desired >= 1f)
                {
                    if (TryDeliver(item.Type, item.ValueLot))
                    {
                        ReleaseItemAt(i);
                        continue;
                    }

                    desired = 1f;
                    jammed = true;
                }

                if (desired < 0f) desired = 0f;
                item.Progress = desired;
                if (item.Visual != null)
                {
                    item.Visual.SetProgress(desired);
                    item.Visual.SetSlotIndex(i);
                }

                _items[i] = item;
            }

            SetJammed(jammed || _items.Count >= MaxItems);

            if (tier == ConveyorBeltTier.Merger)
            {
                TryPullMergeInputs();
            }

            TryFeedFromInputMachine();
        }

        private bool TryDeliver(FactoryItemType type, WoodValueLot lot)
        {
            switch (tier)
            {
                case ConveyorBeltTier.Splitter:
                    return TrySplitDeliver(type, lot);
                case ConveyorBeltTier.Sorter:
                    if (filterType != FactoryItemType.None && type != filterType)
                    {
                        return rejectOutput != null && rejectOutput.TryEnqueue(type, lot);
                    }

                    break;
            }

            if (outputMachine != null && outputMachine.TryAcceptInput(type))
            {
                if (lot.units > 0)
                {
                    outputMachine.GetComponent<WoodValueLedger>()?.DepositInput(lot);
                }

                return true;
            }

            if (splitOutputA != null && splitOutputA.TryEnqueue(type, lot))
            {
                return true;
            }

            if (overflowOutput != null && overflowOutput.TryEnqueue(type, lot))
            {
                return true;
            }

            return false;
        }

        private bool TrySplitDeliver(FactoryItemType type, WoodValueLot lot)
        {
            ConveyorLine first = _splitToggle == 0 ? splitOutputA : splitOutputB;
            ConveyorLine second = _splitToggle == 0 ? splitOutputB : splitOutputA;
            _splitToggle = 1 - _splitToggle;

            if (first != null && first.TryEnqueue(type, lot))
            {
                return true;
            }

            if (second != null && second.TryEnqueue(type, lot))
            {
                return true;
            }

            if (outputMachine != null && outputMachine.TryAcceptInput(type))
            {
                if (lot.units > 0)
                {
                    outputMachine.GetComponent<WoodValueLedger>()?.DepositInput(lot);
                }

                return true;
            }

            return overflowOutput != null && overflowOutput.TryEnqueue(type, lot);
        }

        private void TryPullMergeInputs()
        {
            if (_items.Count >= MaxItems)
            {
                return;
            }

            // Prefer alternate pulls without allocating.
            ConveyorLine a = mergeInputA;
            ConveyorLine b = mergeInputB;
            if (_splitToggle == 0)
            {
                if (!TryStealFrom(a)) TryStealFrom(b);
            }
            else
            {
                if (!TryStealFrom(b)) TryStealFrom(a);
            }

            _splitToggle = 1 - _splitToggle;
        }

        private bool TryStealFrom(ConveyorLine source)
        {
            if (source == null || source._items.Count == 0 || !HasEntrySpacing())
            {
                return false;
            }

            // Only steal items that have reached the end of the source belt.
            int last = source._items.Count - 1;
            BeltItem tip = source._items[last];
            if (tip.Progress < 0.999f)
            {
                return false;
            }

            FactoryItemType type = tip.Type;
            WoodValueLot lot = tip.ValueLot;
            if (!CanAcceptDirect(type))
            {
                return false;
            }

            source.ReleaseItemAt(last);
            return TryEnqueue(type, lot);
        }

        private bool CanAcceptDirect(FactoryItemType type)
        {
            return type != FactoryItemType.None && _items.Count < MaxItems && HasEntrySpacing();
        }

        private bool HasEntrySpacing()
        {
            if (_items.Count == 0)
            {
                return true;
            }

            float spacingProgress = itemSpacing / _pathLength;
            return _items[0].Progress >= spacingProgress;
        }

        private void ReleaseItemAt(int index)
        {
            BeltItem item = _items[index];
            if (item.Visual != null)
            {
                item.Visual.ReleaseToPool();
                _visualPool?.Release(item.Visual);
            }

            _items.RemoveAt(index);
        }

        private void SetJammed(bool jammed)
        {
            if (_jammed == jammed)
            {
                return;
            }

            _jammed = jammed;
            OnJamChanged?.Invoke(this, _jammed);
        }

        public FactoryBeltSaveData CaptureSave()
        {
            int[] types = new int[_items.Count];
            float[] progresses = new float[_items.Count];
            WoodValueLot[] lots = new WoodValueLot[_items.Count];
            for (int i = 0; i < _items.Count; i++)
            {
                types[i] = (int)_items[i].Type;
                progresses[i] = _items[i].Progress;
                lots[i] = _items[i].ValueLot;
            }

            return new FactoryBeltSaveData
            {
                instanceId = InstanceId,
                catalogBeltId = catalogBeltId,
                displayName = displayName,
                tier = (int)tier,
                filterType = (int)filterType,
                speedUnitsPerSecond = speedUnitsPerSecond,
                itemSpacing = itemSpacing,
                maxItemsOnBelt = maxItemsOnBelt,
                itemTypes = types,
                itemProgresses = progresses,
                itemLots = lots,
                inputMachineId = inputMachine != null ? inputMachine.InstanceId : string.Empty,
                outputMachineId = outputMachine != null ? outputMachine.InstanceId : string.Empty,
                splitOutputAId = splitOutputA != null ? splitOutputA.InstanceId : string.Empty,
                splitOutputBId = splitOutputB != null ? splitOutputB.InstanceId : string.Empty,
                rejectOutputId = rejectOutput != null ? rejectOutput.InstanceId : string.Empty,
                overflowOutputId = overflowOutput != null ? overflowOutput.InstanceId : string.Empty,
                posX = transform.position.x,
                posY = transform.position.y,
                posZ = transform.position.z
            };
        }

        public void ApplySaveItems(FactoryBeltSaveData data)
        {
            ClearItems();
            catalogBeltId = data.catalogBeltId;
            displayName = data.displayName;
            tier = (ConveyorBeltTier)data.tier;
            filterType = (FactoryItemType)data.filterType;
            speedUnitsPerSecond = Mathf.Max(0.1f, data.speedUnitsPerSecond);
            itemSpacing = Mathf.Max(0.1f, data.itemSpacing);
            maxItemsOnBelt = Mathf.Max(1, data.maxItemsOnBelt);
            instanceId = data.instanceId;
            RebuildPathCache();

            if (data.itemTypes == null)
            {
                return;
            }

            EnsurePool();
            int count = data.itemTypes.Length;
            for (int i = 0; i < count; i++)
            {
                FactoryItemType type = (FactoryItemType)data.itemTypes[i];
                float progress = data.itemProgresses != null && i < data.itemProgresses.Length
                    ? data.itemProgresses[i]
                    : 0f;
                WoodValueLot lot = data.itemLots != null && i < data.itemLots.Length
                    ? data.itemLots[i]
                    : default;
                ConveyorItemMover visual = _visualPool.Get();
                visual.Bind(this, type, progress, i);
                _items.Add(new BeltItem { Type = type, Progress = progress, Visual = visual, ValueLot = lot });
            }
        }

        public void ClearItems()
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                ReleaseItemAt(i);
            }
        }

        private void OnDestroy()
        {
            ClearItems();
            _visualPool?.Clear();
        }
    }

    [Serializable]
    public class FactoryBeltSaveData
    {
        public string instanceId;
        public string catalogBeltId;
        public string displayName;
        public int tier;
        public int filterType;
        public float speedUnitsPerSecond;
        public float itemSpacing;
        public int maxItemsOnBelt;
        public int[] itemTypes;
        public float[] itemProgresses;
        public WoodValueLot[] itemLots;
        public string inputMachineId;
        public string outputMachineId;
        public string splitOutputAId;
        public string splitOutputBId;
        public string rejectOutputId;
        public string overflowOutputId;
        public float posX;
        public float posY;
        public float posZ;
    }
}
