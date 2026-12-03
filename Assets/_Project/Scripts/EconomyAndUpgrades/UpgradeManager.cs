using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.EconomyAndUpgrades
{
    public class UpgradeManager : MonoBehaviour, IStatProvider
    {
        [Header("References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private List<UpgradeDefinition> availableUpgrades = new List<UpgradeDefinition>();

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition upgradePurchasedCue;
        [SerializeField] private AudioCueDefinition purchaseFailedCue;

        private readonly Dictionary<UpgradeDefinition, int> _levels = new Dictionary<UpgradeDefinition, int>();
        private StatSnapshot _currentStats = StatSnapshot.Default;

        public IReadOnlyList<UpgradeDefinition> AvailableUpgrades => availableUpgrades;
        public StatSnapshot CurrentStats => _currentStats;

        public event Action<UpgradeDefinition, int> OnUpgradePurchased;
        public event Action<StatSnapshot> OnStatsChanged;

        private void Awake()
        {
            for (int i = 0; i < availableUpgrades.Count; i++)
            {
                UpgradeDefinition def = availableUpgrades[i];
                if (def != null && !_levels.ContainsKey(def))
                {
                    _levels[def] = 0;
                }
            }

            RecalculateStats();
        }

        public int GetLevel(UpgradeDefinition upgrade)
        {
            if (upgrade == null)
            {
                return 0;
            }

            return _levels.TryGetValue(upgrade, out int level) ? level : 0;
        }

        public bool IsMaxed(UpgradeDefinition upgrade)
        {
            if (upgrade == null)
            {
                return true;
            }

            return upgrade.IsCapped && GetLevel(upgrade) >= upgrade.MaxLevel;
        }

        public bool MeetsPrerequisite(UpgradeDefinition upgrade)
        {
            if (upgrade == null)
            {
                return false;
            }

            if (upgrade.PrerequisiteUpgrade == null || upgrade.PrerequisiteLevel <= 0)
            {
                return true;
            }

            return GetLevel(upgrade.PrerequisiteUpgrade) >= upgrade.PrerequisiteLevel;
        }

        public double GetNextCost(UpgradeDefinition upgrade)
        {
            if (upgrade == null)
            {
                return 0d;
            }

            return upgrade.GetCostForLevel(GetLevel(upgrade));
        }

        public bool CanPurchase(UpgradeDefinition upgrade)
        {
            if (upgrade == null || economyManager == null)
            {
                return false;
            }

            if (IsMaxed(upgrade) || !MeetsPrerequisite(upgrade))
            {
                return false;
            }

            return economyManager.CanAfford(GetNextCost(upgrade));
        }

        public bool TryPurchase(UpgradeDefinition upgrade)
        {
            if (!CanPurchase(upgrade))
            {
                if (audioChannel != null && purchaseFailedCue != null)
                {
                    audioChannel.RaisePlay2D(purchaseFailedCue);
                }
                return false;
            }

            double cost = GetNextCost(upgrade);
            if (!economyManager.TrySpend(cost))
            {
                return false;
            }

            int nextLevel = GetLevel(upgrade) + 1;
            _levels[upgrade] = nextLevel;

            RecalculateStats();

            if (audioChannel != null && upgradePurchasedCue != null)
            {
                audioChannel.RaisePlay2D(upgradePurchasedCue);
            }

            OnUpgradePurchased?.Invoke(upgrade, nextLevel);
            return true;
        }

        public Dictionary<string, int> GetSerializedLevels()
        {
            Dictionary<string, int> result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<UpgradeDefinition, int> kvp in _levels)
            {
                if (kvp.Key != null && kvp.Value > 0)
                {
                    string id = !string.IsNullOrEmpty(kvp.Key.UpgradeId) ? kvp.Key.UpgradeId : kvp.Key.name;
                    result[id] = kvp.Value;
                }
            }

            return result;
        }

        public void ApplyLoadedLevels(IReadOnlyDictionary<string, int> levelsById)
        {
            for (int i = 0; i < availableUpgrades.Count; i++)
            {
                UpgradeDefinition def = availableUpgrades[i];
                if (def == null) continue;
                string id = !string.IsNullOrEmpty(def.UpgradeId) ? def.UpgradeId : def.name;
                int loaded = 0;
                if (levelsById != null && levelsById.TryGetValue(id, out int val))
                {
                    loaded = Math.Max(0, val);
                    if (def.IsCapped)
                    {
                        loaded = Math.Min(loaded, def.MaxLevel);
                    }
                }

                _levels[def] = loaded;
            }

            RecalculateStats();
        }

        public void ResetToNewGame()
        {
            ApplyLoadedLevels(null);
        }

        private void RecalculateStats()
        {
            StatSnapshot snapshot = StatSnapshot.Default;

            foreach (KeyValuePair<UpgradeDefinition, int> kvp in _levels)
            {
                UpgradeDefinition def = kvp.Key;
                int level = kvp.Value;
                if (def == null || level <= 0)
                {
                    continue;
                }

                float totalEffect = def.GetTotalEffect(level);

                switch (def.StatType)
                {
                    case UpgradeStatType.ChopDamage:
                        if (def.IsAdditiveBonus)
                        {
                            snapshot.ChopDamageBonus += totalEffect;
                        }
                        else
                        {
                            snapshot.ChopDamageMultiplier += totalEffect;
                        }
                        break;

                    case UpgradeStatType.SwingSpeed:
                        snapshot.SwingSpeedMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.CritChance:
                        snapshot.CritChance = Mathf.Clamp01(snapshot.CritChance + totalEffect);
                        break;

                    case UpgradeStatType.CritMultiplier:
                        snapshot.CritMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.DebarkSpeed:
                        snapshot.DebarkSpeedMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.LogValueMultiplier:
                        snapshot.LogValueMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.MoveSpeed:
                        snapshot.MoveSpeedMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.MaxStamina:
                        snapshot.MaxStaminaBonus += totalEffect;
                        break;

                    case UpgradeStatType.CarryThrowForce:
                        snapshot.CarryThrowForceMultiplier += totalEffect;
                        break;

                    case UpgradeStatType.MachineSpeedMultiplier:
                        snapshot.MachineSpeedMultiplier += totalEffect;
                        break;
                }
            }

            _currentStats = snapshot;
            OnStatsChanged?.Invoke(_currentStats);
        }
    }
}
