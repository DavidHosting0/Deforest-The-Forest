using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.Machines
{
    /// <summary>
    /// Stub factory that runs a bound <see cref="RecipeDefinition"/> through the MachineBase cycle.
    /// Seeking cargo / hoppers land in a later step; this only exercises craft times and payout math.
    /// </summary>
    public class FactoryProcessorMachine : MachineBase
    {
        [Header("Factory Recipe")]
        [Tooltip("Step 1 recipe (Firewood / Planks / Paper / Furniture / Bio-Fuel). Craft time drives the cycle.")]
        [SerializeField] private RecipeDefinition recipe;

        [Tooltip("Optional GameManager used to consume input resources and credit sale value.")]
        [SerializeField] private GameManager gameManager;

        [Tooltip("When true, a completed cycle auto-queues another craft if resources remain.")]
        [SerializeField] private bool autoQueue = true;

        private bool _craftQueued;
        private int _pendingCrafts;

        public RecipeDefinition Recipe => recipe;
        public override bool IsRunning => _isPowered && (_craftQueued || _pendingCrafts > 0);

        public void SetRecipe(RecipeDefinition recipeDefinition)
        {
            recipe = recipeDefinition;
        }

        public void SetGameManager(GameManager manager)
        {
            gameManager = manager;
        }

        /// <summary>Queues a single craft if the recipe and inputs are available.</summary>
        public bool TryQueueCraft()
        {
            if (recipe == null || recipe.IsBaseResource || gameManager == null)
            {
                return false;
            }

            string inputId = ResolveInputResourceId(recipe.InputKind);
            if (string.IsNullOrEmpty(inputId))
            {
                return false;
            }

            if (!gameManager.TryConsumeResource(inputId, recipe.InputAmount))
            {
                return false;
            }

            _pendingCrafts++;
            _craftQueued = true;
            return true;
        }

        protected override void Update()
        {
            if (_isPowered && autoQueue && !_craftQueued && _pendingCrafts == 0)
            {
                TryQueueCraft();
            }

            base.Update();
        }

        protected override void OnCycleCompleted()
        {
            if (_pendingCrafts <= 0 || recipe == null)
            {
                _craftQueued = false;
                return;
            }

            _pendingCrafts--;
            double payout = recipe.OutputValue *
                            (machineDefinition != null ? machineDefinition.OutputValueMultiplier : 1f);

            if (gameManager != null && payout > 0d)
            {
                gameManager.TryAddCurrency(payout, recipe.DisplayName, transform.position);
                gameManager.AddResource(recipe.RecipeId, 1d);
            }

            if (_pendingCrafts > 0)
            {
                _craftQueued = true;
            }
            else if (autoQueue)
            {
                _craftQueued = TryQueueCraft();
            }
            else
            {
                _craftQueued = false;
            }
        }

        public override bool TryAcceptInput(GameObject item)
        {
            // Physical log ingestion lands with conveyors; resource crafts use TryQueueCraft.
            return false;
        }

        protected override float GetEffectiveCycleSeconds()
        {
            if (recipe != null && recipe.CraftTimeSeconds > 0f)
            {
                float speedMult = upgradeManager != null ? upgradeManager.CurrentStats.MachineSpeedMultiplier : 1f;
                return recipe.CraftTimeSeconds / Mathf.Max(0.1f, speedMult);
            }

            return base.GetEffectiveCycleSeconds();
        }

        private static string ResolveInputResourceId(RecipeInputKind kind)
        {
            switch (kind)
            {
                case RecipeInputKind.RawLog:
                    return "raw_log";
                case RecipeInputKind.Plank:
                    return "planks";
                default:
                    return null;
            }
        }
    }
}
