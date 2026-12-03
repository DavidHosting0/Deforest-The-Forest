using UnityEngine;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>Input resource kinds referenced by processing recipes.</summary>
    public enum RecipeInputKind
    {
        None = 0,
        RawLog = 1,
        Plank = 2
    }

    /// <summary>
    /// Data-driven processing recipe (craft time, inputs, sale value).
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/Economy/Recipe Definition", fileName = "RecipeDef_New")]
    public class RecipeDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string recipeId = "raw_log";
        [SerializeField] private string displayName = "Raw Log";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Unprocessed log sold or fed into other recipes.";
        [SerializeField] private Sprite icon;

        [Header("Processing")]
        [Tooltip("Seconds to complete one craft cycle. 0 means this is a base resource (no craft).")]
        [Min(0f)]
        [SerializeField] private float craftTimeSeconds;
        [Tooltip("Primary input resource consumed per craft.")]
        [SerializeField] private RecipeInputKind inputKind = RecipeInputKind.None;
        [Tooltip("Units of the primary input consumed per craft.")]
        [Min(0)]
        [SerializeField] private int inputAmount;
        [Tooltip("Sale / output value in currency (double).")]
        [SerializeField] private double outputValue;

        public string RecipeId => recipeId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public float CraftTimeSeconds => craftTimeSeconds;
        public RecipeInputKind InputKind => inputKind;
        public int InputAmount => inputAmount;
        public double OutputValue => outputValue;
        public bool IsBaseResource => craftTimeSeconds <= 0f && inputAmount <= 0;

        /// <summary>Applies a catalog recipe seed (Firewood / Planks / Paper / Furniture / Bio-Fuel).</summary>
        public void ApplySeed(
            string id,
            string name,
            string seedDescription,
            float craftSeconds,
            RecipeInputKind kind,
            int amount,
            double value)
        {
            recipeId = id;
            displayName = name;
            description = seedDescription;
            craftTimeSeconds = craftSeconds;
            inputKind = kind;
            inputAmount = amount;
            outputValue = value;
        }

        private void OnValidate()
        {
            if (outputValue < 0d) outputValue = 0d;
            if (inputAmount < 0) inputAmount = 0;
            if (craftTimeSeconds < 0f) craftTimeSeconds = 0f;
        }
    }
}
