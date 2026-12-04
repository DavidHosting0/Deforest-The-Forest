using System;
using DeforestTheForest.Core;

namespace DeForest.Factory
{
    /// <summary>
    /// Exponential purchase / upgrade cost helpers for industry machines and belts.
    /// Uses the shared vehicle/machine bay growth (1.45) unless overridden.
    /// </summary>
    public static class FactoryUpgradeCosts
    {
        public const double DefaultMachineGrowth = ProgressionFormulas.VehicleMachineBayGrowthFactor;
        public const double DefaultBeltGrowth = 1.35d;
        public const double DefaultBoostGrowth = 1.55d;

        /// <summary>Purchase or level cost: ceil(baseCost * growth^ownedOrLevel).</summary>
        public static double GetCost(double baseCost, double growthFactor, int ownedOrLevel)
        {
            double raw = ProgressionFormulas.GetScaledCost(baseCost, growthFactor, ownedOrLevel);
            return Math.Ceiling(Math.Max(0d, raw));
        }

        public static double GetMachinePurchaseCost(double baseCost, int ownedCount)
        {
            return GetCost(baseCost, DefaultMachineGrowth, ownedCount);
        }

        public static double GetBeltPurchaseCost(double baseCost, int ownedCount)
        {
            return GetCost(baseCost, DefaultBeltGrowth, ownedCount);
        }

        public static double GetMachineUpgradeCost(double baseUpgradeCost, int currentLevel)
        {
            return GetCost(baseUpgradeCost, DefaultMachineGrowth, currentLevel);
        }

        public static double GetOverclockBoostCost(double baseBoostCost, int boostLevel)
        {
            return GetCost(baseBoostCost, DefaultBoostGrowth, boostLevel);
        }
    }
}
