using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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
    /// Player inventory modal (Tab). Minecraft-survival structure in GarageUiKit style:
    /// one centered sheet, equal square slot grid, compact selection line, bottom hotbar 1–9
    /// (same order as world hotbar, drag-rearrangeable). No truncated category pills,
    /// no permanent GarageDetailView, no bolt/screw clutter on the sheet.
    /// </summary>
    public sealed class PlayerInventoryUI : MonoBehaviour
    {
        private const int HotbarSlots = PlayerHotbarUI.MaxSlots;
        private const int GridColumns = 9;
        private const int MainGridCapacity = 27; // 9×3 like Minecraft bag
        private static readonly Vector2 CellSize = new Vector2(68f, 68f);
        private static readonly Vector2 CellSpacing = new Vector2(6f, 6f);

        private enum SelectionKind
        {
            None,
            Tool,
            Resource,
            PlaceableGarage,
            PlaceableFactoryMachine,
            PlaceableFactoryBelt
        }

        private struct InventoryItem
        {
            public SelectionKind Kind;
            public int ToolIndex;
            public string ResourceId;
            public string PlaceableId;
            public string Title;
            public string Subtitle;
            public int Stock;
            public bool IsMachine;
            public Sprite Icon;
            public Color IconTint;
            public bool ShowKeyBadge;
            public int KeyNumber;
            public bool Equipped;
        }

        private struct SlotView
        {
            public Image Background;
            public Image Icon;
            public Image FrameRim;
            public Image SelRim;
            public TMP_Text KeyLabel;
            public TMP_Text QtyLabel;
            public Button Button;
            public int Index;
        }

        [SerializeField] private ToolController toolController;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private bool closeOnEscape = true;

        private GarageModalShell _shell;
        private RectTransform _gridContent;
        private RectTransform _hotbarRow;
        private TMP_Text _sectionCaption;
        private Image _selectIcon;
        private TMP_Text _selectTitle;
        private TMP_Text _selectSub;
        private Button _selectAction;
        private TMP_Text _selectActionLabel;
        private RectTransform _tooltipRoot;
        private TMP_Text _tooltipTitle;
        private TMP_Text _tooltipSub;

        private readonly List<GameObject> _gridCells = new List<GameObject>(48);
        private readonly List<InventoryItem> _items = new List<InventoryItem>(48);
        private readonly List<SlotView> _hotbarSlots = new List<SlotView>(HotbarSlots);

        private GarageManager _garageManager;
        private FactoryManager _factoryManager;
        private FactoryPlacementController _factoryPlacement;
        private bool _built;
        private bool _isOpen;

        private SelectionKind _selection = SelectionKind.None;
        private int _selectedToolIndex = -1;
        private string _selectedResourceId;
        private string _selectedPlaceableId;
        private string _selectedPlaceableTitle;
        private int _selectedPlaceableStock;
        private bool _selectedPlaceableIsMachine;

        private int _dragFromIndex = -1;
        private bool _suppressHotbarClick;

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
            else
            {
                HideTooltip();
                _dragFromIndex = -1;
                _suppressHotbarClick = false;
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
            // Compact Minecraft-like window: larger vertical margins raise the sheet off the
            // screen bottom / debug strip and leave more world visible above.
            _shell = GarageModalShell.Build(
                transform,
                "PlayerInventoryModal",
                "Inventar",
                "Raster  ·  Hotbar 1–9  ·  [Tab]",
                GarageIcon.Box,
                400f,
                168f);
            if (_shell.CloseButton != null)
            {
                _shell.CloseButton.onClick.AddListener(() => SetOpen(false));
            }

            RectTransform body = GarageUiKit.NewRect("BodyCenter", _shell.Body);
            GarageUiKit.Stretch(body);
            // MiddleCenter floats the content-sized sheet — do not stretch it to the body floor.
            GarageUiKit.AddVertical(body.gameObject, 10f, 8, 8, 8, 8, TextAnchor.MiddleCenter, false, false);

            // One inventory sheet — dark panel, NO stripe / bolts competing with the grid.
            RectTransform sheet = GarageUiKit.Panel(body, "InventorySheet", GarageUiKit.PanelFill, 18f, false, false);
            GarageUiKit.AddVertical(sheet.gameObject, 12f, 20, 20, 18, 18, TextAnchor.UpperCenter, false, false);
            float sheetWidth = GridColumns * CellSize.x + (GridColumns - 1) * CellSpacing.x + 52f;
            GarageUiKit.SetLayout(sheet.gameObject, sheetWidth, sheetWidth, -1f, -1f, 0f, 0f);
            ContentSizeFitter sheetFit = sheet.gameObject.GetComponent<ContentSizeFitter>()
                ?? sheet.gameObject.AddComponent<ContentSizeFitter>();
            sheetFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sheetFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _sectionCaption = GarageUiKit.NewText(
                sheet,
                "Caption",
                "WERKZEUGE  ·  LAGER",
                15f,
                FontStyles.Bold | FontStyles.UpperCase,
                GarageUiKit.Teal,
                TextAlignmentOptions.Center);
            _sectionCaption.characterSpacing = 1.8f;
            GarageUiKit.SetLayout(_sectionCaption.gameObject, -1f, -1f, 22f, 22f, 1f, 0f);

            GarageUiKit.NewGridList(sheet, "MainGrid", CellSize, CellSpacing, GridColumns, out _gridContent);
            // Prefer a fixed bag height so empty cells still feel Minecraft-like.
            LayoutElement gridLe = _gridContent.parent != null
                ? _gridContent.parent.parent.GetComponent<LayoutElement>()
                : null;
            if (gridLe != null)
            {
                float rows = 3f;
                float gridH = rows * CellSize.y + (rows - 1f) * CellSpacing.y + 16f;
                gridLe.minHeight = gridH;
                gridLe.preferredHeight = gridH;
                gridLe.flexibleHeight = 0f;
            }

            BuildSelectionLine(sheet);
            BuildHotbarRow(sheet);
            BuildTooltip(sheet);
        }

        private void BuildSelectionLine(Transform parent)
        {
            RectTransform line = GarageUiKit.NewRounded("SelectionLine", parent, GarageUiKit.WellFill, 12f).rectTransform;
            GarageUiKit.AddRim(line, new Color(GarageUiKit.PanelRim.r, GarageUiKit.PanelRim.g, GarageUiKit.PanelRim.b, 0.55f), 12f);
            GarageUiKit.AddHorizontal(line.gameObject, 12f, 12, 12, 8, 8, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(line.gameObject, -1f, -1f, 72f, 72f, 1f, 0f);

            _selectIcon = GarageUiKit.NewImage("Icon", line, null, Color.white, false);
            _selectIcon.preserveAspect = true;
            GarageUiKit.SetLayout(_selectIcon.gameObject, 44f, 44f, 44f, 44f);

            RectTransform textCol = GarageUiKit.NewRect("TextCol", line);
            GarageUiKit.AddVertical(textCol.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(textCol.gameObject, 120f, -1f, -1f, -1f, 1f);

            _selectTitle = GarageUiKit.NewText(textCol, "Title", "Nichts ausgewählt", 18f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineLeft);
            _selectTitle.overflowMode = TextOverflowModes.Ellipsis;
            GarageUiKit.SetLayout(_selectTitle.gameObject, -1f, -1f, 24f, 24f, 1f);

            _selectSub = GarageUiKit.NewText(textCol, "Sub", "Slot anklicken · Hotbar ziehen", 13f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            _selectSub.overflowMode = TextOverflowModes.Ellipsis;
            GarageUiKit.SetLayout(_selectSub.gameObject, -1f, -1f, 20f, 20f, 1f);

            Image actionBg = GarageUiKit.NewRounded("Action", line, Color.white, 12f, true);
            _selectAction = GarageUiKit.NewButton(line, "Action", actionBg);
            GarageUiKit.AddHorizontal(actionBg.gameObject, 0f, 14, 14, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(actionBg.gameObject, 128f, 160f, 44f, 44f);
            _selectActionLabel = GarageUiKit.NewText(actionBg.transform, "Label", "—", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextOnGold, TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(_selectActionLabel.gameObject, -1f, -1f, 44f, 44f, 1f);
            _selectAction.onClick.AddListener(InvokeSelectedAction);
            SetActionIdle();
        }

        private void BuildHotbarRow(Transform parent)
        {
            // Distinct hotbar well so all 9 square frames read clearly (incl. empty).
            RectTransform wrap = GarageUiKit.Panel(parent, "HotbarWrap", GarageUiKit.WellFill, 14f, false, false);
            GarageUiKit.AddVertical(wrap.gameObject, 8f, 14, 14, 10, 12, TextAnchor.MiddleCenter, false, false);
            float hotbarH = 18f + 8f + CellSize.y + 22f;
            GarageUiKit.SetLayout(wrap.gameObject, -1f, -1f, hotbarH, hotbarH, 1f, 0f);

            TMP_Text label = GarageUiKit.NewText(
                wrap,
                "HotbarLabel",
                "HOTBAR  ·  1–9",
                13f,
                FontStyles.Bold | FontStyles.UpperCase,
                GarageUiKit.Teal,
                TextAlignmentOptions.Center);
            label.characterSpacing = 1.4f;
            GarageUiKit.SetLayout(label.gameObject, -1f, -1f, 18f, 18f, 1f, 0f);

            _hotbarRow = GarageUiKit.NewRect("HotbarRow", wrap);
            GarageUiKit.AddHorizontal(_hotbarRow.gameObject, CellSpacing.x + 2f, 0, 0, 0, 0, TextAnchor.MiddleCenter, false, false);
            GarageUiKit.SetLayout(_hotbarRow.gameObject, -1f, -1f, CellSize.y, CellSize.y, 1f, 0f);

            for (int i = 0; i < HotbarSlots; i++)
            {
                _hotbarSlots.Add(BuildHotbarSlot(_hotbarRow, i));
            }
        }

        private SlotView BuildHotbarSlot(Transform parent, int index)
        {
            Image bg = GarageUiKit.NewRounded("Hot_" + (index + 1), parent, Color.white, 10f, true);
            Button btn = GarageUiKit.NewButton(parent, bg.name, bg);
            GarageUiKit.StyleButton(btn, GarageUiKit.WellFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(bg.gameObject, CellSize.x, CellSize.x, CellSize.y, CellSize.y, 0f, 0f);

            // Always-visible Minecraft-like slot frame (empty slots keep this rim).
            Image frame = GarageUiKit.AddRim(bg.transform, GarageUiKit.PanelRim, 10f);
            frame.name = "FrameRim";
            frame.gameObject.SetActive(true);

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.InventorySelectionRim, 10f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            icon.enabled = false;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.18f), new Vector2(0.82f, 0.82f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            key.overflowMode = TextOverflowModes.Overflow;
            key.raycastTarget = false;
            GarageUiKit.SetLayout(key.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 5f, 4f, 3f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 16f);

            TMP_Text qty = GarageUiKit.NewText(bg.transform, "Qty", string.Empty, 11f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.BottomRight);
            qty.overflowMode = TextOverflowModes.Overflow;
            qty.raycastTarget = false;
            GarageUiKit.SetLayout(qty.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(qty.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 3f, 3f, 0f, 2f);
            qty.rectTransform.sizeDelta = new Vector2(0f, 14f);

            int captured = index;
            btn.onClick.AddListener(() =>
            {
                if (_suppressHotbarClick || _dragFromIndex >= 0)
                {
                    _suppressHotbarClick = false;
                    return;
                }

                TryEquipSlot(captured);
            });

            InventoryHotbarDragRelay relay = bg.gameObject.GetComponent<InventoryHotbarDragRelay>()
                ?? bg.gameObject.AddComponent<InventoryHotbarDragRelay>();
            relay.Bind(this, captured);

            InventoryHoverRelay hoverRelay = bg.gameObject.GetComponent<InventoryHoverRelay>()
                ?? bg.gameObject.AddComponent<InventoryHoverRelay>();
            hoverRelay.Bind(this, () => HotbarHoverText(captured), bg.rectTransform);

            return new SlotView
            {
                Background = bg,
                Icon = icon,
                FrameRim = frame,
                SelRim = rim,
                KeyLabel = key,
                QtyLabel = qty,
                Button = btn,
                Index = index
            };
        }

        private void BuildTooltip(Transform parent)
        {
            Image tip = GarageUiKit.NewRounded("HoverTip", parent, new Color(0.04f, 0.07f, 0.055f, 0.96f), 10f, false);
            _tooltipRoot = tip.rectTransform;
            _tooltipRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _tooltipRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _tooltipRoot.pivot = new Vector2(0.5f, 0f);
            _tooltipRoot.sizeDelta = new Vector2(220f, 52f);
            GarageUiKit.AddRim(_tooltipRoot, GarageUiKit.InventorySelectionRim, 10f);
            GarageUiKit.SetLayout(_tooltipRoot.gameObject).ignoreLayout = true;

            _tooltipTitle = GarageUiKit.NewText(_tooltipRoot, "Title", string.Empty, 14f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineLeft);
            RectTransform trt = _tooltipTitle.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(10f, 0f);
            trt.offsetMax = new Vector2(-10f, -4f);

            _tooltipSub = GarageUiKit.NewText(_tooltipRoot, "Sub", string.Empty, 12f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform srt = _tooltipSub.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 0.5f);
            srt.offsetMin = new Vector2(10f, 4f);
            srt.offsetMax = new Vector2(-10f, 0f);

            _tooltipRoot.gameObject.SetActive(false);
        }

        private void EnsureDefaultSelection()
        {
            if (toolController != null && toolController.UnlockedTools.Count > 0)
            {
                int active = toolController.ActiveToolIndex;
                if (active < 0 || active >= toolController.UnlockedTools.Count) active = 0;
                _selection = SelectionKind.Tool;
                _selectedToolIndex = active;
                return;
            }

            _selection = SelectionKind.Tool;
            _selectedToolIndex = -1;
        }

        private void RefreshAll()
        {
            RebuildItemList();
            RefreshGrid();
            RefreshHotbar();
            RefreshSelectionLine();
        }

        private void RebuildItemList()
        {
            _items.Clear();

            IReadOnlyList<ToolDefinition> tools = toolController != null
                ? toolController.UnlockedTools
                : Array.Empty<ToolDefinition>();
            int active = toolController != null ? toolController.ActiveToolIndex : -1;

            if (tools.Count == 0)
            {
                _items.Add(new InventoryItem
                {
                    Kind = SelectionKind.Tool,
                    ToolIndex = -1,
                    Title = InventoryPresentation.ToolNameDe(null),
                    Subtitle = InventoryPresentation.ToolDescriptionDe(null),
                    Icon = GarageUiKit.Icon(GarageIcon.Person),
                    IconTint = GarageUiKit.Emerald,
                    ShowKeyBadge = true,
                    KeyNumber = 1,
                    Equipped = true
                });
            }
            else
            {
                int count = Mathf.Min(tools.Count, HotbarSlots);
                for (int i = 0; i < count; i++)
                {
                    ToolDefinition tool = tools[i];
                    if (tool == null) continue;
                    _items.Add(new InventoryItem
                    {
                        Kind = SelectionKind.Tool,
                        ToolIndex = i,
                        Title = InventoryPresentation.ToolNameDe(tool),
                        Subtitle = InventoryPresentation.ToolDescriptionDe(tool),
                        Icon = InventoryPresentation.ToolIcon(tool),
                        IconTint = InventoryPresentation.ToolIconTint(tool, i == active),
                        ShowKeyBadge = true,
                        KeyNumber = i + 1,
                        Equipped = i == active
                    });
                }
            }

            if (_garageManager == null) _garageManager = GarageManager.Instance;
            if (_garageManager != null && _garageManager.PendingPlacements > 0)
            {
                int pending = _garageManager.PendingPlacements;
                _items.Add(new InventoryItem
                {
                    Kind = SelectionKind.PlaceableGarage,
                    PlaceableId = "garage",
                    Title = "Werkstatt",
                    Subtitle = "Platzierbare Forst-Garage aus dem Tool Shop.",
                    Stock = pending,
                    Icon = GarageUiKit.Icon(GarageIcon.Target),
                    IconTint = GarageUiKit.Gold
                });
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
                        string title = string.IsNullOrEmpty(entry.displayName) ? entry.machineId : entry.displayName;
                        _items.Add(new InventoryItem
                        {
                            Kind = SelectionKind.PlaceableFactoryMachine,
                            PlaceableId = entry.machineId,
                            Title = title,
                            Subtitle = "Fabrik-Maschine — in der Welt platzieren.",
                            Stock = stock,
                            IsMachine = true,
                            Icon = GarageUiKit.Icon(GarageIcon.Bolt),
                            IconTint = GarageUiKit.Teal
                        });
                    }
                }

                if (config?.Belts != null)
                {
                    for (int i = 0; i < config.Belts.Length; i++)
                    {
                        FactoryBeltCatalogEntry entry = config.Belts[i];
                        int stock = _factoryManager.GetInventoryBeltCount(entry.beltId);
                        if (stock <= 0) continue;
                        string title = string.IsNullOrEmpty(entry.displayName) ? entry.beltId : entry.displayName;
                        _items.Add(new InventoryItem
                        {
                            Kind = SelectionKind.PlaceableFactoryBelt,
                            PlaceableId = entry.beltId,
                            Title = title,
                            Subtitle = "Förderband — in der Welt platzieren.",
                            Stock = stock,
                            IsMachine = false,
                            Icon = GarageUiKit.Icon(GarageIcon.Board),
                            IconTint = GarageUiKit.Teal
                        });
                    }
                }
            }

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
                    _items.Add(new InventoryItem
                    {
                        Kind = SelectionKind.Resource,
                        ResourceId = id,
                        Title = InventoryPresentation.ResourceNameDe(id),
                        Subtitle = InventoryPresentation.ResourceDescriptionDe(id),
                        Stock = Mathf.RoundToInt((float)amount),
                        Icon = GarageUiKit.Icon(InventoryPresentation.ResourceIconKind(id)),
                        IconTint = InventoryPresentation.ResourceIconColor(id)
                    });
                }
            }

            if (_sectionCaption != null)
            {
                int toolCount = 0;
                int lagerCount = 0;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].Kind == SelectionKind.Tool) toolCount++;
                    else lagerCount++;
                }

                _sectionCaption.text = toolCount + " Werkzeuge  ·  " + lagerCount + " Lager";
            }
        }

        private void RefreshGrid()
        {
            GarageUiKit.ClearChildren(_gridCells);
            if (_gridContent == null) return;

            int total = Mathf.Max(MainGridCapacity, ((_items.Count + GridColumns - 1) / GridColumns) * GridColumns);
            total = Mathf.Max(total, MainGridCapacity);

            for (int i = 0; i < total; i++)
            {
                if (i < _items.Count)
                {
                    AddFilledCell(_items[i], i);
                }
                else
                {
                    AddEmptyCell(i);
                }
            }
        }

        private void AddEmptyCell(int index)
        {
            Image cell = GarageUiKit.NewRounded("Empty_" + index, _gridContent, GarageUiKit.WellFill, 10f);
            GarageUiKit.AddRim(cell.transform, new Color(GarageUiKit.PanelRim.r, GarageUiKit.PanelRim.g, GarageUiKit.PanelRim.b, 0.35f), 10f);
            _gridCells.Add(cell.gameObject);
        }

        private void AddFilledCell(InventoryItem item, int index)
        {
            bool selected = IsItemSelected(item);
            Image cell = GarageUiKit.NewRounded("Cell_" + index, _gridContent, Color.white, 10f, true);
            Button btn = GarageUiKit.NewButton(_gridContent, cell.name, cell);
            Color fill = selected ? GarageUiKit.InventorySelectionFill : GarageUiKit.WellFill;
            Color hoverColor = selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover;
            GarageUiKit.StyleButton(btn, fill, hoverColor, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            _gridCells.Add(cell.gameObject);

            GarageUiKit.AddRim(
                cell.transform,
                selected ? GarageUiKit.InventorySelectionRim : new Color(GarageUiKit.PanelRim.r, GarageUiKit.PanelRim.g, GarageUiKit.PanelRim.b, 0.55f),
                10f).gameObject.SetActive(true);

            if (item.ShowKeyBadge)
            {
                TMP_Text key = GarageUiKit.NewText(
                    cell.transform,
                    "Key",
                    item.KeyNumber.ToString(),
                    12f,
                    FontStyles.Bold,
                    selected || item.Equipped ? GarageUiKit.Emerald : GarageUiKit.Gold,
                    TextAlignmentOptions.TopLeft);
                key.overflowMode = TextOverflowModes.Overflow;
                GarageUiKit.SetLayout(key.gameObject).ignoreLayout = true;
                GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 4f, 3f, 2f, 0f);
                key.rectTransform.sizeDelta = new Vector2(0f, 14f);
            }

            Image icon = GarageUiKit.NewImage("Icon", cell.transform, item.Icon, item.IconTint, false);
            icon.preserveAspect = true;
            GarageUiKit.SetLayout(icon.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.18f), new Vector2(0.82f, 0.82f));

            if (item.Kind != SelectionKind.Tool && item.Stock > 0)
            {
                TMP_Text qty = GarageUiKit.NewText(
                    cell.transform,
                    "Qty",
                    "×" + item.Stock,
                    12f,
                    FontStyles.Bold,
                    GarageUiKit.Gold,
                    TextAlignmentOptions.BottomRight);
                qty.overflowMode = TextOverflowModes.Overflow;
                GarageUiKit.SetLayout(qty.gameObject).ignoreLayout = true;
                GarageUiKit.SetAnchoredBox(qty.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 3f, 3f, 0f, 2f);
                qty.rectTransform.sizeDelta = new Vector2(0f, 14f);
            }
            else if (item.Equipped)
            {
                TMP_Text pip = GarageUiKit.NewText(
                    cell.transform,
                    "Aktiv",
                    "●",
                    11f,
                    FontStyles.Bold,
                    GarageUiKit.Emerald,
                    TextAlignmentOptions.BottomRight);
                GarageUiKit.SetLayout(pip.gameObject).ignoreLayout = true;
                GarageUiKit.SetAnchoredBox(pip.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 3f, 3f, 0f, 2f);
                pip.rectTransform.sizeDelta = new Vector2(0f, 14f);
            }

            InventoryItem captured = item;
            btn.onClick.AddListener(() => SelectItem(captured, equipIfTool: false));

            InventoryHoverRelay hoverRelay = cell.gameObject.GetComponent<InventoryHoverRelay>()
                ?? cell.gameObject.AddComponent<InventoryHoverRelay>();
            string tipTitle = item.Title;
            string tipSub = item.Kind == SelectionKind.Tool
                ? (item.Equipped ? "Aktiv" : "Taste " + item.KeyNumber)
                : (item.Stock > 0 ? "×" + item.Stock : item.Subtitle);
            hoverRelay.Bind(this, () => (tipTitle, tipSub), cell.rectTransform);
        }

        private bool IsItemSelected(InventoryItem item)
        {
            switch (item.Kind)
            {
                case SelectionKind.Tool:
                    return _selection == SelectionKind.Tool && _selectedToolIndex == item.ToolIndex;
                case SelectionKind.Resource:
                    return _selection == SelectionKind.Resource && _selectedResourceId == item.ResourceId;
                case SelectionKind.PlaceableGarage:
                    return _selection == SelectionKind.PlaceableGarage;
                case SelectionKind.PlaceableFactoryMachine:
                    return _selection == SelectionKind.PlaceableFactoryMachine && _selectedPlaceableId == item.PlaceableId;
                case SelectionKind.PlaceableFactoryBelt:
                    return _selection == SelectionKind.PlaceableFactoryBelt && _selectedPlaceableId == item.PlaceableId;
                default:
                    return false;
            }
        }

        private void SelectItem(InventoryItem item, bool equipIfTool)
        {
            _selection = item.Kind;
            _selectedToolIndex = item.ToolIndex;
            _selectedResourceId = item.ResourceId;
            _selectedPlaceableId = item.PlaceableId;
            _selectedPlaceableTitle = item.Title;
            _selectedPlaceableStock = item.Stock;
            _selectedPlaceableIsMachine = item.IsMachine;

            if (equipIfTool && item.Kind == SelectionKind.Tool && item.ToolIndex >= 0 && toolController != null)
            {
                toolController.EquipTool(item.ToolIndex);
            }

            RefreshAll();
        }

        private void RefreshHotbar()
        {
            if (_hotbarSlots.Count == 0 || toolController == null) return;

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            int active = toolController.ActiveToolIndex;

            if (tools.Count == 0)
            {
                for (int i = 0; i < HotbarSlots; i++)
                {
                    SlotView slot = _hotbarSlots[i];
                    bool show = i == 0;
                    slot.Background.gameObject.SetActive(true);
                    ApplyEmptyOrToolSlot(slot, show
                        ? new InventoryItem
                        {
                            Kind = SelectionKind.Tool,
                            ToolIndex = -1,
                            Title = "Freie Hände",
                            Icon = GarageUiKit.Icon(GarageIcon.Person),
                            IconTint = GarageUiKit.Emerald,
                            Equipped = true
                        }
                        : default, selected: show, empty: !show);
                }

                return;
            }

            for (int i = 0; i < HotbarSlots; i++)
            {
                SlotView slot = _hotbarSlots[i];
                slot.Background.gameObject.SetActive(true);
                bool has = i < tools.Count && tools[i] != null;
                if (!has)
                {
                    ApplyEmptyOrToolSlot(slot, default, selected: false, empty: true);
                    continue;
                }

                ToolDefinition tool = tools[i];
                bool selected = i == active;
                ApplyEmptyOrToolSlot(slot, new InventoryItem
                {
                    Kind = SelectionKind.Tool,
                    ToolIndex = i,
                    Title = InventoryPresentation.ToolNameDe(tool),
                    Icon = InventoryPresentation.ToolIcon(tool),
                    IconTint = InventoryPresentation.ToolIconTint(tool, selected),
                    Equipped = selected
                }, selected, empty: false);
            }
        }

        private static void ApplyEmptyOrToolSlot(SlotView slot, InventoryItem item, bool selected, bool empty)
        {
            // Empty slots stay as visible square frames (Minecraft-style), never hidden.
            slot.Background.gameObject.SetActive(true);
            if (slot.FrameRim != null)
            {
                slot.FrameRim.color = selected ? GarageUiKit.InventorySelectionRim : GarageUiKit.PanelRim;
                slot.FrameRim.gameObject.SetActive(true);
            }

            if (empty)
            {
                Color emptyFill = new Color(0.055f, 0.090f, 0.072f, 1f);
                GarageUiKit.StyleButton(slot.Button, emptyFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                if (slot.SelRim != null) slot.SelRim.gameObject.SetActive(false);
                slot.Icon.enabled = false;
                slot.KeyLabel.color = GarageUiKit.TextSecondary;
                if (slot.QtyLabel != null) slot.QtyLabel.text = string.Empty;
                return;
            }

            Color fill = selected
                ? new Color(GarageUiKit.Emerald.r * 0.22f, GarageUiKit.Emerald.g * 0.22f, GarageUiKit.Emerald.b * 0.22f, 1f)
                : GarageUiKit.WellFill;
            GarageUiKit.StyleButton(
                slot.Button,
                fill,
                selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover,
                GarageUiKit.RowPressed,
                GarageUiKit.RowDisabled);
            if (slot.SelRim != null)
            {
                slot.SelRim.color = GarageUiKit.InventorySelectionRim;
                slot.SelRim.gameObject.SetActive(selected);
            }

            slot.Icon.enabled = true;
            slot.Icon.sprite = item.Icon;
            slot.Icon.color = item.IconTint;
            slot.KeyLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.Gold;
            if (slot.QtyLabel != null) slot.QtyLabel.text = string.Empty;
        }

        private void RefreshSelectionLine()
        {
            if (_selectTitle == null) return;

            switch (_selection)
            {
                case SelectionKind.Tool:
                {
                    ToolDefinition tool = null;
                    bool bare = toolController == null || toolController.UnlockedTools.Count == 0 || _selectedToolIndex < 0;
                    if (!bare && _selectedToolIndex >= 0 && _selectedToolIndex < toolController.UnlockedTools.Count)
                    {
                        tool = toolController.UnlockedTools[_selectedToolIndex];
                    }

                    int active = toolController != null ? toolController.ActiveToolIndex : -1;
                    bool isActive = bare || _selectedToolIndex == active;
                    _selectIcon.enabled = true;
                    _selectIcon.sprite = InventoryPresentation.ToolIcon(tool);
                    _selectIcon.color = InventoryPresentation.ToolIconTint(tool, isActive);
                    _selectTitle.text = InventoryPresentation.ToolNameDe(tool);
                    _selectSub.text = InventoryPresentation.ToolDescriptionDe(tool);
                    if (isActive)
                    {
                        SetActionState("Aktiv", false, GarageUiKit.EmeraldDeep, GarageUiKit.TextPrimary);
                    }
                    else
                    {
                        SetActionState("Ausrüsten", true, GarageUiKit.EmeraldDeep, GarageUiKit.TextPrimary);
                    }

                    break;
                }
                case SelectionKind.Resource:
                {
                    if (string.IsNullOrEmpty(_selectedResourceId) || gameManager == null)
                    {
                        SetSelectionEmpty();
                        return;
                    }

                    string id = _selectedResourceId;
                    double amount = gameManager.GetResource(id);
                    _selectIcon.enabled = true;
                    _selectIcon.sprite = GarageUiKit.Icon(InventoryPresentation.ResourceIconKind(id));
                    _selectIcon.color = InventoryPresentation.ResourceIconColor(id);
                    _selectTitle.text = InventoryPresentation.ResourceNameDe(id);
                    _selectSub.text = "×" + InventoryPresentation.FormatAmount(amount) + "  ·  " + InventoryPresentation.ResourceDescriptionDe(id);
                    SetActionState("Lager", false, GarageUiKit.WellFill, GarageUiKit.TextSecondary);
                    break;
                }
                case SelectionKind.PlaceableGarage:
                {
                    if (_garageManager == null) _garageManager = GarageManager.Instance;
                    int stock = _garageManager != null ? _garageManager.PendingPlacements : _selectedPlaceableStock;
                    _selectIcon.enabled = true;
                    _selectIcon.sprite = GarageUiKit.Icon(GarageIcon.Target);
                    _selectIcon.color = GarageUiKit.Gold;
                    _selectTitle.text = "Werkstatt";
                    _selectSub.text = "×" + stock + "  ·  Platzierbare Forst-Garage";
                    SetActionState("Platzieren", stock > 0, GarageUiKit.Gold, GarageUiKit.TextOnGold);
                    break;
                }
                case SelectionKind.PlaceableFactoryMachine:
                case SelectionKind.PlaceableFactoryBelt:
                {
                    string title = string.IsNullOrEmpty(_selectedPlaceableTitle) ? _selectedPlaceableId : _selectedPlaceableTitle;
                    _selectIcon.enabled = true;
                    _selectIcon.sprite = GarageUiKit.Icon(_selectedPlaceableIsMachine ? GarageIcon.Bolt : GarageIcon.Board);
                    _selectIcon.color = GarageUiKit.Teal;
                    _selectTitle.text = title;
                    _selectSub.text = "×" + _selectedPlaceableStock + "  ·  " + (_selectedPlaceableIsMachine ? "Maschine" : "Förderband");
                    SetActionState("Platzieren", _selectedPlaceableStock > 0 && !string.IsNullOrEmpty(_selectedPlaceableId), GarageUiKit.Gold, GarageUiKit.TextOnGold);
                    break;
                }
                default:
                    SetSelectionEmpty();
                    break;
            }
        }

        private void SetSelectionEmpty()
        {
            _selectIcon.enabled = false;
            _selectTitle.text = "Nichts ausgewählt";
            _selectSub.text = "Slot anklicken · Hotbar ziehen zum Umsortieren";
            SetActionIdle();
        }

        private void SetActionIdle()
        {
            SetActionState("—", false, GarageUiKit.WellFill, GarageUiKit.TextMuted);
        }

        private void SetActionState(string label, bool interactable, Color fill, Color textColor)
        {
            if (_selectAction == null || _selectActionLabel == null) return;
            _selectActionLabel.text = label;
            _selectActionLabel.color = textColor;
            GarageUiKit.StyleButton(
                _selectAction,
                fill,
                interactable ? GarageUiKit.InventorySelectionHover : fill,
                GarageUiKit.RowPressed,
                GarageUiKit.RowDisabled);
            _selectAction.interactable = interactable;
        }

        private void InvokeSelectedAction()
        {
            switch (_selection)
            {
                case SelectionKind.Tool:
                    if (_selectedToolIndex >= 0 && toolController != null)
                    {
                        toolController.EquipTool(_selectedToolIndex);
                        RefreshAll();
                    }

                    break;
                case SelectionKind.PlaceableGarage:
                    BeginPlaceGarage();
                    break;
                case SelectionKind.PlaceableFactoryMachine:
                case SelectionKind.PlaceableFactoryBelt:
                    BeginPlaceFactory(_selectedPlaceableId, _selectedPlaceableTitle, _selectedPlaceableIsMachine);
                    break;
            }
        }

        private void BeginPlaceGarage()
        {
            if (_garageManager == null) _garageManager = GarageManager.Instance;
            if (_garageManager == null || _garageManager.PendingPlacements <= 0) return;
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

            if (_factoryPlacement == null || string.IsNullOrEmpty(catalogId)) return;

            SetOpen(false);
            bool started = isMachine
                ? _factoryPlacement.BeginPlaceMachine(catalogId, displayName)
                : _factoryPlacement.BeginPlaceBelt(catalogId, displayName);
            if (!started)
            {
                GarageToast.Show("Platzierung nicht möglich.", new Color(1f, 0.55f, 0.4f));
            }
        }

        private void TryEquipSlot(int index)
        {
            if (toolController == null) return;
            if (index < 0 || index >= toolController.UnlockedTools.Count) return;
            toolController.EquipTool(index);
            _selection = SelectionKind.Tool;
            _selectedToolIndex = index;
            RefreshAll();
        }

        private (string title, string sub) HotbarHoverText(int index)
        {
            if (toolController == null || index < 0)
            {
                return ("Hotbar", "Taste " + (index + 1));
            }

            if (toolController.UnlockedTools.Count == 0 && index == 0)
            {
                return ("Freie Hände", "Taste 1");
            }

            if (index >= toolController.UnlockedTools.Count || toolController.UnlockedTools[index] == null)
            {
                return ("Leer", "Taste " + (index + 1));
            }

            ToolDefinition tool = toolController.UnlockedTools[index];
            return (InventoryPresentation.ToolNameDe(tool), "Taste " + (index + 1));
        }

        internal void BeginHotbarDrag(int index)
        {
            _dragFromIndex = index;
            _suppressHotbarClick = true;
        }

        internal void DropOnHotbarSlot(int toIndex)
        {
            int from = _dragFromIndex;
            _dragFromIndex = -1;
            _suppressHotbarClick = true;
            if (from < 0 || toIndex < 0 || from == toIndex || toolController == null)
            {
                return;
            }

            if (toolController.SwapUnlockedTools(from, toIndex))
            {
                if (_selection == SelectionKind.Tool)
                {
                    if (_selectedToolIndex == from) _selectedToolIndex = toIndex;
                    else if (_selectedToolIndex == toIndex) _selectedToolIndex = from;
                }

                RefreshAll();
            }
        }

        internal void CancelHotbarDrag()
        {
            if (_dragFromIndex >= 0)
            {
                _suppressHotbarClick = true;
            }

            _dragFromIndex = -1;
        }

        internal void ShowHoverTooltip(string title, string sub, RectTransform anchor)
        {
            if (_tooltipRoot == null) return;
            _tooltipRoot.gameObject.SetActive(true);
            _tooltipTitle.text = title ?? string.Empty;
            _tooltipSub.text = sub ?? string.Empty;
            if (anchor != null)
            {
                Vector3 world = anchor.TransformPoint(new Vector3(0f, anchor.rect.height * 0.5f + 8f, 0f));
                _tooltipRoot.position = world;
            }
        }

        internal void HideTooltip()
        {
            if (_tooltipRoot != null && _tooltipRoot.gameObject.activeSelf)
            {
                _tooltipRoot.gameObject.SetActive(false);
            }
        }

        private void HandleToolEquipped(ToolDefinition _, int index)
        {
            if (!_isOpen) return;
            _selection = SelectionKind.Tool;
            _selectedToolIndex = index;
            RefreshAll();
        }

        private void HandleResourceChanged(string _, double __)
        {
            if (_isOpen) RefreshAll();
        }

        private void HandleMoneyChanged(double balance, double __)
        {
            if (_isOpen && _shell != null) _shell.SetBalance(balance);
        }

        private void HandlePlaceableInventoryChanged()
        {
            if (_isOpen) RefreshAll();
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
            FactoryBuildModeUI buildMode = FindFirstObjectByType<FactoryBuildModeUI>();
            if (buildMode != null && buildMode.IsOpen) return true;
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

        /// <summary>Hover relay for grid / hotbar tooltips.</summary>
        private sealed class InventoryHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private PlayerInventoryUI _owner;
            private Func<(string title, string sub)> _text;
            private RectTransform _anchor;

            public void Bind(PlayerInventoryUI owner, Func<(string title, string sub)> text, RectTransform anchor)
            {
                _owner = owner;
                _text = text;
                _anchor = anchor != null ? anchor : transform as RectTransform;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (_owner == null || _text == null) return;
                (string title, string sub) tip = _text();
                _owner.ShowHoverTooltip(tip.title, tip.sub, _anchor);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _owner?.HideTooltip();
            }
        }

        /// <summary>Drag rearrange for inventory-sheet hotbar (mirrors world hotbar).</summary>
        private sealed class InventoryHotbarDragRelay : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
        {
            private PlayerInventoryUI _owner;
            private int _index;
            private bool _dragging;
            private Vector2 _startPos;

            public void Bind(PlayerInventoryUI owner, int index)
            {
                _owner = owner;
                _index = index;
            }

            public void OnBeginDrag(PointerEventData eventData)
            {
                _dragging = false;
                _startPos = eventData.position;
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (_owner == null) return;
                if (!_dragging && (eventData.position - _startPos).sqrMagnitude > 36f)
                {
                    _dragging = true;
                    _owner.BeginHotbarDrag(_index);
                }
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (_owner == null) return;
                if (_dragging)
                {
                    _owner.CancelHotbarDrag();
                }

                _dragging = false;
            }

            public void OnDrop(PointerEventData eventData)
            {
                if (_owner == null) return;
                _owner.DropOnHotbarSlot(_index);
                _dragging = false;
            }
        }
    }
}
