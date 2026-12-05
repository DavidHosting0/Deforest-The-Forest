using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Vehicle;

namespace DeForest.Factory
{
    /// <summary>
    /// Baumodus (Taste B): dock with category chips, card grid, detail column + buy-on-place.
    /// Runtime-built with <see cref="GarageUiKit"/> / <see cref="UiTheme"/> (Kap. 13).
    /// </summary>
    public sealed class FactoryBuildModeUI : MonoBehaviour
    {
        private static readonly FactoryBuildCategory[] ChipOrder =
        {
            FactoryBuildCategory.Recent,
            FactoryBuildCategory.Service,
            FactoryBuildCategory.Logistics,
            FactoryBuildCategory.Production,
            FactoryBuildCategory.Power,
            FactoryBuildCategory.Water,
            FactoryBuildCategory.Parts
        };

        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FactoryPlacementController placementController;
        [SerializeField] private FactoryDeconstructController deconstructController;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private FactoryBuildCatalogSO catalog;
        [SerializeField] private KeyCode toggleKey = KeyCode.B;
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<FactoryBuildCatalogEntrySO> _filtered = new List<FactoryBuildCatalogEntrySO>(32);
        private readonly List<string> _recentIds = new List<string>(8);
        private readonly List<GameObject> _cardGos = new List<GameObject>(32);
        private readonly List<Button> _chipButtons = new List<Button>(8);
        private readonly Dictionary<string, Image> _cardRims = new Dictionary<string, Image>(32);

        private bool _built;
        private bool _isOpen;
        private bool _demolishMode;
        private FactoryBuildCategory _category = FactoryBuildCategory.Production;
        private FactoryBuildCatalogEntrySO _selected;
        private GameObject _root;
        private CanvasGroup _rootGroup;
        private TMP_Text _cashText;
        private TMP_Text _lockedText;
        private GameObject _lockedPanel;
        private GameObject _contentPanel;
        private Transform _chipRow;
        private Transform _cardGrid;
        private TMP_Text _detailCategory;
        private TMP_Text _detailTitle;
        private TMP_Text _detailDesc;
        private Image _detailPreview;
        private TMP_Text _statPower;
        private TMP_Text _statFootprint;
        private TMP_Text _statStage;
        private TMP_Text _statCost;
        private Button _placeButton;
        private TMP_Text _placeLabel;
        private GameObject _detailPreviewHost;
        private FactoryMachineRotatingParts _previewMotion;
        private GameObject _previewVisual;
        private float _panelOpacity = 1f;

        public bool IsOpen => _isOpen;
        public bool IsDemolishMode => _demolishMode;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveRefs();
        }

        private void Start()
        {
            EnsureBuilt();
            SetOpen(false);
        }

        private void OnEnable()
        {
            if (factoryManager != null)
            {
                factoryManager.OnFactoryStateChanged += RefreshAll;
                factoryManager.OnIndustryShopUnlocked += RefreshAll;
            }
        }

        private void OnDisable()
        {
            if (factoryManager != null)
            {
                factoryManager.OnFactoryStateChanged -= RefreshAll;
                factoryManager.OnIndustryShopUnlocked -= RefreshAll;
            }

            if (_isOpen)
            {
                _isOpen = false;
                ApplyInputLock(false);
            }
        }

        private void Update()
        {
            if (!GameplayLive)
            {
                if (_isOpen)
                {
                    SetOpen(false);
                }

                return;
            }

            if (GameInput.GetKeyDown(toggleKey) && !IsBlockedByOtherModals())
            {
                if (_isOpen)
                {
                    Close();
                }
                else
                {
                    Open();
                }
            }

            if (!_isOpen)
            {
                return;
            }

            RefreshCash();
            UpdatePanelOpacity();

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                if (placementController != null && placementController.IsPlacing)
                {
                    placementController.CancelPlacement();
                }
                else if (_demolishMode)
                {
                    SetDemolishMode(false);
                }
                else
                {
                    Close();
                }
            }

            if (GameInput.GetKeyDown(KeyCode.X) || GameInput.GetKeyDown(KeyCode.Delete))
            {
                SetDemolishMode(!_demolishMode);
            }

            // Number keys 1–7 → chips
            for (int i = 0; i < ChipOrder.Length; i++)
            {
                if (GameInput.GetKeyDown(KeyCode.Alpha1 + i) || GameInput.GetKeyDown(KeyCode.Keypad1 + i))
                {
                    SelectCategory(ChipOrder[i]);
                }
            }

