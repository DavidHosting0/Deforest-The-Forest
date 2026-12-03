using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.UI
{
    public class UpgradeRowUI : MonoBehaviour
    {
        [Header("UI Elements")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text levelText;
        [SerializeField] private TMP_Text costText;
        [SerializeField] private Image iconImage;
        [SerializeField] private Image cardBackground;
        [SerializeField] private Image borderImage;
        [SerializeField] private Button buyButton;

        private UpgradeDefinition _definition;
        private UpgradeManager _upgradeManager;
        private float _purchasePunch;

        private void OnDestroy()
        {
            if (buyButton != null)
            {
                buyButton.onClick.RemoveListener(HandleBuyClicked);
            }
        }

        private void Update()
        {
            if (_purchasePunch > 0f)
            {
                _purchasePunch = Mathf.MoveTowards(_purchasePunch, 0f, Time.unscaledDeltaTime * 4f);
                float s = 1f + Mathf.Sin(_purchasePunch * Mathf.PI) * 0.03f;
                transform.localScale = new Vector3(s, s, 1f);
            }
        }

        public UpgradeDefinition BoundDefinition => _definition;

        public void PlayPurchaseJuice()
        {
            _purchasePunch = 1f;
        }

        public void Bind(UpgradeDefinition definition, UpgradeManager upgradeManager)
        {
            _definition = definition;
            _upgradeManager = upgradeManager;

            if (titleText != null)
            {
                titleText.text = definition != null ? definition.DisplayName : string.Empty;
            }

            if (descriptionText != null)
            {
                descriptionText.text = definition != null ? definition.Description : string.Empty;
            }

            if (iconImage != null)
            {
                bool hasIcon = definition != null && definition.Icon != null;
                iconImage.enabled = hasIcon;
                if (hasIcon)
                {
                    iconImage.sprite = definition.Icon;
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
            if (_definition == null || _upgradeManager == null)
            {
                return;
            }

            int level = _upgradeManager.GetLevel(_definition);
            bool isMaxed = _upgradeManager.IsMaxed(_definition);
            bool meetsPrereq = _upgradeManager.MeetsPrerequisite(_definition);
            bool canBuy = _upgradeManager.CanPurchase(_definition);

            if (levelText != null)
            {
                levelText.text = _definition.IsCapped
                    ? $"LV. {level} / {_definition.MaxLevel}"
                    : $"LV. {level}";
                levelText.color = isMaxed ? UiTheme.AccentEmerald : UiTheme.AccentTeal;
            }

            if (costText != null)
            {
                if (isMaxed)
                {
                    costText.text = "MAXED";
                    costText.color = UiTheme.AccentEmerald;
                }
                else if (!meetsPrereq && _definition.PrerequisiteUpgrade != null)
                {
                    costText.text = $"LOCKED";
                    costText.color = UiTheme.TextMuted;
                }
                else
                {
                    costText.text = CurrencyFormatter.Format(_upgradeManager.GetNextCost(_definition));
                    costText.color = canBuy ? UiTheme.TextOnAccent : UiTheme.TextSecondary;
                }
            }

            if (buyButton != null)
            {
                buyButton.interactable = canBuy;
                buyButton.colors = isMaxed
                    ? UiTheme.SecondaryButtonColors()
                    : (canBuy ? UiTheme.PrimaryButtonColors() : UiTheme.SecondaryButtonColors());
            }

            if (borderImage != null)
            {
                borderImage.color = isMaxed
                    ? new Color(UiTheme.AccentEmerald.r, UiTheme.AccentEmerald.g, UiTheme.AccentEmerald.b, 0.45f)
                    : (canBuy ? UiTheme.BorderGold : UiTheme.BorderSubtle);
            }

            if (cardBackground != null)
            {
                cardBackground.color = canBuy
                    ? UiTheme.PanelElevated
                    : new Color(0.06f, 0.095f, 0.08f, 0.88f);
            }
        }

        private void HandleBuyClicked()
        {
            if (_upgradeManager != null && _definition != null && _upgradeManager.TryPurchase(_definition))
            {
                _purchasePunch = 1f;
            }
        }
    }
}
