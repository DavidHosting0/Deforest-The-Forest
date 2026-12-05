using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI.Vehicle;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// True bottom-center hotbar for unlocked tools (slots 1–9). Drag slots to rearrange;
    /// equip via click / ToolController keys 1–9 / scroll. Neon emerald rim on the active slot.
    /// Hidden while inventory open, title screen, or boarded (vehicle dash owns BR).
    /// </summary>
    public sealed class PlayerHotbarUI : MonoBehaviour
    {
        public const int MaxSlots = 9;

        [SerializeField] private ToolController toolController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private PlayerInventoryUI inventoryUi;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private bool hideWhileInventoryOpen = true;
        [SerializeField] private bool hideWhileBoarded = true;
        [SerializeField] private bool hideOnTitleMenu = true;

        private RectTransform _root;
        private Canvas _overlayCanvas;
        private readonly List<HotbarSlot> _slots = new List<HotbarSlot>(MaxSlots);
        private bool _built;
        private int _lastToolCount = -1;
        private int _lastActive = -2;
        private int _dragFromIndex = -1;
        private bool _suppressClick;

        private struct HotbarSlot
        {
            public Image Background;
            public Image Icon;
            public TMP_Text KeyLabel;
            public TMP_Text NameLabel;
            public Image SelRim;
            public Button Button;
            public int Index;
        }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private static bool IsBoarded =>
            VehicleAgent.ActiveDriver != null && VehicleAgent.ActiveDriver.IsBoarded;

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

            if (hideWhileBoarded && IsBoarded)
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
            // Truly bottom-center; stamina sits above this strip (see UiThemeApplier / VerticalSliceBuilder).
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, 18f);
            root.sizeDelta = new Vector2(78f * MaxSlots + 28f, 96f);

            GarageUiKit.AddHorizontal(root.gameObject, 8f, 12, 12, 10, 10, TextAnchor.MiddleCenter, false, true);

            for (int i = 0; i < MaxSlots; i++)
            {
                _slots.Add(BuildSlot(root, i));
            }
        }

        private HotbarSlot BuildSlot(Transform parent, int index)
        {
            Image bg = GarageUiKit.NewRounded("Slot_" + (index + 1), parent, Color.white, 12f, true);
            Button btn = GarageUiKit.NewButton(parent, bg.name, bg);
            GarageUiKit.StyleButton(btn, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(bg.gameObject, 70f, 70f, 70f, 70f);

            // Neon emerald selection rim (inventory / HUD live accent).
            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Emerald, 12f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.28f), new Vector2(0.82f, 0.90f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            key.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 5f, 4f, 2f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 16f);

            TMP_Text name = GarageUiKit.NewText(bg.transform, "Name", string.Empty, 10f, FontStyles.Bold, GarageUiKit.TextMuted, TextAlignmentOptions.Bottom);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Overflow;
            GarageUiKit.SetAnchoredBox(name.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 2f, 2f, 0f, 2f);
            name.rectTransform.sizeDelta = new Vector2(0f, 16f);

            int captured = index;
            btn.onClick.AddListener(() =>
            {
                if (_suppressClick || _dragFromIndex >= 0)
                {
                    _suppressClick = false;
                    return;
                }

                if (toolController != null && captured < toolController.UnlockedTools.Count)
                {
                    toolController.EquipTool(captured);
                }
            });

            HotbarDragRelay relay = bg.gameObject.GetComponent<HotbarDragRelay>()
                ?? bg.gameObject.AddComponent<HotbarDragRelay>();
            relay.Bind(this, captured);

            return new HotbarSlot
            {
                Background = bg,
                Icon = icon,
                KeyLabel = key,
                NameLabel = name,
                SelRim = rim,
                Button = btn,
                Index = index
            };
        }

        internal void BeginSlotDrag(int index)
        {
            _dragFromIndex = index;
            _suppressClick = true;
        }

        internal void DropOnSlot(int toIndex)
        {
            int from = _dragFromIndex;
            _dragFromIndex = -1;
            _suppressClick = true;
            if (from < 0 || toIndex < 0 || from == toIndex || toolController == null)
            {
                return;
            }

            if (toolController.SwapUnlockedTools(from, toIndex))
            {
                Refresh(force: true);
            }
        }

        internal void CancelSlotDrag()
        {
            if (_dragFromIndex >= 0)
            {
                _suppressClick = true;
            }

            _dragFromIndex = -1;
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
                empty.Icon.color = GarageUiKit.Emerald;
                empty.NameLabel.text = "Hände";
                empty.NameLabel.color = GarageUiKit.TextMuted;
                empty.KeyLabel.color = GarageUiKit.Gold;
                empty.SelRim.color = GarageUiKit.Emerald;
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
                Color selectedFill = new Color(
                    GarageUiKit.Emerald.r * 0.22f,
                    GarageUiKit.Emerald.g * 0.22f,
                    GarageUiKit.Emerald.b * 0.22f,
                    0.95f);
                GarageUiKit.StyleButton(
                    slot.Button,
                    selected ? selectedFill : GarageUiKit.RowFill,
                    selected ? GarageUiKit.RowSelectedHover : GarageUiKit.RowHover,
                    GarageUiKit.RowPressed,
                    GarageUiKit.RowDisabled);
                slot.SelRim.color = GarageUiKit.Emerald;
                slot.SelRim.gameObject.SetActive(selected);

                slot.Icon.enabled = true;
                slot.Icon.sprite = InventoryPresentation.ToolIcon(tool);
                slot.Icon.color = InventoryPresentation.ToolIconTint(tool, selected);

                slot.NameLabel.text = InventoryPresentation.ToolShortNameDe(tool);
                slot.NameLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.TextMuted;
                slot.KeyLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.Gold;
            }
        }

        /// <summary>EventSystem drag relay so slots can rearrange without stealing click-to-equip.</summary>
        private sealed class HotbarDragRelay : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
        {
            private PlayerHotbarUI _owner;
            private int _index;
            private bool _dragging;
            private Vector2 _startPos;

            public void Bind(PlayerHotbarUI owner, int index)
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
                    _owner.BeginSlotDrag(_index);
                }
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (_owner == null) return;
                if (_dragging)
                {
                    // Drop may have already handled swap; clear residual drag state.
                    _owner.CancelSlotDrag();
                }

                _dragging = false;
            }

            public void OnDrop(PointerEventData eventData)
            {
                if (_owner == null) return;
                _owner.DropOnSlot(_index);
                _dragging = false;
            }
        }
    }
}
