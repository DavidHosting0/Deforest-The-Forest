using System;
using UnityEngine;
using UnityEngine.Events;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EconomyAndUpgrades
{
    [RequireComponent(typeof(Collider))]
    public class SellZone : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private UpgradeManager upgradeManager;

        [Header("Behavior")]
        [Tooltip("If false, logs must be dropped inside the SellZone before selling so walking through does not snatch held items.")]
        [SerializeField] private bool sellHeldItems = false;

        [Header("Feedback")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition sellCue;
        [SerializeField] private GameObject sellVfxPrefab;
        [SerializeField] private Transform feedbackSpawnPoint;
        [SerializeField] private float vfxLifetime = 2f;

        [Header("Events")]
        [SerializeField] private UnityEvent<double> onItemSoldValue;

        [Header("Aggregation")]
        [Tooltip("Optional primary drop-off that also receives this zone's log-stem count (Garage / Factory unlocks watch the primary zone).")]
        [SerializeField] private SellZone countTowards;

        private int _logStemsDeposited;

        /// <summary>Number of <see cref="LogPiece"/> stems sold through this drop-off pad.</summary>
        public int LogStemsDeposited => _logStemsDeposited;

        public event Action<string, double, Vector3> OnItemSold;
        /// <summary>Fires after each log stem deposit with the running total.</summary>
        public event Action<int> OnLogStemDeposited;

        /// <summary>
        /// DEV/cheat helper: bumps the deposited stem counter and notifies listeners (e.g. Garage unlock).
        /// No-op outside Editor / Development builds.
        /// </summary>
        public void DebugAddLogStems(int count)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (count <= 0)
            {
                return;
            }

            _logStemsDeposited += count;
            OnLogStemDeposited?.Invoke(_logStemsDeposited);
#endif
        }

        /// <summary>Counts stems sold elsewhere (secondary drop-off zones, conveyor sell ports) toward this zone's unlock counter.</summary>
        public void RegisterLogStemDeposits(int count)
        {
            if (count <= 0)
            {
                return;
            }

            _logStemsDeposited += count;
            OnLogStemDeposited?.Invoke(_logStemsDeposited);
        }

        private void Reset()
        {
            Collider col = GetComponent<Collider>();
            if (col != null)
            {
                col.isTrigger = true;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            TrySellCollider(other);
        }

        private void OnTriggerStay(Collider other)
        {
            TrySellCollider(other);
        }

        private void TrySellCollider(Collider other)
        {
            if (economyManager == null)
            {
                return;
            }

            ISellable sellable = other.GetComponentInParent<ISellable>();
            if (sellable == null || !sellable.CanBeSold)
            {
                return;
            }

            if (!sellHeldItems)
            {
                IHoldable holdable = other.GetComponentInParent<IHoldable>();
                if (holdable != null && holdable.IsHeld)
                {
                    return;
                }
            }

            float valueMultiplier = upgradeManager != null
                ? upgradeManager.CurrentStats.LogValueMultiplier
                : 1f;

            double earned = sellable.GetSaleValue(valueMultiplier);
            string itemName = sellable.DisplayName;
            Vector3 feedbackPos = feedbackSpawnPoint != null
                ? feedbackSpawnPoint.position
                : other.bounds.center + Vector3.up * 0.5f;

            LogPiece logStem = other.GetComponentInParent<LogPiece>();
            LogTrunk logTrunk = logStem == null ? other.GetComponentInParent<LogTrunk>() : null;
            int stemCount = logStem != null
                ? 1
                : (logTrunk != null ? Mathf.Max(1, logTrunk.RemainingPieces) : 0);
            sellable.OnSold();

            if (earned > 0d)
            {
                economyManager.AddMoney(earned, itemName, feedbackPos);
            }

            if (stemCount > 0)
            {
                _logStemsDeposited += stemCount;
                OnLogStemDeposited?.Invoke(_logStemsDeposited);
                if (countTowards != null && countTowards != this)
                {
                    countTowards.RegisterLogStemDeposits(stemCount);
                }
            }

            if (sellVfxPrefab != null)
            {
                GameObject vfx = Instantiate(sellVfxPrefab, feedbackPos, Quaternion.identity);
                Destroy(vfx, vfxLifetime);
            }

            if (audioChannel != null && sellCue != null)
            {
                audioChannel.RaisePlayAtPoint(sellCue, feedbackPos);
            }

            onItemSoldValue?.Invoke(earned);
            OnItemSold?.Invoke(itemName, earned, feedbackPos);
        }
    }
}
