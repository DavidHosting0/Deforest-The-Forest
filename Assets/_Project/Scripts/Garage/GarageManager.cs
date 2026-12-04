using System;
using System.Collections.Generic;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.Vehicles;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Scene singleton of the placeable garage system. Owns pricing of new garages (shop offer injected into every
    /// <see cref="CampShop"/>), placement, the per-garage diesel economy (order totals, history), the shared money ledger
    /// and persistence (<c>garages_placed_v1</c>) through <see cref="SaveSystem"/>, mirroring FactoryManager and
    /// <see cref="VehicleFleetManager"/>. The vehicle fleet itself stays in <see cref="VehicleFleetManager"/> and is shared.
    /// </summary>
    public sealed class GarageManager : MonoBehaviour
    {
        public const string SaveCustomStateKey = "garages_placed_v1";
        public const string ShopOfferId = "garage_placeable";
        public const float DefaultDieselPricePerLiter = 1.80f;
        public const float DefaultHeliFuelPricePerLiter = 2.40f;
        public const float MinPricePerLiter = 0.05f;
        public const float MaxPricePerLiter = 50f;

        private static GarageManager _instance;
        private static int _lastSearchFrame = -1;

        [Header("Pricing")]
        [SerializeField] private double baseGaragePrice = 18000d;
        [Tooltip("1 = every garage costs the same, >1 = each further garage costs this much more than the previous.")]
        [SerializeField, Min(1f)] private float priceGrowth = 1.5f;
        [SerializeField] private float dieselPricePerLiter = DefaultDieselPricePerLiter;
        [SerializeField] private float heliFuelPricePerLiter = DefaultHeliFuelPricePerLiter;

        [Header("New garage")]
        [SerializeField] private float starterSiloLiters = 300f;
        [SerializeField] private float starterHeliLiters = 100f;
        [SerializeField] private float[] orderPresetLiters = { 500f, 1000f, 2500f, 5000f };
        [Tooltip("Optional baked prefab (GaragePrefabBuilder). Empty = the primitive fallback is built at runtime.")]
        [SerializeField] private GameObject garagePrefab;

        [Header("References (auto-found when empty)")]
        [SerializeField] private SaveSystem saveSystem;
        [SerializeField] private EconomyManager economy;

        private readonly List<ShopOfferDefinition> _runtimeOffers = new List<ShopOfferDefinition>();
        private readonly HashSet<CampShop> _hookedShops = new HashSet<CampShop>();
        private GarageLedgerData _ledger = new GarageLedgerData();
        private GaragePlacementController _placement;
        private ShopOfferDefinition _offer;
        private DieselOrderTerminalUI _terminalUi;
        private GarageOfficePanelUI _officeUi;
        private int _purchasedCount;
        private int _pendingPlacements;
        private int _nextGarageNumber = 1;
        private bool _subscribed;
        private bool _initialLoadDone;
        private bool _placeWhenShopCloses;

        public static GarageManager Instance
        {
            get
            {
                if (_instance == null && _lastSearchFrame != Time.frameCount)
                {
                    _lastSearchFrame = Time.frameCount;
                    _instance = FindFirstObjectByType<GarageManager>();
                }

                return _instance;
            }
        }

        public GarageLedgerData Ledger => _ledger;
        public int PurchasedCount => _purchasedCount;
        public int PendingPlacements => _pendingPlacements;
        public int NextGarageNumber => _nextGarageNumber;
        public double BaseGaragePrice => baseGaragePrice;
        public float PriceGrowth => priceGrowth;
        public float DieselPricePerLiter => dieselPricePerLiter;
        public float HeliFuelPricePerLiter => heliFuelPricePerLiter;
        public IReadOnlyList<float> OrderPresetLiters => orderPresetLiters;
        public ShopOfferDefinition ShopOffer => _offer;
        public GaragePlacementController Placement => EnsurePlacementController();
        public EconomyManager Economy => economy;

        public event Action Changed;
        public event Action<PlaceableGarage> GaragePlaced;
        public event Action<PlaceableGarage, GarageOrderRecord> FuelOrdered;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[GarageManager] Duplicate instance on " + name, this);
            }
            else
            {
                _instance = this;
            }

            ResolveReferences();
        }

        private void OnEnable()
        {
            Subscribe();
            FuelStationPad.RefuelBlocked += HandleRefuelBlocked;
        }

        private void OnDisable()
        {
            Unsubscribe();
            FuelStationPad.RefuelBlocked -= HandleRefuelBlocked;
            UnhookShops();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Start()
        {
            ResolveReferences();
            Subscribe();
            InjectShopOffer();
            if (!_initialLoadDone && PlaceableGarage.All.Count == 0)
            {
                TryLoadFromSaveSystem();
            }

            _initialLoadDone = true;
        }

        private void Update()
        {
            if (_pendingPlacements > 0
                && !(_placement != null && _placement.IsPlacing)
                && !GarageModalShell.AnyOpen
                && GameInput.GetKeyDown(KeyCode.H))
            {
                BeginPlacement();
            }
        }

        public void SetReferences(SaveSystem save, EconomyManager eco)
        {
            Unsubscribe();
            saveSystem = save;
            economy = eco;
            if (isActiveAndEnabled)
            {
                Subscribe();
            }
        }

        public void SetGaragePrefab(GameObject prefab)
        {
            garagePrefab = prefab;
        }

        public void ConfigurePricing(double basePrice, float growth)
        {
            baseGaragePrice = Math.Max(0d, basePrice);
            priceGrowth = Mathf.Max(1f, growth);
            NotifyChanged();
        }

        private void ResolveReferences()
        {
            if (saveSystem == null) saveSystem = FindFirstObjectByType<SaveSystem>();
            if (economy == null) economy = FindFirstObjectByType<EconomyManager>();
        }

        // ------------------------------------------------------------------ pricing and buying

        /// <summary>Price of the next garage: grows by <see cref="PriceGrowth"/> per garage already bought (1 = fixed), rounded up to 50.</summary>
        public double GetNextGaragePrice() => GetGaragePrice(_purchasedCount);

        public double GetGaragePrice(int alreadyOwned)
        {
            double raw = baseGaragePrice * Math.Pow(Math.Max(1d, priceGrowth), Math.Max(0, alreadyOwned));
            return Math.Ceiling(raw / 50d) * 50d;
        }

        public bool CanPurchaseGarage()
        {
            ResolveReferences();
            return economy != null && economy.CanAfford(GetNextGaragePrice());
        }

        public bool TryPurchaseGarage(out string failReason)
        {
            failReason = string.Empty;
            ResolveReferences();
            if (economy == null)
            {
                failReason = "Keine Wirtschaft gefunden.";
                return false;
            }

            double price = GetNextGaragePrice();
            if (!economy.TrySpend(price))
            {
                failReason = "Nicht genug Geld.";
                return false;
            }

            _purchasedCount++;
            _pendingPlacements++;
            _placeWhenShopCloses = true;
            GarageLedger.Record(GarageLedgerCategory.GaragePurchase, price);
            GarageToast.Show("Garage gekauft. Schliesse den Shop und platziere sie.", new Color(0.45f, 0.95f, 0.6f));
            NotifyChanged();
            return true;
        }

        // ------------------------------------------------------------------ placement

        public bool BeginPlacement()
        {
            if (_pendingPlacements <= 0)
            {
                return false;
            }

            GaragePlacementController controller = EnsurePlacementController();
            controller.Confirmed -= HandlePlacementConfirmed;
            controller.Cancelled -= HandlePlacementCancelled;
            controller.Confirmed += HandlePlacementConfirmed;
            controller.Cancelled += HandlePlacementCancelled;
            return controller.Begin();
        }

        private GaragePlacementController EnsurePlacementController()
        {
            if (_placement == null)
            {
                _placement = GaragePlacementController.Instance;
            }

            if (_placement == null)
            {
                _placement = gameObject.AddComponent<GaragePlacementController>();
            }

            return _placement;
        }

        private void HandlePlacementConfirmed(Vector3 position, Quaternion rotation)
        {
            PlaceGarageAt(position, rotation, consumePending: true);
        }

        private void HandlePlacementCancelled()
        {
            if (_pendingPlacements > 0)
            {
                GarageToast.Show($"Garage vorgemerkt ({_pendingPlacements}). Mit [H] platzieren.", new Color(1f, 0.85f, 0.4f));
            }
        }

        /// <summary>Creates a garage at the given pose with starter fuel and consumes one pending placement when asked to.</summary>
        public PlaceableGarage PlaceGarageAt(Vector3 position, Quaternion rotation, bool consumePending)
        {
            PlaceableGarage garage = SpawnGarage(position, rotation, "garage_" + Guid.NewGuid().ToString("N").Substring(0, 8), _nextGarageNumber++);
            if (garage.GroundSilo != null)
            {
                garage.GroundSilo.SetStock(starterSiloLiters);
            }

            if (garage.HeliTank != null)
            {
                garage.HeliTank.SetStock(starterHeliLiters);
            }

            if (consumePending)
            {
                _pendingPlacements = Mathf.Max(0, _pendingPlacements - 1);
            }

            GarageToast.Show(garage.DisplayName + " platziert.", new Color(0.45f, 0.95f, 0.6f));
            GaragePlaced?.Invoke(garage);
            NotifyChanged();
            return garage;
        }

        private PlaceableGarage SpawnGarage(Vector3 position, Quaternion rotation, string id, int number)
        {
            GameObject go;
            if (garagePrefab != null)
            {
                go = Instantiate(garagePrefab, position, rotation);
                go.name = "PlaceableGarage_" + number;
            }
            else
            {
                go = GarageVisualFactory.CreateGarage("PlaceableGarage_" + number);
                go.transform.SetPositionAndRotation(position, rotation);
            }

            PlaceableGarage garage = go.GetComponent<PlaceableGarage>();
            if (garage == null)
            {
                garage = go.AddComponent<PlaceableGarage>();
            }

            garage.AutoWire();
            garage.Initialize(id, number);
            garage.Changed += HandleGarageChanged;
            return garage;
        }

        public void RemoveAllGarages()
        {
            List<PlaceableGarage> snapshot = new List<PlaceableGarage>(PlaceableGarage.All);
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] != null)
                {
                    snapshot[i].Changed -= HandleGarageChanged;
                    snapshot[i].gameObject.SetActive(false);
                    Destroy(snapshot[i].gameObject);
                }
            }
        }

        private void HandleGarageChanged(PlaceableGarage garage)
        {
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ diesel economy

        public float GetPricePerLiter(GarageFuelKind kind) => kind == GarageFuelKind.HeliFuel ? heliFuelPricePerLiter : dieselPricePerLiter;

        public void SetDieselPrice(float pricePerLiter)
        {
            dieselPricePerLiter = Mathf.Clamp(pricePerLiter, MinPricePerLiter, MaxPricePerLiter);
            NotifyChanged();
        }

        public void SetHeliFuelPrice(float pricePerLiter)
        {
            heliFuelPricePerLiter = Mathf.Clamp(pricePerLiter, MinPricePerLiter, MaxPricePerLiter);
            NotifyChanged();
        }

        /// <summary>Total for an order, rounded to cents: 5000 L at 1.80 = 9000.</summary>
        public double QuoteOrder(GarageFuelKind kind, float liters)
        {
            return Math.Round((double)Mathf.Max(0f, liters) * Math.Round((double)GetPricePerLiter(kind), 4), 2);
        }

        public GarageDieselSilo GetTank(PlaceableGarage garage, GarageFuelKind kind)
        {
            if (garage == null)
            {
                return null;
            }

            return kind == GarageFuelKind.HeliFuel ? garage.HeliTank : garage.GroundSilo;
        }

        /// <summary>Pays for and delivers fuel into one garage's own tank. Fails when it does not fit or cannot be afforded.</summary>
        public bool TryOrderFuel(PlaceableGarage garage, GarageFuelKind kind, float liters, out GarageOrderRecord record, out string failReason)
        {
            record = null;
            failReason = string.Empty;
            ResolveReferences();
            GarageDieselSilo tank = GetTank(garage, kind);
            if (garage == null || tank == null)
            {
                failReason = "Kein Tank an dieser Garage.";
                return false;
            }

            liters = Mathf.Floor(liters);
            if (liters < 1f)
            {
                failReason = "Menge waehlen.";
                return false;
            }

            if (liters > tank.FreeCapacityLiters + 0.01f)
            {
                failReason = $"Tank hat nur Platz fuer {Mathf.FloorToInt(tank.FreeCapacityLiters):N0} L.";
                return false;
            }

            double total = QuoteOrder(kind, liters);
            if (economy == null || !economy.TrySpend(total))
            {
                failReason = "Nicht genug Geld.";
                return false;
            }

            float accepted = tank.Add(liters);
            garage.AddOrder(kind, accepted, GetPricePerLiter(kind), total);
            record = garage.Orders[garage.Orders.Count - 1];
            if (kind == GarageFuelKind.HeliFuel)
            {
                _ledger.heliLitersOrdered += accepted;
            }
            else
            {
                _ledger.dieselLitersOrdered += accepted;
            }

            GarageLedger.Record(kind == GarageFuelKind.HeliFuel ? GarageLedgerCategory.HeliFuelOrder : GarageLedgerCategory.DieselOrder, total);
            FuelOrdered?.Invoke(garage, record);
            NotifyChanged();
            return true;
        }

        public void NotifyLedgerChanged() => NotifyChanged();

        private void NotifyChanged()
        {
            Changed?.Invoke();
        }

        private void HandleRefuelBlocked(FuelStationPad pad, string message)
        {
            if (pad != null && pad.IsGarageBound)
            {
                GarageToast.Show(message, new Color(1f, 0.55f, 0.4f));
            }
        }

        // ------------------------------------------------------------------ UI entry points

        public void OpenDieselTerminal(PlaceableGarage garage)
        {
            if (_terminalUi == null)
            {
                _terminalUi = new GameObject("DieselOrderTerminalUI").AddComponent<DieselOrderTerminalUI>();
                _terminalUi.transform.SetParent(transform, false);
            }

            _terminalUi.Open(garage, this);
        }

        public void OpenOfficePanel(PlaceableGarage garage)
        {
            if (_officeUi == null)
            {
                _officeUi = new GameObject("GarageOfficePanelUI").AddComponent<GarageOfficePanelUI>();
                _officeUi.transform.SetParent(transform, false);
            }

            _officeUi.Open(garage, this);
        }

        public void OpenVehiclePanel(PlaceableGarage garage)
        {
            GarageVehiclePanelUI panel = FindFirstObjectByType<GarageVehiclePanelUI>(FindObjectsInactive.Include);
            if (panel == null)
            {
                GarageToast.Show("Fahrzeugpanel nicht gefunden.", new Color(1f, 0.55f, 0.4f));
                return;
            }

            panel.OpenAtGarage(garage);
        }

        // ------------------------------------------------------------------ shop integration

        private void InjectShopOffer()
        {
            if (_offer == null)
            {
                _offer = ShopOfferDefinition.CreateRuntime(
                    ShopOfferId,
                    "Garage",
                    "Werkstatt mit 4 Hallen, Buero, Diesel-Silo, Tankstelle und Heli-Dach. Beliebig platzierbar, mehrere moeglich.",
                    ShopOfferKind.Building,
                    baseGaragePrice,
                    0,
                    priceGrowth);
                _runtimeOffers.Add(_offer);
            }

            CampShop[] shops = FindObjectsByType<CampShop>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < shops.Length; i++)
            {
                CampShop shop = shops[i];
                if (shop == null || shop.HasOfferId(ShopOfferId))
                {
                    continue;
                }

                shop.AddOffer(_offer);
                if (_hookedShops.Add(shop))
                {
                    shop.Closed += HandleShopClosed;
                }
            }
        }

        private void UnhookShops()
        {
            foreach (CampShop shop in _hookedShops)
            {
                if (shop != null)
                {
                    shop.Closed -= HandleShopClosed;
                }
            }

            _hookedShops.Clear();
        }

        private void HandleShopClosed()
        {
            if (_placeWhenShopCloses && _pendingPlacements > 0)
            {
                _placeWhenShopCloses = false;
                BeginPlacement();
            }
        }

        // ------------------------------------------------------------------ persistence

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

        public GarageSystemSaveData CaptureSaveData()
        {
            List<GarageInstanceSaveData> items = new List<GarageInstanceSaveData>();
            IReadOnlyList<PlaceableGarage> all = PlaceableGarage.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null)
                {
                    items.Add(all[i].CaptureSaveData());
                }
            }

            return new GarageSystemSaveData
            {
                purchasedCount = _purchasedCount,
                pendingPlacements = _pendingPlacements,
                nextGarageNumber = _nextGarageNumber,
                dieselPricePerLiter = dieselPricePerLiter,
                heliFuelPricePerLiter = heliFuelPricePerLiter,
                ledger = _ledger,
                garages = items.ToArray()
            };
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
            GarageSystemSaveData data = null;
            try
            {
                data = JsonUtility.FromJson<GarageSystemSaveData>(json);
            }
            catch (ArgumentException ex)
            {
                Debug.LogWarning("[GarageManager] Invalid garage save json: " + ex.Message);
            }

            if (data == null)
            {
                return;
            }

            if (_placement != null && _placement.IsPlacing)
            {
                _placement.Cancel();
            }

            RemoveAllGarages();
            _purchasedCount = Mathf.Max(0, data.purchasedCount);
            _pendingPlacements = Mathf.Max(0, data.pendingPlacements);
            _nextGarageNumber = Mathf.Max(1, data.nextGarageNumber);
            dieselPricePerLiter = Mathf.Clamp(data.dieselPricePerLiter > 0f ? data.dieselPricePerLiter : DefaultDieselPricePerLiter, MinPricePerLiter, MaxPricePerLiter);
            heliFuelPricePerLiter = Mathf.Clamp(data.heliFuelPricePerLiter > 0f ? data.heliFuelPricePerLiter : DefaultHeliFuelPricePerLiter, MinPricePerLiter, MaxPricePerLiter);
            _ledger = data.ledger ?? new GarageLedgerData();

            if (data.garages != null)
            {
                for (int i = 0; i < data.garages.Length; i++)
                {
                    GarageInstanceSaveData saved = data.garages[i];
                    if (saved == null)
                    {
                        continue;
                    }

                    Vector3 position = new Vector3(saved.posX, saved.posY, saved.posZ);
                    Quaternion rotation = new Quaternion(saved.rotX, saved.rotY, saved.rotZ, saved.rotW);
                    PlaceableGarage garage = SpawnGarage(position, rotation, saved.garageId, Mathf.Max(1, saved.number));
                    garage.ApplySaveData(saved);
                    _nextGarageNumber = Mathf.Max(_nextGarageNumber, garage.Number + 1);
                    GaragePlaced?.Invoke(garage);
                }
            }

            NotifyChanged();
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
                RemoveAllGarages();
                _purchasedCount = 0;
                _pendingPlacements = 0;
                _nextGarageNumber = 1;
                _ledger = new GarageLedgerData();
                dieselPricePerLiter = DefaultDieselPricePerLiter;
                heliFuelPricePerLiter = DefaultHeliFuelPricePerLiter;
                NotifyChanged();
                return;
            }

            ApplySaveJson(json);
        }
    }
}
