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
        private readonly Dictionary<string, int> _ownedMachineCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _ownedBeltCounts = new Dictionary<string, int>(StringComparer.Ordinal);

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
        public event Action<ProcessingMachine> OnMachinePurchased;
        public event Action<ConveyorLine> OnBeltPurchased;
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
            RefreshLogProgress(forceEvent: true);
            TryLoadFromSaveSystem();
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

        public bool TryPurchaseMachine(string machineId, Vector3? worldPosition = null)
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

            Vector3 pos = worldPosition ?? machineRoot.position + Vector3.right * _machines.Count * 3f;
            ProcessingMachine machine = SpawnMachine(entry, pos);
            OnMachinePurchased?.Invoke(machine);
            OnFactoryStateChanged?.Invoke();
            PersistToSaveSystem();
            return true;
        }

        public bool TryPurchaseBelt(string beltId, Vector3? worldPosition = null)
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

            Vector3 pos = worldPosition ?? beltRoot.position + Vector3.forward * _belts.Count * 2f;
            ConveyorLine belt = SpawnBelt(entry, pos);
            OnBeltPurchased?.Invoke(belt);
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

            ProcessingMachine sawmill = SpawnMachine(sawEntry, origin);
            ProcessingMachine seller = SpawnMachine(sellerEntry, origin + Vector3.right * 8f);
            ConveyorLine inBelt = SpawnBelt(beltEntry, origin + Vector3.left * 4f);
            ConveyorLine outBelt = SpawnBelt(beltEntry, origin + Vector3.right * 4f);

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
            FactorySaveData data = new FactorySaveData
            {
                unlocked = _unlocked,
                trackedLogs = _trackedLogs,
                machines = new FactoryMachineSaveData[_machines.Count],
                belts = new FactoryBeltSaveData[_belts.Count]
            };

            for (int i = 0; i < _machines.Count; i++)
            {
                data.machines[i] = _machines[i].CaptureSave();
            }

            for (int i = 0; i < _belts.Count; i++)
            {
                data.belts[i] = _belts[i].CaptureSave();
            }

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
            Dictionary<string, ProcessingMachine> machineMap = new Dictionary<string, ProcessingMachine>(StringComparer.Ordinal);
            Dictionary<string, ConveyorLine> beltMap = new Dictionary<string, ConveyorLine>(StringComparer.Ordinal);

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
                    ProcessingMachine machine = SpawnMachine(entry, pos, registerOwned: false);
                    machine.ApplySave(machineData, recipe);
                    machineMap[machine.InstanceId] = machine;
                    IncrementOwned(_ownedMachineCounts, machine.CatalogMachineId);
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
                    ConveyorLine belt = SpawnBelt(entry, pos, registerOwned: false);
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

            RefreshLogProgress(forceEvent: true);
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

                int sold = machine.TryPullOutput(type, count);
                if (sold <= 0)
                {
                    continue;
                }

                double unit = config.GetSaleValue(type);
                double payout = unit * sold;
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
            double payout = unit * sold;
            if (payout > 0d)
            {
                gameManager.TryAddCurrency(payout, FactoryItemIds.DisplayName(type) + " (Auto-Sell)", seller.transform.position);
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

        private ProcessingMachine SpawnMachine(FactoryMachineCatalogEntry entry, Vector3 position, bool registerOwned = true)
        {
            ProcessingMachine machine;
            if (machinePrefab != null)
            {
                machine = Instantiate(machinePrefab, position, Quaternion.identity, machineRoot);
            }
            else
            {
                GameObject go = new GameObject(entry.displayName);
                go.transform.SetParent(machineRoot, false);
                go.transform.position = position;
                machine = go.AddComponent<ProcessingMachine>();
            }

            MachineRecipeSO recipe = config.FindRecipe(entry.recipeId) ?? config.FindRecipeForMachine(entry.machineId);
            machine.ConfigureFromCatalog(entry, recipe);
            FactoryMachineVisualFactory.BuildInto(machine.gameObject, entry.machineId);
            _machines.Add(machine);
            if (registerOwned)
            {
                IncrementOwned(_ownedMachineCounts, entry.machineId);
            }

            return machine;
        }

        private ConveyorLine SpawnBelt(FactoryBeltCatalogEntry entry, Vector3 position, bool registerOwned = true)
        {
            ConveyorLine belt;
            if (beltPrefab != null)
            {
                belt = Instantiate(beltPrefab, position, Quaternion.identity, beltRoot);
            }
            else
            {
                GameObject go = new GameObject(entry.displayName);
                go.transform.SetParent(beltRoot, false);
                go.transform.position = position;
                belt = go.AddComponent<ConveyorLine>();
            }

            belt.ConfigureFromCatalog(entry);
            FactoryBeltVisualFactory.BuildInto(belt.gameObject, entry.beltId, entry.tier);
            _belts.Add(belt);
            if (registerOwned)
            {
                IncrementOwned(_ownedBeltCounts, entry.beltId);
            }

            return belt;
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

        private static void IncrementOwned(Dictionary<string, int> map, string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            map.TryGetValue(id, out int count);
            map[id] = count + 1;
        }
    }

    [Serializable]
    public class FactorySaveData
    {
        public bool unlocked;
        public int trackedLogs;
        public FactoryMachineSaveData[] machines;
        public FactoryBeltSaveData[] belts;
    }
}
