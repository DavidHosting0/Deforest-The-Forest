using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Data-driven processing recipe: consume input buffer items, wait process time, emit output.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Deforest The Forest/Factory/Machine Recipe",
        fileName = "Recipe_Factory_New")]
    public class MachineRecipeSO : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string recipeId = "planks";
        [SerializeField] private string displayName = "Planks";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Mill raw logs into planks.";
        [SerializeField] private Sprite icon;

        [Header("IO")]
        [SerializeField] private FactoryItemType inputType = FactoryItemType.RawLog;
        [Min(1)]
        [SerializeField] private int inputAmount = 2;
        [SerializeField] private FactoryItemType outputType = FactoryItemType.Planks;
        [Min(1)]
        [SerializeField] private int outputAmount = 1;

        [Header("Timing & Value")]
        [Min(0.05f)]
        [SerializeField] private float processTimeSeconds = 2f;
        [Tooltip("Currency credited when auto-sold (per output unit).")]
        [SerializeField] private double saleValuePerOutput = 10d;

        [Header("Binding")]
        [Tooltip("Optional machine catalog id that prefers this recipe (e.g. kreissaege_station).")]
        [SerializeField] private string preferredMachineId = "kreissaege_station";

        public string RecipeId => recipeId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public FactoryItemType InputType => inputType;
        public int InputAmount => Mathf.Max(1, inputAmount);
        public FactoryItemType OutputType => outputType;
        public int OutputAmount => Mathf.Max(1, outputAmount);
        public float ProcessTimeSeconds => Mathf.Max(0.05f, processTimeSeconds);
        public double SaleValuePerOutput => MathMaxZero(saleValuePerOutput);
        public string PreferredMachineId => preferredMachineId;

        public double SaleValuePerCraft => SaleValuePerOutput * OutputAmount;

        public void ApplySeed(
            string id,
            string name,
            string seedDescription,
            FactoryItemType input,
            int inAmount,
            FactoryItemType output,
            int outAmount,
            float processSeconds,
            double salePerOutput,
            string machineId)
        {
            recipeId = id;
            displayName = name;
            description = seedDescription;
            inputType = input;
            inputAmount = Mathf.Max(1, inAmount);
            outputType = output;
            outputAmount = Mathf.Max(1, outAmount);
            processTimeSeconds = Mathf.Max(0.05f, processSeconds);
            saleValuePerOutput = MathMaxZero(salePerOutput);
            preferredMachineId = machineId ?? string.Empty;
        }

        private static double MathMaxZero(double value) => value < 0d ? 0d : value;

        private void OnValidate()
        {
            if (inputAmount < 1) inputAmount = 1;
            if (outputAmount < 1) outputAmount = 1;
            if (processTimeSeconds < 0.05f) processTimeSeconds = 0.05f;
            if (saleValuePerOutput < 0d) saleValuePerOutput = 0d;
        }
    }
}
