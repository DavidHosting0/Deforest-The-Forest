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
    /// True bottom-center hotbar for unlocked tools (slots 1–9). Always shows nine
    /// Minecraft-like square frames (empty wells included). Drag slots to rearrange;
    /// equip via click / ToolController keys 1–9 / scroll. Neon emerald rim on the active slot.
    /// Hidden while inventory open, title screen, or boarded (vehicle dash owns BR).
    /// </summary>
    public sealed class PlayerHotbarUI : MonoBehaviour
    {
        public const int MaxSlots = 9;
        private const float SlotSize = 70f;
        private const float SlotGap = 8f;
        // Lift above bottom debug / ControlsHint strip; stamina stays higher (~y 128).
        private const float BottomOffset = 56f;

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
            public Image FrameRim;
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

            RectTransform root = GarageUiKit.Panel(canvasGo.transform, "PlayerHotbar", GarageUiKit.PanelFill, 16f, false, false);
            _root = root;
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, BottomOffset);
            float innerW = SlotSize * MaxSlots + SlotGap * (MaxSlots - 1);
            root.sizeDelta = new Vector2(innerW + 24f, SlotSize + 24f);

            GarageUiKit.AddHorizontal(root.gameObject, SlotGap, 12, 12, 12, 12, TextAnchor.MiddleCenter, false, false);

            for (int i = 0; i < MaxSlots; i++)
            {
                _slots.Add(BuildSlot(root, i));
            }
        }

        private HotbarSlot BuildSlot(Transform parent, int index)
        {
            Image bg = GarageUiKit.NewRounded("Slot_" + (index + 1), parent, Color.white, 12f, true);
            Button btn = GarageUiKit.NewButton(parent, bg.name, bg);
            GarageUiKit.StyleButton(btn, EmptySlotFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(bg.gameObject, SlotSize, SlotSize, SlotSize, SlotSize, 0f, 0f);

            // Always-visible Minecraft-like slot frame (empty slots keep this rim).
            Image frame = GarageUiKit.AddRim(bg.transform, GarageUiKit.PanelRim, 12f);
            frame.name = "FrameRim";
            frame.gameObject.SetActive(true);

            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.InventorySelectionRim, 12f);
            rim.name = "SelRim";
            rim.gameObject.SetActive(false);

            Image icon = GarageUiKit.NewImage("Icon", bg.transform, null, Color.white, false);
            icon.preserveAspect = true;
            icon.enabled = false;
            GarageUiKit.SetAnchoredBox(icon.rectTransform, new Vector2(0.18f, 0.26f), new Vector2(0.82f, 0.88f));

            TMP_Text key = GarageUiKit.NewText(bg.transform, "Key", (index + 1).ToString(), 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.TopLeft);
            key.overflowMode = TextOverflowModes.Overflow;
            key.raycastTarget = false;
            GarageUiKit.SetLayout(key.gameObject).ignoreLayout = true;
            GarageUiKit.SetAnchoredBox(key.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), 5f, 4f, 2f, 0f);
            key.rectTransform.sizeDelta = new Vector2(0f, 16f);

            TMP_Text name = GarageUiKit.NewText(bg.transform, "Name", string.Empty, 10f, FontStyles.Bold, GarageUiKit.TextMuted, TextAlignmentOptions.Bottom);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Overflow;
            name.raycastTarget = false;
            GarageUiKit.SetLayout(name.gameObject).ignoreLayout = true;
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
                FrameRim = frame,
                SelRim = rim,
                Button = btn,
                Index = index
            };
        }

        private static readonly Color EmptySlotFill = new Color(0.055f, 0.090f, 0.072f, 1f);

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

            for (int i = 0; i < MaxSlots; i++)
            {
                HotbarSlot slot = _slots[i];
                // Always keep all 9 square frames visible (Minecraft-style empty wells).
                slot.Background.gameObject.SetActive(true);
                if (slot.FrameRim != null)
                {
                    slot.FrameRim.gameObject.SetActive(true);
                }

                bool bareHandsOnly = tools.Count == 0 && i == 0;
                bool has = bareHandsOnly || (i < tools.Count && tools[i] != null);
                if (!has)
                {
                    ApplyEmpty(slot);
                    continue;
                }

                if (bareHandsOnly)
                {
                    ApplyFilled(
                        slot,
                        GarageUiKit.Icon(GarageIcon.Person),
                        GarageUiKit.Emerald,
                        "Hände",
                        selected: true);
                    continue;
                }

                ToolDefinition tool = tools[i];
                bool selected = i == active;
                ApplyFilled(
                    slot,
                    InventoryPresentation.ToolIcon(tool),
                    InventoryPresentation.ToolIconTint(tool, selected),
                    InventoryPresentation.ToolShortNameDe(tool),
                    selected);
            }
        }

        private static void ApplyEmpty(HotbarSlot slot)
        {
            GarageUiKit.StyleButton(slot.Button, EmptySlotFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            if (slot.FrameRim != null)
            {
                slot.FrameRim.color = GarageUiKit.PanelRim;
            }

            if (slot.SelRim != null)
            {
                slot.SelRim.gameObject.SetActive(false);
            }

            slot.Icon.enabled = false;
            slot.NameLabel.text = string.Empty;
            slot.KeyLabel.color = GarageUiKit.TextSecondary;
        }

        private static void ApplyFilled(HotbarSlot slot, Sprite icon, Color iconTint, string shortName, bool selected)
        {
            Color selectedFill = new Color(
                GarageUiKit.Emerald.r * 0.22f,
                GarageUiKit.Emerald.g * 0.22f,
                GarageUiKit.Emerald.b * 0.22f,
                0.95f);
            GarageUiKit.StyleButton(
                slot.Button,
                selected ? selectedFill : GarageUiKit.WellFill,
                selected ? GarageUiKit.InventorySelectionHover : GarageUiKit.RowHover,
                GarageUiKit.RowPressed,
                GarageUiKit.RowDisabled);

            if (slot.FrameRim != null)
            {
                slot.FrameRim.color = selected ? GarageUiKit.InventorySelectionRim : GarageUiKit.PanelRim;
            }

            if (slot.SelRim != null)
            {
                slot.SelRim.color = GarageUiKit.InventorySelectionRim;
                slot.SelRim.gameObject.SetActive(selected);
            }

            slot.Icon.enabled = true;
            slot.Icon.sprite = icon;
            slot.Icon.color = iconTint;
            slot.NameLabel.text = shortName ?? string.Empty;
            slot.NameLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.TextMuted;
            slot.KeyLabel.color = selected ? GarageUiKit.Emerald : GarageUiKit.Gold;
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
