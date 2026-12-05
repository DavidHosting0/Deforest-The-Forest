using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.UI;

namespace DeForest.Factory
{
    /// <summary>Single industry shop card (machine or belt) bound by <see cref="FactoryShopUI"/>.</summary>
    public class FactoryShopCardUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text costText;
        [SerializeField] private TMP_Text ownedText;
        [SerializeField] private TMP_Text categoryText;
        [SerializeField] private Image iconImage;
        [SerializeField] private Button buyButton;

        private FactoryManager _manager;
        private FactoryShopCategory _category;
        private string _catalogId;
        private bool _isMachine;

        private void OnDestroy()
        {
            if (buyButton != null)
            {
                buyButton.onClick.RemoveListener(HandleBuy);
            }
        }

        public void BindMachine(FactoryManager manager, FactoryMachineCatalogEntry entry)
        {
            _manager = manager;
            _category = FactoryShopCategory.Machine;
            _catalogId = entry.machineId;
            _isMachine = true;
            ApplyCommon(entry.displayName, entry.description, entry.icon, "Machine");
            WireButton();
            Refresh();
        }

        public void BindBelt(FactoryManager manager, FactoryBeltCatalogEntry entry)
        {
            _manager = manager;
            _category = FactoryShopCategory.Belt;
            _catalogId = entry.beltId;
            _isMachine = false;
            ApplyCommon(entry.displayName, entry.description, entry.icon, entry.tier.ToString());
            WireButton();
            Refresh();
        }

        public void Refresh()
        {
            if (_manager == null || string.IsNullOrEmpty(_catalogId))
            {
                return;
            }

            bool isMachine = _category == FactoryShopCategory.Machine || _isMachine;
            double cost = isMachine
                ? _manager.GetMachinePurchaseCost(_catalogId)
                : _manager.GetBeltPurchaseCost(_catalogId);
            int stock = isMachine
                ? _manager.GetInventoryMachineCount(_catalogId)
                : _manager.GetInventoryBeltCount(_catalogId);
            int owned = isMachine
                ? _manager.GetOwnedMachineCount(_catalogId)
                : _manager.GetOwnedBeltCount(_catalogId);

            if (costText != null)
            {
                costText.text = NumberFormatter.FormatCurrency(cost);
            }

            if (ownedText != null)
            {
                ownedText.text = stock > 0 ? $"Stock {stock}" : $"Owned {owned}";
            }

            bool unlocked = _manager.IsUnlocked;
            bool canAfford = _manager.GameManager != null && _manager.GameManager.Currency >= cost;
            if (buyButton != null)
            {
                bool canBuy = unlocked && canAfford;
                buyButton.interactable = canBuy;
                UiTheme.StyleButton(buyButton, canBuy, null, null);
            }

            if (costText != null)
            {
                costText.color = canAfford ? UiTheme.AccentGold : UiTheme.TextMuted;
            }

            Image cardBg = GetComponent<Image>();
            if (cardBg != null)
            {
                cardBg.color = canAfford ? UiTheme.RowFill : UiTheme.WellFill;
            }
        }

        private void ApplyCommon(string title, string description, Sprite icon, string category)
        {
            if (titleText != null) titleText.text = title ?? string.Empty;
            if (descriptionText != null) descriptionText.text = description ?? string.Empty;
            if (categoryText != null) categoryText.text = category ?? string.Empty;
            if (iconImage != null)
            {
                bool has = icon != null;
                iconImage.enabled = has;
                if (has) iconImage.sprite = icon;
            }
        }

        private void WireButton()
        {
            if (buyButton == null)
            {
                return;
            }

            buyButton.onClick.RemoveListener(HandleBuy);
            buyButton.onClick.AddListener(HandleBuy);
        }

        private void HandleBuy()
        {
            if (_manager == null || string.IsNullOrEmpty(_catalogId))
            {
                return;
            }

            if (_category == FactoryShopCategory.Machine || _isMachine)
            {
                _manager.TryPurchaseMachine(_catalogId);
            }
            else
            {
                _manager.TryPurchaseBelt(_catalogId);
            }

            Refresh();
        }

        /// <summary>Used by runtime-built fallback cards before prefab wiring exists.</summary>
        public void RuntimeInject(
            TMP_Text title,
            TMP_Text description,
            TMP_Text cost,
            TMP_Text owned,
            TMP_Text category,
            Image icon,
            Button buy)
        {
            titleText = title;
            descriptionText = description;
            costText = cost;
            ownedText = owned;
            categoryText = category;
            iconImage = icon;
            buyButton = buy;
        }
    }
}
