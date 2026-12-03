using System;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.Machines
{
    public enum MachineRole
    {
        AutoDebarker = 0,
        Sawmill = 1,
        Conveyor = 2,
        AutoHarvester = 3,
        WoodChipper = 4,
        /// <summary>Processing / unload bay slot (uses 1.45 cost growth with vehicles/machines).</summary>
        Bay = 5
    }

    [CreateAssetMenu(menuName = "Deforest The Forest/Machines/Machine Definition", fileName = "MachineDef_New")]
    public class MachineDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string machineId = "auto_debarker_mk1";
        [SerializeField] private string displayName = "Auto-Debarker Mk.1";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Automatically strips bark off raw logs fed into its chute.";
        [SerializeField] private MachineRole role = MachineRole.AutoDebarker;
        [SerializeField] private Sprite icon;

        [Header("Continuous Scaling (No Prestige)")]
        [SerializeField] private double basePurchaseCost = 150d;
        [Tooltip("Vehicles/machines/bays use 1.45: cost = baseCost * growthFactor^ownedCount.")]
        [SerializeField] private double costGrowthFactor = ProgressionFormulas.VehicleMachineBayGrowthFactor;
        [Min(0.25f)]
        [SerializeField] private float baseCycleSeconds = 4f;
        [Min(1f)]
        [SerializeField] private float outputValueMultiplier = 1f;
        [Min(1)]
        [SerializeField] private int inputCapacity = 4;

        [Header("Factory Recipe")]
        [Tooltip("Optional RecipeDefinition id (firewood/planks/paper/furniture/bio_fuel) for factory processors.")]
        [SerializeField] private string boundRecipeId;

        [Header("Placement")]
        [SerializeField] private GameObject machinePrefab;
        [SerializeField] private Vector2Int footprintSize = new Vector2Int(2, 2);

        [Header("Audio")]
        [SerializeField] private AudioCueDefinition cycleCompleteCue;

        public string MachineId => machineId;
        public string DisplayName => displayName;
        public string Description => description;
        public MachineRole Role => role;
        public Sprite Icon => icon;
        public double BasePurchaseCost => basePurchaseCost;
        public double CostGrowthFactor => costGrowthFactor;
        public float BaseCycleSeconds => baseCycleSeconds;
        public float OutputValueMultiplier => outputValueMultiplier;
        public int InputCapacity => inputCapacity;
        public string BoundRecipeId => boundRecipeId;
        public GameObject MachinePrefab => machinePrefab;
        public Vector2Int FootprintSize => footprintSize;
        public AudioCueDefinition CycleCompleteCue => cycleCompleteCue;

        public double GetPurchaseCost(int ownedCount)
        {
            return Math.Ceiling(ProgressionFormulas.GetScaledCost(basePurchaseCost, costGrowthFactor, Math.Max(0, ownedCount)));
        }

        /// <summary>Applies a catalog machine seed (debarker / sawmill / conveyor / bay / factories).</summary>
        public void ApplySeed(
            string id,
            string name,
            string seedDescription,
            MachineRole machineRole,
            double purchaseCost,
            float cycleSeconds,
            float valueMultiplier,
            int capacity,
            string recipeId = null)
        {
            machineId = id;
            displayName = name;
            description = seedDescription;
            role = machineRole;
            basePurchaseCost = purchaseCost;
            costGrowthFactor = ProgressionFormulas.VehicleMachineBayGrowthFactor;
            baseCycleSeconds = cycleSeconds;
            outputValueMultiplier = valueMultiplier;
            inputCapacity = capacity;
            boundRecipeId = recipeId ?? string.Empty;
        }

        private void OnValidate()
        {
            if (basePurchaseCost < 1d) basePurchaseCost = 1d;
            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
        }
    }
}
