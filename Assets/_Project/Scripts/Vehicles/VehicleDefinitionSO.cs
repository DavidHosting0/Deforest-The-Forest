using System;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;

namespace DeforestTheForest.Vehicles
{
    public enum VehicleTier { Tier1 = 1, Tier2 = 2, Tier3 = 3, Special = 4 }

    public enum VehicleFunctionType
    {
        LogHauler = 0,
        MixedCargo = 1,
        SkidderWinch = 2,
        ForwarderCrane = 3,
        HarvesterFell = 4,
        MobileChipper = 5,
        MobileSawmill = 6,
        BiomassBulk = 7,
        SkycraneAir = 8,
        TankerRefuel = 9,
        ContainerLogistics = 10
    }

    public enum FuelConsumptionMode { LitersPer100Km = 0, LitersPerHour = 1 }

    /// <summary>
    /// Stats an upgrade slot can modify. Aggregation lives in <see cref="VehicleUpgradeComponent"/>.
    /// Sign convention: <c>*Mult</c> stats store a fractional delta per level (0.07 = +7 %/level); the "time" and
    /// "consumption" stats store a negative delta (FellTimeMult -0.11, FuelConsumptionMult -0.08);
    /// <c>SawProcessSpeedMult</c> stores the positive fractional cycle-time reduction per level; <c>*Add</c> stats store an
    /// absolute amount per level (integer-valued stats are rounded up with a tiny epsilon).
    /// </summary>
    public enum VehicleUpgradeStat
    {
        None = -1,
        MoveSpeedMult = 0,
        FuelTankMult,
        FuelConsumptionMult,
        CargoCapacityAdd,
        OffroadTractionAdd,
        WinchPullCapacityAdd,
        WinchRangeMult,
        CraneRangeMult,
        FellTimeMult,
        AutoDelimbLevel,
        ChipSpeedMult,
        HopperRadiusMult,
        SuspensionStabilityAdd,
        SawProcessSpeedMult,
        IntakeSpeedMult,
        OutputSpeedMult,
        RotorLiftAdd,
        WinchPrecisionMult,
        TankerCargoMult,
        PumpRateMult,
        ExtraContainerSlot
    }

    [Serializable]
    public struct VehicleUpgradeSlotDef
    {
        public const double CostGrowthFactor = 1.55d;

        public string slotId;
        public string displayNameDe;
        public string displayNameEn;
        public VehicleUpgradeStat primaryStat;
        public float valuePerLevel;
        public VehicleUpgradeStat secondaryStat;
        public float secondaryPerLevel;
        public int maxLevel;
        public double baseCost;

        /// <summary>Cost to buy the next level: <c>Ceil(baseCost * 1.55^currentLevel)</c>, currentLevel in 0..maxLevel-1.</summary>
        public double CostForNextLevel(int currentLevel)
        {
            int lvl = Math.Max(0, currentLevel);
            return Math.Ceiling(Math.Max(0d, baseCost) * Math.Pow(CostGrowthFactor, lvl));
        }
    }

    [Serializable]
    public struct VehicleLiveryDef
    {
        public string liveryId;
        public string displayNameDe;
        public string displayNameEn;
        public Color swatchPrimary;
        public Color swatchAccent;
        public Texture2D baseColorTexture;
        public double unlockCost;
    }

    /// <summary>Canonical livery ids (index == position in <see cref="VehicleDefinitionSO.liveries"/>).</summary>
    public static class VehicleLiveryIds
    {
        public const string Default = "Default";
        public const string ForestryGreen = "ForestryGreen";
        public const string HazardYellow = "HazardYellow";
        public const string TimberRed = "TimberRed";
        public const string SteelSlate = "SteelSlate";
        public const int Count = 5;

        public static readonly string[] All = { Default, ForestryGreen, HazardYellow, TimberRed, SteelSlate };
    }

    [CreateAssetMenu(menuName = "Deforest The Forest/Vehicles/Vehicle Definition", fileName = "VehicleDef_New")]
    public class VehicleDefinitionSO : ScriptableObject
    {
        public const int UpgradeSlotCount = 4;
        public const int LiveryCount = 5;
        public const float KmhToMps = 1f / 3.6f;

