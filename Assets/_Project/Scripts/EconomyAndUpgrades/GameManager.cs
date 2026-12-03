using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>
    /// Central runtime hub for currency (via EconomyManager), resources, XP, and scaled costs.
    /// Assign references in the inspector — do not use FindObjectOfType.
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Existing economy service for double currency. Required — assign on the GameManagers object.")]
        [SerializeField] private EconomyManager economyManager;

        [Tooltip("Optional offline save stub on the same managers object.")]
        [SerializeField] private SaveSystem saveSystem;

        [Header("Starting Progression")]
        [Tooltip("Starting player level (XP curve uses Floor(100 * level^1.6)).")]
        [Min(0)]
        [SerializeField] private int startingLevel = 1;

        [Tooltip("Starting XP toward the next level.")]
        [Min(0f)]
        [SerializeField] private double startingXp;

        [Header("Starting Resources")]
        [Tooltip("Optional resource id/amount pairs applied on Awake (e.g. raw_log).")]
        [SerializeField] private List<ResourceAmount> startingResources = new List<ResourceAmount>();

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition xpGainCue;
        [SerializeField] private AudioCueDefinition levelUpCue;

        private readonly Dictionary<string, double> _resources = new Dictionary<string, double>(StringComparer.Ordinal);
        private int _level;
        private double _xp;
        private double _lifetimeXp;

        public EconomyManager Economy => economyManager;
        public SaveSystem SaveSystem => saveSystem;
        public double Currency => economyManager != null ? economyManager.CurrentMoney : 0d;
        public int Level => _level;
        public double Xp => _xp;
        public double LifetimeXp => _lifetimeXp;
        public double XpRequiredForNextLevel => ProgressionFormulas.GetXpRequiredForLevel(_level + 1);
        public IReadOnlyDictionary<string, double> Resources => _resources;

        public event Action<double, double> OnCurrencyChanged;
        public event Action<string, double> OnResourceChanged;
        public event Action<double, double> OnXpChanged;
        /// <summary>Fired with (currentXp, required, gainedAmount) after each XP grant.</summary>
        public event Action<double, double, double> OnXpGained;
        public event Action<int> OnLevelChanged;
        /// <summary>Fired once per level gained inside a single AddXp call (may fire multiple times).</summary>
        public event Action<int> OnLevelUp;

        [Serializable]
        public struct ResourceAmount
        {
            [Tooltip("Resource id matching a recipe or inventory key (e.g. raw_log).")]
            public string resourceId;

            [Tooltip("Starting amount as double for large incremental stacks.")]
            public double amount;
        }

        private void OnValidate()
        {
            if (startingLevel < 0) startingLevel = 0;
            if (startingXp < 0d) startingXp = 0d;
        }

        private void Awake()
        {
            if (economyManager == null)
            {
                Debug.LogError("[GameManager] EconomyManager reference is missing. Assign it in the inspector (no FindObjectOfType).");
            }

            _level = Math.Max(0, startingLevel);
            _xp = Math.Max(0d, startingXp);
            _lifetimeXp = _xp;

            for (int i = 0; i < startingResources.Count; i++)
            {
                ResourceAmount entry = startingResources[i];
                if (string.IsNullOrWhiteSpace(entry.resourceId) || entry.amount <= 0d)
                {
                    continue;
                }

                _resources[entry.resourceId] = entry.amount;
            }
        }

        private void OnEnable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged += HandleMoneyChanged;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
            }
        }

        private void Start()
        {
            OnLevelChanged?.Invoke(_level);
            OnXpChanged?.Invoke(_xp, XpRequiredForNextLevel);
            if (economyManager != null)
            {
                OnCurrencyChanged?.Invoke(economyManager.CurrentMoney, 0d);
            }

            foreach (KeyValuePair<string, double> pair in _resources)
            {
                OnResourceChanged?.Invoke(pair.Key, pair.Value);
            }
        }

        public double GetResource(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId))
            {
                return 0d;
            }

            return _resources.TryGetValue(resourceId, out double amount) ? amount : 0d;
        }

        public void AddResource(string resourceId, double amount)
        {
            if (string.IsNullOrEmpty(resourceId) || amount <= 0d)
            {
                return;
            }

            _resources.TryGetValue(resourceId, out double current);
            double next = current + amount;
            _resources[resourceId] = next;
            OnResourceChanged?.Invoke(resourceId, next);
        }

        public bool TryConsumeResource(string resourceId, double amount)
        {
            if (string.IsNullOrEmpty(resourceId) || amount <= 0d)
            {
                return false;
            }

            if (!_resources.TryGetValue(resourceId, out double current) || current < amount)
            {
                return false;
            }

            double next = current - amount;
            _resources[resourceId] = next;
            OnResourceChanged?.Invoke(resourceId, next);
            return true;
        }

        public void AddXp(double amount)
        {
            if (amount <= 0d)
            {
                return;
            }

            _xp += amount;
            _lifetimeXp += amount;

            bool leveled = false;
            while (_xp >= ProgressionFormulas.GetXpRequiredForLevel(_level + 1) &&
                   ProgressionFormulas.GetXpRequiredForLevel(_level + 1) > 0d)
            {
                double required = ProgressionFormulas.GetXpRequiredForLevel(_level + 1);
                _xp -= required;
                _level++;
                leveled = true;
                OnLevelChanged?.Invoke(_level);
                OnLevelUp?.Invoke(_level);
            }

            if (audioChannel != null)
            {
                if (leveled && levelUpCue != null)
                {
                    audioChannel.RaisePlay2D(levelUpCue);
                }
                else if (xpGainCue != null)
                {
                    audioChannel.RaisePlay2D(xpGainCue);
                }
            }

            OnXpChanged?.Invoke(_xp, XpRequiredForNextLevel);
            OnXpGained?.Invoke(_xp, XpRequiredForNextLevel, amount);
        }

        public bool TryAddCurrency(double amount, string sourceLabel = null, Vector3? worldPosition = null)
        {
            if (economyManager == null || amount <= 0d)
            {
                return false;
            }

            economyManager.AddMoney(amount, sourceLabel, worldPosition);
            return true;
        }

        public bool TrySpendCurrency(double cost)
        {
            if (economyManager == null)
            {
                return false;
            }

            return economyManager.TrySpend(cost);
        }

        /// <summary>Stat upgrade cost: baseCost * 1.15^level.</summary>
        public double GetStatUpgradeCost(double baseCost, int level)
        {
            return ProgressionFormulas.GetStatUpgradeCost(baseCost, level);
        }

        /// <summary>Vehicle / machine / bay cost: baseCost * 1.45^level.</summary>
        public double GetVehicleMachineBayCost(double baseCost, int level)
        {
            return ProgressionFormulas.GetVehicleMachineBayCost(baseCost, level);
        }

        /// <summary>Generic scaled cost: baseCost * growthFactor^level.</summary>
        public double GetScaledCost(double baseCost, double growthFactor, int level)
        {
            return ProgressionFormulas.GetScaledCost(baseCost, growthFactor, level);
        }

        public double GetXpRequiredForLevel(int level)
        {
            return ProgressionFormulas.GetXpRequiredForLevel(level);
        }

        public void ApplyLoadedState(int level, double xp, double lifetimeXp, IReadOnlyList<ResourceAmount> resources)
        {
            _level = Math.Max(1, level);
            _xp = Math.Max(0d, xp);
            _lifetimeXp = Math.Max(_xp, lifetimeXp);
            _resources.Clear();
            if (resources != null)
            {
                for (int i = 0; i < resources.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(resources[i].resourceId) && resources[i].amount > 0d)
                    {
                        _resources[resources[i].resourceId] = resources[i].amount;
                    }
                }
            }

            OnLevelChanged?.Invoke(_level);
            OnXpChanged?.Invoke(_xp, XpRequiredForNextLevel);
            foreach (KeyValuePair<string, double> pair in _resources)
            {
                OnResourceChanged?.Invoke(pair.Key, pair.Value);
            }
        }

        public void ResetToNewGame()
        {
            ApplyLoadedState(Math.Max(1, startingLevel), Math.Max(0d, startingXp), Math.Max(0d, startingXp), startingResources);
        }

        private void HandleMoneyChanged(double currentMoney, double delta)
        {
            OnCurrencyChanged?.Invoke(currentMoney, delta);
        }
    }
}
