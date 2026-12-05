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
    /// Player inventory modal (Tab). Unlocked tools (equip on click / slots 1–9),
    /// placeable buildings/factory stock, and <see cref="GameManager"/> resource stacks.
    /// GarageUiKit / GarageModalShell chrome. Replaces the removed B build menu for placement.
    /// </summary>
    public sealed class PlayerInventoryUI : MonoBehaviour
    {
        private const int HotbarSlots = PlayerHotbarUI.MaxSlots;

        [SerializeField] private ToolController toolController;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private bool closeOnEscape = true;

        private GarageModalShell _shell;
        private RectTransform _toolsContent;
        private RectTransform _resourcesContent;
        private RectTransform _hotbarStrip;
        private TMP_Text _toolsCaption;
        private TMP_Text _resourcesCaption;
        private readonly List<GameObject> _toolRows = new List<GameObject>(16);
        private readonly List<GameObject> _resourceRows = new List<GameObject>(32);
        private readonly List<InventoryHotbarSlot> _stripSlots = new List<InventoryHotbarSlot>(HotbarSlots);
        private GarageManager _garageManager;
        private FactoryManager _factoryManager;
        private FactoryPlacementController _factoryPlacement;
        private bool _built;
        private bool _isOpen;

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
                "Werkzeuge 1–9  ·  Gebaeude/Fabrik platzieren  ·  Ressourcen  ·  [Tab]",
                GarageIcon.Box,
                100f,
                56f);
            if (_shell.CloseButton != null)
            {
                _shell.CloseButton.onClick.AddListener(() => SetOpen(false));
            }

            RectTransform body = GarageUiKit.NewRect("BodyStack", _shell.Body);
            GarageUiKit.Stretch(body);
            GarageUiKit.AddVertical(body.gameObject, 14f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, false);

            RectTransform columns = GarageUiKit.NewRect("BodyRow", body);
            GarageUiKit.AddHorizontal(columns.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);
            GarageUiKit.SetLayout(columns.gameObject, -1f, -1f, 280f, -1f, 1f, 1f);

            _toolsContent = BuildToolColumn(columns);
            _resourcesContent = BuildResourceColumn(columns);

            BuildHotbarStrip(body);
        }

        private RectTransform BuildToolColumn(Transform parent)
        {
            RectTransform panel = GarageUiKit.Panel(parent, "ToolsCol", GarageUiKit.PanelFill, 22f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 10f, 22, 22, 28, 20, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 340f, -1f, -1f, -1f, 0.44f, 1f);

            _toolsCaption = GarageUiKit.NewText(panel, "Caption", "WERKZEUGE", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal);
            _toolsCaption.characterSpacing = 2.2f;
            GarageUiKit.SetLayout(_toolsCaption.gameObject, -1f, -1f, 22f, 22f, 1f);

            TMP_Text head = GarageUiKit.NewText(panel, "Title", "Hotbar-Slots", 26f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(head.gameObject, -1f, -1f, 34f, 34f, 1f);
            GarageUiKit.NewDivider(panel);

            GarageUiKit.NewVerticalList(panel, "List", out RectTransform content);
            return content;
        }

        private RectTransform BuildResourceColumn(Transform parent)
        {
            RectTransform panel = GarageUiKit.Panel(parent, "ResourcesCol", GarageUiKit.PanelFill, 22f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 10f, 22, 22, 28, 20, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 380f, -1f, -1f, -1f, 0.56f, 1f);

            _resourcesCaption = GarageUiKit.NewText(panel, "Caption", "RESSOURCEN", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal);
            _resourcesCaption.characterSpacing = 2.2f;
            GarageUiKit.SetLayout(_resourcesCaption.gameObject, -1f, -1f, 22f, 22f, 1f);

            TMP_Text head = GarageUiKit.NewText(panel, "Title", "Lager & Platzieren", 26f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(head.gameObject, -1f, -1f, 34f, 34f, 1f);
            GarageUiKit.NewDivider(panel);

            GarageUiKit.NewVerticalList(panel, "List", out RectTransform content);
            _resourcesContent = content;
            return content;
        }

        private void BuildHotbarStrip(Transform parent)
        {
            RectTransform stripPanel = GarageUiKit.Panel(parent, "HotbarStrip", GarageUiKit.PanelFill, 18f, false, true);
            GarageUiKit.AddVertical(stripPanel.gameObject, 8f, 16, 16, 14, 14, TextAnchor.MiddleCenter, true, false);
            GarageUiKit.SetLayout(stripPanel.gameObject, -1f, -1f, 118f, 118f, 1f);

            TMP_Text caption = GarageUiKit.NewText(stripPanel, "Caption", "AKTIVE HOTBAR  ·  Tasten 1–9", 14f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal, TextAlignmentOptions.Center);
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

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Gold, 14f);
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

        private void RefreshAll()
        {
            RefreshTools();
            RefreshResources();
            RefreshHotbarStrip();
        }

        private void RefreshTools()
        {
            GarageUiKit.ClearChildren(_toolRows);
            if (_toolsContent == null)
            {
                return;
            }

            IReadOnlyList<ToolDefinition> tools = toolController != null
                ? toolController.UnlockedTools
                : System.Array.Empty<ToolDefinition>();
            int active = toolController != null ? toolController.ActiveToolIndex : -1;

            if (_toolsCaption != null)
            {
                _toolsCaption.text = tools.Count > 0
                    ? "WERKZEUGE  ·  " + tools.Count + " / " + HotbarSlots
                    : "WERKZEUGE  ·  FREIE HAENDE";
            }

            if (tools.Count == 0)
            {
                // Bare-hands start: still present a selectable slot so the list is never an empty panel.
                AddToolRow(_toolsContent, null, 0, selected: true, equipIndex: -1);
                return;
            }

            int count = Mathf.Min(tools.Count, HotbarSlots);
            for (int i = 0; i < count; i++)
            {
                ToolDefinition tool = tools[i];
                if (tool == null) continue;
                AddToolRow(_toolsContent, tool, i, i == active, i);
            }
        }

        private void AddToolRow(Transform parent, ToolDefinition tool, int slotIndex, bool selected, int equipIndex)
        {
            Button row = GarageUiKit.NewRow(parent, "Tool_" + slotIndex, 84f, selected);
            _toolRows.Add(row.gameObject);

            GarageUiKit.NewSlotKeyBadge(row.transform, slotIndex + 1, 30f);

            Image emblem = GarageUiKit.NewRounded("Emblem", row.transform, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(emblem.gameObject, 52f, 52f, 52f, 52f);
            GarageUiKit.AddRim(emblem.transform, selected ? GarageUiKit.Gold : GarageUiKit.PanelRim, 14f);

            Image icon = GarageUiKit.NewImage(
                "Icon",
                emblem.transform,
                InventoryPresentation.ToolIcon(tool),
                InventoryPresentation.ToolIconTint(tool, selected),
                false);
            icon.preserveAspect = true;
            GarageUiKit.SetLayout(icon.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.16f, 0.16f), new Vector2(0.84f, 0.84f));

            RectTransform col = GarageUiKit.NewRect("Col", row.transform);
            GarageUiKit.AddVertical(col.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(col.gameObject, 160f, -1f, -1f, -1f, 1f);

            string display = InventoryPresentation.ToolNameDe(tool);
            TMP_Text name = GarageUiKit.NewText(col, "Name", display, 22f, FontStyles.Bold, GarageUiKit.TextPrimary);
            name.overflowMode = TextOverflowModes.Overflow;
            name.textWrappingMode = TextWrappingModes.NoWrap;
            GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 28f, 28f, 1f);

            string meta = "Taste " + (slotIndex + 1) + "  ·  " + InventoryPresentation.CategoryNameDe(tool != null ? tool.Category : ToolCategory.Hands);
            TMP_Text sub = GarageUiKit.NewText(col, "Meta", meta, 15f, FontStyles.Normal, GarageUiKit.TextSecondary);
            sub.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(sub.gameObject, -1f, -1f, 22f, 22f, 1f);

            Image stateChip = GarageUiKit.NewRounded("StateChip", row.transform, selected ? GarageUiKit.ChipGreen : GarageUiKit.ChipDim, 12f);
            GarageUiKit.AddHorizontal(stateChip.gameObject, 0f, 12, 12, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(stateChip.gameObject, 108f, 108f, 36f, 36f);
            TMP_Text state = GarageUiKit.NewText(
                stateChip.transform,
                "State",
                selected ? "Aktiv" : "Ausruesten",
                15f,
                FontStyles.Bold,
                selected ? GarageUiKit.ChipGreenText : GarageUiKit.ChipDimText,
                TextAlignmentOptions.Center);
            state.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(state.gameObject, 84f, -1f, 36f, 36f, 1f);

            if (equipIndex >= 0)
            {
                int captured = equipIndex;
                row.onClick.AddListener(() =>
                {
                    if (toolController != null)
                    {
                        toolController.EquipTool(captured);
                    }

                    RefreshTools();
                    RefreshHotbarStrip();
                });
            }
        }

        private void RefreshResources()
        {
            GarageUiKit.ClearChildren(_resourceRows);
            if (_resourcesContent == null)
            {
                return;
            }

            int placeables = 0;
            placeables += AddGaragePlaceableRows();
            placeables += AddFactoryPlaceableRows();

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
                    AddResourceSlot(id, amount);
                    shown++;
                }
            }

            if (_resourcesCaption != null)
            {
                if (placeables > 0 || shown > 0)
                {
                    _resourcesCaption.text = "LAGER  ·  " + placeables + " platzierbar  ·  " + shown + " Ressourcen";
                }
                else
                {
                    _resourcesCaption.text = "LAGER";
                }
            }

            if (placeables == 0 && shown == 0)
            {
                AddEmptyResourceNote();
            }
        }

        private int AddGaragePlaceableRows()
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
            AddPlaceableRow(
                "Garage",
                "Werkstatt  ·  Inventar ×" + pending,
                GarageIcon.Target,
                GarageUiKit.Gold,
                pending,
                BeginPlaceGarage);
            return 1;
        }

        private int AddFactoryPlaceableRows()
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
                    AddPlaceableRow(
                        title,
                        "Maschine  ·  Inventar ×" + stock,
                        GarageIcon.Bolt,
                        GarageUiKit.Teal,
                        stock,
                        () => BeginPlaceFactory(id, title, isMachine: true));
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
                    AddPlaceableRow(
                        title,
                        "Foerderband  ·  Inventar ×" + stock,
                        GarageIcon.Board,
                        GarageUiKit.Teal,
                        stock,
                        () => BeginPlaceFactory(id, title, isMachine: false));
                    listed++;
                }
            }

            return listed;
        }

        private void AddPlaceableRow(string title, string meta, GarageIcon icon, Color iconColor, int stock, System.Action onPlace)
        {
            Image row = GarageUiKit.NewRounded("Placeable_" + title, _resourcesContent, GarageUiKit.RowFill, 16f);
            GarageUiKit.AddHorizontal(row.gameObject, 14f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 84f, 84f, 1f);
            GarageUiKit.AddRim(row.transform, GarageUiKit.Gold, 16f);
            _resourceRows.Add(row.gameObject);

            Image emblem = GarageUiKit.NewRounded("Emblem", row.transform, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(emblem.gameObject, 48f, 48f, 48f, 48f);
            Image glyph = GarageUiKit.NewIcon(emblem.transform, "Icon", icon, iconColor, 30f);
            GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
            RectTransform grt = glyph.rectTransform;
            grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
            grt.sizeDelta = new Vector2(30f, 30f);

            RectTransform col = GarageUiKit.NewRect("Col", row.transform);
            GarageUiKit.AddVertical(col.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(col.gameObject, 120f, -1f, -1f, -1f, 1f);

            TMP_Text name = GarageUiKit.NewText(col, "Name", title, 20f, FontStyles.Bold, GarageUiKit.TextPrimary);
            name.overflowMode = TextOverflowModes.Ellipsis;
            name.textWrappingMode = TextWrappingModes.NoWrap;
            GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 26f, 26f, 1f);

            TMP_Text metaLabel = GarageUiKit.NewText(col, "Meta", meta, 13f, FontStyles.Normal, GarageUiKit.TextMuted);
            metaLabel.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(metaLabel.gameObject, -1f, -1f, 20f, 20f, 1f);

            GarageUiKit.NewQuantityBadge(row.transform, "× " + stock, 72f, 40f);

            Image placeChip = GarageUiKit.NewRounded("PlaceChip", row.transform, GarageUiKit.ChipGreen, 12f);
            GarageUiKit.AddHorizontal(placeChip.gameObject, 0f, 10, 10, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(placeChip.gameObject, 118f, 118f, 40f, 40f);
            Button placeBtn = GarageUiKit.NewButton(row.transform, placeChip.name, placeChip);
            GarageUiKit.StyleButton(placeBtn, GarageUiKit.ChipGreen, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            TMP_Text placeLabel = GarageUiKit.NewText(
                placeChip.transform,
                "Label",
                "Platzieren",
                15f,
                FontStyles.Bold,
                GarageUiKit.ChipGreenText,
                TextAlignmentOptions.Center);
            placeLabel.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(placeLabel.gameObject, 98f, -1f, 40f, 40f, 1f);
            placeBtn.onClick.AddListener(() => onPlace?.Invoke());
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

            if (_factoryPlacement == null)
            {
                return;
            }

            SetOpen(false);
            bool started = isMachine
                ? _factoryPlacement.BeginPlaceMachine(catalogId, displayName)
                : _factoryPlacement.BeginPlaceBelt(catalogId, displayName);
            if (!started)
            {
                GarageToast.Show("Platzierung nicht moeglich.", new Color(1f, 0.55f, 0.4f));
            }
        }

        private void AddResourceSlot(string id, double amount)
        {
            Image row = GarageUiKit.NewRounded("Res_" + id, _resourcesContent, GarageUiKit.RowFill, 16f);
            GarageUiKit.AddHorizontal(row.gameObject, 14f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 72f, 72f, 1f);
            GarageUiKit.AddRim(row.transform, GarageUiKit.PanelRim, 16f);
            _resourceRows.Add(row.gameObject);

            Image emblem = GarageUiKit.NewRounded("Emblem", row.transform, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(emblem.gameObject, 48f, 48f, 48f, 48f);
            Image glyph = GarageUiKit.NewIcon(
                emblem.transform,
                "Icon",
                InventoryPresentation.ResourceIconKind(id),
                InventoryPresentation.ResourceIconColor(id),
                30f);
            GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
            RectTransform grt = glyph.rectTransform;
            grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
            grt.sizeDelta = new Vector2(30f, 30f);

            RectTransform col = GarageUiKit.NewRect("Col", row.transform);
            GarageUiKit.AddVertical(col.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(col.gameObject, 140f, -1f, -1f, -1f, 1f);

            TMP_Text name = GarageUiKit.NewText(
                col,
                "Name",
                InventoryPresentation.ResourceNameDe(id),
                20f,
                FontStyles.Bold,
                GarageUiKit.TextPrimary);
            name.overflowMode = TextOverflowModes.Ellipsis;
            name.textWrappingMode = TextWrappingModes.NoWrap;
            GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 26f, 26f, 1f);

            TMP_Text idLabel = GarageUiKit.NewText(col, "Kind", "Stapel", 13f, FontStyles.Normal, GarageUiKit.TextMuted);
            idLabel.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(idLabel.gameObject, -1f, -1f, 18f, 18f, 1f);

            GarageUiKit.NewQuantityBadge(row.transform, "× " + InventoryPresentation.FormatAmount(amount), 88f, 44f);
        }

        private void AddEmptyResourceNote()
        {
            Image cell = GarageUiKit.NewRounded("EmptyNote", _resourcesContent, GarageUiKit.WellFill, 16f);
            GarageUiKit.AddHorizontal(cell.gameObject, 14f, 18, 18, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(cell.gameObject, -1f, -1f, 72f, 72f, 1f);
            _resourceRows.Add(cell.gameObject);

            Image glyph = GarageUiKit.NewIcon(cell.transform, "Icon", GarageIcon.Box, GarageUiKit.TextMuted, 32f);
            GarageUiKit.SetLayout(glyph.gameObject, 32f, 32f, 32f, 32f);

            TMP_Text note = GarageUiKit.NewText(
                cell.transform,
                "Note",
                "Kein Lagerinhalt — kaufe eine Garage im Tool Shop oder sammele Material.",
                17f,
                FontStyles.Normal,
                GarageUiKit.TextSecondary);
            note.textWrappingMode = TextWrappingModes.Normal;
            note.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetLayout(note.gameObject, -1f, -1f, 56f, 56f, 1f);
        }

        private void RefreshHotbarStrip()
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

                    GarageUiKit.StyleButton(slot.Button, GarageUiKit.RowSelected, GarageUiKit.RowSelectedHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                    slot.SelRim.gameObject.SetActive(true);
                    slot.Icon.enabled = true;
                    slot.Icon.sprite = GarageUiKit.Icon(GarageIcon.Person);
                    slot.Icon.color = GarageUiKit.Gold;
                    slot.KeyLabel.color = GarageUiKit.TextOnGold;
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
                GarageUiKit.StyleButton(
                    slot.Button,
                    selected ? GarageUiKit.RowSelected : GarageUiKit.RowFill,
                    selected ? GarageUiKit.RowSelectedHover : GarageUiKit.RowHover,
                    GarageUiKit.RowPressed,
                    GarageUiKit.RowDisabled);
                slot.SelRim.gameObject.SetActive(selected);
                slot.Icon.enabled = true;
                slot.Icon.sprite = InventoryPresentation.ToolIcon(tool);
                slot.Icon.color = InventoryPresentation.ToolIconTint(tool, selected);
                slot.KeyLabel.color = selected ? GarageUiKit.TextOnGold : GarageUiKit.Gold;
            }
        }

        private void TryEquipSlot(int index)
        {
            if (toolController == null) return;
            if (index < 0 || index >= toolController.UnlockedTools.Count) return;
            toolController.EquipTool(index);
            RefreshTools();
            RefreshHotbarStrip();
        }

        private void HandleToolEquipped(ToolDefinition _, int __)
        {
            if (_isOpen)
            {
                RefreshTools();
                RefreshHotbarStrip();
            }
        }

        private void HandleResourceChanged(string _, double __)
        {
            if (_isOpen) RefreshResources();
        }

        private void HandleMoneyChanged(double balance, double __)
        {
            if (_isOpen && _shell != null) _shell.SetBalance(balance);
        }

        private void HandlePlaceableInventoryChanged()
        {
            if (_isOpen) RefreshResources();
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
