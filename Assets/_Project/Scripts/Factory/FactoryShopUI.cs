using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI;

namespace DeForest.Factory
{
    /// <summary>
    /// Industry shop panel: locked progress (N / unlockRequiredLogs), catalog cards, bottleneck strip.
    /// Independent of CampShopUI — do not restyle the camp shop from here.
    /// </summary>
    public class FactoryShopUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private FactoryInventoryUI inventoryUi;

        [Header("UI Roots")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private GameObject lockedPanel;
        [SerializeField] private GameObject unlockedPanel;
        [SerializeField] private Transform cardsContainer;
        [SerializeField] private FactoryShopCardUI cardPrefab;
        [SerializeField] private Button closeButton;

        [Header("Locked Progress")]
        [SerializeField] private TMP_Text lockedTitleText;
        [SerializeField] private TMP_Text unlockProgressText;
        [SerializeField] private Slider unlockProgressSlider;

        [Header("Unlocked Header")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private TMP_Text bottleneckText;

        [Header("Input")]
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<FactoryShopCardUI> _cards = new List<FactoryShopCardUI>(24);
        private bool _isOpen;
        private bool _cardPrefabUnusable;
        private bool _catalogScrollEnsured;
        private ScrollRect _catalogScroll;

        public bool IsOpen => _isOpen;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            if (rainforestIntro == null)
            {
                rainforestIntro = FindAnyObjectByType<RainforestIntro>();
            }

            if (playerController == null)
            {
                playerController = FindAnyObjectByType<FirstPersonController>();
            }

            if (inventoryUi == null)
            {
                inventoryUi = FindAnyObjectByType<FactoryInventoryUI>();
            }

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            if (titleText != null && string.IsNullOrEmpty(titleText.text))
            {
                titleText.text = "Industry Shop";
            }

            if (lockedTitleText != null && string.IsNullOrEmpty(lockedTitleText.text))
            {
                lockedTitleText.text = "Industry Locked";
            }
        }

        private void OnEnable()
        {
            BindManager(factoryManager);
        }

        private void OnDisable()
        {
            UnbindManager(factoryManager);
            // If this component is disabled while open, never leave look/move locked.
            if (_isOpen)
            {
                _isOpen = false;
                ApplyInputLock(false);
            }
        }

        private void OnDestroy()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(Close);
            }
        }

        private void Start()
        {
            // Close + release lock first so a card rebuild failure cannot leave the player stuck.
            SetOpen(false);
            EnsureCatalogScroll();
            RebuildCards();
            RefreshAll();
            SetOpen(false);
            EnsureInventoryUiHost();
        }

        /// <summary>
        /// Older VerticalSlice scenes may lack FactoryInventoryUI host wiring; keep the component for
        /// deconstruct blockers. Placement itself is via Tab inventory (B menu removed).
        /// </summary>
        public void EnsureInventoryUiHost()
        {
            if (inventoryUi == null)
            {
                inventoryUi = FindAnyObjectByType<FactoryInventoryUI>();
            }

            FactoryPlacementController placement = FindAnyObjectByType<FactoryPlacementController>();
            if (placement == null)
            {
                placement = gameObject.AddComponent<FactoryPlacementController>();
                placement.SetReferences(
                    factoryManager,
                    playerController,
                    playerController != null ? playerController.GetComponentInChildren<Camera>() : Camera.main,
                    rainforestIntro,
                    FindAnyObjectByType<DeforestTheForest.Tools.ToolController>());
            }

            if (inventoryUi == null)
            {
                inventoryUi = gameObject.AddComponent<FactoryInventoryUI>();
                inventoryUi.SetReferences(
                    factoryManager,
                    placement,
                    playerController,
                    this,
                    rainforestIntro);
            }

            if (FindAnyObjectByType<FactoryDeconstructController>() == null)
            {
                FactoryDeconstructController deconstruct = gameObject.AddComponent<FactoryDeconstructController>();
                deconstruct.SetReferences(
                    factoryManager,
                    placement,
                    this,
                    inventoryUi,
                    playerController,
                    rainforestIntro,
                    playerController != null ? playerController.GetComponentInChildren<Camera>() : Camera.main);
            }

            if (FindAnyObjectByType<FactoryBuildModeUI>() == null)
            {
                FactoryBuildModeUI buildMode = gameObject.AddComponent<FactoryBuildModeUI>();
                buildMode.SetReferences(
                    factoryManager,
                    placement,
                    playerController,
                    rainforestIntro);
            }
        }

        private void Update()
        {
            if (!_isOpen)
            {
                return;
            }

            if (!GameplayLive)
            {
                SetOpen(false);
                return;
            }

            RefreshBottlenecks();
            RefreshBalance();

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        public void SetFactoryManager(FactoryManager manager)
        {
            if (factoryManager == manager)
            {
                return;
            }

            UnbindManager(factoryManager);
            factoryManager = manager;
            BindManager(factoryManager);
            RebuildCards();
            RefreshAll();
        }

        public void Open()
        {
            if (!GameplayLive)
            {
                return;
            }

            // Kap. 13: Industry Shop replaced by Baumodus (B). Redirect any leftover callers.
            FactoryBuildModeUI buildMode = FindAnyObjectByType<FactoryBuildModeUI>();
            if (buildMode != null)
            {
                buildMode.Open();
                return;
            }

            if (inventoryUi == null)
            {
                inventoryUi = FindAnyObjectByType<FactoryInventoryUI>();
            }

            inventoryUi?.Close();

            // Rebuild every open — cardPrefab is stored inactive in the scene, and Start may
            // have run before FactoryManager.Config was ready.
            EnsureCatalogScroll();
            RebuildCards();
            RefreshAll();
            ResetCatalogScrollPosition();
            SetOpen(true);
        }

        /// <summary>
        /// Ensures the machine/belt catalog has a real vertical ScrollRect (viewport + mask + sized content).
        /// Repairs older VerticalSlice scenes that wired ScrollRect viewport = unlocked panel.
        /// </summary>
        public void EnsureCatalogScroll()
        {
            if (_catalogScrollEnsured && _catalogScroll != null && cardsContainer != null)
            {
                return;
            }

            if (unlockedPanel == null || cardsContainer == null)
            {
                return;
            }

            RectTransform content = cardsContainer as RectTransform;
            if (content == null)
            {
                content = cardsContainer.GetComponent<RectTransform>();
            }

            if (content == null)
            {
                return;
            }

            RectTransform unlockedRt = unlockedPanel.transform as RectTransform;
            ScrollRect existing = unlockedPanel.GetComponent<ScrollRect>();
            RectTransform viewport = null;

            // Prefer an existing CatalogViewport child if the builder already created one.
            Transform existingViewport = unlockedPanel.transform.Find("CatalogViewport");
            if (existingViewport != null)
            {
                viewport = existingViewport as RectTransform;
            }

            bool needsRebuild =
                existing == null ||
                existing.viewport == null ||
                existing.viewport == unlockedRt ||
                existing.content == null ||
                content.parent == unlockedPanel.transform;

            if (needsRebuild)
            {
                if (viewport == null)
                {
                    GameObject viewportGo = new GameObject("CatalogViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
                    viewportGo.transform.SetParent(unlockedPanel.transform, false);
                    viewport = viewportGo.GetComponent<RectTransform>();
                    StretchRect(viewport, 16f, 16f, 16f, 88f);
                    Image vpImg = viewportGo.GetComponent<Image>();
                    vpImg.color = new Color(0f, 0f, 0f, 0.02f);
                    vpImg.raycastTarget = true;
                }
                else if (viewport.GetComponent<RectMask2D>() == null)
                {
                    viewport.gameObject.AddComponent<RectMask2D>();
                }

                if (content.parent != viewport)
                {
                    content.SetParent(viewport, false);
                }

                // Top-anchored content that grows downward (scrollable).
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0.5f, 1f);
                content.anchoredPosition = Vector2.zero;
                content.sizeDelta = new Vector2(0f, content.sizeDelta.y);

                VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
                if (vlg == null)
                {
                    vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
                }

                vlg.spacing = 10f;
                vlg.padding = new RectOffset(4, 4, 4, 8);
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                ContentSizeFitter fit = content.GetComponent<ContentSizeFitter>();
                if (fit == null)
                {
                    fit = content.gameObject.AddComponent<ContentSizeFitter>();
                }

                fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                if (existing == null)
                {
                    existing = unlockedPanel.AddComponent<ScrollRect>();
                }

                existing.content = content;
                existing.viewport = viewport;
                existing.horizontal = false;
                existing.vertical = true;
                existing.movementType = ScrollRect.MovementType.Clamped;
                existing.scrollSensitivity = 45f;
                existing.inertia = true;
            }
            else
            {
                // Builder path already correct — still guarantee content sizing.
                ContentSizeFitter fit = content.GetComponent<ContentSizeFitter>();
                if (fit == null)
                {
                    fit = content.gameObject.AddComponent<ContentSizeFitter>();
                    fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                    fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                }

                if (existing.viewport != null && existing.viewport.GetComponent<RectMask2D>() == null)
                {
                    existing.viewport.gameObject.AddComponent<RectMask2D>();
                }

                existing.horizontal = false;
                existing.vertical = true;
                existing.movementType = ScrollRect.MovementType.Clamped;
                existing.scrollSensitivity = Mathf.Max(30f, existing.scrollSensitivity);
            }

            _catalogScroll = existing;
            cardsContainer = content;
            _catalogScrollEnsured = true;
        }

        private void ResetCatalogScrollPosition()
        {
            if (_catalogScroll != null)
            {
                _catalogScroll.verticalNormalizedPosition = 1f;
            }
        }

        private static void StretchRect(RectTransform rect, float left, float bottom, float right, float top)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        public void Close()
        {
            SetOpen(false);
        }

        public void Toggle()
        {
            if (_isOpen) Close();
            else Open();
        }

        private void SetOpen(bool open)
        {
            if (open && !GameplayLive)
            {
                return;
            }

            _isOpen = open;
            if (menuRoot != null)
            {
                menuRoot.SetActive(open);
            }

            ApplyInputLock(open);
        }

        private void ApplyInputLock(bool shopOpen)
        {
            if (playerController == null)
            {
                return;
            }

            bool inventoryOpen = inventoryUi != null && inventoryUi.IsOpen;
            // Match CampShopUI / UpgradeMenuUI: title keeps input locked; menus unlock cursor while open.
            playerController.SetInputLocked(shopOpen || inventoryOpen || !GameplayLive);
        }

        private void BindManager(FactoryManager manager)
        {
            if (manager == null)
            {
                return;
            }

            manager.OnIndustryShopUnlocked += HandleUnlocked;
            manager.OnUnlockProgressChanged += HandleProgress;
            manager.OnFactoryStateChanged += HandleFactoryChanged;
            manager.OnMachinePurchased += HandleMachinePurchased;
            manager.OnBeltPurchased += HandleBeltPurchased;
        }

        private void UnbindManager(FactoryManager manager)
        {
            if (manager == null)
            {
                return;
            }

            manager.OnIndustryShopUnlocked -= HandleUnlocked;
            manager.OnUnlockProgressChanged -= HandleProgress;
            manager.OnFactoryStateChanged -= HandleFactoryChanged;
            manager.OnMachinePurchased -= HandleMachinePurchased;
            manager.OnBeltPurchased -= HandleBeltPurchased;
        }

        private void HandleUnlocked()
        {
            RebuildCards();
            RefreshAll();
        }

        private void HandleProgress(int current, int required)
        {
            RefreshLockProgress(current, required);
            RefreshPanels();
        }

        private void HandleFactoryChanged()
        {
            RefreshCards();
            RefreshBottlenecks();
            RefreshBalance();
        }

        private void HandleMachinePurchased(string _) => RefreshCards();
        private void HandleBeltPurchased(string _) => RefreshCards();

        private void RebuildCards()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i] != null)
                {
                    Destroy(_cards[i].gameObject);
                }
            }

            _cards.Clear();

            if (factoryManager == null || cardsContainer == null)
            {
                return;
            }

            IndustryConfigSO config = factoryManager.Config;
            if (config == null)
            {
                Debug.LogWarning("[FactoryShopUI] RebuildCards: FactoryManager.Config is null");
                return;
            }

            FactoryMachineCatalogEntry[] machines = config.Machines;
            if (machines != null)
            {
                for (int i = 0; i < machines.Length; i++)
                {
                    if (string.IsNullOrEmpty(machines[i].machineId))
                    {
                        continue;
                    }

                    FactoryShopCardUI card = CreateCard();
                    if (card == null) break;
                    card.BindMachine(factoryManager, machines[i]);
                    _cards.Add(card);
                }
            }

            FactoryBeltCatalogEntry[] belts = config.Belts;
            if (belts != null)
            {
                for (int i = 0; i < belts.Length; i++)
                {
                    if (string.IsNullOrEmpty(belts[i].beltId))
                    {
                        continue;
                    }

                    FactoryShopCardUI card = CreateCard();
                    if (card == null) break;
                    card.BindBelt(factoryManager, belts[i]);
                    _cards.Add(card);
                }
            }

            Debug.Log(
                $"[FactoryShopUI] RebuildCards machines={(machines != null ? machines.Length : 0)} " +
                $"belts={(belts != null ? belts.Length : 0)} cards={_cards.Count}");

            if (cardsContainer is RectTransform contentRt)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
            }

            ResetCatalogScrollPosition();
        }

        private FactoryShopCardUI CreateCard()
        {
            if (!_cardPrefabUnusable && cardPrefab != null)
            {
                try
                {
                    FactoryShopCardUI spawned = Instantiate(cardPrefab, cardsContainer);
                    if (spawned != null)
                    {
                        // Scene template is stored inactive so it does not show in the panel —
                        // Activate clones or the catalog looks empty (header only).
                        spawned.gameObject.SetActive(true);
                        return spawned;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning(
                        "[FactoryShopUI] cardPrefab Instantiate failed; falling back to runtime cards. " + ex.Message);
                    _cardPrefabUnusable = true;
                }
            }

            return CreateRuntimeCard();
        }

        private FactoryShopCardUI CreateRuntimeCard()
        {
            GameObject go = new GameObject("FactoryShopCard", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(cardsContainer, false);
            go.SetActive(true);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, 96f);

            Image bg = go.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.09f, 0.07f, 0.92f);
            bg.raycastTarget = true;

            LayoutElement layout = go.GetComponent<LayoutElement>();
            layout.minHeight = 96f;
            layout.preferredHeight = 96f;
            layout.flexibleWidth = 1f;

            FactoryShopCardUI card = go.AddComponent<FactoryShopCardUI>();

            TMP_Text title = CreateLabel(go.transform, "Title", "Machine", 18f, FontStyles.Bold);
            PlaceLabel(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -10f), new Vector2(420f, 28f));
            TMP_Text desc = CreateLabel(go.transform, "Description", string.Empty, 14f, FontStyles.Normal);
            PlaceLabel(desc.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -40f), new Vector2(520f, 36f));
            TMP_Text cost = CreateLabel(go.transform, "Cost", "$0", 16f, FontStyles.Bold);
            PlaceLabel(cost.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-140f, -12f), new Vector2(140f, 28f));
            TMP_Text owned = CreateLabel(go.transform, "Owned", "Owned 0", 14f, FontStyles.Normal);
            PlaceLabel(owned.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-140f, -40f), new Vector2(140f, 24f));
            TMP_Text category = CreateLabel(go.transform, "Category", "Machine", 12f, FontStyles.Italic);
            PlaceLabel(category.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 10f), new Vector2(160f, 20f));

            GameObject buttonGo = new GameObject("BuyButton", typeof(RectTransform), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(go.transform, false);
            RectTransform buyRt = buttonGo.GetComponent<RectTransform>();
            buyRt.anchorMin = new Vector2(1f, 0f);
            buyRt.anchorMax = new Vector2(1f, 0f);
            buyRt.pivot = new Vector2(1f, 0f);
            buyRt.anchoredPosition = new Vector2(-16f, 12f);
            buyRt.sizeDelta = new Vector2(110f, 36f);
            Image buyBg = buttonGo.GetComponent<Image>();
            buyBg.color = new Color(0.98f, 0.79f, 0.32f, 1f);
            Button button = buttonGo.GetComponent<Button>();
            TMP_Text buyLabel = CreateLabel(buttonGo.transform, "Label", "Buy", 16f, FontStyles.Bold);
            PlaceLabel(buyLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            buyLabel.alignment = TextAlignmentOptions.Center;
            buyLabel.color = new Color(0.08f, 0.08f, 0.06f, 1f);

            card.RuntimeInject(title, desc, cost, owned, category, null, button);
            return card;
        }

        private static void PlaceLabel(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size)
        {
            if (rt == null)
            {
                return;
            }

            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(anchorMin.x < 0.5f ? 0f : (anchorMax.x > 0.5f ? 1f : 0.5f),
                anchorMin.y < 0.5f ? 0f : (anchorMax.y > 0.5f ? 1f : 0.5f));
            if (size == Vector2.zero && anchorMin == Vector2.zero && anchorMax == Vector2.one)
            {
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            else
            {
                rt.anchoredPosition = anchoredPos;
                rt.sizeDelta = size;
            }
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float size, FontStyles style)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = Color.white;
            return label;
        }

        private void RefreshAll()
        {
            if (factoryManager == null)
            {
                return;
            }

            RefreshLockProgress(factoryManager.CurrentLogProgress, factoryManager.UnlockRequiredLogs);
            RefreshPanels();
            RefreshCards();
            RefreshBottlenecks();
            RefreshBalance();
        }

        private void RefreshPanels()
        {
            bool unlocked = factoryManager != null && factoryManager.IsUnlocked;
            if (lockedPanel != null) lockedPanel.SetActive(!unlocked);
            if (unlockedPanel != null) unlockedPanel.SetActive(unlocked);
        }

        private void RefreshLockProgress(int current, int required)
        {
            required = Mathf.Max(1, required);
            current = Mathf.Clamp(current, 0, required);
            if (unlockProgressText != null)
            {
                unlockProgressText.text = $"{current} / {required}";
            }

            if (unlockProgressSlider != null)
            {
                unlockProgressSlider.minValue = 0f;
                unlockProgressSlider.maxValue = required;
                unlockProgressSlider.value = current;
            }
        }

        private void RefreshCards()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i] != null)
                {
                    _cards[i].Refresh();
                }
            }
        }

        private void RefreshBottlenecks()
        {
            if (bottleneckText == null || factoryManager == null)
            {
                return;
            }

            int total = factoryManager.CountBottlenecks(out int missing, out int full, out int jammed);
            if (total <= 0)
            {
                bottleneckText.text = "Flow clear";
                return;
            }

            bottleneckText.text = $"Bottlenecks: {missing} starved · {full} output-full · {jammed} jammed belts";
        }

        private void RefreshBalance()
        {
            if (balanceText == null || factoryManager == null || factoryManager.GameManager == null)
            {
                return;
            }

            balanceText.text = NumberFormatter.FormatCurrency(factoryManager.GameManager.Currency);
        }
    }
}
