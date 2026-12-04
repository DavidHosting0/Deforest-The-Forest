using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI.Map;
using DeforestTheForest.UI.Vehicle;
using DeForest.Factory;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Player inventory modal (Tab). Shows unlocked tools (equip on click) and
    /// <see cref="GameManager"/> resource stacks. Built with GarageUiKit / GarageModalShell
    /// so it matches the vehicle GUI. Does not invent a parallel inventory backend.
    /// </summary>
    public sealed class PlayerInventoryUI : MonoBehaviour
    {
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
        private readonly List<GameObject> _toolRows = new List<GameObject>(16);
        private readonly List<GameObject> _resourceRows = new List<GameObject>(32);
        private bool _built;
        private bool _isOpen;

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
        }

        private void OnDisable()
        {
            if (toolController != null) toolController.OnToolEquipped -= HandleToolEquipped;
            if (gameManager != null) gameManager.OnResourceChanged -= HandleResourceChanged;
            if (economyManager != null) economyManager.OnMoneyChanged -= HandleMoneyChanged;
            if (_isOpen)
            {
                SetOpen(false);
            }
        }

        private void Start()
        {
            ResolveRefs();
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

            // Don't steal Tab while other full-screen GUIs own input.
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
                // UpgradeMenuUI may still listen to Tab only when allowHotkeyToggle is true (default false).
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
            _shell = GarageModalShell.Build(transform, "PlayerInventoryModal", "Inventar", "Werkzeuge & Ressourcen  ·  [Tab]", GarageIcon.Box, 120f, 70f);
            if (_shell.CloseButton != null)
            {
                _shell.CloseButton.onClick.AddListener(() => SetOpen(false));
            }

            RectTransform row = GarageUiKit.NewRect("BodyRow", _shell.Body);
            GarageUiKit.Stretch(row);
            GarageUiKit.AddHorizontal(row.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);

            _toolsContent = BuildColumn(row, "Werkzeuge", "ToolsCol", 0.42f);
            _resourcesContent = BuildColumn(row, "Ressourcen", "ResourcesCol", 0.58f);
        }

        private RectTransform BuildColumn(Transform parent, string title, string name, float flex)
        {
            RectTransform panel = GarageUiKit.Panel(parent, name, GarageUiKit.PanelFill, 22f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 10f, 22, 22, 34, 20, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 280f, -1f, -1f, -1f, flex, 1f);

            TMP_Text head = GarageUiKit.NewText(panel, "Title", title, 28f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(head.gameObject, -1f, -1f, 36f, 36f, 1f);
            GarageUiKit.NewDivider(panel);

            GarageUiKit.NewVerticalList(panel, "List", out RectTransform content);
            return content;
        }

        private void RefreshAll()
        {
            RefreshTools();
            RefreshResources();
        }

        private void RefreshTools()
        {
            GarageUiKit.ClearChildren(_toolRows);
            if (_toolsContent == null || toolController == null)
            {
                return;
            }

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            int active = toolController.ActiveToolIndex;

            if (tools.Count == 0)
            {
                AddNote(_toolsContent, _toolRows, "Keine Werkzeuge freigeschaltet. Haende sind aktiv.");
                return;
            }

            for (int i = 0; i < tools.Count; i++)
            {
                ToolDefinition tool = tools[i];
                if (tool == null) continue;
                bool selected = i == active;
                int captured = i;

                Button row = GarageUiKit.NewRow(_toolsContent, "Tool_" + i, 72f, selected);
                _toolRows.Add(row.gameObject);

                Image icon = GarageUiKit.NewImage("Icon", row.transform, tool.Icon != null ? tool.Icon : GarageUiKit.Icon(GarageIcon.Bolt), Color.white, false);
                icon.preserveAspect = true;
                GarageUiKit.SetLayout(icon.gameObject, 44f, 44f, 44f, 44f);

                RectTransform col = GarageUiKit.NewRect("Col", row.transform);
                GarageUiKit.AddVertical(col.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
                GarageUiKit.SetLayout(col.gameObject, 120f, -1f, -1f, -1f, 1f);

                TMP_Text name = GarageUiKit.NewText(col, "Name", tool.DisplayName, 22f, FontStyles.Bold, GarageUiKit.TextPrimary);
                GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 28f, 28f, 1f);
                string meta = "Taste " + (i + 1) + "  ·  " + CategoryDe(tool.Category);
                TMP_Text sub = GarageUiKit.NewText(col, "Meta", meta, 15f, FontStyles.Normal, GarageUiKit.TextSecondary);
                GarageUiKit.SetLayout(sub.gameObject, -1f, -1f, 22f, 22f, 1f);

                TMP_Text state = GarageUiKit.NewText(row.transform, "State", selected ? "Aktiv" : "Ausruesten", 16f, FontStyles.Bold, selected ? GarageUiKit.Emerald : GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
                GarageUiKit.SetLayout(state.gameObject, 110f, 110f, 66f, 66f);

                row.onClick.AddListener(() =>
                {
                    toolController.EquipTool(captured);
                    RefreshTools();
                });
            }
        }

        private void RefreshResources()
        {
            GarageUiKit.ClearChildren(_resourceRows);
            if (_resourcesContent == null || gameManager == null)
            {
                return;
            }

            // Stable order: known factory ids first, then any extra keys.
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

            int shown = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                string id = ordered[i];
                double amount = gameManager.GetResource(id);
                if (amount <= 0.0001d) continue;

                Image row = GarageUiKit.NewRounded("Res_" + id, _resourcesContent, GarageUiKit.RowFill, 14f);
                GarageUiKit.AddHorizontal(row.gameObject, 12f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
                GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 56f, 56f, 1f);
                _resourceRows.Add(row.gameObject);

                Image emblem = GarageUiKit.NewRounded("Emblem", row.transform, GarageUiKit.WellFill, 12f);
                GarageUiKit.SetLayout(emblem.gameObject, 36f, 36f, 36f, 36f);
                Image glyph = GarageUiKit.NewIcon(emblem.transform, "Icon", GarageIcon.Box, GarageUiKit.Gold, 22f);
                GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
                RectTransform grt = glyph.rectTransform;
                grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
                grt.sizeDelta = new Vector2(22f, 22f);

                RectTransform col = GarageUiKit.NewRect("Col", row.transform);
                GarageUiKit.AddVertical(col.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
                GarageUiKit.SetLayout(col.gameObject, 100f, -1f, -1f, -1f, 1f);
                TMP_Text name = GarageUiKit.NewText(col, "Name", ResourceNameDe(id), 20f, FontStyles.Bold, GarageUiKit.TextPrimary);
                GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 26f, 26f, 1f);
                TMP_Text idLabel = GarageUiKit.NewText(col, "Id", id, 13f, FontStyles.Normal, GarageUiKit.TextMuted);
                GarageUiKit.SetLayout(idLabel.gameObject, -1f, -1f, 18f, 18f, 1f);

                TMP_Text qty = GarageUiKit.NewText(row.transform, "Qty", FormatAmount(amount), 22f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
                GarageUiKit.SetLayout(qty.gameObject, 120f, 120f, 56f, 56f);
                shown++;
            }

            if (shown == 0)
            {
                AddNote(_resourcesContent, _resourceRows, "Keine Ressourcen im Inventar.");
            }
        }

        private static void AddNote(Transform parent, List<GameObject> track, string message)
        {
            TMP_Text note = GarageUiKit.NewText(parent, "Note", message, 18f, FontStyles.Normal, GarageUiKit.TextSecondary);
            note.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(note.gameObject, -1f, -1f, 48f, 48f, 1f);
            track.Add(note.gameObject);
        }

        private void HandleToolEquipped(ToolDefinition _, int __)
        {
            if (_isOpen) RefreshTools();
        }

        private void HandleResourceChanged(string _, double __)
        {
            if (_isOpen) RefreshResources();
        }

        private void HandleMoneyChanged(double balance, double __)
        {
            if (_isOpen && _shell != null) _shell.SetBalance(balance);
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

        private static string FormatAmount(double amount)
        {
            if (amount >= 1000d) return amount.ToString("N0");
            if (System.Math.Abs(amount - System.Math.Round(amount)) < 0.001d) return ((long)System.Math.Round(amount)).ToString();
            return amount.ToString("0.##");
        }

        private static string CategoryDe(ToolCategory category)
        {
            switch (category)
            {
                case ToolCategory.Axe: return "Axt";
                case ToolCategory.Saw: return "Saege";
                case ToolCategory.Debarker: return "Entrinder";
                case ToolCategory.Hands: return "Haende";
                default: return category.ToString();
            }
        }

        /// <summary>German labels for known resource ids; falls back to id.</summary>
        public static string ResourceNameDe(string resourceId)
        {
            FactoryItemType type = FactoryItemIds.FromResourceId(resourceId);
            switch (type)
            {
                case FactoryItemType.RawLog: return "Rohholz";
                case FactoryItemType.DebarkedLog: return "Entrindetes Holz";
                case FactoryItemType.Firewood: return "Brennholz";
                case FactoryItemType.Planks: return "Bretter";
                case FactoryItemType.Paper: return "Papier";
                case FactoryItemType.Furniture: return "Moebel";
                case FactoryItemType.BioFuel: return "Biokraftstoff";
                case FactoryItemType.WoodChips: return "Hackschnitzel";
                case FactoryItemType.Stone: return "Stein";
                case FactoryItemType.ResinSap: return "Harz";
                case FactoryItemType.PeatBiomass: return "Torf-Biomasse";
                case FactoryItemType.BranchesBark: return "Aeste & Rinde";
                case FactoryItemType.CharcoalWood: return "Holzkohle";
                case FactoryItemType.MushroomsMoss: return "Pilze & Moos";
                case FactoryItemType.WoodPellets: return "Holzpellets";
                case FactoryItemType.Chipboard: return "Spanplatte";
                case FactoryItemType.DieselFuel: return "Diesel";
                default:
                    return string.IsNullOrEmpty(resourceId) ? "Unbekannt" : resourceId;
            }
        }
    }
}
