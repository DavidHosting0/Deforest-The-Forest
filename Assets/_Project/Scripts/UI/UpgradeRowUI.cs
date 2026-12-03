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
        [SerializeField] private Button buyButton;

        private UpgradeDefinition _definition;
        private UpgradeManager _upgradeManager;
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

        public UpgradeDefinition BoundDefinition => _definition;

        public void PlayPurchaseJuice()
        {
            _punch = 1f;
            if (costText != null)
            {
                costText.color = UiJuice.Gold;
            }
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

            if (levelText != null)
            {
                levelText.text = _definition.IsCapped
                    ? $"Lv. {level} / {_definition.MaxLevel}"
                    : $"Lv. {level}";
            }

            if (costText != null)
            {
                if (isMaxed)
                {
                    costText.text = "MAX";
                }
                else if (!meetsPrereq && _definition.PrerequisiteUpgrade != null)
                {
                    costText.text = $"Req: {_definition.PrerequisiteUpgrade.DisplayName} Lv.{_definition.PrerequisiteLevel}";
                }
                else
                {
                    costText.text = NumberFormatter.FormatCurrency(_upgradeManager.GetNextCost(_definition));
                }
            }

            if (buyButton != null)
            {
                buyButton.interactable = _upgradeManager.CanPurchase(_definition);
            }
        }

        private void HandleBuyClicked()
        {
            if (_upgradeManager != null && _definition != null)
            {
                _upgradeManager.TryPurchase(_definition);
            }
        }
    }
}
