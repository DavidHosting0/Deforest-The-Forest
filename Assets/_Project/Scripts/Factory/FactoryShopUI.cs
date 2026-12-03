using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;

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

        public bool IsOpen => _isOpen;

        private void Awake()
        {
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
            RebuildCards();
            RefreshAll();
            SetOpen(false);
        }

        private void Update()
        {
            if (!_isOpen)
            {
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
            SetOpen(true);
            RefreshAll();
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
            _isOpen = open;
            if (menuRoot != null)
            {
                menuRoot.SetActive(open);
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(open);
            }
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

        private void HandleUnlocked() => RefreshAll();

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

        private void HandleMachinePurchased(ProcessingMachine _) => RefreshCards();
        private void HandleBeltPurchased(ConveyorLine _) => RefreshCards();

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
                return;
            }

            FactoryMachineCatalogEntry[] machines = config.Machines;
            if (machines != null)
            {
                for (int i = 0; i < machines.Length; i++)
                {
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
                    FactoryShopCardUI card = CreateCard();
                    if (card == null) break;
                    card.BindBelt(factoryManager, belts[i]);
                    _cards.Add(card);
                }
            }
        }

        private FactoryShopCardUI CreateCard()
        {
            if (cardPrefab != null)
            {
                return Instantiate(cardPrefab, cardsContainer);
            }

            // Runtime fallback card so the panel works before prefabs exist.
            GameObject go = new GameObject("FactoryShopCard", typeof(RectTransform));
            go.transform.SetParent(cardsContainer, false);
            FactoryShopCardUI card = go.AddComponent<FactoryShopCardUI>();

            TMP_Text title = CreateLabel(go.transform, "Title", "Machine", 18f, FontStyles.Bold);
            TMP_Text desc = CreateLabel(go.transform, "Description", string.Empty, 14f, FontStyles.Normal);
            TMP_Text cost = CreateLabel(go.transform, "Cost", "$0", 16f, FontStyles.Bold);
            TMP_Text owned = CreateLabel(go.transform, "Owned", "Owned 0", 14f, FontStyles.Normal);
            TMP_Text category = CreateLabel(go.transform, "Category", "Machine", 12f, FontStyles.Italic);

            GameObject buttonGo = new GameObject("BuyButton", typeof(RectTransform), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(go.transform, false);
            Button button = buttonGo.GetComponent<Button>();
            CreateLabel(buttonGo.transform, "Label", "Buy", 16f, FontStyles.Bold);

            card.RuntimeInject(title, desc, cost, owned, category, null, button);
            return card;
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
