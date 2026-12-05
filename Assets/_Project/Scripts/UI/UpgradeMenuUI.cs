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
    /// Upgrade panel opened from world-space <see cref="UpgradeStation"/> benches ([E]).
    /// Hotkey toggle (Tab/B) is disabled by default so upgrades require walking to a station.
    /// </summary>
    public class UpgradeMenuUI : MonoBehaviour, IUpgradeStationUi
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
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button closeButton;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Input")]
        [Tooltip("When false (default), hotkeys do not open upgrades — walk to a world station instead.")]
        [SerializeField] private bool allowHotkeyToggle = false;
        [SerializeField] private KeyCode toggleKey = KeyCode.Tab;
        [SerializeField] private KeyCode alternateToggleKey = KeyCode.None;
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<UpgradeRowUI> _spawnedRows = new List<UpgradeRowUI>();
        private bool _isOpen;
        private float _animProgress;
        private IUpgradeStation _activeStation;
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

            if (menuRoot != null && menuCanvasGroup == null)
            {
                menuCanvasGroup = menuRoot.GetComponent<CanvasGroup>();
            }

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
            SetMenuOpen(false);
        }

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Update()
        {
            AnimateModal();

            if (_isOpen && balanceText != null)
            {
                UiJuice.TickPunch(balanceText.rectTransform, ref _balancePunch, 2.8f, 0.18f);
                UiJuice.TickColorFlash(balanceText, _balanceBaseColor, ref _balanceFlash, 3.2f, Color.white);
            }

            if (!GameplayLive)
            {
                return;
            }

            if (allowHotkeyToggle && (GameInput.GetKeyDown(toggleKey) || GameInput.GetKeyDown(alternateToggleKey)))
            {
                if (_isOpen)
                {
                    CloseMenu();
                }
                else
                {
                    OpenAllUpgradesFallback();
                }
            }
            else if (_isOpen && closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                CloseMenu();
            }
        }

        public void OpenFromStation(IUpgradeStation station)
        {
            if (station == null || !GameplayLive)
            {
                return;
            }

            _activeStation = station;
            if (station.UpgradeManager != null)
            {
                upgradeManager = station.UpgradeManager;
            }

            BuildRows(station.StationUpgrades);
            SetMenuOpen(true);
        }

        public void OpenMenu()
        {
            if (_activeStation != null)
            {
                OpenFromStation(_activeStation);
                return;
            }

            OpenAllUpgradesFallback();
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
                if (titleText != null)
                {
                    titleText.text = _activeStation != null ? _activeStation.StationTitle : "Upgrades";
                }

                RefreshAll();
            }
            else if (wasOpen)
            {
                _activeStation?.NotifyClosed();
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


        private void OpenAllUpgradesFallback()
        {
            if (upgradeManager == null || !GameplayLive)
            {
                return;
            }

            _activeStation = null;
            BuildRows(upgradeManager.AvailableUpgrades);
            SetMenuOpen(true);
        }

        private void BuildRows(IReadOnlyList<UpgradeDefinition> upgrades)
        {
            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                if (_spawnedRows[i] != null)
                {
                    Destroy(_spawnedRows[i].gameObject);
                }
            }
            _spawnedRows.Clear();

            if (upgrades == null || rowPrefab == null || rowsContainer == null || upgradeManager == null)
            {
                return;
            }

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
                balanceText.text = NumberFormatter.FormatCurrency(balance);
            }

            if (_isOpen && delta < 0d && balanceText != null)
            {
                _balancePunch = 1f;
                _balanceFlash = 1f;
                RectTransform parent = balanceText.rectTransform.parent as RectTransform;
                if (parent != null)
                {
                    Vector2 pop = balanceText.rectTransform.anchoredPosition + new Vector2(-40f, -28f);
                    UiJuice.SpawnFloatingLabel(parent, pop, UiJuice.FormatDeltaCurrency(delta), UiJuice.SpendAmber, 28f);
                    UiJuice.SpawnSparkBurst(parent, pop, UiJuice.Gold, 10);
                }
            }

            if (_isOpen)
            {
                RefreshRows();
            }
        }

        private void HandleUpgradePurchased(UpgradeDefinition upgrade, int newLevel)
        {
            RefreshAll();
            for (int i = 0; i < _spawnedRows.Count; i++)
            {
                UpgradeRowUI row = _spawnedRows[i];
                if (row != null && ReferenceEquals(row.BoundDefinition, upgrade))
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
