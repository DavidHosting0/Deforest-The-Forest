using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>
    /// World-space upgrade table. Interact with [E] to open the linked upgrade UI for this station's tools/stats.
    /// Purchases go through <see cref="UpgradeManager"/> (same costs as the old Tab menu).
    /// </summary>
    public class UpgradeStation : MonoBehaviour, IInteractable, IUpgradeStation
    {
        [Header("Station")]
        [SerializeField] private string stationTitle = "Upgrade Bench";
        [SerializeField] private string interactionPrompt = "[E] Open  ·  Upgrade Bench";
        [SerializeField] private List<UpgradeDefinition> stationUpgrades = new List<UpgradeDefinition>();

        [Header("References")]
        [SerializeField] private UpgradeManager upgradeManager;

        [Header("UI")]
        [Tooltip("Assigned UpgradeMenuUI; opened on Interact.")]
        [SerializeField] private MonoBehaviour upgradeUiBehaviour;

        private IUpgradeStationUi _upgradeUi;

        public string StationTitle => stationTitle;
        public IReadOnlyList<UpgradeDefinition> StationUpgrades => stationUpgrades;
        public UpgradeManager UpgradeManager => upgradeManager;
        public string InteractionPrompt => interactionPrompt;

        public event Action Opened;
        public event Action Closed;

        private void Awake()
        {
            _upgradeUi = upgradeUiBehaviour as IUpgradeStationUi;
        }

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null && stationUpgrades != null && stationUpgrades.Count > 0;
        }

        public void Interact(GameObject interactor)
        {
            OpenStation();
        }

        public void OpenStation()
        {
            if (_upgradeUi == null)
            {
                _upgradeUi = upgradeUiBehaviour as IUpgradeStationUi;
            }

            _upgradeUi?.OpenFromStation(this);
            Opened?.Invoke();
        }

        public void NotifyClosed()
        {
            Closed?.Invoke();
        }
    }

    /// <summary>Station contract for the shared upgrade panel.</summary>
    public interface IUpgradeStation
    {
        string StationTitle { get; }
        IReadOnlyList<UpgradeDefinition> StationUpgrades { get; }
        UpgradeManager UpgradeManager { get; }

        event Action Opened;
        event Action Closed;

        void NotifyClosed();
    }

    /// <summary>UI bridge so stations open without a hard UI assembly cycle beyond MonoBehaviour refs.</summary>
    public interface IUpgradeStationUi
    {
        void OpenFromStation(IUpgradeStation station);
    }
}
