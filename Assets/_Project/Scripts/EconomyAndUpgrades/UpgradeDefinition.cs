using System;
using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.EconomyAndUpgrades
{
    [CreateAssetMenu(menuName = "Deforest The Forest/Economy/Upgrade Definition", fileName = "UpgradeDef_New")]
    public class UpgradeDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string upgradeId = "axe_damage";
        [SerializeField] private string displayName = "Sharper Axe Edge";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Increases chop damage dealt to jungle trees.";
        [SerializeField] private Sprite icon;

        [Header("Stat Effect")]
        [SerializeField] private UpgradeStatType statType = UpgradeStatType.ChopDamage;
        [Tooltip("Bonus added per purchased level (e.g. 0.25 = +25% multiplier, or +5 flat when isAdditiveBonus is true).")]
        [SerializeField] private float effectPerLevel = 0.25f;
        [Tooltip("If true, adds flat value (e.g. +5 damage). If false, adds to multiplier/percentage.")]
        [SerializeField] private bool isAdditiveBonus = false;

        [Header("Continuous Progression (No Prestige)")]
        [Tooltip("0 means unlimited continuous scaling; > 0 caps the maximum level.")]
        [Min(0)]
        [SerializeField] private int maxLevel = 0;
        [SerializeField] private double baseCost = 25d;
        [Tooltip("Stat upgrades use 1.15 growth. cost = ceil((baseCost + linearCostIncrement * level) * growth^level).")]
        [SerializeField] private double costGrowthFactor = ProgressionFormulas.StatsGrowthFactor;
        [SerializeField] private double linearCostIncrement = 0d;

        [Header("Optional Prerequisite")]
        [SerializeField] private UpgradeDefinition prerequisiteUpgrade;
        [Min(0)]
        [SerializeField] private int prerequisiteLevel = 0;

        public string UpgradeId => upgradeId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public UpgradeStatType StatType => statType;
        public float EffectPerLevel => effectPerLevel;
        public bool IsAdditiveBonus => isAdditiveBonus;
        public int MaxLevel => maxLevel;
        public double BaseCost => baseCost;
        public double CostGrowthFactor => costGrowthFactor;
        public double LinearCostIncrement => linearCostIncrement;
        public UpgradeDefinition PrerequisiteUpgrade => prerequisiteUpgrade;
        public int PrerequisiteLevel => prerequisiteLevel;

        public bool IsCapped => maxLevel > 0;

        public double GetCostForLevel(int currentLevel)
        {
            int safeLevel = Math.Max(0, currentLevel);
            double scaledBase = baseCost + (linearCostIncrement * safeLevel);
            return Math.Ceiling(scaledBase * Math.Pow(costGrowthFactor, safeLevel));
        }

        public float GetTotalEffect(int currentLevel)
        {
            return Math.Max(0, currentLevel) * effectPerLevel;
        }

        private void OnValidate()
        {
            if (baseCost < 1d) baseCost = 1d;
            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
            if (linearCostIncrement < 0d) linearCostIncrement = 0d;
        }
    }
}
