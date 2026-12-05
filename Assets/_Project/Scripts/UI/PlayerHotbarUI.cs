using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI.Vehicle;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Bottom-center hotbar for unlocked tools (slots 1–9). Always visible during gameplay
    /// (hidden on title menu / while inventory is open is optional). Uses GarageUiKit chrome.
    /// Equipping still goes through <see cref="ToolController"/> (number keys / scroll).
    /// </summary>
    public sealed class PlayerHotbarUI : MonoBehaviour
    {
        public const int MaxSlots = 9;

        [SerializeField] private ToolController toolController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private PlayerInventoryUI inventoryUi;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private bool hideWhileInventoryOpen = true;
        [SerializeField] private bool hideOnTitleMenu = true;

        private RectTransform _root;
        private readonly List<HotbarSlot> _slots = new List<HotbarSlot>(MaxSlots);
        private bool _built;

        private struct HotbarSlot
        {
            public Image Background;
            public Image Icon;
            public TMP_Text KeyLabel;
            public TMP_Text NameLabel;
            public Image SelRim;
        }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveRefs();
        }

        private void Start()
        {
            ResolveRefs();
            EnsureBuilt();
            Refresh();
        }

        private void OnEnable()
        {
            ResolveRefs();
            if (toolController != null)
            {
                toolController.OnToolEquipped += HandleToolEquipped;
            }
        }

        private void OnDisable()
        {
            if (toolController != null)
            {
                toolController.OnToolEquipped -= HandleToolEquipped;
            }
        }

        private void Update()
        {
            EnsureBuilt();
            bool show = GameplayLive || !hideOnTitleMenu;
            if (hideWhileInventoryOpen && inventoryUi != null && inventoryUi.IsOpen)
            {
                show = false;
            }

            if (_root != null && _root.gameObject.activeSelf != show)
            {
                _root.gameObject.SetActive(show);
            }

            if (show)
            {
                Refresh();
            }
        }

        private void HandleToolEquipped(ToolDefinition _, int __)
        {
            Refresh();
        }

        private void ResolveRefs()
        {
            if (toolController == null) toolController = FindFirstObjectByType<ToolController>();
            if (rainforestIntro == null) rainforestIntro = FindFirstObjectByType<RainforestIntro>();
            if (inventoryUi == null) inventoryUi = FindFirstObjectByType<PlayerInventoryUI>();
            if (playerController == null) playerController = FindFirstObjectByType<FirstPersonController>();
        }

        private void EnsureBuilt()
        {
            if (_built) return;
            Build();
            _built = true;
        }

        private void Build()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null) canvas = FindFirstObjectByType<Canvas>();
            Transform host = canvas != null ? canvas.transform : transform;

            RectTransform root = GarageUiKit.Panel(host, "PlayerHotbar", GarageUiKit.PanelFill, 18f, false, false);
            _root = root;
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, 36f);
            root.sizeDelta = new Vector2(78f * MaxSlots + 28f, 92f);

            GarageUiKit.AddHorizontal(root.gameObject, 10f, 14, 14, 12, 12, TextAnchor.MiddleCenter, false, true);

            for (int i = 0; i < MaxSlots; i++)
            {
                _slots.Add(BuildSlot(root, i));
            }
        }

        private HotbarSlot BuildSlot(Transform parent, int index)
        {
            Image bg = GarageUiKit.NewRounded("Slot_" + (index + 1), parent, Color.white, 14f, true);
            Button btn = GarageUiKit.NewButton(parent, bg.name, bg);
            GarageUiKit.StyleButton(btn, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(bg.gameObject, 68f, 68f, 68f, 68f);

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Gold, 14f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.15f, 0.22f), new Vector2(0.85f, 0.88f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 6f, 4f, 2f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 18f);

            TMP_Text name = GarageUiKit.NewText(bg.transform, "Name", string.Empty, 10f, FontStyles.Bold, GarageUiKit.TextMuted, TextAlignmentOptions.Bottom);
            GarageUiKit.SetAnchoredBox(name.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 2f, 2f, 0f, 2f);
            name.rectTransform.sizeDelta = new Vector2(0f, 16f);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;

            int captured = index;
            btn.onClick.AddListener(() =>
            {
                if (toolController != null && captured < toolController.UnlockedTools.Count)
                {
                    toolController.EquipTool(captured);
                }
            });

            return new HotbarSlot
            {
                Background = bg,
                Icon = icon,
                KeyLabel = key,
                NameLabel = name,
                SelRim = rim
            };
        }

        private void Refresh()
        {
            if (!_built || toolController == null) return;

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            int active = toolController.ActiveToolIndex;

            if (tools.Count == 0)
            {
                for (int i = 0; i < MaxSlots; i++)
                {
                    _slots[i].Background.gameObject.SetActive(i == 0);
                }

                HotbarSlot empty = _slots[0];
                GarageUiKit.StyleButton(empty.Background.GetComponent<Button>(), GarageUiKit.WellFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                empty.Icon.enabled = true;
                empty.Icon.sprite = GarageUiKit.Icon(GarageIcon.Person);
                empty.Icon.color = GarageUiKit.TextSecondary;
                empty.NameLabel.text = "Haende";
                empty.NameLabel.color = GarageUiKit.TextMuted;
                empty.KeyLabel.color = GarageUiKit.Gold;
                empty.SelRim.gameObject.SetActive(true);
                return;
            }

            for (int i = 0; i < MaxSlots; i++)
            {
                HotbarSlot slot = _slots[i];
                bool has = i < tools.Count && tools[i] != null;
                slot.Background.gameObject.SetActive(has);
                if (!has) continue;

                ToolDefinition tool = tools[i];
                bool selected = i == active;
                GarageUiKit.StyleButton(
                    slot.Background.GetComponent<Button>(),
                    selected ? GarageUiKit.RowSelected : GarageUiKit.RowFill,
                    selected ? GarageUiKit.RowSelectedHover : GarageUiKit.RowHover,
                    GarageUiKit.RowPressed,
                    GarageUiKit.RowDisabled);
                slot.SelRim.gameObject.SetActive(selected);

                if (tool.Icon != null)
                {
                    slot.Icon.enabled = true;
                    slot.Icon.sprite = tool.Icon;
                    slot.Icon.color = Color.white;
                }
                else
                {
                    slot.Icon.enabled = true;
                    slot.Icon.sprite = GarageUiKit.Icon(GarageIcon.Bolt);
                    slot.Icon.color = selected ? GarageUiKit.Gold : GarageUiKit.TextSecondary;
                }

                slot.NameLabel.text = ShortName(tool.DisplayName);
                slot.NameLabel.color = selected ? GarageUiKit.TextOnGold : GarageUiKit.TextMuted;
                slot.KeyLabel.color = selected ? GarageUiKit.TextOnGold : GarageUiKit.Gold;
            }
        }

        private static string ShortName(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return string.Empty;
            return displayName.Length <= 10 ? displayName : displayName.Substring(0, 9) + "…";
        }
    }
}
