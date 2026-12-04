using System;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Per-vehicle 4-slot upgrade state (levels 0..5) and runtime stat aggregation. All numbers come from the
    /// <see cref="VehicleDefinitionSO.upgradeSlots"/> table (56 upgrades across 14 vehicles); no per-vehicle code.
    /// Other systems (VehicleAgent, function modules, HUD, garage UI) read the derived properties below.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleUpgradeComponent : MonoBehaviour
    {
        public const int MaxLevel = 5;
        public const float AccelPerSpeedUpgrade = 1.5f;
        public const float RotorClimbPerLevel = 0.12f;
        public const float SwayReductionPerPrecision = 0.16f / 0.18f;
        public const int HarvesterTier4Level = 3;
        public const int ContainerExtraUnitsPerLevel = 10;
        private const float CeilEpsilon = 0.001f;

        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField] private int[] levels = new int[VehicleDefinitionSO.UpgradeSlotCount];

        private int[] _scratch = new int[VehicleDefinitionSO.UpgradeSlotCount];

        public event Action OnUpgradesChanged;

        public VehicleDefinitionSO Definition => definition;
        public int SlotCount => VehicleDefinitionSO.UpgradeSlotCount;

        public void Initialize(VehicleDefinitionSO def, int[] savedLevels = null)
        {
            definition = def;
            EnsureLevelArray();
            if (savedLevels != null)
            {
                ApplyLevels(savedLevels, notify: false);
            }

            OnUpgradesChanged?.Invoke();
        }

        private void Awake()
        {
            EnsureLevelArray();
        }

        private void EnsureLevelArray()
        {
            if (levels == null || levels.Length != VehicleDefinitionSO.UpgradeSlotCount)
            {
                Array.Resize(ref levels, VehicleDefinitionSO.UpgradeSlotCount);
            }

            if (_scratch == null || _scratch.Length != VehicleDefinitionSO.UpgradeSlotCount)
            {
                _scratch = new int[VehicleDefinitionSO.UpgradeSlotCount];
            }
        }

        // ------------------------------------------------------------------ levels

        public int GetLevel(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < levels.Length ? levels[slotIndex] : 0;
        }

        public int GetMaxLevel(int slotIndex)
        {
            if (definition != null && definition.TryGetUpgradeSlot(slotIndex, out VehicleUpgradeSlotDef slot))
            {
                return slot.maxLevel > 0 ? Mathf.Min(slot.maxLevel, MaxLevel) : MaxLevel;
            }

            return MaxLevel;
        }

        public bool IsMaxed(int slotIndex) => GetLevel(slotIndex) >= GetMaxLevel(slotIndex);

        public bool SetLevel(int slotIndex, int level)
        {
            if (slotIndex < 0 || slotIndex >= levels.Length)
            {
                return false;
            }

            int clamped = Mathf.Clamp(level, 0, GetMaxLevel(slotIndex));
            if (levels[slotIndex] == clamped)
            {
                return false;
            }

            levels[slotIndex] = clamped;
            OnUpgradesChanged?.Invoke();
            return true;
        }

        public void ApplyLevels(int[] saved, bool notify = true)
        {
            EnsureLevelArray();
            for (int i = 0; i < levels.Length; i++)
            {
                int value = saved != null && i < saved.Length ? saved[i] : 0;
                levels[i] = Mathf.Clamp(value, 0, GetMaxLevel(i));
            }

            if (notify)
            {
                OnUpgradesChanged?.Invoke();
            }
        }

        public int[] CaptureLevels()
        {
            int[] copy = new int[levels.Length];
            Array.Copy(levels, copy, levels.Length);
            return copy;
        }

        // ------------------------------------------------------------------ purchasing

        public double GetNextCost(int slotIndex)
        {
            if (definition == null || !definition.TryGetUpgradeSlot(slotIndex, out VehicleUpgradeSlotDef slot) || IsMaxed(slotIndex))
            {
                return -1d;
            }

            return slot.CostForNextLevel(GetLevel(slotIndex));
        }

        public bool CanPurchase(int slotIndex, EconomyManager economy, out string reason)
        {
            reason = string.Empty;
            if (definition == null || slotIndex < 0 || slotIndex >= levels.Length)
            {
                reason = "Kein Slot";
                return false;
            }

            if (IsMaxed(slotIndex))
            {
                reason = "Max. Stufe";
                return false;
            }

            if (economy != null && !economy.CanAfford(GetNextCost(slotIndex)))
            {
                reason = "Nicht genug Geld";
                return false;
            }

            return true;
        }

        public bool TryPurchase(int slotIndex, EconomyManager economy)
        {
            if (!CanPurchase(slotIndex, economy, out _))
            {
                return false;
            }

            double upgradeCost = GetNextCost(slotIndex);
            if (economy != null && !economy.TrySpend(upgradeCost))
            {
                return false;
            }

            GarageSystem.GarageLedger.Record(GarageSystem.GarageLedgerCategory.Upgrade, upgradeCost);
            levels[slotIndex] = Mathf.Min(levels[slotIndex] + 1, GetMaxLevel(slotIndex));
            OnUpgradesChanged?.Invoke();
            return true;
        }

        // ------------------------------------------------------------------ aggregation

        /// <summary>Sum of primary and secondary bonuses for <paramref name="stat"/> at the current levels.</summary>
        public float GetStatTotal(VehicleUpgradeStat stat) => Total(stat, levels);

        private float Total(VehicleUpgradeStat stat, int[] lv)
        {
            if (definition == null || definition.upgradeSlots == null || stat == VehicleUpgradeStat.None)
            {
                return 0f;
            }

            float total = 0f;
            VehicleUpgradeSlotDef[] slots = definition.upgradeSlots;
            int count = Mathf.Min(slots.Length, lv.Length);
            for (int i = 0; i < count; i++)
            {
                int level = lv[i];
                if (level <= 0)
                {
                    continue;
                }

                VehicleUpgradeSlotDef slot = slots[i];
                bool containerSlot = slot.primaryStat == VehicleUpgradeStat.ExtraContainerSlot;
                if (slot.primaryStat == stat)
                {
                    total += containerSlot ? 1f : level * slot.valuePerLevel;
                }

                if (slot.secondaryStat == stat && Mathf.Abs(slot.secondaryPerLevel) > 0f)
                {
                    int effective = containerSlot ? Mathf.Max(0, level - 1) : level;
                    total += effective * slot.secondaryPerLevel;
                }
            }

            return total;
        }

        private static int CeilInt(float value) => Mathf.CeilToInt(value - CeilEpsilon);

        private int FindSlotLevel(VehicleUpgradeStat primary, int[] lv)
        {
            if (definition == null || definition.upgradeSlots == null)
            {
                return 0;
            }

            for (int i = 0; i < definition.upgradeSlots.Length && i < lv.Length; i++)
            {
                if (definition.upgradeSlots[i].primaryStat == primary)
                {
                    return lv[i];
                }
            }

            return 0;
        }

        private int FindSlotMaxLevel(VehicleUpgradeStat primary)
        {
            if (definition == null || definition.upgradeSlots == null)
            {
                return MaxLevel;
            }

            for (int i = 0; i < definition.upgradeSlots.Length; i++)
            {
                if (definition.upgradeSlots[i].primaryStat == primary)
                {
                    return GetMaxLevel(i);
                }
            }

            return MaxLevel;
        }

        // ------------------------------------------------------------------ derived stats (current levels)

        public float MoveSpeedMultiplier => 1f + Total(VehicleUpgradeStat.MoveSpeedMult, levels);
        public float MaxSpeedKmh => definition != null ? definition.maxSpeedKmh * MoveSpeedMultiplier : 0f;
        public float MaxSpeedMps => MaxSpeedKmh * VehicleDefinitionSO.KmhToMps;
        public float AccelerationMultiplier => 1f + AccelPerSpeedUpgrade * Total(VehicleUpgradeStat.MoveSpeedMult, levels);
        public float AccelerationMps2 => definition != null ? definition.accelerationMps2 * AccelerationMultiplier : 0f;
        public float FuelTankLiters => FuelTankAt(levels);
        public float FuelConsumptionMultiplier => ConsumptionMultAt(levels);
        public int CargoCapacity => CargoCapacityAt(levels);
        public int SecondaryCapacity => SecondaryCapacityAt(levels);
        public float OffroadTraction => TractionAt(levels);
        public int WinchPullCapacity => WinchPullAt(levels);
        public float WinchRangeMeters => definition != null ? definition.workRangeMeters * (1f + Total(VehicleUpgradeStat.WinchRangeMult, levels)) : 0f;
        public float WinchReelSpeedMultiplier => 1f + Total(VehicleUpgradeStat.WinchPrecisionMult, levels);
        public float PendulumSwayMultiplier => Mathf.Max(0.2f, 1f - Total(VehicleUpgradeStat.WinchPrecisionMult, levels) * SwayReductionPerPrecision);
        public float CraneRangeMeters => definition != null ? definition.workRangeMeters * (1f + Total(VehicleUpgradeStat.CraneRangeMult, levels)) : 0f;
        public float CraneSpeedMultiplier => 1f + Total(VehicleUpgradeStat.CraneRangeMult, levels);
        public float WorkCycleSeconds => WorkCycleAt(levels);
        public int ToolTier => ToolTierAt(levels);
        public int AutoDelimbLevel => CeilInt(Total(VehicleUpgradeStat.AutoDelimbLevel, levels));
        public float ChipSpeedMultiplier => 1f + Total(VehicleUpgradeStat.ChipSpeedMult, levels);
        public float HopperRadiusMeters => definition != null ? definition.workRangeMeters * (1f + Total(VehicleUpgradeStat.HopperRadiusMult, levels)) : 0f;
        public float SuspensionStability => Mathf.Clamp(Total(VehicleUpgradeStat.SuspensionStabilityAdd, levels), 0f, 0.9f);
        public float IntakeSpeedMultiplier => 1f + Total(VehicleUpgradeStat.IntakeSpeedMult, levels);
        public float OutputSpeedMultiplier => 1f + Total(VehicleUpgradeStat.OutputSpeedMult, levels);
        public bool SawBonusPlankUnlocked => FindSlotLevel(VehicleUpgradeStat.SawProcessSpeedMult, levels) >= FindSlotMaxLevel(VehicleUpgradeStat.SawProcessSpeedMult)
                                             && FindSlotLevel(VehicleUpgradeStat.SawProcessSpeedMult, levels) > 0;
        public int RotorLiftLogs => RotorLiftAt(levels);
        public float ClimbRateMultiplier => 1f + RotorClimbPerLevel * FindSlotLevel(VehicleUpgradeStat.RotorLiftAdd, levels);
        public float TankerCargoLiters => TankerCargoAt(levels);
        public float PumpRateLitersPerSecond => PumpRateAt(levels);
        public float PumpRadiusMeters => definition != null ? definition.workRangeMeters * (1f + Total(VehicleUpgradeStat.HopperRadiusMult, levels)) : 0f;
        public int ContainerSlots => Total(VehicleUpgradeStat.ExtraContainerSlot, levels) >= 1f ? 2 : 1;
        public bool SecondContainerUnlocked => ContainerSlots >= 2;

        /// <summary>Loaded-speed multiplier with the suspension upgrades reducing the base penalty (0.82 in VehicleAgent).</summary>
        public float GetLoadedSpeedMultiplier(float baseLoadedMultiplier = 0.82f)
        {
            return 1f - (1f - baseLoadedMultiplier) * (1f - SuspensionStability);
        }

        /// <summary>
        /// Applies vehicle traction to a raw surface multiplier from <c>WorldTerrainQuery.GetSurfaceSpeedMultiplier</c>:
        /// <c>rawMult &lt; 1</c> (swamp, ford, hills) lerps toward 0.95 by <c>traction * 0.78</c>. Deep-water blends
        /// (raw &lt; 0.3) and bonus surfaces (raw &gt;= 1) are untouched.
        /// </summary>
        public static float ApplyOffroadTraction(float rawMult, float effectiveTraction)
        {
            if (rawMult >= 1f || rawMult < 0.3f)
            {
                return rawMult;
            }

            return Mathf.Lerp(rawMult, 0.95f, Mathf.Clamp01(effectiveTraction) * 0.78f);
        }

        /// <summary>Convenience: samples <see cref="WorldTerrainQuery"/> at <paramref name="position"/> and applies traction.</summary>
        public float SampleEffectiveSurfaceMultiplier(Vector3 position)
        {
            float raw = WorldTerrainQuery.GetSurfaceSpeedMultiplier(position, true);
            return ApplyOffroadTraction(raw, OffroadTraction);
        }

        // ------------------------------------------------------------------ computations on an arbitrary level array

        private float FuelTankAt(int[] lv) => definition != null ? definition.driveTankCapacityLiters * (1f + Total(VehicleUpgradeStat.FuelTankMult, lv)) : 0f;

        private float ConsumptionMultAt(int[] lv)
        {
            float floor = VehicleFuelConfigSO.Active.minConsumptionMultiplier;
            return Mathf.Max(floor, 1f + Total(VehicleUpgradeStat.FuelConsumptionMult, lv));
        }

        private int CargoCapacityAt(int[] lv)
        {
            if (definition == null)
            {
                return 0;
            }

            int add = CeilInt(Total(VehicleUpgradeStat.CargoCapacityAdd, lv));
            if (definition.functionType == VehicleFunctionType.ContainerLogistics)
            {
                int slots = Total(VehicleUpgradeStat.ExtraContainerSlot, lv) >= 1f ? 2 : 1;
                return definition.baseCargoCapacity * slots + add;
            }

            return definition.baseCargoCapacity + add;
        }

        private int SecondaryCapacityAt(int[] lv)
        {
            if (definition == null)
            {
                return 0;
            }

            float add = Total(VehicleUpgradeStat.CargoCapacityAdd, lv) * definition.secondaryCapacityPerCargoAdd;
            return definition.secondaryCapacity + (add > 0f ? CeilInt(add) : 0);
        }

        private float TractionAt(int[] lv) => definition != null ? Mathf.Clamp01(definition.baseOffroadTraction + Total(VehicleUpgradeStat.OffroadTractionAdd, lv)) : 0f;

        private int WinchPullAt(int[] lv) => definition != null ? definition.baseCargoCapacity + CeilInt(Total(VehicleUpgradeStat.WinchPullCapacityAdd, lv)) : 0;

        private float WorkCycleAt(int[] lv)
        {
            if (definition == null)
            {
                return 0f;
            }

            float fell = Mathf.Clamp(1f + Total(VehicleUpgradeStat.FellTimeMult, lv), 0.3f, 1.5f);
            float saw = Mathf.Clamp(1f - Total(VehicleUpgradeStat.SawProcessSpeedMult, lv), 0.3f, 1.5f);
            return definition.workCycleSeconds * fell * saw;
        }

        private int ToolTierAt(int[] lv)
        {
            if (definition == null)
            {
                return 0;
            }

            int bonus = FindSlotLevel(VehicleUpgradeStat.FellTimeMult, lv) >= HarvesterTier4Level ? 1 : 0;
            return definition.toolTier + bonus;
        }

        private int RotorLiftAt(int[] lv) => definition != null ? definition.baseCargoCapacity + CeilInt(Total(VehicleUpgradeStat.RotorLiftAdd, lv)) : 0;

        private float TankerCargoAt(int[] lv) => definition != null ? definition.secondaryCapacity * (1f + Total(VehicleUpgradeStat.TankerCargoMult, lv)) : 0f;

        private float PumpRateAt(int[] lv) => VehicleFuelConfigSO.Active.tankerBasePumpLitersPerSecond * (1f + Total(VehicleUpgradeStat.PumpRateMult, lv));

        // ------------------------------------------------------------------ UI preview helpers

        /// <summary>
        /// Absolute display value of <paramref name="stat"/> with the supplied levels, plus its unit string
        /// (km/h, L, m, s, x, %, ...). Used for "35.0 -> 37.5 km/h" previews.
        /// </summary>
        public float GetDisplayValue(VehicleUpgradeStat stat, int[] lv, out string unit)
        {
            unit = string.Empty;
            if (definition == null)
            {
                return 0f;
            }

            switch (stat)
            {
                case VehicleUpgradeStat.MoveSpeedMult:
                    unit = "km/h";
                    return definition.maxSpeedKmh * (1f + Total(stat, lv));
                case VehicleUpgradeStat.FuelTankMult:
                    unit = "L";
                    return FuelTankAt(lv);
                case VehicleUpgradeStat.FuelConsumptionMult:
                    unit = definition.UsesLitersPerHour ? "L/h" : "L/100km";
                    return definition.baseFuelConsumption * ConsumptionMultAt(lv);
                case VehicleUpgradeStat.CargoCapacityAdd:
                    return CargoCapacityAt(lv);
                case VehicleUpgradeStat.OffroadTractionAdd:
                    unit = "%";
                    return TractionAt(lv) * 100f;
                case VehicleUpgradeStat.WinchPullCapacityAdd:
                    return WinchPullAt(lv);
                case VehicleUpgradeStat.WinchRangeMult:
                    unit = "m";
                    return definition.workRangeMeters * (1f + Total(stat, lv));
                case VehicleUpgradeStat.CraneRangeMult:
                    unit = "m";
                    return definition.workRangeMeters * (1f + Total(stat, lv));
                case VehicleUpgradeStat.FellTimeMult:
                    unit = "s";
                    return WorkCycleAt(lv);
                case VehicleUpgradeStat.AutoDelimbLevel:
                    return CeilInt(Total(stat, lv));
                case VehicleUpgradeStat.ChipSpeedMult:
                    unit = "x";
                    return 1f + Total(stat, lv);
                case VehicleUpgradeStat.HopperRadiusMult:
                    unit = "m";
                    return definition.workRangeMeters * (1f + Total(stat, lv));
                case VehicleUpgradeStat.SuspensionStabilityAdd:
                    unit = "%";
                    return Mathf.Clamp(Total(stat, lv), 0f, 0.9f) * 100f;
                case VehicleUpgradeStat.SawProcessSpeedMult:
                    unit = "s";
                    return WorkCycleAt(lv);
                case VehicleUpgradeStat.IntakeSpeedMult:
                case VehicleUpgradeStat.OutputSpeedMult:
                case VehicleUpgradeStat.WinchPrecisionMult:
                    unit = "x";
                    return 1f + Total(stat, lv);
                case VehicleUpgradeStat.RotorLiftAdd:
                    return RotorLiftAt(lv);
                case VehicleUpgradeStat.TankerCargoMult:
                    unit = "L";
                    return TankerCargoAt(lv);
                case VehicleUpgradeStat.PumpRateMult:
                    unit = "L/s";
                    return PumpRateAt(lv);
                case VehicleUpgradeStat.ExtraContainerSlot:
                    return Total(stat, lv) >= 1f ? 2f : 1f;
                default:
                    return 0f;
            }
        }

        /// <summary>"35.0 -&gt; 37.5 km/h" style preview of buying the next level of a slot's primary stat.</summary>
        public string DescribeNextLevel(int slotIndex)
        {
            if (definition == null || !definition.TryGetUpgradeSlot(slotIndex, out VehicleUpgradeSlotDef slot))
            {
                return string.Empty;
            }

            EnsureLevelArray();
            Array.Copy(levels, _scratch, levels.Length);
            float current = GetDisplayValue(slot.primaryStat, _scratch, out string unit);
            if (IsMaxed(slotIndex))
            {
                return FormatValue(current, unit) + " (MAX)";
            }

            _scratch[slotIndex] = levels[slotIndex] + 1;
            float next = GetDisplayValue(slot.primaryStat, _scratch, out _);
            return FormatValue(current, unit, includeUnit: false) + " \u2192 " + FormatValue(next, unit);
        }

        private static string FormatValue(float value, string unit, bool includeUnit = true)
        {
            string number = Mathf.Abs(value - Mathf.Round(value)) < 0.05f ? Mathf.RoundToInt(value).ToString() : value.ToString("0.0");
            return includeUnit && !string.IsNullOrEmpty(unit) ? number + " " + unit : number;
        }
    }
}
