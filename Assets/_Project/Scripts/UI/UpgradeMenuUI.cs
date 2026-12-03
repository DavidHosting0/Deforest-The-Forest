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
        [SerializeField] private Transform rowsContainer;
        [SerializeField] private UpgradeRowUI rowPrefab;
        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private Button closeButton;

        [Header("Input")]
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private KeyCode alternateToggleKey = KeyCode.B;
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<UpgradeRowUI> _spawnedRows = new List<UpgradeRowUI>();
        private bool _isOpen;

        public bool IsOpen => _isOpen;

        private void Awake()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(CloseMenu);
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

        private void Update()
        {
            if (GameInput.GetKeyDown(toggleKey) || GameInput.GetKeyDown(alternateToggleKey))
            {
                SetMenuOpen(!_isOpen);
            }
            else if (_isOpen && closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        public void OpenMenu()
        {
            SetMenuOpen(true);
        }

        public void CloseMenu()
        {
            SetMenuOpen(false);
        }

        public void SetMenuOpen(bool open)
        {
            _isOpen = open;

            if (menuRoot != null)
            {
                menuRoot.SetActive(_isOpen);
            }

            if (playerController != null)
            {
                playerController.SetInputLocked(_isOpen);
            }

            if (_isOpen)
            {
                RefreshAll();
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
                if (def == null)
                {
                    continue;
                }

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
