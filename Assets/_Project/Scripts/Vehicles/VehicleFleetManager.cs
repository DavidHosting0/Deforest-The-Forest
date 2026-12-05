using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Machines;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Vehicles
{
    /// <summary>One persisted cargo line. <c>kind</c> is module-defined ("resource", "log", "fuel", ...).</summary>
    [Serializable]
    public struct SavedCargoEntry
    {
        public string kind;
        public string resourceId;
        public string treeId;
        public bool debarked;
        public int count;
    }

    [Serializable]
    public class VehicleInstanceSaveData
    {
        public string instanceId;
        public string vehicleId;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW = 1f;
        public float driveFuelLiters;
        public float cargoDieselLiters;
        public float condition = 1f;
        public int liveryIndex;
        public int unlockedLiveryMask = 1;
        public int[] upgradeLevels = new int[VehicleDefinitionSO.UpgradeSlotCount];
        public SavedCargoEntry[] cargo = Array.Empty<SavedCargoEntry>();
    }

    [Serializable]
    public class VehicleFleetSaveData
    {
        public int garageTierUnlocked = 1;
        public VehicleInstanceSaveData[] vehicles = Array.Empty<VehicleInstanceSaveData>();
    }

    /// <summary>Runtime handle for one owned vehicle with all core components resolved.</summary>
    public sealed class FleetVehicle
    {
        public string InstanceId;
        public VehicleDefinitionSO Definition;
        public GameObject GameObject;
        public VehicleAgent Agent;
        public VehicleUpgradeComponent Upgrades;
        public VehicleFuelComponent Fuel;
        public VehicleDamageComponent Damage;
        public VehicleLiveryController Livery;
        public VehicleAnimatorController Animator;
        public VehicleCameraRig CameraRig;

        public bool IsAlive => GameObject != null;
        public Vector3 Position => GameObject != null ? GameObject.transform.position : Vector3.zero;
    }

    /// <summary>
    /// Owns every purchased vehicle instance: spawn/adopt, component wiring order (upgrades -> fuel -> livery -> animator -> camera),
    /// purchase gating (garage tier, player level, stems felled), and <c>vehicles_fleet_v1</c> persistence through
    /// <see cref="SaveSystem"/> (<c>OnSaveStarted</c> persist, <c>OnLoadCompleted</c> restore), mirroring FactoryManager.
    /// </summary>
    public sealed class VehicleFleetManager : MonoBehaviour
    {
        public const string SaveCustomStateKey = "vehicles_fleet_v1";
        public const int MaxGarageTier = 3;

        private static VehicleFleetManager _instance;

        [SerializeField] private VehicleDefinitionSO[] catalog = Array.Empty<VehicleDefinitionSO>();
        [SerializeField] private VehicleFuelConfigSO fuelConfig;
        [SerializeField] private SaveSystem saveSystem;
        [SerializeField] private EconomyManager economy;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private ForestZoneStreamer forestZones;
        [SerializeField, Range(1, MaxGarageTier)] private int garageTierUnlocked = 1;

        private readonly List<FleetVehicle> _vehicles = new List<FleetVehicle>(16);
        private readonly List<SavedCargoEntry> _cargoScratch = new List<SavedCargoEntry>(16);
        private bool _subscribed;
        private bool _forestSubscribed;
        private bool _initialLoadDone;

        public static VehicleFleetManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<VehicleFleetManager>();
                }

                return _instance;
            }
        }

        public IReadOnlyList<VehicleDefinitionSO> Catalog => catalog;
        public IReadOnlyList<FleetVehicle> Vehicles => _vehicles;
        public int GarageTierUnlocked => garageTierUnlocked;
        public VehicleFuelConfigSO FuelConfig => fuelConfig;

        public event Action OnFleetChanged;
        public event Action<FleetVehicle> OnVehicleSpawned;
        public event Action<FleetVehicle> OnVehicleRemoved;
        public event Action<int> OnGarageTierChanged;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[VehicleFleetManager] Duplicate instance on " + name, this);
            }
            else
            {
                _instance = this;
            }

            if (fuelConfig != null)
            {
                VehicleFuelConfigSO.SetActive(fuelConfig);
            }
        }

        private void OnEnable()
        {
            Subscribe();
            SubscribeForest();
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnsubscribeForest();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            UnsubscribeForest();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Start()
        {
            ResolveReferences();
            Subscribe();
            SubscribeForest();
            if (!_initialLoadDone && _vehicles.Count == 0)
            {
                TryLoadFromSaveSystem();
            }

            _initialLoadDone = true;
        }

        public void SetReferences(SaveSystem save, EconomyManager eco, GameManager gm, ForestZoneStreamer forest)
        {
            Unsubscribe();
            UnsubscribeForest();
            saveSystem = save;
            economy = eco;
            gameManager = gm;
            forestZones = forest;
            if (isActiveAndEnabled)
            {
                Subscribe();
                SubscribeForest();
            }
        }

        public void SetCatalog(VehicleDefinitionSO[] definitions)
        {
            catalog = definitions ?? Array.Empty<VehicleDefinitionSO>();
        }

        private void ResolveReferences()
        {
            if (saveSystem == null) saveSystem = FindFirstObjectByType<SaveSystem>();
            if (economy == null) economy = FindFirstObjectByType<EconomyManager>();
            if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
            if (forestZones == null)
            {
                UnsubscribeForest();
                forestZones = FindFirstObjectByType<ForestZoneStreamer>();
            }
        }

        private void Subscribe()
        {
            if (_subscribed || saveSystem == null)
            {
                return;
            }

            saveSystem.OnSaveStarted += HandleSaveStarted;
            saveSystem.OnLoadCompleted += HandleLoadCompleted;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed || saveSystem == null)
            {
                _subscribed = false;
                return;
            }

            saveSystem.OnSaveStarted -= HandleSaveStarted;
            saveSystem.OnLoadCompleted -= HandleLoadCompleted;
            _subscribed = false;
        }

        private void SubscribeForest()
        {
            if (_forestSubscribed || forestZones == null)
            {
                return;
            }

            forestZones.OnFelledCountChanged += HandleFelledCountChanged;
            _forestSubscribed = true;
        }

        private void UnsubscribeForest()
        {
            if (!_forestSubscribed)
            {
                return;
            }

            if (forestZones != null)
            {
                forestZones.OnFelledCountChanged -= HandleFelledCountChanged;
            }

            _forestSubscribed = false;
        }

        private void HandleFelledCountChanged(int _)
        {
            OnFleetChanged?.Invoke();
        }

        // ------------------------------------------------------------------ catalog + gating

        public VehicleDefinitionSO FindDefinition(string vehicleId)
        {
            if (string.IsNullOrEmpty(vehicleId) || catalog == null)
            {
                return null;
            }

            for (int i = 0; i < catalog.Length; i++)
            {
                if (catalog[i] != null && catalog[i].MatchesId(vehicleId))
                {
                    return catalog[i];
                }
            }

            return null;
        }

        public int GetOwnedCount(string vehicleId)
        {
            int count = 0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i].IsAlive && _vehicles[i].Definition != null && _vehicles[i].Definition.MatchesId(vehicleId))
                {
                    count++;
                }
            }

            return count;
        }

        public double GetNextPurchaseCost(VehicleDefinitionSO def)
        {
            return def != null ? def.GetPurchaseCost(GetOwnedCount(def.vehicleId)) : 0d;
        }

        /// <summary>True while the DEV vehicle cheat (<see cref="DevCheats"/> F8) waives cash and unlock requirements.</summary>
        public static bool IsDevFreePurchase => DevCheats.VehicleCheatActive;

        /// <summary>Lets open Garage UI refresh after the DEV vehicle cheat is toggled.</summary>
        public void NotifyDevCheatChanged()
        {
            OnFleetChanged?.Invoke();
        }

        /// <summary>Empty string when the vehicle may be bought, otherwise a lock reason (German).</summary>
        public string GetLockReason(VehicleDefinitionSO def)
        {
            if (def == null)
            {
                return "Unbekanntes Fahrzeug";
            }

            if (IsDevFreePurchase)
            {
                return string.Empty;
            }

            if (garageTierUnlocked < def.requiredGarageTier)
            {
                return "Garage Stufe " + def.requiredGarageTier;
            }

            int level = gameManager != null ? gameManager.Level : int.MaxValue;
            if (level < def.requiredPlayerLevel)
            {
                return "Level " + def.requiredPlayerLevel;
            }

            int stems = forestZones != null ? forestZones.TreesFelled : int.MaxValue;
            if (stems < def.requiredStemsFelled)
            {
                // Show live progress so the garage footer ticks up as trees fall (gate still Madajo TreesFelled).
                return stems.ToString("N0") + "/" + def.requiredStemsFelled.ToString("N0") + " Stämme gefällt";
            }

            return string.Empty;
        }

        public bool IsUnlocked(VehicleDefinitionSO def) => string.IsNullOrEmpty(GetLockReason(def));

        public bool CanAfford(VehicleDefinitionSO def)
        {
            if (def != null && IsDevFreePurchase)
            {
                return true;
            }

            return economy != null && def != null && economy.CurrentMoney + 0.0001d >= GetNextPurchaseCost(def);
        }

        public void SetGarageTier(int tier)
        {
            int clamped = Mathf.Clamp(tier, 1, MaxGarageTier);
            if (clamped == garageTierUnlocked)
            {
                return;
            }

            garageTierUnlocked = clamped;
            OnGarageTierChanged?.Invoke(garageTierUnlocked);
            OnFleetChanged?.Invoke();
        }

        /// <summary>Gate + pay + spawn. Returns null (with <paramref name="failReason"/>) on failure.</summary>
        public FleetVehicle PurchaseVehicle(VehicleDefinitionSO def, Vector3 position, Quaternion rotation, out string failReason)
        {
            failReason = GetLockReason(def);
            if (!string.IsNullOrEmpty(failReason))
            {
                return null;
            }

            bool devFree = IsDevFreePurchase;
            double cost = devFree ? 0d : GetNextPurchaseCost(def);
            if (!devFree && (economy == null || !economy.TrySpend(cost)))
            {
                failReason = "Nicht genug Geld";
                return null;
            }

            FleetVehicle vehicle = SpawnVehicle(def, position, rotation, null);
            if (vehicle == null)
            {
                if (!devFree)
                {
                    economy.AddMoney(cost);
                }

                failReason = "Fahrzeug-Prefab fehlt";
            }
            else if (!devFree)
            {
                GarageLedger.Record(GarageLedgerCategory.VehiclePurchase, cost);
            }

            return vehicle;
        }

        // ------------------------------------------------------------------ sell + repair

        public const float SellFractionOfNew = 0.55f;
        public const float SellUpgradeRefundFraction = 0.35f;

        /// <summary>Payout for selling <paramref name="vehicle"/>: 55 % of the base price scaled by condition, plus 35 % of the upgrade money invested.</summary>
        public double GetSellValue(FleetVehicle vehicle)
        {
            if (vehicle == null || vehicle.Definition == null)
            {
                return 0d;
            }

            VehicleDefinitionSO def = vehicle.Definition;
            float condition = vehicle.Damage != null ? vehicle.Damage.Condition01 : 1f;
            double value = Math.Max(0d, def.basePurchaseCost) * SellFractionOfNew * (0.45d + 0.55d * condition);
            if (vehicle.Upgrades != null && def.upgradeSlots != null)
            {
                double invested = 0d;
                int slots = Math.Min(def.upgradeSlots.Length, VehicleDefinitionSO.UpgradeSlotCount);
                for (int s = 0; s < slots; s++)
                {
                    int level = vehicle.Upgrades.GetLevel(s);
                    for (int l = 0; l < level; l++)
                    {
                        invested += def.upgradeSlots[s].CostForNextLevel(l);
                    }
                }

                value += invested * SellUpgradeRefundFraction;
            }

            return Math.Floor(value);
        }

        /// <summary>Empty string when the vehicle can be sold, otherwise the reason (German).</summary>
        public string GetSellBlockReason(FleetVehicle vehicle)
        {
            if (vehicle == null || !vehicle.IsAlive)
            {
                return "Kein Fahrzeug gewählt";
            }

            if (vehicle.Agent != null && vehicle.Agent.IsBoarded)
            {
                return "Erst aus dem Fahrzeug aussteigen";
            }

            return string.Empty;
        }

        public bool SellVehicle(FleetVehicle vehicle, out double payout, out string failReason)
        {
            payout = 0d;
            failReason = GetSellBlockReason(vehicle);
            if (!string.IsNullOrEmpty(failReason))
            {
                return false;
            }

            if (economy == null)
            {
                failReason = "Keine Wirtschaft verfügbar";
                return false;
            }

            payout = GetSellValue(vehicle);
            if (!RemoveVehicle(vehicle, destroy: true))
            {
                failReason = "Fahrzeug nicht im Fuhrpark";
                payout = 0d;
                return false;
            }

            if (payout > 0d)
            {
                economy.AddMoney(payout, "Fahrzeugverkauf");
            }

            GarageLedger.Record(GarageLedgerCategory.VehicleSale, payout);
            return true;
        }

        public double GetRepairCost(FleetVehicle vehicle)
        {
            if (vehicle == null || vehicle.Damage == null)
            {
                return 0d;
            }

            return VehicleDamageComponent.GetRepairCost(vehicle.Definition, vehicle.Damage.Condition01);
        }

        public bool NeedsRepair(FleetVehicle vehicle) => vehicle != null && vehicle.Damage != null && vehicle.Damage.IsDamaged;

        public bool TryRepairVehicle(FleetVehicle vehicle, out double cost, out string failReason)
        {
            cost = 0d;
            failReason = string.Empty;
            if (vehicle == null || !vehicle.IsAlive || vehicle.Damage == null)
            {
                failReason = "Kein Fahrzeug gewählt";
                return false;
            }

            if (!vehicle.Damage.IsDamaged)
            {
                failReason = "Kein Schaden";
                return false;
            }

            cost = GetRepairCost(vehicle);
            if (economy == null || !economy.TrySpend(cost))
            {
                failReason = "Nicht genug Geld";
                cost = 0d;
                return false;
            }

            vehicle.Damage.RepairFully();
            GarageLedger.Record(GarageLedgerCategory.Repair, cost);
            OnFleetChanged?.Invoke();
            return true;
        }

        // ------------------------------------------------------------------ spawn / adopt

        public FleetVehicle SpawnVehicle(VehicleDefinitionSO def, Vector3 position, Quaternion rotation, VehicleInstanceSaveData saved)
        {
            if (def == null)
            {
                return null;
            }

            if (def.vehiclePrefab == null)
            {
                Debug.LogWarning("[VehicleFleetManager] " + def.vehicleId + " has no vehiclePrefab bound; run VehicleAssetBuilder.BindAllPrefabsAndLiveries.", def);
                return null;
            }

            GameObject instance = Instantiate(def.vehiclePrefab, position, rotation);
            instance.name = "Vehicle_" + def.vehicleId;
            return Adopt(instance, def, saved);
        }

        /// <summary>Registers an already-instantiated vehicle (Garage spawner) and wires all core components.</summary>
        public FleetVehicle Adopt(GameObject instance, VehicleDefinitionSO def, VehicleInstanceSaveData saved = null)
        {
            if (instance == null || def == null)
            {
                return null;
            }

            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i].GameObject == instance)
                {
                    return _vehicles[i];
                }
            }

            FleetVehicle vehicle = new FleetVehicle
            {
                InstanceId = saved != null && !string.IsNullOrEmpty(saved.instanceId) ? saved.instanceId : "veh_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                Definition = def,
                GameObject = instance,
                Agent = instance.GetComponent<VehicleAgent>(),
                Upgrades = GetOrAdd<VehicleUpgradeComponent>(instance),
                Fuel = GetOrAdd<VehicleFuelComponent>(instance),
                Damage = GetOrAdd<VehicleDamageComponent>(instance),
                Livery = GetOrAdd<VehicleLiveryController>(instance),
                Animator = GetOrAdd<VehicleAnimatorController>(instance),
                CameraRig = GetOrAdd<VehicleCameraRig>(instance)
            };

            vehicle.Upgrades.Initialize(def, saved != null ? saved.upgradeLevels : null);
            vehicle.Fuel.Initialize(def, fuelConfig, saved != null ? saved.driveFuelLiters : -1f, saved != null ? saved.cargoDieselLiters : -1f);
            vehicle.Damage.Initialize(def, saved != null ? saved.condition : 1f);
            vehicle.Fuel.RefreshModules();
            vehicle.Livery.Initialize(def, saved != null ? saved.liveryIndex : 0, saved != null ? saved.unlockedLiveryMask : 1);
            vehicle.Animator.Initialize(def);
            vehicle.CameraRig.Initialize(def);
            vehicle.Fuel.RefreshModules();
            vehicle.Animator.RefreshModules();

            IVehicleFunctionModule[] modules = instance.GetComponents<IVehicleFunctionModule>();
            if (modules.Length > 0)
            {
                VehicleModuleContext context = VehicleModuleContext.Resolve(instance);
                for (int i = 0; i < modules.Length; i++)
                {
                    modules[i].Bind(context);
                    if (saved != null && saved.cargo != null && saved.cargo.Length > 0)
                    {
                        modules[i].RestoreCargo(saved.cargo);
                    }
                }
            }

            VehicleCargoBedVisual bedVisual = instance.GetComponent<VehicleCargoBedVisual>();
            if (bedVisual == null)
            {
                bedVisual = instance.AddComponent<VehicleCargoBedVisual>();
            }

            bedVisual.ForceRefresh();

            _vehicles.Add(vehicle);
            OnVehicleSpawned?.Invoke(vehicle);
            OnFleetChanged?.Invoke();
            return vehicle;
        }

        public bool RemoveVehicle(FleetVehicle vehicle, bool destroy = true)
        {
            if (vehicle == null || !_vehicles.Remove(vehicle))
            {
                return false;
            }

            if (destroy && vehicle.GameObject != null)
            {
                Destroy(vehicle.GameObject);
            }

            OnVehicleRemoved?.Invoke(vehicle);
            OnFleetChanged?.Invoke();
            return true;
        }

        public FleetVehicle Find(GameObject instance)
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i].GameObject == instance)
                {
                    return _vehicles[i];
                }
            }

            return null;
        }

        public FleetVehicle FindByInstanceId(string instanceId)
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i].InstanceId == instanceId)
                {
                    return _vehicles[i];
                }
            }

            return null;
        }

        /// <summary>Nearest owned vehicle within <paramref name="radius"/> of <paramref name="center"/> (Garage service pad lookup).</summary>
        public FleetVehicle FindNearest(Vector3 center, float radius)
        {
            FleetVehicle best = null;
            float bestSqr = radius * radius;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (!_vehicles[i].IsAlive)
                {
                    continue;
                }

                float sqr = (_vehicles[i].Position - center).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = _vehicles[i];
                }
            }

            return best;
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T existing = go.GetComponent<T>();
            return existing != null ? existing : go.AddComponent<T>();
        }

        // ------------------------------------------------------------------ persistence

        public VehicleFleetSaveData CaptureSaveData()
        {
            _vehicles.RemoveAll(v => !v.IsAlive);
            VehicleInstanceSaveData[] items = new VehicleInstanceSaveData[_vehicles.Count];
            for (int i = 0; i < _vehicles.Count; i++)
            {
                FleetVehicle v = _vehicles[i];
                Transform t = v.GameObject.transform;
                Quaternion q = t.rotation;
                _cargoScratch.Clear();
                IVehicleFunctionModule[] modules = v.GameObject.GetComponents<IVehicleFunctionModule>();
                for (int m = 0; m < modules.Length; m++)
                {
                    modules[m].CaptureCargo(_cargoScratch);
                }

                items[i] = new VehicleInstanceSaveData
                {
                    instanceId = v.InstanceId,
                    vehicleId = v.Definition != null ? v.Definition.vehicleId : string.Empty,
                    posX = t.position.x,
                    posY = t.position.y,
                    posZ = t.position.z,
                    rotX = q.x,
                    rotY = q.y,
                    rotZ = q.z,
                    rotW = q.w,
                    driveFuelLiters = v.Fuel != null ? v.Fuel.CurrentFuelLiters : 0f,
                    cargoDieselLiters = v.Fuel != null ? v.Fuel.CargoDieselLiters : 0f,
                    condition = v.Damage != null ? v.Damage.Condition01 : 1f,
                    liveryIndex = v.Livery != null ? v.Livery.LiveryIndex : 0,
                    unlockedLiveryMask = v.Livery != null ? v.Livery.UnlockedLiveryMask : 1,
                    upgradeLevels = v.Upgrades != null ? v.Upgrades.CaptureLevels() : new int[VehicleDefinitionSO.UpgradeSlotCount],
                    cargo = _cargoScratch.ToArray()
                };
            }

            return new VehicleFleetSaveData { garageTierUnlocked = garageTierUnlocked, vehicles = items };
        }

        public string CaptureSaveJson() => JsonUtility.ToJson(CaptureSaveData());

        public void PersistToSaveSystem()
        {
            if (saveSystem != null)
            {
                saveSystem.SetCustomState(SaveCustomStateKey, CaptureSaveJson());
            }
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

        public void ApplySaveJson(string json)
        {
            VehicleFleetSaveData data = null;
            try
            {
                data = JsonUtility.FromJson<VehicleFleetSaveData>(json);
            }
            catch (ArgumentException ex)
            {
                Debug.LogWarning("[VehicleFleetManager] Invalid fleet save json: " + ex.Message);
            }

            if (data == null)
            {
                return;
            }

            ClearFleet();
            garageTierUnlocked = Mathf.Clamp(data.garageTierUnlocked, 1, MaxGarageTier);
            if (data.vehicles != null)
            {
                for (int i = 0; i < data.vehicles.Length; i++)
                {
                    VehicleInstanceSaveData saved = data.vehicles[i];
                    if (saved == null)
                    {
                        continue;
                    }

                    VehicleDefinitionSO def = FindDefinition(saved.vehicleId);
                    if (def == null)
                    {
                        Debug.LogWarning("[VehicleFleetManager] Unknown vehicleId in save: " + saved.vehicleId);
                        continue;
                    }

                    Vector3 pos = new Vector3(saved.posX, saved.posY, saved.posZ);
                    Quaternion rot = new Quaternion(saved.rotX, saved.rotY, saved.rotZ, saved.rotW);
                    if (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                    {
                        rot = Quaternion.identity;
                    }

                    SpawnVehicle(def, pos, rot, saved);
                }
            }

            OnGarageTierChanged?.Invoke(garageTierUnlocked);
            OnFleetChanged?.Invoke();
        }

        private void ClearFleet()
        {
            for (int i = _vehicles.Count - 1; i >= 0; i--)
            {
                FleetVehicle v = _vehicles[i];
                _vehicles.RemoveAt(i);
                if (v.GameObject != null)
                {
                    Destroy(v.GameObject);
                }

                OnVehicleRemoved?.Invoke(v);
            }
        }

        private void HandleSaveStarted()
        {
            PersistToSaveSystem();
        }

        private void HandleLoadCompleted()
        {
            _initialLoadDone = true;
            string json = saveSystem != null ? saveSystem.GetCustomState(SaveCustomStateKey, string.Empty) : string.Empty;
            if (string.IsNullOrEmpty(json))
            {
                ClearFleet();
                garageTierUnlocked = 1;
                OnFleetChanged?.Invoke();
                return;
            }

            ApplySaveJson(json);
        }
    }
}