        [Header("Identity")]
        public string vehicleId;
        [Tooltip("Legacy VehicleDefinition ids (';' separated) that map to this vehicle when loading old saves, e.g. forest_harvester;feller_buncher.")]
        public string legacyIdAlias;
        public string displayNameDe;
        public string displayNameEn;
        [TextArea(2, 3)] public string description;
        public VehicleTier tier;
        public VehicleFunctionType functionType;
        public Sprite icon;
        public GameObject vehiclePrefab;

        [Header("Unlock & Economy")]
        public int requiredGarageTier;
        public int requiredPlayerLevel;
        [Tooltip("Stems (felled trees) required before the garage lists this vehicle (12 / 25 / 100 / 120 / 150 / 180 / 200 / 450 / 700).")]
        public int requiredStemsFelled;
        public double basePurchaseCost;
        public double costGrowthFactor = 1.45d;

        [Header("Kinematics & Seats")]
        public float maxSpeedKmh;
        public float accelerationMps2;
        public float brakeDecelMps2;
        public float coastDecelMps2;
        public float turnSpeedDegPerSec;
        [Range(1, 3)] public int seatCount = 1;
        [Range(0f, 1f)] public float baseOffroadTraction;
        public float trailWearWeight = 1.0f;
        public float wheelRadiusMeters = 0.55f;
        public bool isAircraft;

        [Header("Diesel & Fuel")]
        public FuelConsumptionMode fuelMode;
        public float baseFuelConsumption;
        public float idleFuelLitersPerHour;
        public float workFuelLitersPerHour;
        public float driveTankCapacityLiters;

        [Header("Cargo & Active Work")]
        public int baseCargoCapacity;
        public int secondaryCapacity;
        [Tooltip("Extra small-unit (secondary) capacity granted per +1 cargo capacity from upgrades (Pickup: 8/3 so 2 logs/4 units -> 5 logs/12 units).")]
        public float secondaryCapacityPerCargoAdd;
        public float workCycleSeconds;
        public float workRangeMeters;
        public int toolTier;
        public FactoryItemType[] acceptedItems = new FactoryItemType[0];

        [Header("4-Slot Upgrades & 5 Liveries")]
        public VehicleUpgradeSlotDef[] upgradeSlots = new VehicleUpgradeSlotDef[UpgradeSlotCount];
        public VehicleLiveryDef[] liveries = new VehicleLiveryDef[LiveryCount];

        public float MaxSpeedMps => maxSpeedKmh * KmhToMps;
        public bool UsesLitersPerHour => fuelMode == FuelConsumptionMode.LitersPerHour;

        public string GetDisplayName(bool german)
        {
            string name = german ? displayNameDe : displayNameEn;
            return string.IsNullOrEmpty(name) ? vehicleId : name;
        }

        public double GetPurchaseCost(int ownedCount)
        {
            return Math.Ceiling(ProgressionFormulas.GetScaledCost(basePurchaseCost, costGrowthFactor, Math.Max(0, ownedCount)));
        }

        public bool MatchesId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            if (string.Equals(vehicleId, id, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.IsNullOrEmpty(legacyIdAlias))
            {
                return false;
            }

            string[] aliases = legacyIdAlias.Split(';');
            for (int i = 0; i < aliases.Length; i++)
            {
                if (string.Equals(aliases[i].Trim(), id, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public int FindLiveryIndex(string liveryId)
        {
            if (liveries == null || string.IsNullOrEmpty(liveryId))
            {
                return -1;
            }

            for (int i = 0; i < liveries.Length; i++)
            {
                if (string.Equals(liveries[i].liveryId, liveryId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        public bool TryGetUpgradeSlot(int slotIndex, out VehicleUpgradeSlotDef slot)
        {
            if (upgradeSlots != null && slotIndex >= 0 && slotIndex < upgradeSlots.Length)
            {
                slot = upgradeSlots[slotIndex];
                return true;
            }

            slot = default;
            return false;
        }

        private void OnValidate()
        {
            if (upgradeSlots == null || upgradeSlots.Length != UpgradeSlotCount)
            {
                Array.Resize(ref upgradeSlots, UpgradeSlotCount);
            }

            if (liveries == null || liveries.Length != LiveryCount)
            {
                Array.Resize(ref liveries, LiveryCount);
            }

            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
            if (basePurchaseCost < 0d) basePurchaseCost = 0d;
            if (maxSpeedKmh < 0f) maxSpeedKmh = 0f;
            if (wheelRadiusMeters < 0.05f) wheelRadiusMeters = 0.05f;
            seatCount = Mathf.Clamp(seatCount, 1, 3);
        }
    }
}
