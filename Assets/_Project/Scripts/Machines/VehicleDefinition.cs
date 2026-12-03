using System;
using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.Machines
{
    /// <summary>Garage / catalog role for logging vehicles.</summary>
    public enum VehicleRole
    {
        Transport = 0,
        TreeFell = 1
    }

    /// <summary>
    /// Data-driven logging vehicle. Purchase cost uses the shared 1.45 vehicles/machines/bays growth factor.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/Machines/Vehicle Definition", fileName = "VehicleDef_New")]
    public class VehicleDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string vehicleId = "pickup_truck";
        [SerializeField] private string displayName = "Pickup Truck";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Entry-level logging truck that hauls raw logs back to the depot.";
        [SerializeField] private Sprite icon;
        [SerializeField] private VehicleRole role = VehicleRole.Transport;

        [Header("Continuous Scaling (No Prestige)")]
        [SerializeField] private double basePurchaseCost = 100d;
        [Tooltip("Vehicles share the 1.45 growth factor with machines and bays.")]
        [SerializeField] private double costGrowthFactor = ProgressionFormulas.VehicleMachineBayGrowthFactor;

        [Header("Work Loop")]
        [Tooltip("Seconds spent in the Working state before returning to depot.")]
        [Min(0.25f)]
        [SerializeField] private float workDurationSeconds = 8f;
        [Tooltip("Seconds spent unloading at the depot.")]
        [Min(0.1f)]
        [SerializeField] private float unloadDurationSeconds = 2f;
        [Min(1)]
        [SerializeField] private int cargoCapacity = 4;
        [Min(0.5f)]
        [SerializeField] private float moveSpeed = 6f;
        [Tooltip("When true (Hand Cart), the player attaches, pulls, and loads cargo instead of the AI work loop.")]
        [SerializeField] private bool playerDriven;
        [Tooltip("When true, the player enters a seat and drives with WASD (garage fleet).")]
        [SerializeField] private bool driveable;

        [Header("Tree-Fell")]
        [Tooltip("Chop power applied each auto-fell pulse while boarded (TreeFell role).")]
        [Min(0f)]
        [SerializeField] private float fellPower = 0f;
        [Tooltip("Auto-fell search radius while boarded.")]
        [Min(0.5f)]
        [SerializeField] private float fellRadius = 5f;
        [Tooltip("Seconds between auto-fell pulses.")]
        [Min(0.1f)]
        [SerializeField] private float fellIntervalSeconds = 0.55f;
        [Tooltip("Max trees damaged per pulse.")]
        [Min(1)]
        [SerializeField] private int fellTargetsPerPulse = 1;
        [Tooltip("Tool tier granted to vehicle chop hits.")]
        [Min(1)]
        [SerializeField] private int fellToolTier = 1;

        [Header("Placement")]
        [SerializeField] private GameObject vehiclePrefab;

        public string VehicleId => vehicleId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public VehicleRole Role => role;
        public double BasePurchaseCost => basePurchaseCost;
        public double CostGrowthFactor => costGrowthFactor;
        public float WorkDurationSeconds => workDurationSeconds;
        public float UnloadDurationSeconds => unloadDurationSeconds;
        public int CargoCapacity => cargoCapacity;
        public float MoveSpeed => moveSpeed;
        /// <summary>True for Hand Cart tow mode; also inferred from vehicleId when the serialized flag is unset on older assets.</summary>
        public bool IsPlayerDriven => playerDriven || string.Equals(vehicleId, "hand_cart", StringComparison.Ordinal) || driveable;
        /// <summary>True when the player boards and drives (garage fleet). Hand Cart stays tow-only.</summary>
        public bool IsDriveable => driveable && !string.Equals(vehicleId, "hand_cart", StringComparison.Ordinal);
        /// <summary>Hand-cart style hitch tow (not a seated driveable).</summary>
        public bool IsTowMode => IsPlayerDriven && !IsDriveable;
        public float FellPower => fellPower;
        public float FellRadius => fellRadius;
        public float FellIntervalSeconds => fellIntervalSeconds;
        public int FellTargetsPerPulse => Mathf.Max(1, fellTargetsPerPulse);
        public int FellToolTier => Mathf.Max(1, fellToolTier);
        public GameObject VehiclePrefab => vehiclePrefab;

        public double GetPurchaseCost(int ownedCount)
        {
            return Math.Ceiling(ProgressionFormulas.GetScaledCost(basePurchaseCost, costGrowthFactor, Math.Max(0, ownedCount)));
        }

        /// <summary>Applies a catalog vehicle seed (Hand Cart → Mega Saw-Crawler).</summary>
        public void ApplySeed(
            string id,
            string name,
            string seedDescription,
            double purchaseCost,
            float workSeconds,
            float unloadSeconds,
            int capacity,
            float speed,
            bool drivenByPlayer = false,
            VehicleRole vehicleRole = VehicleRole.Transport,
            bool isDriveable = false,
            float seedFellPower = 0f,
            float seedFellRadius = 5f,
            float seedFellInterval = 0.55f,
            int seedFellTargets = 1,
            int seedFellTier = 1)
        {
            vehicleId = id;
            displayName = name;
            description = seedDescription;
            role = vehicleRole;
            basePurchaseCost = purchaseCost;
            costGrowthFactor = ProgressionFormulas.VehicleMachineBayGrowthFactor;
            workDurationSeconds = workSeconds;
            unloadDurationSeconds = unloadSeconds;
            cargoCapacity = capacity;
            moveSpeed = speed;
            driveable = isDriveable && !string.Equals(id, "hand_cart", StringComparison.Ordinal);
            playerDriven = drivenByPlayer || driveable || string.Equals(id, "hand_cart", StringComparison.Ordinal);
            fellPower = seedFellPower;
            fellRadius = seedFellRadius;
            fellIntervalSeconds = seedFellInterval;
            fellTargetsPerPulse = Mathf.Max(1, seedFellTargets);
            fellToolTier = Mathf.Max(1, seedFellTier);
        }

        private void OnValidate()
        {
            if (basePurchaseCost < 1d) basePurchaseCost = 1d;
            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
            if (string.Equals(vehicleId, "hand_cart", StringComparison.Ordinal))
            {
                driveable = false;
            }
        }
    }
}
