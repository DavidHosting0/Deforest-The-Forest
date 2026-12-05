using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI.Map;
using DeforestTheForest.UI.Vehicle;
using DeForest.Factory;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Player inventory modal (Tab). Reference layout: Werkzeuge/Ressourcen grid,
    /// right-hand <see cref="GarageDetailView"/>, bottom Schnellzugriff 1–9.
    /// Neon emerald selection; gold reserved for garage buy CTAs.
    /// </summary>
    public sealed class PlayerInventoryUI : MonoBehaviour
    {
        private const int HotbarSlots = PlayerHotbarUI.MaxSlots;
        private static readonly Vector2 GridCellSize = new Vector2(108f, 108f);
        private static readonly Vector2 GridSpacing = new Vector2(10f, 10f);
        private const int GridColumns = 4;

        private enum InventoryPane
        {
            Tools,
            Resources
        }

        private enum SelectionKind
        {
            None,
            Tool,
            Resource,
            PlaceableGarage,
            PlaceableFactoryMachine,
            PlaceableFactoryBelt
        }

        [SerializeField] private ToolController toolController;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private bool closeOnEscape = true;

        private GarageModalShell _shell;
        private Button _toolsTab;
        private Button _resourcesTab;
        private TMP_Text _gridCaption;
        private RectTransform _gridContent;
        private GarageDetailView _detail;
        private RectTransform _hotbarStrip;
        private readonly List<GameObject> _gridCells = new List<GameObject>(48);
        private readonly List<InventoryHotbarSlot> _stripSlots = new List<InventoryHotbarSlot>(HotbarSlots);
        private GarageManager _garageManager;
        private FactoryManager _factoryManager;
        private FactoryPlacementController _factoryPlacement;
        private bool _built;
        private bool _isOpen;

        private InventoryPane _pane = InventoryPane.Tools;
        private SelectionKind _selection = SelectionKind.None;
        private int _selectedToolIndex = -1;
        private string _selectedResourceId;
        private string _selectedPlaceableId;
        private string _selectedPlaceableTitle;
        private int _selectedPlaceableStock;
        private bool _selectedPlaceableIsMachine;

        private struct InventoryHotbarSlot
        {
            public Image Background;
            public Image Icon;
            public TMP_Text KeyLabel;
            public Image SelRim;
            public Button Button;
        }

        public bool IsOpen => _isOpen;
        public static PlayerInventoryUI Instance { get; private set; }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            Instance = this;
            ResolveRefs();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            ResolveRefs();
            if (toolController != null) toolController.OnToolEquipped += HandleToolEquipped;
            if (gameManager != null) gameManager.OnResourceChanged += HandleResourceChanged;
            if (economyManager != null) economyManager.OnMoneyChanged += HandleMoneyChanged;
            BindPlaceableSources();
        }

        private void OnDisable()
        {
            if (toolController != null) toolController.OnToolEquipped -= HandleToolEquipped;
            if (gameManager != null) gameManager.OnResourceChanged -= HandleResourceChanged;
            if (economyManager != null) economyManager.OnMoneyChanged -= HandleMoneyChanged;
            UnbindPlaceableSources();
            if (_isOpen)
            {
                SetOpen(false);
            }
        }

        private void Start()
        {
            ResolveRefs();
            BindPlaceableSources();
            EnsureBuilt();
            SetOpen(false);
        }

        private void Update()
        {
            if (!GameplayLive)
            {
                if (_isOpen) SetOpen(false);
                return;
            }

            if (GarageModalShell.AnyOpen && !_isOpen)
            {
                return;
            }

            if (WorldMapScreenUIBlocks())
            {
                return;
            }

            if (GameInput.GetKeyDown(toggleKey))
            {
                if (!OtherBlockingMenuOpen())
                {
                    SetOpen(!_isOpen);
                }
            }
            else if (_isOpen && closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                SetOpen(false);
            }
        }

        public void SetOpen(bool open)
        {
            EnsureBuilt();
            if (open && !GameplayLive)
            {
                return;
            }

            if (_isOpen == open && _shell != null)
            {
                return;
            }

            if (open)
            {
                EnsureDefaultSelection();
                RefreshAll();
                double money = economyManager != null
                    ? economyManager.CurrentMoney
                    : (gameManager != null ? gameManager.Currency : 0d);
                if (_shell != null)
                {
                    _shell.SetBalance(money);
                }
            }

            _isOpen = open;
            if (_shell != null)
            {
                _shell.SetOpen(open);
            }
            else if (playerController != null)
            {
                playerController.SetInputLocked(open || !GameplayLive);
            }
        }

        private void EnsureBuilt()
        {
            if (_built) return;
            Build();
            _built = true;
        }

        private void Build()
        {
            _shell = GarageModalShell.Build(
                transform,
                "PlayerInventoryModal",
                "Inventar",
                "Werkzeuge  ·  Ressourcen  ·  Schnellzugriff 1–9  ·  [Tab]",
                GarageIcon.Box,
                72f,
                40f);
            if (_shell.CloseButton != null)
            {
                _shell.CloseButton.onClick.AddListener(() => SetOpen(false));
            }

            RectTransform body = GarageUiKit.NewRect("BodyStack", _shell.Body);
            GarageUiKit.Stretch(body);
            GarageUiKit.AddVertical(body.gameObject, 12f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, false);

            BuildSegmentBar(body);

            RectTransform columns = GarageUiKit.NewRect("BodyRow", body);
            GarageUiKit.AddHorizontal(columns.gameObject, 16f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);
            GarageUiKit.SetLayout(columns.gameObject, -1f, -1f, 280f, -1f, 1f, 1f);

            BuildGridColumn(columns);
            _detail = GarageDetailView.Build(columns);
            GarageUiKit.SetLayout(_detail.Root.gameObject, 340f, 400f, -1f, -1f, 0f, 1f);

            BuildSchnellzugriff(body);
            ApplyPaneTabs();
        }

        private void BuildSegmentBar(Transform parent)
        {
            RectTransform bar = GarageUiKit.NewRect("SegmentBar", parent);
            GarageUiKit.AddHorizontal(bar.gameObject, 10f, 0, 0, 0, 0, TextAnchor.MiddleLeft, false, false);
            GarageUiKit.SetLayout(bar.gameObject, -1f, -1f, 52f, 52f, 1f, 0f);

            _toolsTab = GarageUiKit.NewTab(bar, "TabWerkzeuge", "Werkzeuge");
            _toolsTab.onClick.AddListener(() => SetPane(InventoryPane.Tools));
            GarageUiKit.SetLayout(_toolsTab.gameObject, 160f, 180f, 48f, 48f);

            _resourcesTab = GarageUiKit.NewTab(bar, "TabRessourcen", "Ressourcen");
            _resourcesTab.onClick.AddListener(() => SetPane(InventoryPane.Resources));
            GarageUiKit.SetLayout(_resourcesTab.gameObject, 160f, 180f, 48f, 48f);
        }

        private void BuildGridColumn(Transform parent)
        {
            RectTransform panel = GarageUiKit.Panel(parent, "GridCol", GarageUiKit.PanelFill, 22f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 10f, 18, 18, 22, 18, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 360f, -1f, -1f, -1f, 1f, 1f);

            _gridCaption = GarageUiKit.NewText(panel, "Caption", "WERKZEUGE", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal);
            _gridCaption.characterSpacing = 2.2f;
            GarageUiKit.SetLayout(_gridCaption.gameObject, -1f, -1f, 22f, 22f, 1f);

            TMP_Text head = GarageUiKit.NewText(panel, "Title", "Slots", 24f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(head.gameObject, -1f, -1f, 30f, 30f, 1f);
            GarageUiKit.NewDivider(panel);

            GarageUiKit.NewGridList(panel, "Grid", GridCellSize, GridSpacing, GridColumns, out _gridContent);
        }

        private void BuildSchnellzugriff(Transform parent)
        {
            RectTransform stripPanel = GarageUiKit.Panel(parent, "Schnellzugriff", GarageUiKit.PanelFill, 18f, false, true);
            GarageUiKit.AddVertical(stripPanel.gameObject, 8f, 14, 14, 12, 12, TextAnchor.MiddleCenter, true, false);
            GarageUiKit.SetLayout(stripPanel.gameObject, -1f, -1f, 118f, 118f, 1f);

            TMP_Text caption = GarageUiKit.NewText(
                stripPanel,
                "Caption",
                "Schnellzugriff",
                14f,
                FontStyles.Bold | FontStyles.UpperCase,
                GarageUiKit.Teal,
                TextAlignmentOptions.Center);
            caption.characterSpacing = 1.6f;
            GarageUiKit.SetLayout(caption.gameObject, -1f, -1f, 20f, 20f, 1f);

            _hotbarStrip = GarageUiKit.NewRect("Slots", stripPanel);
            GarageUiKit.AddHorizontal(_hotbarStrip.gameObject, 10f, 0, 0, 0, 0, TextAnchor.MiddleCenter, false, true);
            GarageUiKit.SetLayout(_hotbarStrip.gameObject, -1f, -1f, 72f, 72f, 1f);

            for (int i = 0; i < HotbarSlots; i++)
            {
                _stripSlots.Add(BuildStripSlot(_hotbarStrip, i));
            }
        }

        private InventoryHotbarSlot BuildStripSlot(Transform parent, int index)
        {
            Image bg = GarageUiKit.NewRounded("StripSlot_" + (index + 1), parent, Color.white, 14f, true);
            Button btn = GarageUiKit.NewButton(parent, bg.name, bg);
            GarageUiKit.StyleButton(btn, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(bg.gameObject, 64f, 64f, 64f, 64f);

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.InventorySelectionRim, 14f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.18f), new Vector2(0.82f, 0.82f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 5f, 4f, 2f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 16f);
            key.overflowMode = TextOverflowModes.Overflow;

            int captured = index;
            btn.onClick.AddListener(() => TryEquipSlot(captured));

            return new InventoryHotbarSlot
            {
                Background = bg,
                Icon = icon,
                KeyLabel = key,
                SelRim = rim,
                Button = btn
            };
        }

        private void SetPane(InventoryPane pane)
        {
            if (_pane == pane)
            {
                ApplyPaneTabs();
                return;
            }

            _pane = pane;
            if (_pane == InventoryPane.Tools)
            {
                EnsureToolSelection();
            }
            else
            {
                EnsureResourceSelection();
            }

            ApplyPaneTabs();
            RefreshAll();
        }

        private void ApplyPaneTabs()
        {
            GarageUiKit.StyleInventoryTab(_toolsTab, _pane == InventoryPane.Tools);
            GarageUiKit.StyleInventoryTab(_resourcesTab, _pane == InventoryPane.Resources);
        }

        private void EnsureDefaultSelection()
        {
            _pane = InventoryPane.Tools;
            EnsureToolSelection();
        }

        private void EnsureToolSelection()
        {
            if (toolController == null)
            {
                _selection = SelectionKind.None;
                _selectedToolIndex = -1;
                return;
            }

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            if (tools.Count == 0)
            {
                _selection = SelectionKind.Tool;
                _selectedToolIndex = -1;
                return;
            }

            int active = toolController.ActiveToolIndex;
            if (active < 0 || active >= tools.Count)
            {
                active = 0;
            }

            _selection = SelectionKind.Tool;
            _selectedToolIndex = active;
        }

        private void EnsureResourceSelection()
        {
            _selection = SelectionKind.None;
            _selectedResourceId = null;
            _selectedPlaceableId = null;
        }

        private void RefreshAll()
        {
            RefreshGrid();
            RefreshDetail();
            RefreshSchnellzugriff();
        }

        private void RefreshGrid()
        {
            GarageUiKit.ClearChildren(_gridCells);
            if (_gridContent == null)
            {
                return;
            }

            if (_pane == InventoryPane.Tools)
            {
                RefreshToolGrid();
            }
            else
            {
                RefreshResourceGrid();
            }
        }

        private void RefreshToolGrid()
        {
            IReadOnlyList<ToolDefinition> tools = toolController != null
                ? toolController.UnlockedTools
                : Array.Empty<ToolDefinition>();
            int active = toolController != null ? toolController.ActiveToolIndex : -1;

            if (_gridCaption != null)
            {
                _gridCaption.text = tools.Count > 0
                    ? "WERKZEUGE  ·  " + tools.Count + " / " + HotbarSlots
                    : "WERKZEUGE  ·  FREIE HÄNDE";
            }

            if (tools.Count == 0)
            {
                bool selected = _selection == SelectionKind.Tool && _selectedToolIndex < 0;
                AddToolCell(null, 0, selected, equipped: true, equipIndex: -1);
                return;
            }

            int count = Mathf.Min(tools.Count, HotbarSlots);
            for (int i = 0; i < count; i++)
            {
                ToolDefinition tool = tools[i];
                if (tool == null) continue;
                bool selected = _selection == SelectionKind.Tool && _selectedToolIndex == i;
                AddToolCell(tool, i, selected, i == active, i);
            }
        }

        private void AddToolCell(ToolDefinition tool, int slotIndex, bool selected, bool equipped, int equipIndex)
        {
            Image cell = GarageUiKit.NewRounded("ToolCell_" + slotIndex, _gridContent, Color.white, 14f, true);
            Button btn = GarageUiKit.NewButton(_gridContent, cell.name, cell);
            Color fill = selected ? GarageUiKit.InventorySelectionFill : GarageUiKit.WellFill;
            Color hover = selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover;
            GarageUiKit.StyleButton(btn, fill, hover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            _gridCells.Add(cell.gameObject);

            Image rim = GarageUiKit.AddRim(
                cell.transform,
                selected ? GarageUiKit.InventorySelectionRim : GarageUiKit.PanelRim,
                14f);
            rim.gameObject.SetActive(true);

            TMP_Text keyBadge = GarageUiKit.NewSlotKeyBadge(cell.transform, slotIndex + 1, 26f);
            GarageUiKit.SetLayout(keyBadge.transform.parent.gameObject).ignoreLayout = true;
            RectTransform keyRt = keyBadge.transform.parent as RectTransform;
            if (keyRt != null)
            {
                keyRt.anchorMin = new Vector2(0f, 1f);
                keyRt.anchorMax = new Vector2(0f, 1f);
                keyRt.pivot = new Vector2(0f, 1f);
                keyRt.anchoredPosition = new Vector2(6f, -6f);
                keyRt.sizeDelta = new Vector2(26f, 26f);
            }

            Image icon = GarageUiKit.NewImage(
                "Icon",
                cell.transform,
                InventoryPresentation.ToolIcon(tool),
                InventoryPresentation.ToolIconTint(tool, selected || equipped),
                false);
            icon.preserveAspect = true;
            GarageUiKit.SetLayout(icon.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.20f), new Vector2(0.82f, 0.82f));

            if (equipped)
            {
                TMP_Text pip = GarageUiKit.NewText(
                    cell.transform,
                    "AktivPip",
                    "●",
                    12f,
                    FontStyles.Bold,
                    GarageUiKit.Emerald,
                    TextAlignmentOptions.BottomRight);
                GarageUiKit.SetLayout(pip.gameObject).ignoreLayout = true;
                GarageUiKit.SetAnchoredBox(pip.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 4f, 6f, 0f, 2f);
                pip.rectTransform.sizeDelta = new Vector2(0f, 16f);
            }

            int capturedIndex = equipIndex;
            btn.onClick.AddListener(() =>
            {
                _selection = SelectionKind.Tool;
                _selectedToolIndex = capturedIndex < 0 ? -1 : capturedIndex;
                RefreshAll();
            });
        }

        private void RefreshResourceGrid()
        {
            if (_selection == SelectionKind.None || !ResourceSelectionStillValid())
            {
                TryPickDefaultResourceSelection();
            }

            int placeables = 0;
            placeables += AddGaragePlaceableCell();
            placeables += AddFactoryPlaceableCells();

            int shown = 0;
            if (gameManager != null)
            {
                List<string> ordered = new List<string>(24);
                for (int i = 1; i <= 17; i++)
                {
                    string id = FactoryItemIds.ToResourceId((FactoryItemType)i);
                    if (!string.IsNullOrEmpty(id) && !ordered.Contains(id))
                    {
                        ordered.Add(id);
                    }
                }

                foreach (KeyValuePair<string, double> pair in gameManager.Resources)
                {
                    if (!ordered.Contains(pair.Key))
                    {
                        ordered.Add(pair.Key);
                    }
                }

                for (int i = 0; i < ordered.Count; i++)
                {
                    string id = ordered[i];
                    double amount = gameManager.GetResource(id);
                    if (amount <= 0.0001d) continue;
                    bool selected = _selection == SelectionKind.Resource && _selectedResourceId == id;
                    AddResourceCell(id, amount, selected);
                    shown++;
                }
            }

            if (_gridCaption != null)
            {
                if (placeables > 0 || shown > 0)
                {
                    _gridCaption.text = "RESSOURCEN  ·  " + placeables + " platzierbar  ·  " + shown + " Stapel";
                }
                else
                {
                    _gridCaption.text = "RESSOURCEN";
                }
            }

            if (placeables == 0 && shown == 0)
            {
                _selection = SelectionKind.None;
                AddEmptyResourceNote();
            }
        }

        private bool ResourceSelectionStillValid()
        {
            switch (_selection)
            {
                case SelectionKind.PlaceableGarage:
                    if (_garageManager == null) _garageManager = GarageManager.Instance;
                    return _garageManager != null && _garageManager.PendingPlacements > 0;
                case SelectionKind.PlaceableFactoryMachine:
                    return _factoryManager != null
                        && !string.IsNullOrEmpty(_selectedPlaceableId)
                        && _factoryManager.GetInventoryMachineCount(_selectedPlaceableId) > 0;
                case SelectionKind.PlaceableFactoryBelt:
                    return _factoryManager != null
                        && !string.IsNullOrEmpty(_selectedPlaceableId)
                        && _factoryManager.GetInventoryBeltCount(_selectedPlaceableId) > 0;
                case SelectionKind.Resource:
                    return gameManager != null
                        && !string.IsNullOrEmpty(_selectedResourceId)
                        && gameManager.GetResource(_selectedResourceId) > 0.0001d;
                default:
                    return false;
            }
        }

        private void TryPickDefaultResourceSelection()
        {
            if (_garageManager == null) _garageManager = GarageManager.Instance;
            if (_garageManager != null && _garageManager.PendingPlacements > 0)
            {
                _selection = SelectionKind.PlaceableGarage;
                _selectedPlaceableId = "garage";
                _selectedPlaceableTitle = "Werkstatt";
                _selectedPlaceableStock = _garageManager.PendingPlacements;
                _selectedResourceId = null;
                return;
            }

            if (_factoryManager != null)
            {
                IndustryConfigSO config = _factoryManager.Config;
                if (config?.Machines != null)
                {
                    for (int i = 0; i < config.Machines.Length; i++)
                    {
                        FactoryMachineCatalogEntry entry = config.Machines[i];
                        int stock = _factoryManager.GetInventoryMachineCount(entry.machineId);
                        if (stock <= 0) continue;
                        _selection = SelectionKind.PlaceableFactoryMachine;
                        _selectedPlaceableId = entry.machineId;
                        _selectedPlaceableTitle = string.IsNullOrEmpty(entry.displayName) ? entry.machineId : entry.displayName;
                        _selectedPlaceableStock = stock;
                        _selectedPlaceableIsMachine = true;
                        _selectedResourceId = null;
                        return;
                    }
                }

                if (config?.Belts != null)
                {
                    for (int i = 0; i < config.Belts.Length; i++)
                    {
                        FactoryBeltCatalogEntry entry = config.Belts[i];
                        int stock = _factoryManager.GetInventoryBeltCount(entry.beltId);
                        if (stock <= 0) continue;
                        _selection = SelectionKind.PlaceableFactoryBelt;
                        _selectedPlaceableId = entry.beltId;
                        _selectedPlaceableTitle = string.IsNullOrEmpty(entry.displayName) ? entry.beltId : entry.displayName;
                        _selectedPlaceableStock = stock;
                        _selectedPlaceableIsMachine = false;
                        _selectedResourceId = null;
                        return;
                    }
                }
            }

            if (gameManager != null)
            {
                foreach (KeyValuePair<string, double> pair in gameManager.Resources)
                {
                    if (pair.Value <= 0.0001d) continue;
                    _selection = SelectionKind.Resource;
                    _selectedResourceId = pair.Key;
                    _selectedPlaceableId = null;
                    return;
                }
            }

            _selection = SelectionKind.None;
            _selectedResourceId = null;
            _selectedPlaceableId = null;
        }

        private int AddGaragePlaceableCell()
        {
            if (_garageManager == null)
            {
                _garageManager = GarageManager.Instance;
            }

            if (_garageManager == null || _garageManager.PendingPlacements <= 0)
            {
                return 0;
            }

            int pending = _garageManager.PendingPlacements;
            bool selected = _selection == SelectionKind.PlaceableGarage;
            AddPlaceableCell(
                "Garage",
                "Werkstatt",
                GarageIcon.Target,
                GarageUiKit.Gold,
                pending,
                selected,
                SelectGaragePlaceable);
            return 1;
        }

        private int AddFactoryPlaceableCells()
        {
            if (_factoryManager == null)
            {
                return 0;
            }

            IndustryConfigSO config = _factoryManager.Config;
            int listed = 0;

            if (config?.Machines != null)
            {
                for (int i = 0; i < config.Machines.Length; i++)
                {
                    FactoryMachineCatalogEntry entry = config.Machines[i];
                    int stock = _factoryManager.GetInventoryMachineCount(entry.machineId);
                    if (stock <= 0) continue;

                    string id = entry.machineId;
                    string title = string.IsNullOrEmpty(entry.displayName) ? id : entry.displayName;
                    bool selected = _selection == SelectionKind.PlaceableFactoryMachine && _selectedPlaceableId == id;
                    AddPlaceableCell(
                        title,
                        "Maschine",
                        GarageIcon.Bolt,
                        GarageUiKit.Teal,
                        stock,
                        selected,
                        () => SelectFactoryPlaceable(id, title, stock, true));
                    listed++;
                }
            }

            if (config?.Belts != null)
            {
                for (int i = 0; i < config.Belts.Length; i++)
                {
                    FactoryBeltCatalogEntry entry = config.Belts[i];
                    int stock = _factoryManager.GetInventoryBeltCount(entry.beltId);
                    if (stock <= 0) continue;

                    string id = entry.beltId;
                    string title = string.IsNullOrEmpty(entry.displayName) ? id : entry.displayName;
                    bool selected = _selection == SelectionKind.PlaceableFactoryBelt && _selectedPlaceableId == id;
                    AddPlaceableCell(
                        title,
                        "Förderband",
                        GarageIcon.Board,
                        GarageUiKit.Teal,
                        stock,
                        selected,
                        () => SelectFactoryPlaceable(id, title, stock, false));
                    listed++;
                }
            }

            return listed;
        }

        private void SelectGaragePlaceable()
        {
            if (_garageManager == null) _garageManager = GarageManager.Instance;
            _selection = SelectionKind.PlaceableGarage;
            _selectedPlaceableId = "garage";
            _selectedPlaceableTitle = "Werkstatt";
            _selectedPlaceableStock = _garageManager != null ? _garageManager.PendingPlacements : 0;
            _selectedPlaceableIsMachine = false;
            _selectedResourceId = null;
            RefreshAll();
        }

        private void SelectFactoryPlaceable(string id, string title, int stock, bool isMachine)
        {
            _selection = isMachine ? SelectionKind.PlaceableFactoryMachine : SelectionKind.PlaceableFactoryBelt;
            _selectedPlaceableId = id;
            _selectedPlaceableTitle = title;
            _selectedPlaceableStock = stock;
            _selectedPlaceableIsMachine = isMachine;
            _selectedResourceId = null;
            RefreshAll();
        }

        private void AddPlaceableCell(
            string title,
            string kind,
            GarageIcon icon,
            Color iconColor,
            int stock,
            bool selected,
            Action onSelect)
        {
            Image cell = GarageUiKit.NewRounded("Place_" + title, _gridContent, Color.white, 14f, true);
            Button btn = GarageUiKit.NewButton(_gridContent, cell.name, cell);
            Color fill = selected ? GarageUiKit.InventorySelectionFill : GarageUiKit.WellFill;
            Color hover = selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover;
            GarageUiKit.StyleButton(btn, fill, hover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            _gridCells.Add(cell.gameObject);

            GarageUiKit.AddRim(
                cell.transform,
                selected ? GarageUiKit.InventorySelectionRim : GarageUiKit.Gold,
                14f).gameObject.SetActive(true);

            Image glyph = GarageUiKit.NewIcon(cell.transform, "Icon", icon, iconColor, 36f);
            GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
            RectTransform grt = glyph.rectTransform;
            grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.55f);
            grt.sizeDelta = new Vector2(36f, 36f);

            TMP_Text qty = GarageUiKit.NewText(
                cell.transform,
                "Qty",
                "×" + stock,
                14f,
                FontStyles.Bold,
                GarageUiKit.Gold,
                TextAlignmentOptions.Bottom);
            GarageUiKit.SetLayout(qty.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(qty.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 4f, 4f, 0f, 4f);
            qty.rectTransform.sizeDelta = new Vector2(0f, 18f);

            _ = kind;
            btn.onClick.AddListener(() => onSelect?.Invoke());
        }

        private void AddResourceCell(string id, double amount, bool selected)
        {
            Image cell = GarageUiKit.NewRounded("Res_" + id, _gridContent, Color.white, 14f, true);
            Button btn = GarageUiKit.NewButton(_gridContent, cell.name, cell);
            Color fill = selected ? GarageUiKit.InventorySelectionFill : GarageUiKit.WellFill;
            Color hover = selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover;
            GarageUiKit.StyleButton(btn, fill, hover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            _gridCells.Add(cell.gameObject);

            GarageUiKit.AddRim(
                cell.transform,
                selected ? GarageUiKit.InventorySelectionRim : GarageUiKit.PanelRim,
                14f).gameObject.SetActive(true);

            Image glyph = GarageUiKit.NewIcon(
                cell.transform,
                "Icon",
                InventoryPresentation.ResourceIconKind(id),
                InventoryPresentation.ResourceIconColor(id),
                36f);
            GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
            RectTransform grt = glyph.rectTransform;
            grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.55f);
            grt.sizeDelta = new Vector2(36f, 36f);

            TMP_Text qty = GarageUiKit.NewText(
                cell.transform,
                "Qty",
                "×" + InventoryPresentation.FormatAmount(amount),
                14f,
                FontStyles.Bold,
                GarageUiKit.Gold,
                TextAlignmentOptions.Bottom);
            GarageUiKit.SetLayout(qty.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(qty.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 4f, 4f, 0f, 4f);
            qty.rectTransform.sizeDelta = new Vector2(0f, 18f);

            string captured = id;
            btn.onClick.AddListener(() =>
            {
                _selection = SelectionKind.Resource;
                _selectedResourceId = captured;
                _selectedPlaceableId = null;
                RefreshGrid();
                RefreshDetail();
            });
        }

        private void AddEmptyResourceNote()
        {
            Image cell = GarageUiKit.NewRounded("EmptyNote", _gridContent, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(cell.gameObject, GridCellSize.x * 2f + GridSpacing.x, -1f, GridCellSize.y, GridCellSize.y);
            _gridCells.Add(cell.gameObject);

            TMP_Text note = GarageUiKit.NewText(
                cell.transform,
                "Note",
                "Leer — Garage im Tool Shop kaufen oder Material sammeln.",
                14f,
                FontStyles.Normal,
                GarageUiKit.TextSecondary,
                TextAlignmentOptions.Center);
            note.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.Stretch(note.rectTransform, 10f, 10f, 10f, 10f);
            GarageUiKit.SetLayout(note.gameObject).ignoreLayout = true;

            if (_detail != null)
            {
                _detail.ShowEmpty("Kein Lagerinhalt ausgewählt.");
            }
        }

        private void RefreshDetail()
        {
            if (_detail == null)
            {
                return;
            }

            switch (_selection)
            {
                case SelectionKind.Tool:
                    ShowToolDetail();
                    break;
                case SelectionKind.Resource:
                    ShowResourceDetail();
                    break;
                case SelectionKind.PlaceableGarage:
                    ShowGaragePlaceableDetail();
                    break;
                case SelectionKind.PlaceableFactoryMachine:
                case SelectionKind.PlaceableFactoryBelt:
                    ShowFactoryPlaceableDetail();
                    break;
                default:
                    _detail.ShowEmpty(_pane == InventoryPane.Tools
                        ? "Werkzeug auswählen."
                        : "Ressource oder Gebäude auswählen.");
                    break;
            }
        }

        private void ShowToolDetail()
        {
            ToolDefinition tool = null;
            int slot = _selectedToolIndex;
            bool bareHands = toolController == null || toolController.UnlockedTools.Count == 0 || slot < 0;
            if (!bareHands && toolController != null && slot >= 0 && slot < toolController.UnlockedTools.Count)
            {
                tool = toolController.UnlockedTools[slot];
            }

            int active = toolController != null ? toolController.ActiveToolIndex : -1;
            bool isActive = bareHands ? true : slot == active;
            int displaySlot = bareHands ? 1 : slot + 1;

            string category = InventoryPresentation.CategoryNameDe(tool != null ? tool.Category : ToolCategory.Hands);
            string title = InventoryPresentation.ToolNameDe(tool);
            string desc = InventoryPresentation.ToolDescriptionDe(tool);
            Sprite thumb = InventoryPresentation.ToolIcon(tool);
            Color tint = InventoryPresentation.ToolIconTint(tool, isActive);

            _detail.Show(category, title, desc, thumb, tint);
            _detail.SetRows(
                new GarageDetailRow("SLOT", displaySlot.ToString(), GarageUiKit.Emerald),
                new GarageDetailRow("KATEGORIE", category),
                new GarageDetailRow("STATUS", isActive ? "Aktiv" : "Bereit", isActive ? GarageUiKit.Emerald : GarageUiKit.TextPrimary),
                new GarageDetailRow("TASTE", displaySlot.ToString()));

            if (isActive)
            {
                _detail.SetAction("Aktiv", false, null);
                _detail.SetFooter("Bereits ausgerüstet.", GarageUiKit.Emerald);
            }
            else
            {
                int equipIndex = slot;
                _detail.SetAction("Ausrüsten", true, () =>
                {
                    if (toolController != null && equipIndex >= 0)
                    {
                        toolController.EquipTool(equipIndex);
                    }

                    RefreshAll();
                });
                _detail.SetFooter("Taste " + displaySlot + "  ·  Schnellzugriff", GarageUiKit.TextSecondary);
            }
        }

        private void ShowResourceDetail()
        {
            if (string.IsNullOrEmpty(_selectedResourceId) || gameManager == null)
            {
                _detail.ShowEmpty("Ressource auswählen.");
                return;
            }

            string id = _selectedResourceId;
            double amount = gameManager.GetResource(id);
            string title = InventoryPresentation.ResourceNameDe(id);
            string desc = InventoryPresentation.ResourceDescriptionDe(id);
            Sprite thumb = GarageUiKit.Icon(InventoryPresentation.ResourceIconKind(id));
            Color tint = InventoryPresentation.ResourceIconColor(id);

            _detail.Show("STAPEL", title, desc, thumb, tint);
            _detail.SetRows(
                new GarageDetailRow("MENGE", "× " + InventoryPresentation.FormatAmount(amount), GarageUiKit.Gold),
                new GarageDetailRow("ART", "Ressource"),
                new GarageDetailRow("ID", id, GarageUiKit.TextMuted));
            _detail.SetAction("Lager", false, null);
            _detail.SetFooter("Verkauf über Handel / Fabrik.", GarageUiKit.TextSecondary);
        }

        private void ShowGaragePlaceableDetail()
        {
            if (_garageManager == null) _garageManager = GarageManager.Instance;
            int stock = _garageManager != null ? _garageManager.PendingPlacements : _selectedPlaceableStock;
            Sprite thumb = GarageUiKit.Icon(GarageIcon.Target);
            _detail.Show("GEBÄUDE", "Werkstatt", "Platzierbare Forst-Garage aus dem Tool Shop.", thumb, GarageUiKit.Gold);
            _detail.SetRows(
                new GarageDetailRow("MENGE", "× " + stock, GarageUiKit.Gold),
                new GarageDetailRow("ART", "Garage"),
                new GarageDetailRow("STATUS", stock > 0 ? "Bereit" : "Leer", stock > 0 ? GarageUiKit.Emerald : GarageUiKit.Danger));
            _detail.SetAction("Platzieren", stock > 0, BeginPlaceGarage);
            _detail.SetFooter("Schließt Inventar und startet Platzierung.", GarageUiKit.TextSecondary);
        }

        private void ShowFactoryPlaceableDetail()
        {
            string title = string.IsNullOrEmpty(_selectedPlaceableTitle) ? _selectedPlaceableId : _selectedPlaceableTitle;
            string kind = _selectedPlaceableIsMachine ? "Maschine" : "Förderband";
            Sprite thumb = GarageUiKit.Icon(_selectedPlaceableIsMachine ? GarageIcon.Bolt : GarageIcon.Board);
            _detail.Show(
                kind.ToUpperInvariant(),
                title,
                "Aus dem Fabrik-Inventar — in der Welt platzieren.",
                thumb,
                GarageUiKit.Teal);
            _detail.SetRows(
                new GarageDetailRow("MENGE", "× " + _selectedPlaceableStock, GarageUiKit.Gold),
                new GarageDetailRow("ART", kind),
                new GarageDetailRow("ID", _selectedPlaceableId ?? "—", GarageUiKit.TextMuted));
            string capturedId = _selectedPlaceableId;
            string capturedTitle = title;
            bool capturedMachine = _selectedPlaceableIsMachine;
            _detail.SetAction("Platzieren", _selectedPlaceableStock > 0 && !string.IsNullOrEmpty(capturedId),
                () => BeginPlaceFactory(capturedId, capturedTitle, capturedMachine));
            _detail.SetFooter("Schließt Inventar und startet Platzierung.", GarageUiKit.TextSecondary);
        }

        private void BeginPlaceGarage()
        {
            if (_garageManager == null)
            {
                _garageManager = GarageManager.Instance;
            }

            if (_garageManager == null || _garageManager.PendingPlacements <= 0)
            {
                return;
            }

            SetOpen(false);
            if (!_garageManager.BeginPlacement())
            {
                GarageToast.Show("Garage konnte nicht platziert werden.", new Color(1f, 0.55f, 0.4f));
            }
        }

        private void BeginPlaceFactory(string catalogId, string displayName, bool isMachine)
        {
            if (_factoryPlacement == null)
            {
                _factoryPlacement = FindFirstObjectByType<FactoryPlacementController>();
            }

            if (_factoryPlacement == null || string.IsNullOrEmpty(catalogId))
            {
                return;
            }

            SetOpen(false);
            bool started = isMachine
                ? _factoryPlacement.BeginPlaceMachine(catalogId, displayName)
                : _factoryPlacement.BeginPlaceBelt(catalogId, displayName);
            if (!started)
            {
                GarageToast.Show("Platzierung nicht möglich.", new Color(1f, 0.55f, 0.4f));
            }
        }

        private void RefreshSchnellzugriff()
        {
            if (_stripSlots.Count == 0 || toolController == null)
            {
                return;
            }

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            int active = toolController.ActiveToolIndex;

            if (tools.Count == 0)
            {
                for (int i = 0; i < HotbarSlots; i++)
                {
                    InventoryHotbarSlot slot = _stripSlots[i];
                    bool show = i == 0;
                    slot.Background.gameObject.SetActive(show);
                    if (!show) continue;

                    Color fill = new Color(
                        GarageUiKit.Emerald.r * 0.22f,
                        GarageUiKit.Emerald.g * 0.22f,
                        GarageUiKit.Emerald.b * 0.22f,
                        1f);
                    GarageUiKit.StyleButton(slot.Button, fill, GarageUiKit.InventorySelectionHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                    slot.SelRim.color = GarageUiKit.InventorySelectionRim;
                    slot.SelRim.gameObject.SetActive(true);
                    slot.Icon.enabled = true;
                    slot.Icon.sprite = GarageUiKit.Icon(GarageIcon.Person);
                    slot.Icon.color = GarageUiKit.Emerald;
                    slot.KeyLabel.color = GarageUiKit.Emerald;
                }

                return;
            }

            for (int i = 0; i < HotbarSlots; i++)
            {
                InventoryHotbarSlot slot = _stripSlots[i];
                bool has = i < tools.Count && tools[i] != null;
                slot.Background.gameObject.SetActive(has);
                if (!has) continue;

                ToolDefinition tool = tools[i];
                bool selected = i == active;
                Color fill = selected
                    ? new Color(
                        GarageUiKit.Emerald.r * 0.22f,
                        GarageUiKit.Emerald.g * 0.22f,
                        GarageUiKit.Emerald.b * 0.22f,
                        1f)
                    : GarageUiKit.RowFill;
                GarageUiKit.StyleButton(
                    slot.Button,
                    fill,
                    selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover,
                    GarageUiKit.RowPressed,
                    GarageUiKit.RowDisabled);
                slot.SelRim.color = GarageUiKit.InventorySelectionRim;
                slot.SelRim.gameObject.SetActive(selected);
                slot.Icon.enabled = true;
                slot.Icon.sprite = InventoryPresentation.ToolIcon(tool);
                slot.Icon.color = InventoryPresentation.ToolIconTint(tool, selected);
                slot.KeyLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.Gold;
            }
        }

        private void TryEquipSlot(int index)
        {
            if (toolController == null) return;
            if (index < 0 || index >= toolController.UnlockedTools.Count) return;
            toolController.EquipTool(index);
            _pane = InventoryPane.Tools;
            _selection = SelectionKind.Tool;
            _selectedToolIndex = index;
            ApplyPaneTabs();
            RefreshAll();
        }

        private void HandleToolEquipped(ToolDefinition _, int index)
        {
            if (!_isOpen) return;
            if (_pane == InventoryPane.Tools)
            {
                _selection = SelectionKind.Tool;
                _selectedToolIndex = index;
            }

            RefreshAll();
        }

        private void HandleResourceChanged(string _, double __)
        {
            if (_isOpen && _pane == InventoryPane.Resources) RefreshAll();
        }

        private void HandleMoneyChanged(double balance, double __)
        {
            if (_isOpen && _shell != null) _shell.SetBalance(balance);
        }

        private void HandlePlaceableInventoryChanged()
        {
            if (_isOpen && _pane == InventoryPane.Resources) RefreshAll();
        }

        private void HandleGarageChanged()
        {
            HandlePlaceableInventoryChanged();
        }

        private void BindPlaceableSources()
        {
            if (_garageManager != null)
            {
                _garageManager.Changed -= HandleGarageChanged;
                _garageManager.Changed += HandleGarageChanged;
            }

            if (_factoryManager != null)
            {
                _factoryManager.OnInventoryChanged -= HandlePlaceableInventoryChanged;
                _factoryManager.OnFactoryStateChanged -= HandlePlaceableInventoryChanged;
                _factoryManager.OnInventoryChanged += HandlePlaceableInventoryChanged;
                _factoryManager.OnFactoryStateChanged += HandlePlaceableInventoryChanged;
            }
        }

        private void UnbindPlaceableSources()
        {
            if (_garageManager != null)
            {
                _garageManager.Changed -= HandleGarageChanged;
            }

            if (_factoryManager != null)
            {
                _factoryManager.OnInventoryChanged -= HandlePlaceableInventoryChanged;
                _factoryManager.OnFactoryStateChanged -= HandlePlaceableInventoryChanged;
            }
        }

        private void ResolveRefs()
        {
            if (toolController == null) toolController = FindFirstObjectByType<ToolController>();
            if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
            if (economyManager == null)
            {
                economyManager = gameManager != null ? gameManager.Economy : FindFirstObjectByType<EconomyManager>();
            }

            if (playerController == null) playerController = FindFirstObjectByType<FirstPersonController>();
            if (rainforestIntro == null) rainforestIntro = FindFirstObjectByType<RainforestIntro>();
            if (_garageManager == null) _garageManager = GarageManager.Instance ?? FindFirstObjectByType<GarageManager>();
            if (_factoryManager == null) _factoryManager = FindFirstObjectByType<FactoryManager>();
            if (_factoryPlacement == null) _factoryPlacement = FindFirstObjectByType<FactoryPlacementController>();
        }

        private bool OtherBlockingMenuOpen()
        {
            UpgradeMenuUI upgrades = FindFirstObjectByType<UpgradeMenuUI>();
            if (upgrades != null && upgrades.IsOpen) return true;
            CampShopUI shop = FindFirstObjectByType<CampShopUI>();
            if (shop != null && shop.IsOpen) return true;
            FactoryInventoryUI factoryInv = FindFirstObjectByType<FactoryInventoryUI>();
            if (factoryInv != null && factoryInv.IsOpen) return true;
            FactoryShopUI factoryShop = FindFirstObjectByType<FactoryShopUI>();
            if (factoryShop != null && factoryShop.IsOpen) return true;
            return false;
        }

        private static bool WorldMapScreenUIBlocks()
        {
            return WorldMapScreenUI.Instance != null && WorldMapScreenUI.Instance.IsOpen;
        }

        /// <summary>German labels for known resource ids; falls back to id.</summary>
        public static string ResourceNameDe(string resourceId)
        {
            return InventoryPresentation.ResourceNameDe(resourceId);
        }
    }
}
