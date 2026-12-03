using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;

namespace DeforestTheForest.UI
{
    public class UpgradeMenuUI : MonoBehaviour
    {
        [Header("Gameplay References")]
        [SerializeField] private UpgradeManager upgradeManager;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private FirstPersonController playerController;

        [Header("UI References")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private CanvasGroup menuCanvasGroup;
        [SerializeField] private RectTransform modalCard;
        [SerializeField] private Transform rowsContainer;
        [SerializeField] private UpgradeRowUI rowPrefab;
        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private Button closeButton;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Input")]
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private KeyCode alternateToggleKey = KeyCode.B;
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<UpgradeRowUI> _spawnedRows = new List<UpgradeRowUI>();
        private bool _isOpen;
        private float _animProgress;

        public bool IsOpen => _isOpen;

        private void Awake()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(CloseMenu);
            }

            if (menuRoot != null && menuCanvasGroup == null)
            {
                menuCanvasGroup = menuRoot.GetComponent<CanvasGroup>();
            }
        }

        private void OnEnable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged += HandleMoneyChanged;
            }

            if (upgradeManager != null)
            {
                upgradeManager.OnUpgradePurchased += HandleUpgradePurchased;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
            }

            if (upgradeManager != null)
            {
                upgradeManager.OnUpgradePurchased -= HandleUpgradePurchased;
            }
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
            BuildRows();
            SetMenuOpen(false);
        }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Update()
        {
            AnimateModal();

            if (!GameplayLive)
            {
                return;
            }

            if (GameInput.GetKeyDown(toggleKey) || GameInput.GetKeyDown(alternateToggleKey))
            {
                SetMenuOpen(!_isOpen);
            }
            else if (_isOpen && closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        public void OpenMenu() => SetMenuOpen(true);
        public void CloseMenu() => SetMenuOpen(false);

        public void SetMenuOpen(bool open)
        {
            if (open && !GameplayLive)
            {
                return;
            }

            _isOpen = open;

            if (menuRoot != null)
            {
                if (_isOpen)
                {
                    menuRoot.SetActive(true);
                    _animProgress = 0f;
                }
                else if (menuCanvasGroup == null)
                {
                    menuRoot.SetActive(false);
                }
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(_isOpen || !GameplayLive);
            }

            if (_isOpen)
            {
                RefreshAll();
            }
        }

        private void AnimateModal()
        {
            if (menuRoot == null || menuCanvasGroup == null)
            {
                return;
            }

            float target = _isOpen ? 1f : 0f;
            if (Mathf.Approximately(_animProgress, target))
            {
                if (!_isOpen && menuRoot.activeSelf)
                {
                    menuRoot.SetActive(false);
                }

                return;
            }

            _animProgress = Mathf.MoveTowards(_animProgress, target, Time.unscaledDeltaTime * 7.5f);
            float eased = _animProgress * _animProgress * (3f - 2f * _animProgress);
            menuCanvasGroup.alpha = eased;
            menuCanvasGroup.interactable = _isOpen;
            menuCanvasGroup.blocksRaycasts = _isOpen;

            if (modalCard != null)
            {
                float s = Mathf.Lerp(0.94f, 1f, eased);
                modalCard.localScale = new Vector3(s, s, 1f);
            }

            if (!_isOpen && _animProgress <= 0.001f)
            {
                menuRoot.SetActive(false);
            }
        }

        private void BuildRows()
        {
            if (upgradeManager == null || rowPrefab == null || rowsContainer == null)
            {
                return;
            }

            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                if (_spawnedRows[i] != null)
                {
                    Destroy(_spawnedRows[i].gameObject);
                }
            }
            _spawnedRows.Clear();

            IReadOnlyList<UpgradeDefinition> upgrades = upgradeManager.AvailableUpgrades;
            for (int i = 0; i < upgrades.Count; i++)
            {
                UpgradeDefinition def = upgrades[i];
                if (def == null) continue;

                UpgradeRowUI row = Instantiate(rowPrefab, rowsContainer, false);
                row.Bind(def, upgradeManager);
                _spawnedRows.Add(row);
            }
        }

        private void HandleMoneyChanged(double balance, double delta)
        {
            if (balanceText != null)
            {
                balanceText.text = CurrencyFormatter.Format(balance);
            }

            if (_isOpen)
            {
                RefreshRows();
            }
        }

        private void HandleUpgradePurchased(UpgradeDefinition upgrade, int newLevel)
        {
            RefreshAll();
        }

        private void RefreshAll()
        {
            if (balanceText != null && economyManager != null)
            {
                balanceText.text = CurrencyFormatter.Format(economyManager.CurrentMoney);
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
