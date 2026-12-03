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
        /// <summary>True for Hand Cart; also inferred from vehicleId when the serialized flag is unset on older assets.</summary>
        public bool IsPlayerDriven => playerDriven || string.Equals(vehicleId, "hand_cart", StringComparison.Ordinal);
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
            VehicleRole vehicleRole = VehicleRole.Transport)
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
            playerDriven = drivenByPlayer || string.Equals(id, "hand_cart", StringComparison.Ordinal);
        }

        private void OnValidate()
        {
            if (basePurchaseCost < 1d) basePurchaseCost = 1d;
            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
        }
    }
}
