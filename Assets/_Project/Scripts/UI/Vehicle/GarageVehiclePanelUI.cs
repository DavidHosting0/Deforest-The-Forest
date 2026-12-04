using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Player;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// Garage UI panel with four tabs (<b>Fahrzeuge</b>, <b>Upgrades</b>, <b>Fuhrpark</b>, <b>Lackierung</b>). Implements
    /// <see cref="ICampShopUi"/> so the <see cref="Garage"/> interaction plumbing (<c>shopUiBehaviour</c>) keeps working, and
    /// exposes <see cref="OpenGarage"/> for direct callers. The window builds itself at runtime in the forest-green /
    /// wood-amber palette of the game HUD: header bar with money badge, tab bar, thumbnail strip, content and a shared
    /// detail panel with the big action button on the right.
    /// </summary>
    public sealed class GarageVehiclePanelUI : MonoBehaviour, ICampShopUi
    {
        public enum GarageTab
        {
            Buy = 0,
            Upgrades = 1,
            Paint = 2,
            Fleet = 3
        }

        private static readonly Vector3 DefaultServicePadPosition = new Vector3(22f, 0f, -6f);
        private static readonly Vector3 DefaultSpawnPadPosition = new Vector3(26f, 0f, -4f);
        private const float ServicePadSnapRadius = 8.5f;

        private static readonly GarageTab[] TabOrder = { GarageTab.Buy, GarageTab.Upgrades, GarageTab.Fleet, GarageTab.Paint };
        private static readonly string[] TabLabels = { "Fahrzeuge", "Upgrades", "Fuhrpark", "Lackierung" };
        private static readonly string[] TabObjectNames = { "TabBuy", "TabUpgrades", "TabFleet", "TabPaint" };

        [Header("Gameplay References")]
        [SerializeField] private VehicleFleetManager fleetManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private Transform vehicleSpawnPad;
        [SerializeField] private Transform servicePadPoint;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Input")]
        [SerializeField] private bool closeOnEscape = true;

        private VehicleCatalogPanelUI catalogPanel;
        private VehicleUpgradePanelUI upgradePanel;
        private VehicleFleetPanelUI fleetPanel;
        private VehiclePaintPanelUI paintPanel;

        private GameObject modalRoot;
        private TMP_Text titleText;
        private TMP_Text balanceText;
        private GameObject toastRoot;
        private TMP_Text statusToastText;
        private Image toastBg;
        private Button closeButton;
        private readonly Button[] tabButtons = new Button[4];
        private readonly GameObject[] tabRoots = new GameObject[4];
        private GarageDetailView detailView;

        private IOfferShop _activeShop;
        private PlaceableGarage _garage;
        private GarageTab _activeTab = GarageTab.Buy;
        private FleetVehicle _selectedVehicle;
        private bool _isOpen;
        private bool _refreshPending;
        private float _toastTimer;

        public bool IsOpen => _isOpen;
        public PlaceableGarage ActiveGarage => _garage;
        public FleetVehicle SelectedVehicle => _selectedVehicle;
        public GarageTab ActiveTab => _activeTab;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveDependencies();
            EnsureUiBuilt();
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
            if (_toastTimer > 0f && toastRoot != null)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f)
                {
                    toastRoot.SetActive(false);
                }
            }

            if (!_isOpen || !GameplayLive)
            {
                return;
            }

            if (_garage != null)
            {
                _garage.SetPanelState(true, _selectedVehicle);
            }

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        private void LateUpdate()
        {
            if (!_refreshPending)
            {
                return;
            }

            _refreshPending = false;
            if (!_isOpen)
            {
                return;
            }

            RefreshHeaderBalance();
            if (_activeTab == GarageTab.Paint)
            {
                paintPanel?.SoftRefresh();
            }
            else
            {
                RefreshActiveTab();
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
            _garage = null;
            OpenGarage(fleetManager, vehicleSpawnPad, servicePadPoint);
        }

        /// <summary>Opens the shared vehicle panel at a placed garage: its service pad, bays and title.</summary>
        public void OpenAtGarage(PlaceableGarage garage)
        {
            if (!GameplayLive || garage == null)
            {
                return;
            }

            _activeShop = null;
            _garage = garage;
            OpenGarage(fleetManager, null, null);
        }

        /// <summary>Opens the Garage panel directly with optional fleet/pad overrides.</summary>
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
            for (int i = 0; i < TabOrder.Length; i++)
            {
                if (tabRoots[i] != null) tabRoots[i].SetActive(TabOrder[i] == tab);
            }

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
                if (_isOpen)
                {
                    modalRoot.transform.SetAsLastSibling();
                }
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(_isOpen || !GameplayLive);
            }

            if (wasOpen != _isOpen)
            {
                GarageModalShell.Track(_isOpen);
            }

            if (_isOpen)
            {
                if (titleText != null)
                {
                    titleText.text = _garage != null
                        ? _garage.DisplayName + " - Werkstatt"
                        : _activeShop != null && !string.IsNullOrEmpty(_activeShop.ShopTitle)
                            ? _activeShop.ShopTitle
                            : "Forst-Garage & Werkstatt";
                }

                _garage?.SetPanelState(true, _selectedVehicle);

                if (toastRoot != null) toastRoot.SetActive(false);
                RefreshHeaderBalance();
                RefreshActiveTab();
            }
            else if (wasOpen)
            {
                paintPanel?.CancelPreview();
                _garage?.SetPanelState(false, null);
                _garage = null;
                _activeShop?.NotifyClosed();
            }
        }

        private void RefreshActiveTab()
        {
            RefreshHeaderBalance();
            switch (_activeTab)
            {
                case GarageTab.Buy:
                    catalogPanel?.Refresh(fleetManager, economyManager);
                    break;
                case GarageTab.Upgrades:
                    upgradePanel?.Refresh(fleetManager, economyManager, _selectedVehicle);
                    break;
                case GarageTab.Fleet:
                    Vector3 padPos = CurrentServicePadPosition();
                    fleetPanel?.Refresh(fleetManager, economyManager, _selectedVehicle, padPos, ServicePadSnapRadius);
                    break;
                case GarageTab.Paint:
                    paintPanel?.Refresh(fleetManager, economyManager, _selectedVehicle);
                    break;
            }
        }

        private void HandleBuyVehicle(VehicleDefinitionSO def)
        {
            if (fleetManager == null || def == null) return;

            Vector3 spawnPos = vehicleSpawnPad != null ? vehicleSpawnPad.position : DefaultSpawnPadPosition;
            Quaternion spawnRot = vehicleSpawnPad != null ? vehicleSpawnPad.rotation : Quaternion.identity;
            if (_garage != null)
            {
                Pose bayPose = PickFreeBayPose(_garage);
                spawnPos = bayPose.position;
                spawnRot = bayPose.rotation;
            }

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

        private Vector3 CurrentServicePadPosition()
        {
            if (_garage != null)
            {
                return _garage.ServicePadPosition;
            }

            return servicePadPoint != null ? servicePadPoint.position : DefaultServicePadPosition;
        }

        private Pose PickFreeBayPose(PlaceableGarage garage)
        {
            for (int bay = 0; bay < GarageLayout.BayCount; bay++)
            {
                Pose pose = garage.GetSpawnPose(bay);
                FleetVehicle occupant = fleetManager != null ? fleetManager.FindNearest(pose.position, 3.5f) : null;
                if (occupant == null || !occupant.IsAlive)
                {
                    return pose;
                }
            }

            return garage.GetSpawnPose(0);
        }

        private void AutoSelectServicePadVehicle()
        {
            if (fleetManager == null) return;

            Vector3 padPos = CurrentServicePadPosition();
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
            _refreshPending = true;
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
            if (statusToastText == null || toastRoot == null) return;
            statusToastText.text = message;
            statusToastText.color = color;
            toastRoot.SetActive(true);
            _toastTimer = 3.0f;
        }

        private void StyleTabButtons()
        {
            for (int i = 0; i < TabOrder.Length; i++)
            {
                GarageUiKit.StyleTab(tabButtons[i], TabOrder[i] == _activeTab);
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

            Image backdrop = GarageUiKit.NewImage("GarageVehicleModal", canvas.transform, null, GarageUiKit.Backdrop, true);
            GarageUiKit.Stretch(backdrop.rectTransform);
            modalRoot = backdrop.gameObject;

            RectTransform window = GarageUiKit.NewRect("Window", backdrop.transform);
            GarageUiKit.Stretch(window, 70f, 70f, 40f, 40f);
            GarageUiKit.AddVertical(window.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, false);

            BuildHeader(window);

            RectTransform bodyRow = GarageUiKit.NewRect("BodyRow", window);
            GarageUiKit.AddHorizontal(bodyRow.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);
            GarageUiKit.SetLayout(bodyRow.gameObject, -1f, -1f, 400f, -1f, 1f, 1f);

            BuildMainPanel(bodyRow);
            detailView = GarageDetailView.Build(bodyRow);

            EnsureSubPanels();
            BindPanelEvents();
        }

        private void BuildHeader(Transform window)
        {
            RectTransform header = GarageUiKit.Panel(window, "Header", GarageUiKit.PanelFill, 24f, false, true);
            GarageUiKit.AddHorizontal(header.gameObject, 20f, 30, 26, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(header.gameObject, -1f, -1f, 104f, 104f, 1f);

            Image emblem = GarageUiKit.NewRounded("Emblem", header, GarageUiKit.WoodDark, 18f);
            GarageUiKit.SetLayout(emblem.gameObject, 68f, 68f, 68f, 68f);
            GarageUiKit.AddRim(emblem.transform, GarageUiKit.Wood, 18f);
            Image emblemIcon = GarageUiKit.NewIcon(emblem.transform, "Icon", GarageIcon.Gauge, GarageUiKit.Gold, 40f);
            GarageUiKit.SetLayout(emblemIcon.gameObject).ignoreLayout = true;
            RectTransform eirt = emblemIcon.rectTransform;
            eirt.anchorMin = eirt.anchorMax = new Vector2(0.5f, 0.5f);
            eirt.sizeDelta = new Vector2(42f, 42f);
            eirt.anchoredPosition = Vector2.zero;

            RectTransform titleCol = GarageUiKit.NewRect("TitleCol", header);
            GarageUiKit.AddVertical(titleCol.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(titleCol.gameObject, 300f, -1f, -1f, -1f, 1f);
            titleText = GarageUiKit.NewText(titleCol, "Title", "Forst-Garage & Werkstatt", 44f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(titleText.gameObject, -1f, -1f, 54f, 54f, 1f);
            TMP_Text subtitle = GarageUiKit.NewText(titleCol, "Subtitle", "Fahrzeuge kaufen, aufrüsten und lackieren", 21f, FontStyles.Normal, GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(subtitle.gameObject, -1f, -1f, 26f, 26f, 1f);

            Image badge = GarageUiKit.NewRounded("MoneyBadge", header, GarageUiKit.WellFill, 22f);
            GarageUiKit.AddRim(badge.transform, new Color(0.98f, 0.79f, 0.32f, 0.45f), 22f);
            GarageUiKit.AddHorizontal(badge.gameObject, 16f, 18, 30, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(badge.gameObject, 300f, -1f, 68f, 68f);
            GarageUiKit.NewCoin(badge.transform, 44f);
            balanceText = GarageUiKit.NewText(badge.transform, "Balance", "0", 38f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(balanceText.gameObject, 150f, -1f, 68f, 68f, 1f);

            Image close = GarageUiKit.NewRounded("CloseBtn", header, Color.white, 18f, true);
            closeButton = GarageUiKit.NewButton(header, "CloseBtn", close);
            GarageUiKit.StyleButton(closeButton, new Color(0.075f, 0.118f, 0.096f, 1f), new Color(0.34f, 0.16f, 0.14f, 1f), GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(close.gameObject, 68f, 68f, 68f, 68f);
            Image closeIcon = GarageUiKit.NewIcon(close.transform, "Icon", GarageIcon.Cross, GarageUiKit.TextPrimary, 28f);
            GarageUiKit.SetLayout(closeIcon.gameObject).ignoreLayout = true;
            RectTransform cirt = closeIcon.rectTransform;
            cirt.anchorMin = cirt.anchorMax = new Vector2(0.5f, 0.5f);
            cirt.sizeDelta = new Vector2(28f, 28f);
            cirt.anchoredPosition = Vector2.zero;
        }

        private void BuildMainPanel(Transform bodyRow)
        {
            RectTransform main = GarageUiKit.Panel(bodyRow, "MainPanel", GarageUiKit.PanelFill, 26f, true, true);
            GarageUiKit.AddVertical(main.gameObject, 18f, 30, 30, 40, 28, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(main.gameObject, 600f, -1f, -1f, -1f, 1f, 1f);

            RectTransform tabBar = GarageUiKit.NewRect("TabBar", main);
            GarageUiKit.AddHorizontal(tabBar.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleLeft, false, false);
            GarageUiKit.SetLayout(tabBar.gameObject, -1f, -1f, 54f, 54f, 1f, 0f);
            for (int i = 0; i < TabOrder.Length; i++)
            {
                Button tab = GarageUiKit.NewTab(tabBar, TabObjectNames[i], TabLabels[i]);
                tabButtons[i] = tab;
                GarageTab captured = TabOrder[i];
                tab.onClick.AddListener(() => SelectTab(captured));
            }

            RectTransform body = GarageUiKit.NewRect("Body", main);
            GarageUiKit.SetLayout(body.gameObject, -1f, -1f, 200f, -1f, 1f, 1f);
            for (int i = 0; i < TabOrder.Length; i++)
            {
                RectTransform tabRoot = GarageUiKit.NewRect(TabObjectNames[i] + "Root", body);
                GarageUiKit.Stretch(tabRoot);
                tabRoots[i] = tabRoot.gameObject;
                tabRoot.gameObject.SetActive(TabOrder[i] == _activeTab);
            }

            toastBg = GarageUiKit.NewRounded("Toast", main, new Color(0.02f, 0.04f, 0.03f, 0.96f), 20f);
            GarageUiKit.AddRim(toastBg.transform, new Color(0.62f, 0.88f, 0.72f, 0.4f), 20f);
            GarageUiKit.SetLayout(toastBg.gameObject).ignoreLayout = true;
            RectTransform trt = toastBg.rectTransform;
            trt.anchorMin = new Vector2(0.5f, 0f);
            trt.anchorMax = new Vector2(0.5f, 0f);
            trt.pivot = new Vector2(0.5f, 0f);
            trt.sizeDelta = new Vector2(560f, 56f);
            trt.anchoredPosition = new Vector2(0f, 26f);
            statusToastText = GarageUiKit.NewText(toastBg.transform, "StatusToast", string.Empty, 24f, FontStyles.Bold, GarageUiKit.Emerald, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(statusToastText.rectTransform, 16f, 16f, 0f, 0f);
            toastRoot = toastBg.gameObject;
            toastRoot.SetActive(false);
        }

        private void EnsureSubPanels()
        {
            int buy = System.Array.IndexOf(TabOrder, GarageTab.Buy);
            int upg = System.Array.IndexOf(TabOrder, GarageTab.Upgrades);
            int fleet = System.Array.IndexOf(TabOrder, GarageTab.Fleet);
            int paint = System.Array.IndexOf(TabOrder, GarageTab.Paint);

            if (catalogPanel == null) catalogPanel = gameObject.GetComponent<VehicleCatalogPanelUI>() ?? gameObject.AddComponent<VehicleCatalogPanelUI>();
            if (upgradePanel == null) upgradePanel = gameObject.GetComponent<VehicleUpgradePanelUI>() ?? gameObject.AddComponent<VehicleUpgradePanelUI>();
            if (fleetPanel == null) fleetPanel = gameObject.GetComponent<VehicleFleetPanelUI>() ?? gameObject.AddComponent<VehicleFleetPanelUI>();
            if (paintPanel == null) paintPanel = gameObject.GetComponent<VehiclePaintPanelUI>() ?? gameObject.AddComponent<VehiclePaintPanelUI>();

            catalogPanel.EnsureBuiltUnder(tabRoots[buy].transform, detailView);
            upgradePanel.EnsureBuiltUnder(tabRoots[upg].transform, detailView);
            fleetPanel.EnsureBuiltUnder(tabRoots[fleet].transform, detailView);
            paintPanel.EnsureBuiltUnder(tabRoots[paint].transform, detailView);
        }

        private void BindPanelEvents()
        {
            if (closeButton != null) closeButton.onClick.AddListener(CloseMenu);

            catalogPanel.OnBuyRequested += HandleBuyVehicle;

            upgradePanel.OnSelectedVehicleChanged += fv => _selectedVehicle = fv;
            upgradePanel.OnUpgradePurchased += (fv, slot) =>
            {
                RefreshHeaderBalance();
                ShowToast("Upgrade installiert!", UiTheme.AccentEmerald);
            };

            fleetPanel.OnSelectedVehicleChanged += fv => _selectedVehicle = fv;
            fleetPanel.OnOpenUpgradesRequested += fv =>
            {
                _selectedVehicle = fv;
                SelectTab(GarageTab.Upgrades);
            };

            fleetPanel.OnVehicleRepaired += (fv, cost) =>
            {
                RefreshHeaderBalance();
                ShowToast("Repariert: -" + NumberFormatter.FormatCurrency(cost), UiTheme.AccentEmerald);
            };
            fleetPanel.OnVehicleSold += (fv, payout) =>
            {
                RefreshHeaderBalance();
                ShowToast("Verkauft: +" + NumberFormatter.FormatCurrency(payout), UiTheme.AccentEmerald);
            };
            fleetPanel.OnActionFailed += message => ShowToast(message, UiTheme.AccentDanger);

            paintPanel.OnSelectedVehicleChanged += fv => _selectedVehicle = fv;
            paintPanel.OnLiveryApplied += (fv, idx) =>
            {
                RefreshHeaderBalance();
                ShowToast("Fahrzeug neu lackiert!", UiTheme.AccentEmerald);
            };
        }
    }
}
