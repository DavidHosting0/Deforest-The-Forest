using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Shared offer-shop panel opened from world-space Tool Shop (<see cref="CampShop"/>) or <see cref="Garage"/> ([E]).
    /// Mirrors UpgradeMenuUI patterns: locks look/move, lists buy rows, formats costs with NumberFormatter.
    /// Tool buys stay here; stat upgrades open from separate <see cref="UpgradeStation"/> benches.
    /// </summary>
    public class CampShopUI : MonoBehaviour, ICampShopUi
    {
        [Header("Gameplay References")]
        [SerializeField] private CampShop campShop;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;

        [Header("UI References")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private Transform rowsContainer;
        [SerializeField] private CampShopRowUI rowPrefab;
        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button closeButton;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Input")]
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<CampShopRowUI> _spawnedRows = new List<CampShopRowUI>();
        private bool _isOpen;
        private IOfferShop _activeShop;
        private float _balancePunch;
        private float _balanceFlash;
        private Color _balanceBaseColor = UiJuice.Gold;

        public bool IsOpen => _isOpen;

        private void Awake()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(CloseMenu);
            }

            _activeShop = campShop;
            if (balanceText != null)
            {
                _balanceBaseColor = balanceText.color;
            }
        }

        private void OnEnable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged += HandleMoneyChanged;
            }

            BindShopEvents(_activeShop);
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
            }

            UnbindShopEvents(_activeShop);
        }

        private void OnDestroy()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(CloseMenu);
            }
        }

        private void Start()
        {
            if (_activeShop != null)
            {
                BuildRows(_activeShop);
            }

            SetMenuOpen(false);
        }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Update()
        {
            if (_isOpen && balanceText != null)
            {
                UiJuice.TickPunch(balanceText.rectTransform, ref _balancePunch, 2.8f, 0.18f);
                UiJuice.TickColorFlash(balanceText, _balanceBaseColor, ref _balanceFlash, 3.2f, Color.white);
            }

            if (!GameplayLive || !_isOpen)
            {
                return;
            }

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        public void OpenFromShop(IOfferShop shop)
        {
            if (shop == null || !GameplayLive)
            {
                return;
            }

            if (!ReferenceEquals(_activeShop, shop))
            {
                UnbindShopEvents(_activeShop);
                _activeShop = shop;
                if (shop is CampShop concreteCamp)
                {
                    campShop = concreteCamp;
                }

                BindShopEvents(_activeShop);
                BuildRows(_activeShop);
            }

            SetMenuOpen(true);
        }

        public void OpenMenu()
        {
            if (_activeShop == null)
            {
                _activeShop = campShop;
            }

            OpenFromShop(_activeShop);
        }

        public void CloseMenu()
        {
            SetMenuOpen(false);
        }

        public void SetMenuOpen(bool open)
        {
            if (open && !GameplayLive)
            {
                return;
            }

            bool wasOpen = _isOpen;
            _isOpen = open;

            if (menuRoot != null)
            {
                menuRoot.SetActive(_isOpen);
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(_isOpen || !GameplayLive);
            }

            if (_isOpen)
            {
                if (titleText != null)
                {
                    titleText.text = _activeShop != null ? _activeShop.ShopTitle : "Camp Shop";
                }

                RefreshAll();
            }
            else if (wasOpen)
            {
                _activeShop?.NotifyClosed();
            }
        }

        private void BindShopEvents(IOfferShop shop)
        {
            if (shop != null)
            {
                shop.OnOfferPurchased += HandleOfferPurchased;
            }
        }

        private void UnbindShopEvents(IOfferShop shop)
        {
            if (shop != null)
            {
                shop.OnOfferPurchased -= HandleOfferPurchased;
            }
        }

        private void BuildRows(IOfferShop shop)
        {
            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                if (_spawnedRows[i] != null)
                {
                    Destroy(_spawnedRows[i].gameObject);
                }
            }
            _spawnedRows.Clear();

            if (shop == null || rowPrefab == null || rowsContainer == null)
            {
                return;
            }

            IReadOnlyList<ShopOfferDefinition> offers = shop.Offers;
            for (int i = 0; i < offers.Count; i++)
            {
                ShopOfferDefinition offer = offers[i];
                if (offer == null)
                {
                    continue;
                }

                CampShopRowUI row = Instantiate(rowPrefab, rowsContainer, false);
                row.Bind(offer, shop);
                _spawnedRows.Add(row);
            }
        }

        private void HandleMoneyChanged(double balance, double delta)
        {
            if (balanceText != null)
            {
                balanceText.text = NumberFormatter.FormatCurrency(balance);
            }

            if (_isOpen && delta < 0d)
            {
                _balancePunch = 1f;
                _balanceFlash = 1f;
                if (balanceText != null)
                {
                    RectTransform parent = balanceText.rectTransform.parent as RectTransform;
                    if (parent != null)
                    {
                        Vector2 pop = balanceText.rectTransform.anchoredPosition + new Vector2(-40f, -28f);
                        UiJuice.SpawnFloatingLabel(parent, pop, UiJuice.FormatDeltaCurrency(delta), UiJuice.SpendAmber, 28f);
                        UiJuice.SpawnSparkBurst(parent, pop, UiJuice.Gold, 10);
                    }
                }
            }

            if (_isOpen)
            {
                RefreshRows();
            }
        }

        private void HandleOfferPurchased(ShopOfferDefinition offer, int ownedCount)
        {
            RefreshAll();
            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                CampShopRowUI row = _spawnedRows[i];
                if (row != null && ReferenceEquals(row.BoundOffer, offer))
                {
                    row.PlayPurchaseJuice();
                }
            }

            _balancePunch = 1f;
            _balanceFlash = 1f;
        }

        private void RefreshAll()
        {
            if (balanceText != null && economyManager != null)
            {
                balanceText.text = NumberFormatter.FormatCurrency(economyManager.CurrentMoney);
            }

            RefreshRows();
        }

        private void RefreshRows()
        {
            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                if (_spawnedRows[i] != null)
                {
                    _spawnedRows[i].Refresh();
                }
            }
        }
    }
}
