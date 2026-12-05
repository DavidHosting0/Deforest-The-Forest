using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;

namespace DeForest.Factory
{
    /// <summary>
    /// Owns industry unlock, machine/belt registries, simulation ticks, auto-sell, and save hooks.
    /// Unlock watches <see cref="SellZone.LogStemsDeposited"/> (raw logs sold / deposited at the sell wagon).
    /// Currency & resource IO goes through <see cref="GameManager"/> doubles/events.
    /// </summary>
    public class FactoryManager : MonoBehaviour
    {
        public const string SaveCustomStateKey = "factory_industry_v1";

        [Header("Config")]
        [SerializeField] private IndustryConfigSO config;

        [Header("References")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private SellZone sellZone;
        [Tooltip("Optional legacy ref; industry unlock no longer uses LogsBuckled (sold/deposited stems count instead).")]
        [SerializeField] private ForestZoneStreamer forestZones;
        [SerializeField] private SaveSystem saveSystem;
        [SerializeField] private Transform machineRoot;
        [SerializeField] private Transform beltRoot;

        [Header("Runtime Prefabs (optional)")]
        [SerializeField] private ProcessingMachine machinePrefab;
        [SerializeField] private ConveyorLine beltPrefab;

        private readonly List<ProcessingMachine> _machines = new List<ProcessingMachine>(16);
        private readonly List<ConveyorLine> _belts = new List<ConveyorLine>(16);
        private readonly List<ProcessingMachine> _fixedMachines = new List<ProcessingMachine>(2);
        /// <summary>Total purchased (placed + unplaced). Drives shop cost scaling.</summary>
        private readonly Dictionary<string, int> _ownedMachineCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _ownedBeltCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Owned but not yet placed in the world.</summary>
        private readonly Dictionary<string, int> _inventoryMachineCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _inventoryBeltCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        private float _tickTimer;
        private float _autoSellTimer;
        private bool _unlocked;
        private bool _unlockEventRaised;
        private int _trackedLogs;

        public IndustryConfigSO Config
        {
            get
            {
                EnsureConfig();
                return config;
            }
        }

        public GameManager GameManager => gameManager;
        public bool IsUnlocked => _unlocked;
        public int UnlockRequiredLogs => Config != null ? Config.UnlockRequiredLogs : IndustryConfigSO.DefaultUnlockRequiredLogs;
        public int CurrentLogProgress => _trackedLogs;
        public IReadOnlyList<ProcessingMachine> Machines => _machines;
        public IReadOnlyList<ConveyorLine> Belts => _belts;

        /// <summary>Fired once when the industry shop unlocks.</summary>
        public event Action OnIndustryShopUnlocked;
        public event Action<int, int> OnUnlockProgressChanged;
        /// <summary>Fired when a machine is bought into inventory (not placed yet).</summary>
        public event Action<string> OnMachinePurchased;
        /// <summary>Fired when a belt is bought into inventory (not placed yet).</summary>
        public event Action<string> OnBeltPurchased;
        public event Action<ProcessingMachine> OnMachinePlaced;
        public event Action<ConveyorLine> OnBeltPlaced;
        public event Action OnInventoryChanged;
        public event Action<string, double> OnAutoSold;
        public event Action OnFactoryStateChanged;

        private void Awake()
        {
            EnsureConfig();
            if (machineRoot == null)
            {
                machineRoot = transform;
            }

            if (beltRoot == null)
            {
                beltRoot = transform;
            }
        }

        private void OnEnable()
        {
            BindSellZoneListener();

            if (saveSystem != null)
            {
                saveSystem.OnLoadCompleted += HandleSaveLoaded;
            }
        }

        private void OnDisable()
        {
            UnbindSellZoneListener();

            if (saveSystem != null)
            {
                saveSystem.OnLoadCompleted -= HandleSaveLoaded;
            }
        }

        private void Start()
        {
            // SellZone may enable after FactoryManager — re-resolve and bind before first progress refresh.
            BindSellZoneListener();
            RegisterSellPorts();
            RefreshLogProgress(forceEvent: true);
            TryLoadFromSaveSystem();
        }

        public IReadOnlyList<ProcessingMachine> FixedMachines => _fixedMachines;

        /// <summary>
        /// Scene-authored sell ports (starter house conveyor rails) become permanent auto-sellers:
        /// ticked and cashed out like placed auto-sellers, but never saved, cleared or picked up.
        /// </summary>
        public void RegisterSellPorts()
        {
            EnsureConfig();
            FactorySellPort[] ports = FindObjectsByType<FactorySellPort>(FindObjectsSortMode.None);
            for (int i = 0; i < ports.Length; i++)
            {
                FactorySellPort port = ports[i];
                if (port == null || port.Machine != null)
                {
                    continue;
                }

                if (!config.TryGetMachine(port.CatalogMachineId, out FactoryMachineCatalogEntry entry))
                {
                    Debug.LogWarning($"[Deforest] Sell port catalog machine '{port.CatalogMachineId}' not found; port inactive.", port);
                    continue;
                }

                ProcessingMachine machine = port.GetComponent<ProcessingMachine>() ?? port.gameObject.AddComponent<ProcessingMachine>();
                machine.ConfigureFromCatalog(entry, config.FindRecipe(entry.recipeId) ?? config.FindRecipeForMachine(entry.machineId));
                machine.SetInstanceId(port.PortId);
                WoodValueLedger ledger = port.GetComponent<WoodValueLedger>() ?? port.gameObject.AddComponent<WoodValueLedger>();
                ledger.BindMachine(machine);
                port.Bind(machine);
                _fixedMachines.Add(machine);
            }
        }

        private ProcessingMachine FindMachineNear(Vector3 point, float radius, bool requireOutput, ProcessingMachine exclude = null)
        {
            ProcessingMachine best = null;
            float bestSqr = radius * radius;
            for (int pass = 0; pass < 2; pass++)
            {
                List<ProcessingMachine> list = pass == 0 ? _machines : _fixedMachines;
                for (int i = 0; i < list.Count; i++)
                {
                    ProcessingMachine machine = list[i];
                    if (machine == null || machine == exclude || (requireOutput && machine.IsAutoSeller))
                    {
                        continue;
                    }

                    Vector3 delta = machine.transform.position - point;
                    delta.y = 0f;
                    float sqr = delta.sqrMagnitude;
                    if (sqr <= bestSqr)
                    {
                        bestSqr = sqr;
                        best = machine;
                    }
                }
            }

            return best;
        }

        /// <summary>Placement auto-link: belt end next to a machine/port feeds it, belt start next to a machine pulls from it, belt end next to another belt start chains.</summary>
        private void AutoLinkPlacements()
        {
            const float machineRadius = 2.6f;
            const float beltRadius = 1.1f;
            for (int i = 0; i < _belts.Count; i++)
            {
                ConveyorLine belt = _belts[i];
                if (belt == null)
                {
                    continue;
                }

                ProcessingMachine source = FindMachineNear(belt.StartPoint, machineRadius, requireOutput: true);
                ProcessingMachine target = FindMachineNear(belt.EndPoint, machineRadius, requireOutput: false, exclude: source);
                ConveyorLine next = null;
                float bestSqr = beltRadius * beltRadius;
                for (int j = 0; j < _belts.Count; j++)
                {
                    ConveyorLine other = _belts[j];
                    if (other == null || other == belt)
                    {
                        continue;
                    }

                    float sqr = (other.StartPoint - belt.EndPoint).sqrMagnitude;
                    if (sqr <= bestSqr)
                    {
                        bestSqr = sqr;
                        next = other;
                    }
                }

                belt.AutoLink(source, target, next);
            }
        }

        private void HandleSaveLoaded()
        {
            TryLoadFromSaveSystem();
            RefreshLogProgress(forceEvent: true);
        }

        private void Update()
        {
            EnsureConfig();
            float tickInterval = config.TickIntervalSeconds;
            _tickTimer += Time.deltaTime;
            while (_tickTimer >= tickInterval)
            {
                _tickTimer -= tickInterval;
                TickSimulation(tickInterval);
            }

            if (config.AutoSellEnabled)
            {
                _autoSellTimer += Time.deltaTime;
                float sellInterval = config.AutoSellIntervalSeconds;
                if (_autoSellTimer >= sellInterval)
                {
                    _autoSellTimer = 0f;
                    RunAutoSell();
                }
            }
        }

        public void SetReferences(GameManager gm, ForestZoneStreamer forest, SaveSystem save)
        {
            SetReferences(gm, forest, save, sellZone);
        }

        public void SetReferences(GameManager gm, ForestZoneStreamer forest, SaveSystem save, SellZone zone)
        {
            UnbindSellZoneListener();

            if (saveSystem != null)
            {
                saveSystem.OnLoadCompleted -= HandleSaveLoaded;
            }

            gameManager = gm;
            forestZones = forest;
            saveSystem = save;
            sellZone = zone;

            if (isActiveAndEnabled)
            {
                BindSellZoneListener();

                if (saveSystem != null)
                {
                    saveSystem.OnLoadCompleted += HandleSaveLoaded;
                }
            }

            RefreshLogProgress(forceEvent: true);
        }

        public int GetOwnedMachineCount(string machineId)
        {
            if (string.IsNullOrEmpty(machineId))
            {
                return 0;
            }

            return _ownedMachineCounts.TryGetValue(machineId, out int count) ? count : 0;
        }

        public int GetOwnedBeltCount(string beltId)
        {
            if (string.IsNullOrEmpty(beltId))
            {
                return 0;
            }

            return _ownedBeltCounts.TryGetValue(beltId, out int count) ? count : 0;
        }

        public int GetInventoryMachineCount(string machineId)
        {
            if (string.IsNullOrEmpty(machineId))
            {
                return 0;
            }

            return _inventoryMachineCounts.TryGetValue(machineId, out int count) ? count : 0;
        }

        public int GetInventoryBeltCount(string beltId)
        {
            if (string.IsNullOrEmpty(beltId))
            {
                return 0;
            }

            return _inventoryBeltCounts.TryGetValue(beltId, out int count) ? count : 0;
        }

        public IReadOnlyDictionary<string, int> InventoryMachines => _inventoryMachineCounts;
        public IReadOnlyDictionary<string, int> InventoryBelts => _inventoryBeltCounts;

        public double GetMachinePurchaseCost(string machineId)
        {
            EnsureConfig();
            if (!config.TryGetMachine(machineId, out FactoryMachineCatalogEntry entry))
            {
                return 0d;
            }

            return FactoryUpgradeCosts.GetMachinePurchaseCost(entry.basePurchaseCost, GetOwnedMachineCount(machineId));
        }

        public double GetBeltPurchaseCost(string beltId)
        {
            EnsureConfig();
            if (!config.TryGetBelt(beltId, out FactoryBeltCatalogEntry entry))
            {
                return 0d;
            }

            return FactoryUpgradeCosts.GetBeltPurchaseCost(entry.basePurchaseCost, GetOwnedBeltCount(beltId));
        }

        /// <summary>
        /// Buys a machine into factory inventory. Does not place in the world.
        /// <paramref name="worldPosition"/> is ignored (kept for call-site compat).
        /// </summary>
        public bool TryPurchaseMachine(string machineId, Vector3? worldPosition = null)
        {
            _ = worldPosition;
            if (!_unlocked || gameManager == null)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine(machineId, out FactoryMachineCatalogEntry _))
            {
                return false;
            }

            double cost = GetMachinePurchaseCost(machineId);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            IncrementOwned(_ownedMachineCounts, machineId);
            IncrementOwned(_inventoryMachineCounts, machineId);
            OnMachinePurchased?.Invoke(machineId);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>
        /// Buys a belt into factory inventory. Does not place in the world.
        /// <paramref name="worldPosition"/> is ignored (kept for call-site compat).
        /// </summary>
        public bool TryPurchaseBelt(string beltId, Vector3? worldPosition = null)
        {
            _ = worldPosition;
            if (!_unlocked || gameManager == null)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetBelt(beltId, out FactoryBeltCatalogEntry _))
            {
                return false;
            }

            double cost = GetBeltPurchaseCost(beltId);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            IncrementOwned(_ownedBeltCounts, beltId);
            IncrementOwned(_inventoryBeltCounts, beltId);
            OnBeltPurchased?.Invoke(beltId);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public bool TryPlaceMachine(string machineId, Vector3 worldPosition, Quaternion rotation)
        {
            if (!_unlocked || GetInventoryMachineCount(machineId) <= 0)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine(machineId, out FactoryMachineCatalogEntry entry))
            {
                return false;
            }

            if (!TryDecrement(_inventoryMachineCounts, machineId))
            {
                return false;
            }

            ProcessingMachine machine = SpawnMachine(entry, worldPosition, rotation, registerOwned: false);
            AutoLinkPlacedObjects();
            AutoLinkPlacements();
            OnMachinePlaced?.Invoke(machine);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>
        /// Baumodus buy-on-place (A20): spend currency then spawn immediately — no inventory stock hop.
        /// </summary>
        public bool TryBuyAndPlaceMachine(string machineId, Vector3 worldPosition, Quaternion rotation)
        {
            if (!_unlocked || gameManager == null)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine(machineId, out FactoryMachineCatalogEntry entry))
            {
                return false;
            }

            double cost = GetMachinePurchaseCost(machineId);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            ProcessingMachine machine = SpawnMachine(entry, worldPosition, rotation, registerOwned: true);
            AutoLinkPlacedObjects();
            AutoLinkPlacements();
            OnMachinePurchased?.Invoke(machineId);
            OnMachinePlaced?.Invoke(machine);
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public bool TryPlaceBelt(string beltId, Vector3 worldPosition, Quaternion rotation)
        {
            if (!_unlocked || GetInventoryBeltCount(beltId) <= 0)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetBelt(beltId, out FactoryBeltCatalogEntry entry))
            {
                return false;
            }

            if (!TryDecrement(_inventoryBeltCounts, beltId))
            {
                return false;
            }

            ConveyorLine belt = SpawnBelt(entry, worldPosition, rotation, registerOwned: false);
            AutoLinkPlacedObjects();
            AutoLinkPlacements();
            OnBeltPlaced?.Invoke(belt);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>Baumodus buy-on-place for belts (A20).</summary>
        public bool TryBuyAndPlaceBelt(string beltId, Vector3 worldPosition, Quaternion rotation)
        {
            if (!_unlocked || gameManager == null)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetBelt(beltId, out FactoryBeltCatalogEntry entry))
            {
                return false;
            }

            double cost = GetBeltPurchaseCost(beltId);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            ConveyorLine belt = SpawnBelt(entry, worldPosition, rotation, registerOwned: true);
            AutoLinkPlacedObjects();
            AutoLinkPlacements();
            OnBeltPurchased?.Invoke(beltId);
            OnBeltPlaced?.Invoke(belt);
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>Abriss refund fraction (design A19).</summary>
        public const float DemolishRefundFraction = 0.75f;

        /// <summary>Removes a placed machine and refunds 75% of its last purchase tier cost.</summary>
        public bool TryDemolishMachine(ProcessingMachine machine)
        {
            if (machine == null || !_machines.Contains(machine) || gameManager == null)
            {
                return false;
            }

            string id = machine.CatalogMachineId;
            EnsureConfig();
            double refund = 0d;
            if (config.TryGetMachine(id, out FactoryMachineCatalogEntry entry))
            {
                int owned = Mathf.Max(1, GetOwnedMachineCount(id));
                double lastPaid = FactoryUpgradeCosts.GetMachinePurchaseCost(entry.basePurchaseCost, owned - 1);
                refund = lastPaid * DemolishRefundFraction;
            }

            UnlinkMachineFromBelts(machine);
            _machines.Remove(machine);
            Destroy(machine.gameObject);
            TryDecrement(_ownedMachineCounts, id);
            if (refund > 0d)
            {
                gameManager.TryAddCurrency(refund, "Abriss " + id, Vector3.zero);
            }

            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>Removes a placed belt and refunds 75% of its last purchase tier cost.</summary>
        public bool TryDemolishBelt(ConveyorLine belt)
        {
            if (belt == null || !_belts.Contains(belt) || gameManager == null)
            {
                return false;
            }

            string id = belt.CatalogBeltId;
            EnsureConfig();
            double refund = 0d;
            if (config.TryGetBelt(id, out FactoryBeltCatalogEntry entry))
            {
                int owned = Mathf.Max(1, GetOwnedBeltCount(id));
                double lastPaid = FactoryUpgradeCosts.GetBeltPurchaseCost(entry.basePurchaseCost, owned - 1);
                refund = lastPaid * DemolishRefundFraction;
            }

            UnlinkBeltFromOthers(belt);
            _belts.Remove(belt);
            Destroy(belt.gameObject);
            TryDecrement(_ownedBeltCounts, id);
            if (refund > 0d)
            {
                gameManager.TryAddCurrency(refund, "Abriss " + id, Vector3.zero);
            }

            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>Connects belts to machine ports and to each other wherever an end sits on a free port.</summary>
        public int AutoLinkPlacedObjects()
        {
            return FactoryPorts.AutoLinkAll(_machines, _belts);
        }

        /// <summary>Moves raw material from the player's resource inventory into a machine (as many as fit). Returns amount moved.</summary>
        public int TryFeedMachineFromInventory(ProcessingMachine machine)
        {
            if (machine == null || gameManager == null || machine.Recipe == null || machine.IsAutoSeller)
            {
                return 0;
            }

            FactoryItemType type = machine.Recipe.InputType;
            int amount = Mathf.Min(machine.FreeInputSpace, Mathf.FloorToInt((float)gameManager.GetResource(FactoryItemIds.ToResourceId(type))));
            if (amount <= 0 || !machine.CanAcceptInput(type, amount))
            {
                return 0;
            }

            return TryFeedResourceIntoMachine(machine, type, amount) ? amount : 0;
        }

        public int GetInventoryItemCount(FactoryItemType type)
        {
            return gameManager != null ? Mathf.FloorToInt((float)gameManager.GetResource(FactoryItemIds.ToResourceId(type))) : 0;
        }

        /// <summary>Moves finished goods from a machine output buffer into the player's resource inventory.</summary>
        public int TryTakeMachineOutput(ProcessingMachine machine)
        {
            if (machine == null || gameManager == null || !machine.TryPeekOutput(out FactoryItemType type, out int count))
            {
                return 0;
            }

            WoodValueLedger ledger = machine.GetComponent<WoodValueLedger>();
            if (ledger != null && count > 0)
            {
                ledger.TakeOutputValue(count, out _);
            }

            int taken = machine.TryPullOutput(type, count);
            if (taken > 0)
            {
                gameManager.AddResource(FactoryItemIds.ToResourceId(type), taken);
            }

            return taken;
        }

        /// <summary>Puts one item from the resource inventory onto the start of a belt.</summary>
        public bool TryFeedBeltFromInventory(ConveyorLine belt, FactoryItemType type)
        {
            if (belt == null || gameManager == null || !belt.CanAccept(type))
            {
                return false;
            }

            string resourceId = FactoryItemIds.ToResourceId(type);
            if (!gameManager.TryConsumeResource(resourceId, 1d))
            {
                return false;
            }

            if (belt.TryEnqueue(type))
            {
                return true;
            }

            gameManager.AddResource(resourceId, 1d);
            return false;
        }

        /// <summary>Removes a placed machine from the world and returns it to unplaced inventory stock.</summary>
        public bool TryPickupMachine(ProcessingMachine machine)
        {
            if (machine == null || !_machines.Contains(machine))
            {
                return false;
            }

            string id = machine.CatalogMachineId;
            UnlinkMachineFromBelts(machine);
            _machines.Remove(machine);
            Destroy(machine.gameObject);
            IncrementOwned(_inventoryMachineCounts, id);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>Removes a placed belt from the world and returns it to unplaced inventory stock.</summary>
        public bool TryPickupBelt(ConveyorLine belt)
        {
            if (belt == null || !_belts.Contains(belt))
            {
                return false;
            }

            string id = belt.CatalogBeltId;
            UnlinkBeltFromOthers(belt);
            _belts.Remove(belt);
            Destroy(belt.gameObject);
            IncrementOwned(_inventoryBeltCounts, id);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public bool TryUpgradeMachine(ProcessingMachine machine)
        {
            if (machine == null || gameManager == null || !_unlocked)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine(machine.CatalogMachineId, out FactoryMachineCatalogEntry entry))
            {
                return false;
            }

            double cost = FactoryUpgradeCosts.GetMachineUpgradeCost(entry.baseUpgradeCost, machine.UpgradeLevel);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            machine.SetUpgradeLevel(machine.UpgradeLevel + 1);
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public bool TryBoostOverclock(ProcessingMachine machine)
        {
            if (machine == null || gameManager == null || !_unlocked)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine(machine.CatalogMachineId, out FactoryMachineCatalogEntry entry))
            {
                return false;
            }

            double cost = FactoryUpgradeCosts.GetOverclockBoostCost(entry.baseOverclockCost, machine.OverclockLevel);
            if (!gameManager.TrySpendCurrency(cost))
            {
                return false;
            }

            machine.SetOverclockLevel(machine.OverclockLevel + 1);
            machine.SetOverclockActive(true);
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        /// <summary>
        /// Pulls raw logs from GameManager inventory into a machine input buffer.
        /// </summary>
        public bool TryFeedResourceIntoMachine(ProcessingMachine machine, FactoryItemType type, int amount = 1)
        {
            if (machine == null || gameManager == null || amount <= 0 || type == FactoryItemType.None)
            {
                return false;
            }

            string resourceId = FactoryItemIds.ToResourceId(type);
            if (string.IsNullOrEmpty(resourceId))
            {
                return false;
            }

            if (!gameManager.TryConsumeResource(resourceId, amount))
            {
                return false;
            }

            if (!machine.TryAcceptInput(type, amount))
            {
                // Refund on failure.
                gameManager.AddResource(resourceId, amount);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Playtest helper: Log inventory → belt → Sawmill → belt → AutoSeller.
        /// Spawns/wires a minimal chain near <paramref name="origin"/>.
        /// </summary>
        public bool TryBuildSampleSawmillChain(Vector3 origin)
        {
            if (!_unlocked)
            {
                return false;
            }

            EnsureConfig();
            if (!config.TryGetMachine("kreissaege_station", out FactoryMachineCatalogEntry sawEntry) ||
                !config.TryGetMachine("auto_seller", out FactoryMachineCatalogEntry sellerEntry) ||
                !config.TryGetBelt("belt_standard", out FactoryBeltCatalogEntry beltEntry))
            {
                return false;
            }

            ProcessingMachine sawmill = SpawnMachine(sawEntry, origin, Quaternion.identity);
            ProcessingMachine seller = SpawnMachine(sellerEntry, origin + Vector3.right * 8f, Quaternion.identity);
            ConveyorLine inBelt = SpawnBelt(beltEntry, origin + Vector3.left * 4f, Quaternion.identity);
            ConveyorLine outBelt = SpawnBelt(beltEntry, origin + Vector3.right * 4f, Quaternion.identity);

            inBelt.SetLinks(null, null, null, null, null, sawmill);
            outBelt.SetLinks(null, null, null, null, sawmill, seller);

            // Seed a few raw logs from inventory if available; otherwise buffer-inject for playtest.
            if (gameManager != null && gameManager.GetResource(FactoryItemIds.RawLog) >= 2d)
            {
                TryFeedResourceIntoMachine(sawmill, FactoryItemType.RawLog, 2);
            }
            else
            {
                sawmill.TryAcceptInput(FactoryItemType.RawLog, 2);
            }

            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public int CountBottlenecks(out int missingInput, out int outputFull, out int jammedBelts)
        {
            missingInput = 0;
            outputFull = 0;
            jammedBelts = 0;

            for (int i = 0; i < _machines.Count; i++)
            {
                ProcessingMachine machine = _machines[i];
                if (machine == null) continue;
                if (machine.State == MachineProcessState.MissingInput) missingInput++;
                else if (machine.State == MachineProcessState.OutputFull) outputFull++;
            }

            for (int i = 0; i < _belts.Count; i++)
            {
                if (_belts[i] != null && _belts[i].IsJammed) jammedBelts++;
            }

            return missingInput + outputFull + jammedBelts;
        }

        public string CaptureSaveJson()
        {
            var ledgerList = new List<WoodValueLedger.SaveData>(_machines.Count + _fixedMachines.Count);
            var cutterList = new List<TrunkCutterStation.SaveData>();

            FactorySaveData data = new FactorySaveData
            {
                unlocked = _unlocked,
                trackedLogs = _trackedLogs,
                machines = new FactoryMachineSaveData[_machines.Count],
                belts = new FactoryBeltSaveData[_belts.Count],
                inventoryMachines = CaptureStock(_inventoryMachineCounts),
                inventoryBelts = CaptureStock(_inventoryBeltCounts)
            };

            for (int i = 0; i < _machines.Count; i++)
            {
                ProcessingMachine machine = _machines[i];
                data.machines[i] = machine.CaptureSave();
                WoodValueLedger ledger = machine.GetComponent<WoodValueLedger>();
                if (ledger != null)
                {
                    ledgerList.Add(ledger.Capture());
                }

                TrunkCutterStation cutter = machine.GetComponent<TrunkCutterStation>();
                if (cutter != null)
                {
                    cutterList.Add(cutter.Capture());
                }
            }

            for (int i = 0; i < _fixedMachines.Count; i++)
            {
                ProcessingMachine fixedMachine = _fixedMachines[i];
                if (fixedMachine == null)
                {
                    continue;
                }

                WoodValueLedger ledger = fixedMachine.GetComponent<WoodValueLedger>();
                if (ledger != null)
                {
                    ledgerList.Add(ledger.Capture());
                }
            }

            for (int i = 0; i < _belts.Count; i++)
            {
                data.belts[i] = _belts[i].CaptureSave();
            }

            data.ledgers = ledgerList.ToArray();
            data.trunkCutters = cutterList.ToArray();
            return JsonUtility.ToJson(data);
        }

        public void ApplySaveJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return;
            }

            FactorySaveData data = JsonUtility.FromJson<FactorySaveData>(json);
            if (data == null)
            {
                return;
            }

            ClearRuntimeFactory();
            _trackedLogs = Mathf.Max(_trackedLogs, data.trackedLogs);
            _unlocked = data.unlocked || _trackedLogs >= UnlockRequiredLogs;
            _unlockEventRaised = _unlocked;

            EnsureConfig();
            ApplyStock(data.inventoryMachines, _inventoryMachineCounts);
            ApplyStock(data.inventoryBelts, _inventoryBeltCounts);

            Dictionary<string, ProcessingMachine> machineMap = new Dictionary<string, ProcessingMachine>(StringComparer.Ordinal);
            Dictionary<string, ConveyorLine> beltMap = new Dictionary<string, ConveyorLine>(StringComparer.Ordinal);
            for (int i = 0; i < _fixedMachines.Count; i++)
            {
                if (_fixedMachines[i] != null)
                {
                    machineMap[_fixedMachines[i].InstanceId] = _fixedMachines[i];
                }
            }

            if (data.machines != null)
            {
                for (int i = 0; i < data.machines.Length; i++)
                {
                    FactoryMachineSaveData machineData = data.machines[i];
                    if (!config.TryGetMachine(machineData.catalogMachineId, out FactoryMachineCatalogEntry entry))
                    {
                        continue;
                    }

                    MachineRecipeSO recipe = config.FindRecipe(machineData.recipeId) ??
                                            config.FindRecipeForMachine(machineData.catalogMachineId);
                    Vector3 pos = new Vector3(machineData.posX, machineData.posY, machineData.posZ);
                    ProcessingMachine machine = SpawnMachine(entry, pos, Quaternion.identity, registerOwned: false);
                    machine.ApplySave(machineData, recipe);
                    TrunkCutterStation cutter = machine.GetComponent<TrunkCutterStation>();
                    if (cutter != null)
                    {
                        cutter.SetStationId(machine.InstanceId);
                    }

                    machineMap[machine.InstanceId] = machine;
                    IncrementOwned(_ownedMachineCounts, machine.CatalogMachineId);
                }
            }

            if (data.ledgers != null)
            {
                for (int i = 0; i < data.ledgers.Length; i++)
                {
                    WoodValueLedger.SaveData ledgerData = data.ledgers[i];
                    if (ledgerData == null || string.IsNullOrEmpty(ledgerData.machineInstanceId))
                    {
                        continue;
                    }

                    if (machineMap.TryGetValue(ledgerData.machineInstanceId, out ProcessingMachine machine))
                    {
                        WoodValueLedger ledger = machine.GetComponent<WoodValueLedger>();
                        if (ledger != null)
                        {
                            ledger.Restore(ledgerData);
                        }
                    }
                }
            }

            if (data.trunkCutters != null)
            {
                for (int i = 0; i < data.trunkCutters.Length; i++)
                {
                    TrunkCutterStation.SaveData cutterData = data.trunkCutters[i];
                    if (cutterData == null || string.IsNullOrEmpty(cutterData.stationId))
                    {
                        continue;
                    }

                    if (machineMap.TryGetValue(cutterData.stationId, out ProcessingMachine machine))
                    {
                        TrunkCutterStation cutter = machine.GetComponent<TrunkCutterStation>();
                        if (cutter != null)
                        {
                            cutter.Restore(cutterData);
                        }
                    }
                }
            }

            if (data.belts != null)
            {
                for (int i = 0; i < data.belts.Length; i++)
                {
                    FactoryBeltSaveData beltData = data.belts[i];
                    if (!config.TryGetBelt(beltData.catalogBeltId, out FactoryBeltCatalogEntry entry))
                    {
                        continue;
                    }

                    Vector3 pos = new Vector3(beltData.posX, beltData.posY, beltData.posZ);
                    ConveyorLine belt = SpawnBelt(entry, pos, Quaternion.identity, registerOwned: false);
                    belt.ApplySaveItems(beltData);
                    beltMap[belt.InstanceId] = belt;
                    IncrementOwned(_ownedBeltCounts, belt.CatalogBeltId);
                }

                // Second pass: restore links by instance id.
                for (int i = 0; i < data.belts.Length; i++)
                {
                    FactoryBeltSaveData beltData = data.belts[i];
                    if (!beltMap.TryGetValue(beltData.instanceId, out ConveyorLine belt))
                    {
                        continue;
                    }

                    beltMap.TryGetValue(beltData.splitOutputAId ?? string.Empty, out ConveyorLine splitA);
                    beltMap.TryGetValue(beltData.splitOutputBId ?? string.Empty, out ConveyorLine splitB);
                    beltMap.TryGetValue(beltData.rejectOutputId ?? string.Empty, out ConveyorLine reject);
                    beltMap.TryGetValue(beltData.overflowOutputId ?? string.Empty, out ConveyorLine overflow);
                    machineMap.TryGetValue(beltData.inputMachineId ?? string.Empty, out ProcessingMachine inMachine);
                    machineMap.TryGetValue(beltData.outputMachineId ?? string.Empty, out ProcessingMachine outMachine);
                    belt.SetLinks(splitA, splitB, reject, overflow, inMachine, outMachine);
                    belt.SetFilterType((FactoryItemType)beltData.filterType);
                }
            }

            // Owned totals = placed + still in inventory.
            foreach (KeyValuePair<string, int> pair in _inventoryMachineCounts)
            {
                IncrementOwned(_ownedMachineCounts, pair.Key, pair.Value);
            }

            foreach (KeyValuePair<string, int> pair in _inventoryBeltCounts)
            {
                IncrementOwned(_ownedBeltCounts, pair.Key, pair.Value);
            }

            RefreshLogProgress(forceEvent: true);
            OnInventoryChanged?.Invoke();
            OnFactoryStateChanged?.Invoke();
        }

        public void PersistToSaveSystem()
        {
            if (saveSystem == null)
            {
                return;
            }

            saveSystem.SetCustomState(SaveCustomStateKey, CaptureSaveJson());
        }

        public void TryLoadFromSaveSystem()
        {
            if (saveSystem == null)
            {
                return;
            }

            string json = saveSystem.GetCustomState(SaveCustomStateKey, string.Empty);
            if (!string.IsNullOrEmpty(json))
            {
                ApplySaveJson(json);
            }
        }

        private void TickSimulation(float dt)
        {
            for (int i = 0; i < _machines.Count; i++)
            {
                if (_machines[i] != null)
                {
                    _machines[i].Tick(dt);
                }
            }

            for (int i = 0; i < _fixedMachines.Count; i++)
            {
                if (_fixedMachines[i] != null)
                {
                    _fixedMachines[i].Tick(dt);
                }
            }

            for (int i = 0; i < _belts.Count; i++)
            {
                if (_belts[i] != null)
                {
                    _belts[i].Tick(dt);
                }
            }
        }

        private void RunAutoSell()
        {
            if (gameManager == null)
            {
                return;
            }

            EnsureConfig();
            for (int i = 0; i < _fixedMachines.Count; i++)
            {
                if (_fixedMachines[i] != null)
                {
                    SellAutoSellerBuffer(_fixedMachines[i]);
                }
            }

            for (int i = 0; i < _machines.Count; i++)
            {
                ProcessingMachine machine = _machines[i];
                if (machine == null)
                {
                    continue;
                }

                if (machine.IsAutoSeller)
                {
                    SellAutoSellerBuffer(machine);
                    continue;
                }

                // Optional: machines with full output and no outbound belt can auto-sell.
                if (!machine.TryPeekOutput(out FactoryItemType type, out int count) || count <= 0)
                {
                    continue;
                }

                if (HasOutboundBelt(machine))
                {
                    continue;
                }

                WoodValueLedger ledger = machine.GetComponent<WoodValueLedger>();
                double ledgerPayout = 0d;
                int ledgerUnits = 0;
                if (ledger != null && ledger.OutputUnits > 0)
                {
                    ledger.TakeOutputValue(count, out WoodValueLot takenLot);
                    ledgerPayout = takenLot.totalValue;
                    ledgerUnits = takenLot.units;
                }

                int sold = machine.TryPullOutput(type, count);
                if (sold <= 0)
                {
                    continue;
                }

                double unit = config.GetSaleValue(type);
                int fallbackUnits = Math.Max(0, sold - ledgerUnits);
                double payout = ledgerPayout + unit * fallbackUnits;
                if (payout > 0d)
                {
                    gameManager.TryAddCurrency(payout, FactoryItemIds.DisplayName(type), machine.transform.position);
                    // Mirror sold goods into GameManager inventory lifetime ledger as consumed output.
                    OnAutoSold?.Invoke(FactoryItemIds.ToResourceId(type), payout);
                }
            }
        }

        private void SellAutoSellerBuffer(ProcessingMachine seller)
        {
            // Auto-seller convention: belts deliver into the input buffer; we cash it out here.
            FactoryItemType type = seller.InputStoredType;
            int available = seller.InputCount;
            if (available <= 0 || type == FactoryItemType.None)
            {
                return;
            }

            int sold = seller.TryPullInput(type, available);
            if (sold <= 0)
            {
                return;
            }

            double unit = config.GetSaleValue(type);
            double payout;
            WoodValueLedger ledger = seller.GetComponent<WoodValueLedger>();
            WoodValueLot takenLot = default;
            double ledgerValue = ledger != null ? ledger.TakeInputValue(sold, out takenLot) : 0d;
            if (ledger != null && takenLot.units > 0)
            {
                int fallbackUnits = Math.Max(0, sold - takenLot.units);
                payout = ledgerValue + unit * fallbackUnits;
            }
            else
            {
                payout = unit * sold;
            }

            if (payout > 0d)
            {
                gameManager.TryAddCurrency(payout, FactoryItemIds.DisplayName(type) + " (Auto-Sell)", seller.transform.position);
                if (type == FactoryItemType.RawLog && _fixedMachines.Contains(seller) && sellZone != null)
                {
                    sellZone.RegisterLogStemDeposits(sold);
                }

                OnAutoSold?.Invoke(FactoryItemIds.ToResourceId(type), payout);
            }
        }

        private bool HasOutboundBelt(ProcessingMachine machine)
        {
            for (int i = 0; i < _belts.Count; i++)
            {
                ConveyorLine belt = _belts[i];
                if (belt != null && belt.InputMachine == machine)
                {
                    return true;
                }
            }

            return false;
        }

        private ProcessingMachine SpawnMachine(
            FactoryMachineCatalogEntry entry,
            Vector3 position,
            Quaternion rotation,
            bool registerOwned = true)
        {
            ProcessingMachine machine;
            if (machinePrefab != null)
            {
                machine = Instantiate(machinePrefab, position, rotation, machineRoot);
            }
            else
            {
                GameObject go = new GameObject(entry.displayName);
                go.transform.SetParent(machineRoot, false);
                go.transform.SetPositionAndRotation(position, rotation);
                machine = go.AddComponent<ProcessingMachine>();
            }

            MachineRecipeSO recipe = config.FindRecipe(entry.recipeId) ?? config.FindRecipeForMachine(entry.machineId);
            machine.ConfigureFromCatalog(entry, recipe);
            FactoryMachineVisualFactory.BuildInto(machine.gameObject, entry.machineId);
            FactoryMachineMotion.ApplyForMachineId(machine.gameObject, entry.machineId, machine);
            FactoryMachineVisualFactory.MachineFootprint footprint = FactoryMachineVisualFactory.FootprintFor(entry.machineId);
            EnsurePickupCollider(machine.gameObject, footprint.size, footprint.center);
            WoodValueLedger ledger = machine.gameObject.GetComponent<WoodValueLedger>();
            if (ledger == null)
            {
                ledger = machine.gameObject.AddComponent<WoodValueLedger>();
            }

            ledger.BindMachine(machine);

            if (!entry.isAutoSeller)
            {
                FactoryMachineStation station = machine.gameObject.GetComponent<FactoryMachineStation>();
                if (station == null)
                {
                    station = machine.gameObject.AddComponent<FactoryMachineStation>();
                }

                station.Bind(this, machine);

                if (string.Equals(entry.machineId, "kreissaege_station", StringComparison.Ordinal))
                {
                    TrunkCutterStation cutter = machine.gameObject.GetComponent<TrunkCutterStation>();
                    if (cutter == null)
                    {
                        cutter = machine.gameObject.AddComponent<TrunkCutterStation>();
                    }

                    cutter.TargetMachine = machine;
                    cutter.Ledger = ledger;
                    cutter.SetStationId(machine.InstanceId);
                }
            }

            _machines.Add(machine);
            if (registerOwned)
            {
                IncrementOwned(_ownedMachineCounts, entry.machineId);
            }

            return machine;
        }

        private ConveyorLine SpawnBelt(
            FactoryBeltCatalogEntry entry,
            Vector3 position,
            Quaternion rotation,
            bool registerOwned = true)
        {
            ConveyorLine belt;
            if (beltPrefab != null)
            {
                belt = Instantiate(beltPrefab, position, rotation, beltRoot);
            }
            else
            {
                GameObject go = new GameObject(entry.displayName);
                go.transform.SetParent(beltRoot, false);
                go.transform.SetPositionAndRotation(position, rotation);
                belt = go.AddComponent<ConveyorLine>();
            }

            belt.ConfigureFromCatalog(entry);
            FactoryBeltVisualFactory.BuildInto(belt.gameObject, entry.beltId, entry.tier);
            EnsurePickupCollider(belt.gameObject, new Vector3(1.2f, 0.6f, 4.2f), new Vector3(0f, 0.25f, 0f));
            FactoryBeltStation beltStation = belt.gameObject.GetComponent<FactoryBeltStation>();
            if (beltStation == null)
            {
                beltStation = belt.gameObject.AddComponent<FactoryBeltStation>();
            }

            beltStation.Bind(this, belt);
            _belts.Add(belt);
            if (registerOwned)
            {
                IncrementOwned(_ownedBeltCounts, entry.beltId);
            }

            return belt;
        }

        private void UnlinkMachineFromBelts(ProcessingMachine machine)
        {
            for (int i = 0; i < _belts.Count; i++)
            {
                if (_belts[i] != null)
                {
                    _belts[i].ClearMachineLink(machine);
                }
            }
        }

        private void UnlinkBeltFromOthers(ConveyorLine belt)
        {
            for (int i = 0; i < _belts.Count; i++)
            {
                ConveyorLine other = _belts[i];
                if (other != null && other != belt)
                {
                    other.ClearBeltLink(belt);
                }
            }
        }

        private static void EnsurePickupCollider(GameObject root, Vector3 size, Vector3 center)
        {
            if (root == null)
            {
                return;
            }

            BoxCollider box = root.GetComponent<BoxCollider>();
            if (box == null)
            {
                box = root.AddComponent<BoxCollider>();
            }

            box.isTrigger = false;
            box.size = size;
            box.center = center;
        }

        private void ClearRuntimeFactory()
        {
            for (int i = 0; i < _machines.Count; i++)
            {
                if (_machines[i] != null)
                {
                    Destroy(_machines[i].gameObject);
                }
            }

            for (int i = 0; i < _belts.Count; i++)
            {
                if (_belts[i] != null)
                {
                    Destroy(_belts[i].gameObject);
                }
            }

            _machines.Clear();
            _belts.Clear();
            _ownedMachineCounts.Clear();
            _ownedBeltCounts.Clear();
            _inventoryMachineCounts.Clear();
            _inventoryBeltCounts.Clear();
        }

        private void HandleLogStemDeposited(int totalDeposited)
        {
            _trackedLogs = Math.Max(_trackedLogs, totalDeposited);
            EvaluateUnlock();
            OnUnlockProgressChanged?.Invoke(_trackedLogs, UnlockRequiredLogs);
        }

        private void RefreshLogProgress(bool forceEvent)
        {
            ResolveSellZone();
            if (sellZone != null)
            {
                _trackedLogs = Math.Max(_trackedLogs, sellZone.LogStemsDeposited);
            }

            EvaluateUnlock();
            if (forceEvent)
            {
                OnUnlockProgressChanged?.Invoke(_trackedLogs, UnlockRequiredLogs);
            }
        }

        private void ResolveSellZone()
        {
            if (sellZone == null)
            {
                sellZone = FindAnyObjectByType<SellZone>();
            }
        }

        private void BindSellZoneListener()
        {
            ResolveSellZone();
            if (sellZone == null)
            {
                return;
            }

            sellZone.OnLogStemDeposited -= HandleLogStemDeposited;
            sellZone.OnLogStemDeposited += HandleLogStemDeposited;
        }

        private void UnbindSellZoneListener()
        {
            if (sellZone == null)
            {
                return;
            }

            sellZone.OnLogStemDeposited -= HandleLogStemDeposited;
        }

        private void EvaluateUnlock()
        {
            bool shouldUnlock = _trackedLogs >= UnlockRequiredLogs;
            if (shouldUnlock && !_unlocked)
            {
                _unlocked = true;
            }

            if (_unlocked && !_unlockEventRaised)
            {
                _unlockEventRaised = true;
                OnIndustryShopUnlocked?.Invoke();
            }
        }

        private void EnsureConfig()
        {
            if (config == null)
            {
                config = IndustryConfigSO.CreateRuntimeDefault();
            }
        }

        private static void IncrementOwned(Dictionary<string, int> map, string id, int amount = 1)
        {
            if (string.IsNullOrEmpty(id) || amount <= 0)
            {
                return;
            }

            map.TryGetValue(id, out int count);
            map[id] = count + amount;
        }

        private static bool TryDecrement(Dictionary<string, int> map, string id)
        {
            if (string.IsNullOrEmpty(id) || !map.TryGetValue(id, out int count) || count <= 0)
            {
                return false;
            }

            count--;
            if (count <= 0)
            {
                map.Remove(id);
            }
            else
            {
                map[id] = count;
            }

            return true;
        }

        private static FactoryStockSaveData[] CaptureStock(Dictionary<string, int> map)
        {
            if (map == null || map.Count == 0)
            {
                return Array.Empty<FactoryStockSaveData>();
            }

            var list = new List<FactoryStockSaveData>(map.Count);
            foreach (KeyValuePair<string, int> pair in map)
            {
                if (string.IsNullOrEmpty(pair.Key) || pair.Value <= 0)
                {
                    continue;
                }

                list.Add(new FactoryStockSaveData { id = pair.Key, count = pair.Value });
            }

            return list.ToArray();
        }

        private static void ApplyStock(FactoryStockSaveData[] entries, Dictionary<string, int> map)
        {
            map.Clear();
            if (entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                FactoryStockSaveData entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.id) || entry.count <= 0)
                {
                    continue;
                }

                IncrementOwned(map, entry.id, entry.count);
            }
        }
    }

    [Serializable]
    public class FactorySaveData
    {
        public bool unlocked;
        public int trackedLogs;
        public FactoryMachineSaveData[] machines;
        public FactoryBeltSaveData[] belts;
        public FactoryStockSaveData[] inventoryMachines;
        public FactoryStockSaveData[] inventoryBelts;
        public WoodValueLedger.SaveData[] ledgers;
        public TrunkCutterStation.SaveData[] trunkCutters;
    }

    [Serializable]
    public class FactoryStockSaveData
    {
        public string id;
        public int count;
    }
}
