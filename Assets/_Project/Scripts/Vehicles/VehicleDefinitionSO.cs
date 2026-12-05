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

    public enum VehicleHandlingClass
    {
        LightUtility = 0,
        OffroadTractor = 1,
        TrackedCrawler = 2,
        MediumTruck = 3,
        HeavyHauler = 4,
        Aircraft = 5
    }

    [Serializable]
    public struct VehicleHandlingProfile
    {
        public bool configured;
        public VehicleHandlingClass handlingClass;
        [Range(0.2f, 0.7f)] public float reverseSpeedFraction;
        [Range(0f, 1f)] public float crawlSteerFactor;
        [Range(0.25f, 1f)] public float highSpeedSteerScale;
        public float steerResponseRate;
        public float steerReturnRate;
        public float lateralGrip;
        public float offroadLateralGrip;
        public float lowSpeedTorqueBoost;
        public float hillClimbTorque;
        public float handbrakeDrag;
        public float antiRollStiffness;

        public static VehicleHandlingProfile DefaultFor(VehicleHandlingClass cls)
        {
            switch (cls)
            {
                case VehicleHandlingClass.LightUtility:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = cls,
                        reverseSpeedFraction = 0.48f,
                        crawlSteerFactor = 0.42f,
                        highSpeedSteerScale = 0.48f,
                        steerResponseRate = 7.5f,
                        steerReturnRate = 9.5f,
                        lateralGrip = 11.0f,
                        offroadLateralGrip = 8.0f,
                        lowSpeedTorqueBoost = 1.32f,
                        hillClimbTorque = 3.6f,
                        handbrakeDrag = 24f,
                        antiRollStiffness = 0.90f
                    };
                case VehicleHandlingClass.OffroadTractor:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = cls,
                        reverseSpeedFraction = 0.46f,
                        crawlSteerFactor = 0.60f,
                        highSpeedSteerScale = 0.58f,
                        steerResponseRate = 6.2f,
                        steerReturnRate = 8.0f,
                        lateralGrip = 12.8f,
                        offroadLateralGrip = 10.6f,
                        lowSpeedTorqueBoost = 1.40f,
                        hillClimbTorque = 4.6f,
                        handbrakeDrag = 26f,
                        antiRollStiffness = 0.95f
                    };
                case VehicleHandlingClass.TrackedCrawler:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = cls,
                        reverseSpeedFraction = 0.48f,
                        crawlSteerFactor = 0.80f,
                        highSpeedSteerScale = 0.68f,
                        steerResponseRate = 5.8f,
                        steerReturnRate = 8.5f,
                        lateralGrip = 16.5f,
                        offroadLateralGrip = 14.5f,
                        lowSpeedTorqueBoost = 1.45f,
                        hillClimbTorque = 5.2f,
                        handbrakeDrag = 32f,
                        antiRollStiffness = 1.20f
                    };
                case VehicleHandlingClass.HeavyHauler:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = cls,
                        reverseSpeedFraction = 0.38f,
                        crawlSteerFactor = 0.32f,
                        highSpeedSteerScale = 0.40f,
                        steerResponseRate = 4.8f,
                        steerReturnRate = 6.8f,
                        lateralGrip = 9.4f,
                        offroadLateralGrip = 6.4f,
                        lowSpeedTorqueBoost = 1.28f,
                        hillClimbTorque = 4.2f,
                        handbrakeDrag = 22f,
                        antiRollStiffness = 0.82f
                    };
                case VehicleHandlingClass.Aircraft:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = cls,
                        reverseSpeedFraction = 0.35f,
                        crawlSteerFactor = 0.45f,
                        highSpeedSteerScale = 0.85f,
                        steerResponseRate = 7.0f,
                        steerReturnRate = 8.5f,
                        lateralGrip = 10.0f,
                        offroadLateralGrip = 8.0f,
                        lowSpeedTorqueBoost = 1.15f,
                        hillClimbTorque = 2.0f,
                        handbrakeDrag = 18f,
                        antiRollStiffness = 1.0f
                    };
                default:
                    return new VehicleHandlingProfile
                    {
                        configured = true,
                        handlingClass = VehicleHandlingClass.MediumTruck,
                        reverseSpeedFraction = 0.40f,
                        crawlSteerFactor = 0.34f,
                        highSpeedSteerScale = 0.45f,
                        steerResponseRate = 5.4f,
                        steerReturnRate = 7.4f,
                        lateralGrip = 10.2f,
                        offroadLateralGrip = 7.0f,
                        lowSpeedTorqueBoost = 1.25f,
                        hillClimbTorque = 3.9f,
                        handbrakeDrag = 23f,
                        antiRollStiffness = 0.88f
                    };
            }
        }
    }

    [Serializable]
    public struct VehicleCameraProfile
    {
        public bool configured;
        public Vector3 chasePivotOffset;
        public float chaseDistance;
        public float chasePitchDegrees;
        public float lookAheadDistance;
        public Vector3 cockpitAnchorOffset;
        public float cockpitPitchDegrees;
        public Vector3 bellyAnchorOffset;
        public float bellyDistance;

        public static VehicleCameraProfile DefaultFallback => new VehicleCameraProfile
        {
            configured = false,
            chasePivotOffset = new Vector3(0f, 2.3f, 0f),
            chaseDistance = 8.5f,
            chasePitchDegrees = 15f,
            lookAheadDistance = 1.5f,
            cockpitAnchorOffset = new Vector3(0f, 1.7f, 0.45f),
            cockpitPitchDegrees = -6f,
            bellyAnchorOffset = new Vector3(0f, 0.35f, 0.85f),
            bellyDistance = 6.5f
        };
    }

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

        [Header("Handling & Camera Profiles")]
        public VehicleHandlingProfile handlingProfile;
        public VehicleCameraProfile cameraProfile;

        public float MaxSpeedMps => maxSpeedKmh * KmhToMps;
        public bool UsesLitersPerHour => fuelMode == FuelConsumptionMode.LitersPerHour;

        public VehicleHandlingProfile GetEffectiveHandlingProfile()
        {
            if (handlingProfile.configured && handlingProfile.lateralGrip > 0.01f)
            {
                return handlingProfile;
            }

            return GetPresetHandlingProfile(vehicleId, isAircraft, functionType);
        }

        public VehicleCameraProfile GetEffectiveCameraProfile()
        {
            if (cameraProfile.configured && cameraProfile.chaseDistance > 0.1f)
            {
                return cameraProfile;
            }

            return GetPresetCameraProfile(vehicleId);
        }

        public static VehicleHandlingProfile GetPresetHandlingProfile(string id, bool aircraft = false, VehicleFunctionType fn = VehicleFunctionType.LogHauler)
        {
            if (aircraft || fn == VehicleFunctionType.SkycraneAir || string.Equals(id, "Skycrane", StringComparison.OrdinalIgnoreCase))
            {
                return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.Aircraft);
            }

            switch (id)
            {
                case "Pickup":
                case "pickup_truck":
                    return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.LightUtility);

                case "Tractor":
                case "Skidder":
                case "Forwarder":
                case "chainsaw_skidder":
                    return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.OffroadTractor);

                case "Harvester":
                case "MobileSawmill":
                case "forest_harvester":
                case "feller_buncher":
                case "mega_saw_crawler":
                    return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.TrackedCrawler);

                case "LongLogTruck":
                case "HeavyLogTruck":
                case "ContainerTruck":
                case "heavy_logging_truck":
                    return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.HeavyHauler);

                default:
                    return VehicleHandlingProfile.DefaultFor(VehicleHandlingClass.MediumTruck);
            }
        }

        public static VehicleCameraProfile GetPresetCameraProfile(string id)
        {
            switch (id)
            {
                case "Pickup":
                    // Cockpit inside cabin (SeatCushion ~y1.07/z-0.35); nose is -Z after FBX import.
                    return MakeCam(new Vector3(0f, 1.85f, 0.15f), 6.2f, 14f, 1.4f, new Vector3(0f, 1.62f, 0.35f), -6f);
                case "Tractor":
                    return MakeCam(new Vector3(0f, 1.95f, 0.10f), 6.8f, 15f, 1.3f, new Vector3(0f, 1.85f, 0.55f), -6f);
                case "Skidder":
                    return MakeCam(new Vector3(0f, 1.85f, -0.10f), 7.2f, 16f, 1.3f, new Vector3(0f, 1.78f, 0.40f), -6f);
                case "LogTruck":
                    return MakeCam(new Vector3(0f, 2.40f, 0.00f), 8.2f, 15f, 1.6f, new Vector3(0f, 2.35f, 0.85f), -7f);
                case "Forwarder":
                    return MakeCam(new Vector3(0f, 2.85f, 0.10f), 9.6f, 16f, 1.5f, new Vector3(0f, 2.45f, 0.90f), -7f);
                case "Harvester":
                    return MakeCam(new Vector3(0f, 3.15f, -0.35f), 10.2f, 17f, 1.5f, new Vector3(-0.15f, 2.55f, 0.35f), -7f);
                case "ChipperTruck":
                    return MakeCam(new Vector3(0f, 2.45f, 0.00f), 8.8f, 15f, 1.6f, new Vector3(0f, 2.25f, 0.85f), -7f);
                case "LongLogTruck":
                    return MakeCam(new Vector3(0f, 2.70f, -0.25f), 11.6f, 16f, 1.8f, new Vector3(0f, 2.35f, 1.10f), -7f);
                case "HeavyLogTruck":
                    return MakeCam(new Vector3(0f, 2.80f, -0.25f), 12.2f, 16f, 1.8f, new Vector3(0f, 2.40f, 1.15f), -7f);
                case "MobileSawmill":
                    return MakeCam(new Vector3(0f, 2.95f, -0.30f), 10.6f, 16f, 1.4f, new Vector3(0.25f, 2.45f, 0.70f), -7f);
                case "BiomassTruck":
                    return MakeCam(new Vector3(0f, 2.65f, 0.00f), 9.4f, 15f, 1.6f, new Vector3(0f, 2.30f, 0.95f), -7f);
                case "Skycrane":
                    return new VehicleCameraProfile
                    {
                        configured = true,
                        chasePivotOffset = new Vector3(0f, 3.20f, 0.00f),
                        chaseDistance = 13.8f,
                        chasePitchDegrees = 14f,
                        lookAheadDistance = 2.6f,
                        cockpitAnchorOffset = new Vector3(0f, 2.75f, 5.75f),
                        cockpitPitchDegrees = -6f,
                        bellyAnchorOffset = new Vector3(0f, 0.35f, 0.85f),
                        bellyDistance = 6.5f
                    };
                case "TankerTruck":
                    return MakeCam(new Vector3(0f, 2.55f, 0.00f), 9.5f, 15f, 1.6f, new Vector3(0f, 2.25f, 1.00f), -7f);
                case "ContainerTruck":
                    return MakeCam(new Vector3(0f, 2.85f, -0.10f), 10.8f, 16f, 1.7f, new Vector3(0f, 2.40f, 1.05f), -7f);
                case "pickup_truck":
                    return MakeCam(new Vector3(0f, 1.65f, 0.00f), 5.8f, 14f, 1.3f, new Vector3(0f, 1.58f, 0.30f), -6f);
                case "flatbed_hauler":
                    return MakeCam(new Vector3(0f, 1.85f, 0.00f), 7.0f, 15f, 1.4f, new Vector3(0f, 1.72f, 0.55f), -6f);
                case "heavy_logging_truck":
                    return MakeCam(new Vector3(0f, 2.05f, 0.00f), 8.4f, 15f, 1.6f, new Vector3(0f, 1.95f, 0.70f), -7f);
                case "chainsaw_skidder":
                    return MakeCam(new Vector3(0f, 1.65f, 0.00f), 6.2f, 15f, 1.3f, new Vector3(0f, 1.55f, 0.25f), -6f);
                case "forest_harvester":
                    return MakeCam(new Vector3(0f, 1.90f, 0.00f), 6.8f, 16f, 1.3f, new Vector3(0f, 1.85f, 0.20f), -7f);
                case "feller_buncher":
                    return MakeCam(new Vector3(0f, 2.05f, 0.00f), 7.0f, 16f, 1.3f, new Vector3(0f, 1.95f, 0.15f), -7f);
                case "mega_saw_crawler":
                    return MakeCam(new Vector3(0f, 2.25f, 0.00f), 8.2f, 16f, 1.4f, new Vector3(0f, 2.15f, 0.25f), -7f);
                default:
                    return VehicleCameraProfile.DefaultFallback;
            }
        }

        private static VehicleCameraProfile MakeCam(Vector3 pivot, float dist, float pitch, float lookAhead, Vector3 cockpit, float cockpitPitch)
        {
            return new VehicleCameraProfile
            {
                configured = true,
                chasePivotOffset = pivot,
                chaseDistance = dist,
                chasePitchDegrees = pitch,
                lookAheadDistance = lookAhead,
                cockpitAnchorOffset = cockpit,
                cockpitPitchDegrees = cockpitPitch,
                bellyAnchorOffset = new Vector3(0f, 0.35f, 0.85f),
                bellyDistance = 6.5f
            };
        }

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
