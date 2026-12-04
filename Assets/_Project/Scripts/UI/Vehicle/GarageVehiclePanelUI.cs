using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// 3-tab Garage UI panel (**Kaufen**, **Upgrades**, **Umlackieren**). Implements <see cref="ICampShopUi"/>
    /// so Stream E can drop it directly onto <see cref="Garage"/> (<c>shopUiBehaviour</c>) without modifying
    /// <c>Garage.cs</c> interaction plumbing, and also exposes <see cref="OpenGarage"/> for direct callers.
    /// Self-builds a dark-forest-glass modal layout if serialized UI references are not pre-wired in the scene.
    /// </summary>
    public sealed class GarageVehiclePanelUI : MonoBehaviour, ICampShopUi
    {
        public enum GarageTab
        {
            Buy = 0,
            Upgrades = 1,
            Paint = 2
        }

        private static readonly Vector3 DefaultServicePadPosition = new Vector3(22f, 0f, -6f);
        private static readonly Vector3 DefaultSpawnPadPosition = new Vector3(26f, 0f, -4f);
        private const float ServicePadSnapRadius = 8.5f;

        [Header("Gameplay References")]
        [SerializeField] private VehicleFleetManager fleetManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private Transform vehicleSpawnPad;
        [SerializeField] private Transform servicePadPoint;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Sub-Panels (auto-created if null)")]
        [SerializeField] private VehicleUpgradePanelUI upgradePanel;
        [SerializeField] private VehiclePaintPanelUI paintPanel;

        [Header("Optional Pre-Wired UI")]
        [SerializeField] private GameObject modalRoot;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private TMP_Text statusToastText;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button buyTabButton;
        [SerializeField] private Button upgradesTabButton;
        [SerializeField] private Button paintTabButton;
        [SerializeField] private GameObject buyTabRoot;
        [SerializeField] private Transform buyListContainer;
        [SerializeField] private GameObject upgradesTabRoot;
        [SerializeField] private GameObject paintTabRoot;

        [Header("Input")]
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<GameObject> _spawnedCatalogItems = new List<GameObject>(32);

        private IOfferShop _activeShop;
        private GarageTab _activeTab = GarageTab.Buy;
        private FleetVehicle _selectedVehicle;
        private bool _isOpen;
        private float _toastTimer;

        public bool IsOpen => _isOpen;
        public GarageTab ActiveTab => _activeTab;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveDependencies();
            EnsureUiBuilt();
            BindPanelEvents();
            SetMenuOpen(false);
        }

        private void OnEnable()
        {
            ResolveDependencies();
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged += HandleMoneyChanged;
            }

            if (fleetManager != null)
            {
                fleetManager.OnFleetChanged += HandleFleetChanged;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
            }

            if (fleetManager != null)
            {
                fleetManager.OnFleetChanged -= HandleFleetChanged;
            }

            paintPanel?.CancelPreview();
        }

        private void Update()
        {
            if (_toastTimer > 0f && statusToastText != null)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f)
                {
                    statusToastText.gameObject.SetActive(false);
                }
            }

            if (!_isOpen || !GameplayLive)
            {
                return;
            }

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        /// <summary><see cref="ICampShopUi"/> entry point invoked by <see cref="Garage.OpenShop"/>.</summary>
        public void OpenFromShop(IOfferShop shop)
        {
            if (!GameplayLive)
            {
                return;
            }

            _activeShop = shop;
            OpenGarage(fleetManager, vehicleSpawnPad, servicePadPoint);
        }

        /// <summary>Opens the 3-tab Garage panel directly with optional fleet/pad overrides.</summary>
        public void OpenGarage(VehicleFleetManager fleet = null, Transform spawnPad = null, Transform servicePad = null)
        {
            if (!GameplayLive)
            {
                return;
            }

            if (fleet != null) fleetManager = fleet;
            if (spawnPad != null) vehicleSpawnPad = spawnPad;
            if (servicePad != null) servicePadPoint = servicePad;

            ResolveDependencies();
            EnsureUiBuilt();
            AutoSelectServicePadVehicle();
            SetMenuOpen(true);
            SelectTab(_activeTab);
        }

        public void CloseMenu()
        {
            SetMenuOpen(false);
        }

        public void SelectTab(GarageTab tab)
        {
            if (_activeTab == GarageTab.Paint && tab != GarageTab.Paint)
            {
                paintPanel?.CancelPreview();
            }

            _activeTab = tab;
            if (buyTabRoot != null) buyTabRoot.SetActive(tab == GarageTab.Buy);
            if (upgradesTabRoot != null) upgradesTabRoot.SetActive(tab == GarageTab.Upgrades);
            if (paintTabRoot != null) paintTabRoot.SetActive(tab == GarageTab.Paint);

            StyleTabButtons();
            RefreshActiveTab();
        }

        private void SetMenuOpen(bool open)
        {
            bool wasOpen = _isOpen;
            _isOpen = open;

            if (modalRoot != null)
            {
                modalRoot.SetActive(_isOpen);
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(_isOpen || !GameplayLive);
            }

            if (_isOpen)
            {
                if (titleText != null)
                {
                    titleText.text = _activeShop != null && !string.IsNullOrEmpty(_activeShop.ShopTitle)
                        ? _activeShop.ShopTitle
                        : "Forst-Garage & Werkstatt";
                }

                RefreshHeaderBalance();
                RefreshActiveTab();
            }
            else if (wasOpen)
            {
                paintPanel?.CancelPreview();
                _activeShop?.NotifyClosed();
            }
        }

        private void RefreshActiveTab()
        {
            RefreshHeaderBalance();
            switch (_activeTab)
            {
                case GarageTab.Buy:
                    RebuildBuyCatalog();
                    break;
                case GarageTab.Upgrades:
                    upgradePanel?.Refresh(fleetManager, economyManager, _selectedVehicle);
                    break;
                case GarageTab.Paint:
                    paintPanel?.Refresh(fleetManager, economyManager, _selectedVehicle);
                    break;
            }
        }

        private void RebuildBuyCatalog()
        {
            ClearList(_spawnedCatalogItems);
            if (buyListContainer == null || fleetManager == null || fleetManager.Catalog == null)
            {
                return;
            }

            IReadOnlyList<VehicleDefinitionSO> catalog = fleetManager.Catalog;
            VehicleTier[] order = { VehicleTier.Tier1, VehicleTier.Tier2, VehicleTier.Tier3, VehicleTier.Special };

            for (int t = 0; t < order.Length; t++)
            {
                VehicleTier tier = order[t];
                bool addedHeader = false;

                for (int i = 0; i < catalog.Count; i++)
                {
                    VehicleDefinitionSO def = catalog[i];
                    if (def == null || def.tier != tier) continue;

                    if (!addedHeader)
                    {
                        addedHeader = true;
                        GameObject hdr = CreateTierHeader(buyListContainer, GetTierLabel(tier));
                        _spawnedCatalogItems.Add(hdr);
                    }

                    GameObject card = BuildVehicleBuyCard(def);
                    _spawnedCatalogItems.Add(card);
                }
            }
        }

        private GameObject BuildVehicleBuyCard(VehicleDefinitionSO def)
        {
            GameObject card = new GameObject("VehCard_" + def.vehicleId, typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            card.transform.SetParent(buyListContainer, false);
            card.GetComponent<Image>().color = UiTheme.PanelElevated;
            card.GetComponent<LayoutElement>().preferredHeight = 82f;

            HorizontalLayoutGroup hlg = card.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 12, 8, 8);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // Swatch / icon badge
            GameObject iconBox = new GameObject("IconBadge", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            iconBox.transform.SetParent(card.transform, false);
            LayoutElement iconLe = iconBox.GetComponent<LayoutElement>();
            iconLe.minWidth = 56f;
            iconLe.preferredWidth = 56f;
            iconLe.preferredHeight = 56f;
            Image iconImg = iconBox.GetComponent<Image>();
            if (def.icon != null)
            {
                iconImg.sprite = def.icon;
                iconImg.color = Color.white;
            }
            else
            {
                Color c = (def.liveries != null && def.liveries.Length > 0 && def.liveries[0].swatchPrimary.a > 0.01f)
                    ? def.liveries[0].swatchPrimary
                    : UiTheme.AccentEmeraldDeep;
                iconImg.color = c;
            }

            // Middle info block
            GameObject info = new GameObject("Info", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            info.transform.SetParent(card.transform, false);
            info.GetComponent<LayoutElement>().flexibleWidth = 1f;
            VerticalLayoutGroup ivlg = info.GetComponent<VerticalLayoutGroup>();
            ivlg.spacing = 2f;
            ivlg.childForceExpandWidth = true;
            ivlg.childForceExpandHeight = false;

            int owned = fleetManager.GetOwnedCount(def.vehicleId);
            string ownedTag = owned > 0 ? $"  ·  Besitz: {owned}" : string.Empty;
            CreateText(info.transform, "Name", 16f, FontStyles.Bold, UiTheme.TextPrimary).text = def.GetDisplayName(german: true) + ownedTag;

            string fuelStr = def.UsesLitersPerHour
                ? $"{def.baseFuelConsumption:0} L/h"
                : $"{def.baseFuelConsumption:0} L/100km";
            string stats = $"{def.maxSpeedKmh:0} km/h  ·  {def.seatCount} Sitze  ·  {fuelStr}  ·  Tank {def.driveTankCapacityLiters:0} L  ·  Kap. {def.baseCargoCapacity}";
            CreateText(info.transform, "Stats", 12f, FontStyles.Normal, UiTheme.TextSecondary).text = stats;

            string lockReason = fleetManager.GetLockReason(def);
            bool unlocked = string.IsNullOrEmpty(lockReason);
            if (!unlocked)
            {
                CreateText(info.transform, "Lock", 12f, FontStyles.Bold, UiTheme.AccentAmber).text = "Gesperrt: " + lockReason;
            }
            else if (!string.IsNullOrEmpty(def.description))
            {
                CreateText(info.transform, "Desc", 11f, FontStyles.Normal, UiTheme.TextMuted).text = def.description;
            }

            // Right buy button
            double cost = fleetManager.GetNextPurchaseCost(def);
            bool canBuy = unlocked && fleetManager.CanAfford(def);
            string btnLabel = unlocked ? NumberFormatter.FormatCurrency(cost) : "Gesperrt";
            Button buyBtn = CreateButton(card.transform, "BuyBtn_" + def.vehicleId, btnLabel, canBuy, 148f, 44f);
            buyBtn.interactable = canBuy;

            VehicleDefinitionSO captured = def;
            buyBtn.onClick.AddListener(() => HandleBuyVehicle(captured));
            return card;
        }

        private void HandleBuyVehicle(VehicleDefinitionSO def)
        {
            if (fleetManager == null || def == null) return;

            Vector3 spawnPos = vehicleSpawnPad != null ? vehicleSpawnPad.position : DefaultSpawnPadPosition;
            Quaternion spawnRot = vehicleSpawnPad != null ? vehicleSpawnPad.rotation : Quaternion.identity;

            FleetVehicle spawned = fleetManager.PurchaseVehicle(def, spawnPos, spawnRot, out string error);
            if (spawned == null)
            {
                ShowToast(string.IsNullOrEmpty(error) ? "Kauf fehlgeschlagen." : error, UiTheme.AccentDanger);
                return;
            }

            _selectedVehicle = spawned;
            ShowToast($"{def.GetDisplayName(german: true)} geliefert!", UiTheme.AccentEmerald);
            RefreshActiveTab();
        }

        private void AutoSelectServicePadVehicle()
        {
            if (fleetManager == null) return;

            Vector3 padPos = servicePadPoint != null ? servicePadPoint.position : DefaultServicePadPosition;
            FleetVehicle onPad = fleetManager.FindNearest(padPos, ServicePadSnapRadius);
            if (onPad != null && onPad.IsAlive)
            {
                _selectedVehicle = onPad;
                return;
            }

            if (_selectedVehicle == null || !_selectedVehicle.IsAlive)
            {
                IReadOnlyList<FleetVehicle> all = fleetManager.Vehicles;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && all[i].IsAlive)
                    {
                        _selectedVehicle = all[i];
                        return;
                    }
                }
            }
        }

        private void HandleMoneyChanged(double balance, double delta)
        {
            if (!_isOpen) return;
            RefreshHeaderBalance();
            RefreshActiveTab();
        }

        private void HandleFleetChanged()
        {
            if (!_isOpen) return;
            AutoSelectServicePadVehicle();
            RefreshActiveTab();
        }

        private void RefreshHeaderBalance()
        {
            if (balanceText != null && economyManager != null)
            {
                balanceText.text = NumberFormatter.FormatCurrency(economyManager.CurrentMoney);
            }
        }

        private void ShowToast(string message, Color color)
        {
            if (statusToastText == null) return;
            statusToastText.text = message;
            statusToastText.color = color;
            statusToastText.gameObject.SetActive(true);
            _toastTimer = 3.0f;
        }

        private void StyleTabButtons()
        {
            if (buyTabButton != null) UiTheme.StyleButton(buyTabButton, _activeTab == GarageTab.Buy);
            if (upgradesTabButton != null) UiTheme.StyleButton(upgradesTabButton, _activeTab == GarageTab.Upgrades);
            if (paintTabButton != null) UiTheme.StyleButton(paintTabButton, _activeTab == GarageTab.Paint);
        }

        private void BindPanelEvents()
        {
            if (closeButton != null) closeButton.onClick.AddListener(CloseMenu);
            if (buyTabButton != null) buyTabButton.onClick.AddListener(() => SelectTab(GarageTab.Buy));
            if (upgradesTabButton != null) upgradesTabButton.onClick.AddListener(() => SelectTab(GarageTab.Upgrades));
            if (paintTabButton != null) paintTabButton.onClick.AddListener(() => SelectTab(GarageTab.Paint));

            if (upgradePanel != null)
            {
                upgradePanel.OnSelectedVehicleChanged += fv => _selectedVehicle = fv;
                upgradePanel.OnUpgradePurchased += (fv, slot) =>
                {
                    RefreshHeaderBalance();
                    ShowToast("Upgrade installiert!", UiTheme.AccentEmerald);
                };
            }

            if (paintPanel != null)
            {
                paintPanel.OnSelectedVehicleChanged += fv => _selectedVehicle = fv;
                paintPanel.OnLiveryApplied += (fv, idx) =>
                {
                    RefreshHeaderBalance();
                    ShowToast("Fahrzeug neu lackiert!", UiTheme.AccentEmerald);
                };
            }
        }

        private void ResolveDependencies()
        {
            if (fleetManager == null) fleetManager = VehicleFleetManager.Instance ?? FindFirstObjectByType<VehicleFleetManager>();
            if (economyManager == null) economyManager = FindFirstObjectByType<EconomyManager>();
            if (playerController == null) playerController = FindFirstObjectByType<FirstPersonController>();
            if (rainforestIntro == null) rainforestIntro = FindFirstObjectByType<RainforestIntro>();
        }

        private void EnsureUiBuilt()
        {
            if (modalRoot != null)
            {
                EnsureSubPanels();
                return;
            }

            Canvas canvas = GetComponentInParent<Canvas>() ?? FindFirstObjectByType<Canvas>();
            if (canvas == null)
            {
                GameObject canvasGo = new GameObject("GarageUiCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvasGo.transform.SetParent(transform, false);
                canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 40;
                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
            }

            // Full-screen dim backdrop
            GameObject backdrop = new GameObject("GarageVehicleModal", typeof(RectTransform), typeof(Image));
            backdrop.transform.SetParent(canvas.transform, false);
            RectTransform bdRt = (RectTransform)backdrop.transform;
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;
            backdrop.GetComponent<Image>().color = UiTheme.PanelOverlay;

            // Centered modal window
            GameObject window = new GameObject("Window", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            window.transform.SetParent(backdrop.transform, false);
            RectTransform winRt = (RectTransform)window.transform;
            winRt.anchorMin = new Vector2(0.5f, 0.5f);
            winRt.anchorMax = new Vector2(0.5f, 0.5f);
            winRt.pivot = new Vector2(0.5f, 0.5f);
            winRt.sizeDelta = new Vector2(960f, 680f);
            window.GetComponent<Image>().color = UiTheme.PanelModal;

            VerticalLayoutGroup winVlg = window.GetComponent<VerticalLayoutGroup>();
            winVlg.padding = new RectOffset(20, 20, 16, 16);
            winVlg.spacing = 12f;
            winVlg.childForceExpandWidth = true;
            winVlg.childForceExpandHeight = false;

            // Header bar
            GameObject header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            header.transform.SetParent(window.transform, false);
            header.GetComponent<LayoutElement>().preferredHeight = 44f;
            HorizontalLayoutGroup hhlg = header.GetComponent<HorizontalLayoutGroup>();
            hhlg.spacing = 12f;
            hhlg.childAlignment = TextAnchor.MiddleLeft;
            hhlg.childForceExpandWidth = false;

            titleText = CreateText(header.transform, "Title", 24f, FontStyles.Bold, UiTheme.TextPrimary);
            titleText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            balanceText = CreateText(header.transform, "Balance", 20f, FontStyles.Bold, UiTheme.AccentGold);
            balanceText.alignment = TextAlignmentOptions.Right;
            balanceText.gameObject.AddComponent<LayoutElement>().minWidth = 160f;

            closeButton = CreateButton(header.transform, "CloseBtn", "X", false, 44f, 38f);

            // Tab bar
            GameObject tabs = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            tabs.transform.SetParent(window.transform, false);
            tabs.GetComponent<LayoutElement>().preferredHeight = 42f;
            HorizontalLayoutGroup thlg = tabs.GetComponent<HorizontalLayoutGroup>();
            thlg.spacing = 10f;
            thlg.childForceExpandWidth = true;
            thlg.childForceExpandHeight = true;

            buyTabButton = CreateButton(tabs.transform, "TabBuy", "Kaufen", true, 160f, 40f);
            upgradesTabButton = CreateButton(tabs.transform, "TabUpgrades", "Upgrades (4 Slots)", false, 160f, 40f);
            paintTabButton = CreateButton(tabs.transform, "TabPaint", "Umlackieren", false, 160f, 40f);

            // Toast strip
            statusToastText = CreateText(window.transform, "StatusToast", 13f, FontStyles.Bold, UiTheme.AccentEmerald);
            statusToastText.gameObject.SetActive(false);

            // Body container
            GameObject body = new GameObject("Body", typeof(RectTransform), typeof(LayoutElement));
            body.transform.SetParent(window.transform, false);
            body.GetComponent<LayoutElement>().flexibleHeight = 1f;

            // Tab 1: Scrollable Buy catalog
            buyTabRoot = BuildScrollTab(body.transform, "BuyTab", out buyListContainer);

            // Tab 2: Upgrades
            upgradesTabRoot = new GameObject("UpgradesTab", typeof(RectTransform));
            upgradesTabRoot.transform.SetParent(body.transform, false);
            Stretch((RectTransform)upgradesTabRoot.transform);

            // Tab 3: Paint
            paintTabRoot = new GameObject("PaintTab", typeof(RectTransform));
            paintTabRoot.transform.SetParent(body.transform, false);
            Stretch((RectTransform)paintTabRoot.transform);

            modalRoot = backdrop;
            EnsureSubPanels();
        }

        private void EnsureSubPanels()
        {
            if (upgradePanel == null)
            {
                upgradePanel = GetComponentInChildren<VehicleUpgradePanelUI>(true) ?? gameObject.AddComponent<VehicleUpgradePanelUI>();
            }

            if (upgradesTabRoot != null)
            {
                upgradePanel.EnsureBuiltUnder(upgradesTabRoot.transform);
            }

            if (paintPanel == null)
            {
                paintPanel = GetComponentInChildren<VehiclePaintPanelUI>(true) ?? gameObject.AddComponent<VehiclePaintPanelUI>();
            }

            if (paintTabRoot != null)
            {
                paintPanel.EnsureBuiltUnder(paintTabRoot.transform);
            }
        }

        private static GameObject BuildScrollTab(Transform parent, string name, out Transform contentOut)
        {
            GameObject scrollGo = new GameObject(name, typeof(RectTransform), typeof(ScrollRect), typeof(Image));
            scrollGo.transform.SetParent(parent, false);
            Stretch((RectTransform)scrollGo.transform);
            scrollGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.14f);

            GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Mask), typeof(Image));
            viewport.transform.SetParent(scrollGo.transform, false);
            Stretch((RectTransform)viewport.transform);
            viewport.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.02f);
            viewport.GetComponent<Mask>().showMaskGraphic = false;

            GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            RectTransform cRt = (RectTransform)content.transform;
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 8f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter fitter = content.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.viewport = (RectTransform)viewport.transform;
            sr.content = cRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 28f;

            contentOut = content.transform;
            return scrollGo;
        }

        private static GameObject CreateTierHeader(Transform parent, string label)
        {
            GameObject go = new GameObject("TierHeader_" + label, typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 28f;
            TMP_Text txt = CreateText(go.transform, "Label", 13f, FontStyles.UpperCase | FontStyles.Bold, UiTheme.AccentGold);
            txt.text = label;
            Stretch(txt.rectTransform);
            return go;
        }

        private static string GetTierLabel(VehicleTier tier)
        {
            switch (tier)
            {
                case VehicleTier.Tier1: return "Tier 1 — Starter & Transport";
                case VehicleTier.Tier2: return "Tier 2 — Forst & Bergung";
                case VehicleTier.Tier3: return "Tier 3 — Großmaschinen & Verarbeitung";
                default: return "Spezial — Luftfracht & Logistik";
            }
        }

        private static TMP_Text CreateText(Transform parent, string name, float size, FontStyles style, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI txt = go.AddComponent<TextMeshProUGUI>();
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = TextAlignmentOptions.Left;
            txt.raycastTarget = false;
            return txt;
        }

        private static Button CreateButton(Transform parent, string name, string label, bool primary, float width, float height)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.preferredHeight = height;

            Button btn = go.GetComponent<Button>();
            TMP_Text txt = CreateText(go.transform, "Label", 14f, FontStyles.Bold, primary ? UiTheme.TextOnAccent : UiTheme.TextPrimary);
            txt.alignment = TextAlignmentOptions.Center;
            txt.text = label;
            Stretch(txt.rectTransform);

            UiTheme.StyleButton(btn, primary);
            return btn;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void ClearList(List<GameObject> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null) Destroy(items[i]);
            }

            items.Clear();
        }
    }
}
