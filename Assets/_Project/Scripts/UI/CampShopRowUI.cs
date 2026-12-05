using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Machines;

namespace DeforestTheForest.UI
{
    public class CampShopRowUI : MonoBehaviour
    {
        [Header("UI Elements")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private TMP_Text costText;
        [SerializeField] private Image iconImage;
        [SerializeField] private Button buyButton;

        private ShopOfferDefinition _offer;
        private IOfferShop _shop;
        private float _punch;
        private Vector3 _baseScale = Vector3.one;

        private void Awake()
        {
            _baseScale = transform.localScale;
        }

        private void Update()
        {
            if (_punch <= 0f)
            {
                return;
            }

            _punch = Mathf.MoveTowards(_punch, 0f, Time.deltaTime * 3.2f);
            float scale = 1f + Mathf.Sin(_punch * Mathf.PI) * 0.08f;
            transform.localScale = _baseScale * scale;
        }

        private void OnDestroy()
        {
            if (buyButton != null)
            {
                buyButton.onClick.RemoveListener(HandleBuyClicked);
            }
        }

        public ShopOfferDefinition BoundOffer => _offer;

        public void PlayPurchaseJuice()
        {
            _punch = 1f;
            if (costText != null)
            {
                costText.color = UiJuice.Gold;
            }
        }

        public void Bind(ShopOfferDefinition offer, IOfferShop shop)
        {
            _offer = offer;
            _shop = shop;

            if (titleText != null)
            {
                titleText.text = offer != null ? offer.DisplayName : string.Empty;
            }

            if (descriptionText != null)
            {
                descriptionText.text = offer != null ? offer.Description : string.Empty;
            }

            if (iconImage != null)
            {
                bool hasIcon = offer != null && offer.Icon != null;
                iconImage.enabled = hasIcon;
                if (hasIcon)
                {
                    iconImage.sprite = offer.Icon;
                }
            }

            if (buyButton != null)
            {
                buyButton.onClick.RemoveListener(HandleBuyClicked);
                buyButton.onClick.AddListener(HandleBuyClicked);
            }

            Refresh();
        }

        public void Refresh()
        {
            if (_offer == null || _shop == null)
            {
                return;
            }

            bool soldOut = _shop.IsSoldOut(_offer);
            int owned = _shop.GetOwnedCount(_offer);

            if (statusText != null)
            {
                if (_offer.OfferKind == ShopOfferKind.Building)
                {
                    int pending = GarageManager.Instance != null ? GarageManager.Instance.PendingPlacements : 0;
                    if (pending > 0)
                    {
                        statusText.text = $"Inventar ×{pending}";
                    }
                    else if (owned > 0)
                    {
                        statusText.text = $"Platziert {owned}";
                    }
                    else
                    {
                        statusText.text = "Gebaeude";
                    }
                }
                else if (soldOut)
                {
                    statusText.text = "Owned";
                }
                else if (_offer.MaxPurchases > 1)
                {
                    statusText.text = $"Owned {owned}/{_offer.MaxPurchases}";
                }
                else if (_offer.OfferKind == ShopOfferKind.Vehicle && _offer.UnlockVehicle != null)
                {
                    statusText.text = _offer.UnlockVehicle.Role == VehicleRole.TreeFell
                        ? "Tree-Fell"
                        : "Transport";
                }
                else
                {
                    statusText.text = _offer.OfferKind == ShopOfferKind.Vehicle ? "Transport" : "Tool";
                }
            }

            if (costText != null)
            {
                costText.text = soldOut ? "OWNED" : NumberFormatter.FormatCurrency(_shop.GetNextCost(_offer));
            }

            if (buyButton != null)
            {
                bool canBuy = _shop.CanPurchase(_offer);
                buyButton.interactable = canBuy;
                UiTheme.StyleButton(buyButton, canBuy && !soldOut, null, null);
                if (soldOut)
                {
                    buyButton.colors = UiTheme.SecondaryButtonColors();
                }
            }

            Image rowBg = GetComponent<Image>();
            if (rowBg != null)
            {
                rowBg.color = soldOut ? UiTheme.WellFill : UiTheme.RowFill;
            }
        }

        private void HandleBuyClicked()
        {
            if (_shop != null && _offer != null)
            {
                _shop.TryPurchase(_offer);
            }
        }
    }
}
