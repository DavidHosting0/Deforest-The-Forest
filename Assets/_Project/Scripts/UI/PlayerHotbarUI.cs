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
    /// Bottom-center hotbar for unlocked tools (slots 1–9). Slot order matches
    /// <see cref="PlayerInventoryUI"/> / <see cref="ToolController.UnlockedTools"/>.
    /// Equipping still goes through <see cref="ToolController"/> (number keys / scroll / click).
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
        private Canvas _overlayCanvas;
        private readonly List<HotbarSlot> _slots = new List<HotbarSlot>(MaxSlots);
        private bool _built;
        private int _lastToolCount = -1;
        private int _lastActive = -2;

        private struct HotbarSlot
        {
            public Image Background;
            public Image Icon;
            public TMP_Text KeyLabel;
            public TMP_Text NameLabel;
            public Image SelRim;
            public Button Button;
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
            Refresh(force: true);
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

        private void OnDestroy()
        {
            if (_overlayCanvas != null)
            {
                Destroy(_overlayCanvas.gameObject);
                _overlayCanvas = null;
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
                Refresh(force: false);
            }
        }

        private void HandleToolEquipped(ToolDefinition _, int __)
        {
            Refresh(force: true);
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
            // Own overlay canvas so the hotbar stays readable above HUD chrome.
            GameObject canvasGo = new GameObject("PlayerHotbarCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(null, false);
            _overlayCanvas = canvasGo.GetComponent<Canvas>();
            _overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _overlayCanvas.sortingOrder = 30;
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            RectTransform root = GarageUiKit.Panel(canvasGo.transform, "PlayerHotbar", GarageUiKit.PanelFill, 18f, false, false);
            _root = root;
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, 28f);
            root.sizeDelta = new Vector2(86f * MaxSlots + 36f, 108f);

            GarageUiKit.AddHorizontal(root.gameObject, 10f, 16, 16, 14, 14, TextAnchor.MiddleCenter, false, true);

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
            GarageUiKit.SetLayout(bg.gameObject, 76f, 76f, 76f, 76f);

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Gold, 14f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.28f), new Vector2(0.82f, 0.90f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 14f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            key.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 6f, 4f, 3f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 18f);

            TMP_Text name = GarageUiKit.NewText(bg.transform, "Name", string.Empty, 11f, FontStyles.Bold, GarageUiKit.TextMuted, TextAlignmentOptions.Bottom);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetAnchoredBox(name.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 3f, 3f, 0f, 3f);
            name.rectTransform.sizeDelta = new Vector2(0f, 18f);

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
                SelRim = rim,
                Button = btn
            };
        }

        private void Refresh(bool force)
        {
            if (!_built || toolController == null) return;

            IReadOnlyList<ToolDefinition> tools = toolController.UnlockedTools;
            int active = toolController.ActiveToolIndex;
            if (!force && tools.Count == _lastToolCount && active == _lastActive)
            {
                return;
            }

            _lastToolCount = tools.Count;
            _lastActive = active;

            if (tools.Count == 0)
            {
                for (int i = 0; i < MaxSlots; i++)
                {
                    _slots[i].Background.gameObject.SetActive(i == 0);
                }

                HotbarSlot empty = _slots[0];
                GarageUiKit.StyleButton(empty.Button, GarageUiKit.WellFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                empty.Icon.enabled = true;
                empty.Icon.sprite = GarageUiKit.Icon(GarageIcon.Person);
                empty.Icon.color = GarageUiKit.Gold;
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
                    slot.Button,
                    selected ? GarageUiKit.RowSelected : GarageUiKit.RowFill,
                    selected ? GarageUiKit.RowSelectedHover : GarageUiKit.RowHover,
                    GarageUiKit.RowPressed,
                    GarageUiKit.RowDisabled);
                slot.SelRim.gameObject.SetActive(selected);

                slot.Icon.enabled = true;
                slot.Icon.sprite = InventoryPresentation.ToolIcon(tool);
                slot.Icon.color = InventoryPresentation.ToolIconTint(tool, selected);

                slot.NameLabel.text = InventoryPresentation.ToolShortNameDe(tool);
                slot.NameLabel.color = selected ? GarageUiKit.TextOnGold : GarageUiKit.TextMuted;
                slot.KeyLabel.color = selected ? GarageUiKit.TextOnGold : GarageUiKit.Gold;
            }
        }
    }
}