            if (GameInput.GetKeyDown(KeyCode.E) &&
                _selected != null &&
                (placementController == null || !placementController.IsPlacing) &&
                !_demolishMode)
            {
                BeginPlaceSelected();
            }
        }

        public void SetReferences(
            FactoryManager manager,
            FactoryPlacementController placement,
            FirstPersonController controller,
            RainforestIntro intro,
            FactoryBuildCatalogSO buildCatalog = null,
            FactoryDeconstructController deconstruct = null)
        {
            factoryManager = manager;
            placementController = placement;
            playerController = controller;
            rainforestIntro = intro;
            if (buildCatalog != null)
            {
                catalog = buildCatalog;
            }

            if (deconstruct != null)
            {
                deconstructController = deconstruct;
            }
        }

        public void Open()
        {
            if (!GameplayLive)
            {
                return;
            }

            EnsureBuilt();
            ResolveRefs();
            FactoryInventoryUI inv = FindAnyObjectByType<FactoryInventoryUI>();
            inv?.Close();
            FactoryShopUI shop = FindAnyObjectByType<FactoryShopUI>();
            shop?.Close();

            SetDemolishMode(false);
            RefreshAll();
            SetOpen(true);
        }

        public void Close()
        {
            if (placementController != null && placementController.IsPlacing)
            {
                placementController.CancelPlacement();
            }

            SetDemolishMode(false);
            ClearPreviewVisual();
            SetOpen(false);
        }

        public void Toggle()
        {
            if (_isOpen) Close();
            else Open();
        }

        private void SetOpen(bool open)
        {
            _isOpen = open;
            if (_root != null)
            {
                _root.SetActive(open);
            }

            if (_rootGroup != null)
            {
                _rootGroup.alpha = open ? 1f : 0f;
                _rootGroup.blocksRaycasts = open;
                _rootGroup.interactable = open;
            }

            _panelOpacity = 1f;
            ApplyInputLock(open);
        }

        private void ApplyInputLock(bool locked)
        {
            if (playerController == null)
            {
                return;
            }

            // Keep look free while placing (ghost aims); lock while browsing the dock.
            bool placing = placementController != null && placementController.IsPlacing;
            playerController.SetInputLocked((locked && !placing) || !GameplayLive);
        }

        private void UpdatePanelOpacity()
        {
            if (_rootGroup == null)
            {
                return;
            }

            bool placing = placementController != null && placementController.IsPlacing;
            float target = placing ? 0.6f : 1f;
            _panelOpacity = Mathf.MoveTowards(_panelOpacity, target, Time.unscaledDeltaTime * 4f);
            _rootGroup.alpha = _panelOpacity;
            _rootGroup.blocksRaycasts = !placing;
            _rootGroup.interactable = !placing;
            ApplyInputLock(_isOpen);
        }

        private bool IsBlockedByOtherModals()
        {
            PlayerInventoryUI tab = FindAnyObjectByType<PlayerInventoryUI>();
            if (tab != null && tab.IsOpen)
            {
                return true;
            }

            return false;
        }

        private void ResolveRefs()
        {
            if (factoryManager == null)
            {
                factoryManager = FindAnyObjectByType<FactoryManager>();
            }

            if (playerController == null)
            {
                playerController = FindAnyObjectByType<FirstPersonController>();
            }

            if (rainforestIntro == null)
            {
                rainforestIntro = FindAnyObjectByType<RainforestIntro>();
            }

            if (placementController == null)
            {
                placementController = FindAnyObjectByType<FactoryPlacementController>();
            }

            if (deconstructController == null)
            {
                deconstructController = FindAnyObjectByType<FactoryDeconstructController>();
            }

            if (catalog == null)
            {
                catalog = Resources.Load<FactoryBuildCatalogSO>("Factory/FactoryBuildCatalog");
            }
        }

        private void EnsureBuilt()
        {
            if (_built)
            {
                return;
            }

            _built = true;
            Transform parent = transform;
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
            {
                GameObject canvasGo = new GameObject(
                    "FactoryBuildModeCanvas",
                    typeof(RectTransform),
                    typeof(Canvas),
                    typeof(CanvasScaler),
                    typeof(GraphicRaycaster));
                canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 42;
                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                parent = canvasGo.transform;
                canvasGo.transform.SetParent(null, false);
            }

            Image backdrop = GarageUiKit.NewImage("BuildModeBackdrop", parent, null, UiTheme.Backdrop, true);
            GarageUiKit.Stretch(backdrop.rectTransform);
            _root = backdrop.gameObject;
            _rootGroup = _root.AddComponent<CanvasGroup>();

            Image shell = GarageUiKit.NewRounded("BuildModeDock", _root.transform, UiTheme.PanelFill, 18f, true);
            GarageUiKit.AddRim(shell.transform, UiTheme.Wood, 18f);
            RectTransform shellRt = shell.rectTransform;
            shellRt.anchorMin = new Vector2(0.5f, 0f);
            shellRt.anchorMax = new Vector2(0.5f, 0f);
            shellRt.pivot = new Vector2(0.5f, 0f);
            shellRt.anchoredPosition = new Vector2(0f, 28f);
            shellRt.sizeDelta = new Vector2(1100f, 620f);
            GarageUiKit.AddVertical(shell.gameObject, 12f, 18, 18, 16, 16, TextAnchor.UpperCenter);

            // Header
            RectTransform header = GarageUiKit.NewRect("Header", shell.transform);
            GarageUiKit.AddHorizontal(header.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(header.gameObject, -1f, -1f, 44f, 44f, 1f);
            TMP_Text title = GarageUiKit.NewText(header, "Title", "Hof bauen", 28f, FontStyles.Bold, UiTheme.TextPrimary);
            GarageUiKit.SetLayout(title.gameObject, -1f, -1f, 44f, 44f);
            _cashText = GarageUiKit.NewText(header, "Cash", "Kasse $0", 24f, FontStyles.Bold, UiTheme.AccentGold);
            GarageUiKit.SetLayout(_cashText.gameObject, -1f, -1f, 44f, 44f, 1f);
            Button closeBtn = GarageUiKit.NewActionButton(header, "Close", "✕", 40f, 22f, out _);
            GarageUiKit.SetLayout(closeBtn.targetGraphic.gameObject, 44f, 44f, 40f, 40f);
            closeBtn.onClick.AddListener(Close);
            GarageUiKit.NewDivider(shell.transform);

            // Locked panel
            _lockedPanel = GarageUiKit.NewRect("LockedPanel", shell.transform).gameObject;
            GarageUiKit.SetLayout(_lockedPanel, -1f, -1f, 200f, -1f, 1f, 1f);
            _lockedText = GarageUiKit.NewText(
                _lockedPanel.transform,
                "LockedHint",
                "Industrie gesperrt",
                22f,
                FontStyles.Normal,
                UiTheme.TextSecondary,
                TextAlignmentOptions.Center);
            GarageUiKit.Stretch(_lockedText.rectTransform, 24f, 24f, 24f, 24f);
            _lockedText.textWrappingMode = TextWrappingModes.Normal;

            // Content
            _contentPanel = GarageUiKit.NewRect("Content", shell.transform).gameObject;
            GarageUiKit.SetLayout(_contentPanel, -1f, -1f, -1f, -1f, 1f, 1f);
            GarageUiKit.AddVertical(_contentPanel, 10f, 0, 0, 0, 0, TextAnchor.UpperCenter);

            _chipRow = GarageUiKit.NewRect("Chips", _contentPanel.transform);
            GarageUiKit.AddHorizontal(_chipRow.gameObject, 8f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(_chipRow.gameObject, -1f, -1f, 44f, 44f, 1f);
            BuildChips();

            RectTransform body = GarageUiKit.NewRect("Body", _contentPanel.transform);
            GarageUiKit.AddHorizontal(body.gameObject, 16f, 0, 0, 0, 0, TextAnchor.UpperCenter);
            GarageUiKit.SetLayout(body.gameObject, -1f, -1f, -1f, -1f, 1f, 1f);

            // Card grid (scroll)
            Image gridWell = GarageUiKit.NewRounded("CardWell", body, UiTheme.WellFill, 14f, true);
            GarageUiKit.SetLayout(gridWell.gameObject, -1f, -1f, -1f, -1f, 1.25f, 1f);
            ScrollRect scroll = gridWell.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            GameObject viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(gridWell.transform, false);
            RectTransform vpRt = viewport.GetComponent<RectTransform>();
            GarageUiKit.Stretch(vpRt, 8f, 8f, 8f, 8f);
            GameObject content = new GameObject("GridContent", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            RectTransform contentRt = content.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            GridLayoutGroup grid = content.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(168f, 196f);
            grid.spacing = new Vector2(12f, 12f);
            grid.padding = new RectOffset(4, 4, 4, 4);
            grid.constraint = GridLayoutGroup.Constraint.Flexible;
            grid.childAlignment = TextAnchor.UpperLeft;
            ContentSizeFitter fit = content.GetComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = vpRt;
            scroll.content = contentRt;
            _cardGrid = content.transform;

            // Detail column
            Image detail = GarageUiKit.NewRounded("Detail", body, UiTheme.PanelElevated, 14f, true);
            GarageUiKit.SetLayout(detail.gameObject, 320f, 340f, -1f, -1f, 0f, 1f);
            GarageUiKit.AddVertical(detail.gameObject, 8f, 14, 14, 12, 12, TextAnchor.UpperCenter);
            _detailCategory = GarageUiKit.NewText(detail.transform, "Cat", "PRODUKTION", 16f, FontStyles.Bold | FontStyles.UpperCase, UiTheme.AccentTeal);
            GarageUiKit.SetLayout(_detailCategory.gameObject, -1f, -1f, 22f, 22f, 1f);
            _detailTitle = GarageUiKit.NewText(detail.transform, "Title", "—", 30f, FontStyles.Bold, UiTheme.TextPrimary);
            _detailTitle.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(_detailTitle.gameObject, -1f, -1f, 40f, -1f, 1f);

            Image previewWell = GarageUiKit.NewRounded("PreviewWell", detail.transform, UiTheme.WellFill, 12f, false);
            GarageUiKit.SetLayout(previewWell.gameObject, -1f, -1f, 140f, 140f, 1f);
            _detailPreview = GarageUiKit.NewImage("PreviewSprite", previewWell.transform, null, Color.white, false);
            GarageUiKit.Stretch(_detailPreview.rectTransform, 10f, 10f, 10f, 10f);
            _detailPreview.preserveAspect = true;
            _detailPreviewHost = previewWell.gameObject;

            _detailDesc = GarageUiKit.NewText(detail.transform, "Desc", string.Empty, 18f, FontStyles.Normal, UiTheme.TextSecondary, TextAlignmentOptions.TopLeft);
            _detailDesc.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(_detailDesc.gameObject, -1f, -1f, 64f, -1f, 1f, 1f);

            _statPower = AddStatRow(detail.transform, "Leistung");
            _statFootprint = AddStatRow(detail.transform, "Maße");
            _statStage = AddStatRow(detail.transform, "Stufe");
            _statCost = AddStatRow(detail.transform, "Kosten");

            _placeButton = GarageUiKit.NewActionButton(detail.transform, "Place", "Platzieren", 48f, 22f, out _placeLabel);
            GarageUiKit.SetLayout(_placeButton.targetGraphic.gameObject, -1f, -1f, 48f, 48f, 1f);
            _placeButton.onClick.AddListener(BeginPlaceSelected);

            TMP_Text hint = GarageUiKit.NewText(
                shell.transform,
                "Hint",
                "R/Q drehen · E setzen · X Abriss · Esc abbrechen · B schließen",
                16f,
                FontStyles.Normal,
                UiTheme.TextMuted,
                TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(hint.gameObject, -1f, -1f, 24f, 24f, 1f);

            _root.SetActive(false);
        }

        private static TMP_Text AddStatRow(Transform parent, string key)
        {
            RectTransform row = GarageUiKit.NewRect("Stat_" + key, parent);
            GarageUiKit.AddHorizontal(row.gameObject, 8f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 24f, 24f, 1f);
            TMP_Text k = GarageUiKit.NewText(row, "Key", key, 16f, FontStyles.Bold, UiTheme.AccentTeal);
            GarageUiKit.SetLayout(k.gameObject, 110f, 110f, 24f, 24f);
            TMP_Text v = GarageUiKit.NewText(row, "Value", "—", 16f, FontStyles.Normal, UiTheme.TextPrimary);
            GarageUiKit.SetLayout(v.gameObject, -1f, -1f, 24f, 24f, 1f);
            return v;
        }

        private void BuildChips()
        {
            _chipButtons.Clear();
            for (int i = 0; i < ChipOrder.Length; i++)
            {
                FactoryBuildCategory cat = ChipOrder[i];
                Button chip = GarageUiKit.NewTab(_chipRow, "Chip_" + cat, FactoryBuildCategoryLabels.DisplayDe(cat));
                GarageUiKit.SetLayout(chip.targetGraphic.gameObject, -1f, -1f, 40f, 40f);
                FactoryBuildCategory captured = cat;
                chip.onClick.AddListener(() => SelectCategory(captured));
                _chipButtons.Add(chip);
            }
        }

        private void SelectCategory(FactoryBuildCategory category)
        {
            _category = category;
            RebuildCards();
            RefreshChipStyles();
            RefreshDetail();
        }

        private void RefreshChipStyles()
        {
            for (int i = 0; i < _chipButtons.Count && i < ChipOrder.Length; i++)
            {
                bool active = ChipOrder[i] == _category;
                GarageUiKit.StyleTab(_chipButtons[i], active);
                Image bg = _chipButtons[i].targetGraphic as Image;
                if (bg != null)
                {
                    bg.color = active ? UiTheme.InventorySelectionFill : GarageUiKit.ChipDim;
                }

                TMP_Text label = _chipButtons[i].GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    label.color = active ? GarageUiKit.ChipGreenText : GarageUiKit.ChipDimText;
                }
            }
        }

        private void RefreshAll()
        {
            EnsureBuilt();
            bool unlocked = factoryManager != null && factoryManager.IsUnlocked;
            if (_lockedPanel != null)
            {
                _lockedPanel.SetActive(!unlocked);
            }

            if (_contentPanel != null)
            {
                _contentPanel.SetActive(unlocked);
            }

            if (!unlocked && factoryManager != null && _lockedText != null)
            {
                int left = Mathf.Max(0, factoryManager.UnlockRequiredLogs - factoryManager.CurrentLogProgress);
                _lockedText.text =
                    "Industrie noch gesperrt\nNoch " + left + " Stämme verkaufen (" +
                    factoryManager.CurrentLogProgress + " / " + factoryManager.UnlockRequiredLogs + ")";
            }

            RefreshCash();
            if (unlocked)
            {
                RebuildCards();
                RefreshChipStyles();
                RefreshDetail();
            }
        }

        private void RefreshCash()
        {
            if (_cashText == null || factoryManager == null || factoryManager.GameManager == null)
            {
                return;
            }

            _cashText.text = "Kasse " + NumberFormatter.FormatCurrency(factoryManager.GameManager.Currency);
        }

        private IReadOnlyList<FactoryBuildCatalogEntrySO> ResolveEntries()
        {
            if (catalog != null && catalog.Entries != null && catalog.Entries.Count > 0)
            {
                return catalog.Entries;
            }

            return FactoryBuildCatalogSeed.EnsureRuntimeEntries();
        }

        private void RebuildCards()
        {
            GarageUiKit.ClearChildren(_cardGos);
            _cardRims.Clear();
            _filtered.Clear();
            IReadOnlyList<FactoryBuildCatalogEntrySO> entries = ResolveEntries();

            if (_category == FactoryBuildCategory.Recent)
            {
                for (int r = 0; r < _recentIds.Count; r++)
                {
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (entries[i] != null &&
                            string.Equals(entries[i].catalogId, _recentIds[r], StringComparison.OrdinalIgnoreCase))
                        {
                            _filtered.Add(entries[i]);
                            break;
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    FactoryBuildCatalogEntrySO e = entries[i];
                    if (e != null && e.category == _category)
                    {
                        _filtered.Add(e);
                    }
                }
            }

            if (_selected == null || !_filtered.Contains(_selected))
            {
                _selected = _filtered.Count > 0 ? _filtered[0] : null;
            }

            for (int i = 0; i < _filtered.Count; i++)
            {
                CreateCard(_filtered[i]);
            }
        }

        private void CreateCard(FactoryBuildCatalogEntrySO entry)
        {
            bool selected = ReferenceEquals(entry, _selected);
            bool locked = IsEntryLocked(entry);
            Image card = GarageUiKit.NewRounded("Card_" + entry.catalogId, _cardGrid, selected ? UiTheme.InventorySelectionFill : UiTheme.RowFill, 12f, true);
            Image rim = GarageUiKit.AddRim(card.transform, selected ? UiTheme.InventorySelectionRim : UiTheme.PanelRim, 12f);
            _cardRims[entry.catalogId] = rim;
            Button btn = GarageUiKit.NewButton(card.transform, "Select", card);
            GarageUiKit.AddVertical(card.gameObject, 6f, 8, 8, 8, 8, TextAnchor.UpperCenter);

            Image thumbWell = GarageUiKit.NewRounded("Thumb", card.transform, UiTheme.WellFill, 10f, false);
            GarageUiKit.SetLayout(thumbWell.gameObject, -1f, -1f, 96f, 96f, 1f);
            Image thumb = GarageUiKit.NewImage("Sprite", thumbWell.transform, entry.previewSprite != null ? entry.previewSprite : GarageUiKit.Icon(GarageIcon.Saw), Color.white, false);
            GarageUiKit.Stretch(thumb.rectTransform, 6f, 6f, 6f, 6f);
            thumb.preserveAspect = true;
            if (locked)
            {
                thumb.color = GarageUiKit.LockedTint;
            }

            TMP_Text name = GarageUiKit.NewText(card.transform, "Name", entry.GetDisplayName(), 16f, FontStyles.Bold, UiTheme.TextPrimary, TextAlignmentOptions.Center);
            name.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 36f, 36f, 1f);

            double cost = GetDisplayCost(entry);
            TMP_Text price = GarageUiKit.NewText(
                card.transform,
                "Price",
                "$" + cost.ToString("N0"),
                18f,
                FontStyles.Bold,
                locked ? UiTheme.TextMuted : UiTheme.AccentGold,
                TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(price.gameObject, -1f, -1f, 22f, 22f, 1f);

            TMP_Text meta = GarageUiKit.NewText(
                card.transform,
                "Meta",
                entry.FormatMetaLine(),
                14f,
                FontStyles.Normal,
                UiTheme.TextMuted,
                TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(meta.gameObject, -1f, -1f, 18f, 18f, 1f);

            FactoryBuildCatalogEntrySO captured = entry;
            btn.onClick.AddListener(() =>
            {
                _selected = captured;
                RebuildCards();
                RefreshDetail();
            });

            _cardGos.Add(card.gameObject);
        }

        private bool IsEntryLocked(FactoryBuildCatalogEntrySO entry)
        {
            if (entry == null || factoryManager == null || !factoryManager.IsUnlocked)
            {
                return true;
            }

            // Stage gates land with P7c; for now stage 1 Entrinder is open once Industry unlocks.
            return entry.unlockStage > 1;
        }

        private double GetDisplayCost(FactoryBuildCatalogEntrySO entry)
        {
            if (entry == null || factoryManager == null)
            {
                return entry != null ? entry.basePurchaseCost : 0d;
            }

            if (entry.isMachine)
            {
                double live = factoryManager.GetMachinePurchaseCost(entry.catalogId);
                return live > 0d ? live : entry.basePurchaseCost;
            }

            double belt = factoryManager.GetBeltPurchaseCost(entry.catalogId);
            return belt > 0d ? belt : entry.basePurchaseCost;
        }

        private void RefreshDetail()
        {
            if (_selected == null)
            {
                _detailCategory.text = string.Empty;
                _detailTitle.text = "Keine Auswahl";
                _detailDesc.text = _category == FactoryBuildCategory.Recent
                    ? "Noch nichts gebaut — platziere eine Maschine."
                    : "Wähle eine Karte.";
                _statPower.text = "—";
                _statFootprint.text = "—";
                _statStage.text = "—";
                _statCost.text = "—";
                _placeButton.gameObject.SetActive(false);
                ClearPreviewVisual();
                _detailPreview.enabled = false;
                return;
            }

            bool locked = IsEntryLocked(_selected);
            _detailCategory.text = FactoryBuildCategoryLabels.DisplayDe(_selected.category);
            _detailTitle.text = _selected.GetDisplayName();
            _detailDesc.text = locked && !string.IsNullOrEmpty(_selected.unlockHintDe)
                ? _selected.unlockHintDe
                : _selected.descriptionDe;
            _statPower.text = _selected.powerKw > 0.01f ? _selected.powerKw.ToString("0") + " kW" : "—";
            _statFootprint.text = _selected.FormatFootprint();
            _statStage.text = _selected.unlockStage.ToString();
            double cost = GetDisplayCost(_selected);
            _statCost.text = "$" + cost.ToString("N0");
            _statCost.color = UiTheme.AccentGold;

            if (_selected.previewSprite != null)
            {
                _detailPreview.enabled = true;
                _detailPreview.sprite = _selected.previewSprite;
            }
            else
            {
                _detailPreview.enabled = false;
            }

            RebuildPreviewVisual(_selected);

            bool canPlace = !locked && factoryManager != null && factoryManager.IsUnlocked;
            _placeButton.gameObject.SetActive(canPlace);
            if (canPlace)
            {
                bool afford = factoryManager.GameManager != null &&
                              factoryManager.GameManager.Currency >= cost;
                GarageUiKit.SetActionLabelInteractable(_placeButton, _placeLabel, afford);
                _placeLabel.text = afford ? "Platzieren" : "Zu teuer";
            }
        }

        private void RebuildPreviewVisual(FactoryBuildCatalogEntrySO entry)
        {
            ClearPreviewVisual();
            if (entry == null || !entry.isMachine || _detailPreviewHost == null)
            {
                return;
            }

            // Optional spinning 3D preview under the sprite (hidden RawImage path: world-scaled miniatures off-canvas not needed —
            // we spin a tiny world ghost parented nowhere; use ForcePreview on a hidden host object).
            _previewVisual = new GameObject("BuildModePreview_" + entry.catalogId);
            _previewVisual.hideFlags = HideFlags.HideAndDontSave;
            _previewVisual.transform.position = new Vector3(0f, -5000f, 0f);
            FactoryMachineVisualFactory.BuildInto(_previewVisual, entry.catalogId);
            FactoryMachineMotionSpec motion = entry.motion.HasParts
                ? entry.motion
                : FactoryMachineMotionSpec.ForMachineId(entry.catalogId);
            _previewMotion = FactoryMachineMotion.Apply(_previewVisual, motion, null, forcePreview: true);
        }

        private void ClearPreviewVisual()
        {
            _previewMotion = null;
            if (_previewVisual != null)
            {
                Destroy(_previewVisual);
                _previewVisual = null;
            }
        }

        private void BeginPlaceSelected()
        {
            if (_selected == null || factoryManager == null || placementController == null)
            {
                return;
            }

            if (IsEntryLocked(_selected))
            {
                return;
            }

            SetDemolishMode(false);
            bool ok = _selected.isMachine
                ? placementController.BeginBuyAndPlaceMachine(_selected.catalogId, _selected.GetDisplayName(), catalog)
                : placementController.BeginBuyAndPlaceBelt(_selected.catalogId, _selected.GetDisplayName(), catalog);
            if (!ok)
            {
                return;
            }

            RememberRecent(_selected.catalogId);
        }

        private void RememberRecent(string catalogId)
        {
            if (string.IsNullOrEmpty(catalogId))
            {
                return;
            }

            _recentIds.RemoveAll(id => string.Equals(id, catalogId, StringComparison.OrdinalIgnoreCase));
            _recentIds.Insert(0, catalogId);
            while (_recentIds.Count > 8)
            {
                _recentIds.RemoveAt(_recentIds.Count - 1);
            }
        }

        private void SetDemolishMode(bool on)
        {
            _demolishMode = on;
            if (deconstructController != null)
            {
                deconstructController.SetDemolishRefundMode(on);
            }
        }
    }

    /// <summary>
    /// Runtime fallback when ScriptableObject catalog assets are not yet imported —
    /// seeds Entrinder (and mirrors Industry machines into PRODUKTION / SERVICE / LOGISTIK).
    /// </summary>
    public static class FactoryBuildCatalogSeed
    {
        private static List<FactoryBuildCatalogEntrySO> _runtime;

        public static IReadOnlyList<FactoryBuildCatalogEntrySO> EnsureRuntimeEntries()
        {
            if (_runtime != null)
            {
                return _runtime;
            }

            _runtime = new List<FactoryBuildCatalogEntrySO>(16);
            _runtime.Add(CreateEntrinder());
            _runtime.Add(CreateStammzerteiler());

            // Mirror remaining Industry machines so the grid is not empty during migration.
            FactoryMachineCatalogEntry[] machines = IndustryCatalog.BuildMachineEntries();
            for (int i = 0; i < machines.Length; i++)
            {
                FactoryMachineCatalogEntry m = machines[i];
                if (string.Equals(m.machineId, "entrinder", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.machineId, "stammzerteiler", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FactoryBuildCatalogEntrySO so = ScriptableObject.CreateInstance<FactoryBuildCatalogEntrySO>();
                so.hideFlags = HideFlags.HideAndDontSave;
                so.catalogId = m.machineId;
                so.displayNameDe = m.displayName;
                so.descriptionDe = m.description;
                so.basePurchaseCost = m.basePurchaseCost;
                so.isMachine = true;
                so.category = m.isAutoSeller || m.machineId == "holzspalter"
                    ? FactoryBuildCategory.Service
                    : FactoryBuildCategory.Production;
                so.unlockStage = 1;
                so.powerKw = 0f;
                so.metaLineDe = string.Empty;
                so.footprintMeters = new Vector3(3f, 2f, 2f);
                _runtime.Add(so);
            }

            FactoryBeltCatalogEntry[] belts = IndustryCatalog.BuildBeltEntries();
            for (int i = 0; i < belts.Length; i++)
            {
                FactoryBeltCatalogEntry b = belts[i];
                FactoryBuildCatalogEntrySO so = ScriptableObject.CreateInstance<FactoryBuildCatalogEntrySO>();
                so.hideFlags = HideFlags.HideAndDontSave;
                so.catalogId = b.beltId;
                so.displayNameDe = b.displayName;
                so.descriptionDe = b.description;
                so.basePurchaseCost = b.basePurchaseCost;
                so.isMachine = false;
                so.category = FactoryBuildCategory.Logistics;
                so.unlockStage = 1;
                so.metaLineDe = "Band";
                so.footprintMeters = new Vector3(1f, 1f, 4f);
                _runtime.Add(so);
            }

            return _runtime;
        }

        public static FactoryBuildCatalogEntrySO CreateEntrinder()
        {
            FactoryBuildCatalogEntrySO so = ScriptableObject.CreateInstance<FactoryBuildCatalogEntrySO>();
            so.hideFlags = HideFlags.HideAndDontSave;
            so.name = "BuildEntry_Entrinder_Runtime";
            so.catalogId = "entrinder";
            so.displayNameDe = "Entrindungsmaschine";
            so.displayNameEn = "Debarker";
            so.descriptionDe = "Entrindet ganze Stämme oder Stammstücke. Nebenprodukt: Rinde.";
            so.category = FactoryBuildCategory.Production;
            so.productionSubgroupDe = "Holzverarbeitung";
            so.basePurchaseCost = 450d;
            so.powerKw = 18f;
            so.footprintMeters = new Vector3(6f, 2.28f, 2.69f);
            so.unlockStage = 1;
            so.metaLineDe = "18 kW";
            so.isMachine = true;
            so.motion = FactoryMachineMotionSpec.EntrinderDefault();
            Sprite preview = Resources.Load<Sprite>("UI/Factory/Entrindungsmaschine_Preview");
            if (preview == null)
            {
#if UNITY_EDITOR
                preview = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(
                    "Assets/_Project/Art/Models/Machines/Entrinder/Entrinder_preview.png");
                if (preview == null)
                {
                    preview = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(
                        "Assets/_Project/Art/UI/Factory/Entrindungsmaschine_Preview.png");
                }
#endif
            }

            so.previewSprite = preview;
            return so;
        }

        public static FactoryBuildCatalogEntrySO CreateStammzerteiler()
        {
            FactoryBuildCatalogEntrySO so = ScriptableObject.CreateInstance<FactoryBuildCatalogEntrySO>();
            so.hideFlags = HideFlags.HideAndDontSave;
            so.name = "BuildEntry_Stammzerteiler_Runtime";
            so.catalogId = "stammzerteiler";
            so.displayNameDe = "Stammzerteiler";
            so.displayNameEn = "Log Bucker";
            so.descriptionDe = "Ablängen ganzer Stämme zu Stammstücken. Zustand (roh/entrindet) erbt.";
            so.category = FactoryBuildCategory.Production;
            so.productionSubgroupDe = "Holzverarbeitung";
            so.basePurchaseCost = 800d;
            so.powerKw = 22f;
            so.footprintMeters = new Vector3(6f, 3f, 3f);
            so.unlockStage = 1;
            so.metaLineDe = "22 kW";
            so.isMachine = true;
            so.motion = FactoryMachineMotionSpec.StammzerteilerDefault();
            Sprite preview = Resources.Load<Sprite>("UI/Factory/Stammzerteiler_Preview");
            if (preview == null)
            {
#if UNITY_EDITOR
                preview = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(
                    "Assets/_Project/Art/Models/Machines/LogSplitter/LogSplitter_thumbnail.png");
                if (preview == null)
                {
                    preview = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(
                        "Assets/_Project/Art/UI/Factory/Stammzerteiler_Preview.png");
                }
#endif
            }

            so.previewSprite = preview;
            return so;
        }
    }
}
