using DeforestTheForest.Machines;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>
    /// Step 1 seed data for trees, vehicles, machines, and factory recipes. Use when creating
    /// ScriptableObject assets in the editor builder or when applying catalog defaults at authoring time.
    /// </summary>
    public static class GameDataCatalog
    {
        public readonly struct TreeSeed
        {
            public readonly string TreeId;
            public readonly string DisplayName;
            public readonly TreeSpeciesTier Tier;
            public readonly int RequiredToolTier;
            public readonly float MaxHealth;
            public readonly float BuckingHealthPerCut;
            public readonly int LogSegmentCount;
            public readonly float DebarkWorkRequired;
            public readonly double BaseLogValue;
            public readonly float DebarkedValueMultiplier;
            public readonly double BarkScrapValue;

            public TreeSeed(
                string treeId,
                string displayName,
                TreeSpeciesTier tier,
                int requiredToolTier,
                float maxHealth,
                float buckingHealthPerCut,
                int logSegmentCount,
                float debarkWorkRequired,
                double baseLogValue,
                float debarkedValueMultiplier,
                double barkScrapValue)
            {
                TreeId = treeId;
                DisplayName = displayName;
                Tier = tier;
                RequiredToolTier = requiredToolTier;
                MaxHealth = maxHealth;
                BuckingHealthPerCut = buckingHealthPerCut;
                LogSegmentCount = logSegmentCount;
                DebarkWorkRequired = debarkWorkRequired;
                BaseLogValue = baseLogValue;
                DebarkedValueMultiplier = debarkedValueMultiplier;
                BarkScrapValue = barkScrapValue;
            }
        }

        public readonly struct VehicleSeed
        {
            public readonly string VehicleId;
            public readonly string DisplayName;
            public readonly string Description;
            public readonly double BasePurchaseCost;
            public readonly float WorkDurationSeconds;
            public readonly float UnloadDurationSeconds;
            public readonly int CargoCapacity;
            public readonly float MoveSpeed;
            public readonly VehicleRole Role;
            public readonly bool SoldInGarage;
            public readonly bool Driveable;
            public readonly float FellPower;
            public readonly float FellRadius;
            public readonly float FellIntervalSeconds;
            public readonly int FellTargetsPerPulse;
            public readonly int FellToolTier;

            public VehicleSeed(
                string vehicleId,
                string displayName,
                string description,
                double basePurchaseCost,
                float workDurationSeconds,
                float unloadDurationSeconds,
                int cargoCapacity,
                float moveSpeed,
                VehicleRole role = VehicleRole.Transport,
                bool soldInGarage = true,
                bool driveable = false,
                float fellPower = 0f,
                float fellRadius = 5f,
                float fellIntervalSeconds = 0.55f,
                int fellTargetsPerPulse = 1,
                int fellToolTier = 1)
            {
                VehicleId = vehicleId;
                DisplayName = displayName;
                Description = description;
                BasePurchaseCost = basePurchaseCost;
                WorkDurationSeconds = workDurationSeconds;
                UnloadDurationSeconds = unloadDurationSeconds;
                CargoCapacity = cargoCapacity;
                MoveSpeed = moveSpeed;
                Role = role;
                SoldInGarage = soldInGarage;
                Driveable = driveable;
                FellPower = fellPower;
                FellRadius = fellRadius;
                FellIntervalSeconds = fellIntervalSeconds;
                FellTargetsPerPulse = fellTargetsPerPulse;
                FellToolTier = fellToolTier;
            }
        }

        public readonly struct RecipeSeed
        {
            public readonly string RecipeId;
            public readonly string DisplayName;
            public readonly string Description;
            public readonly float CraftTimeSeconds;
            public readonly RecipeInputKind InputKind;
            public readonly int InputAmount;
            public readonly double OutputValue;

            public RecipeSeed(
                string recipeId,
                string displayName,
                string description,
                float craftTimeSeconds,
                RecipeInputKind inputKind,
                int inputAmount,
                double outputValue)
            {
                RecipeId = recipeId;
                DisplayName = displayName;
                Description = description;
                CraftTimeSeconds = craftTimeSeconds;
                InputKind = inputKind;
                InputAmount = inputAmount;
                OutputValue = outputValue;
            }
        }

        public readonly struct MachineSeed
        {
            public readonly string MachineId;
            public readonly string DisplayName;
            public readonly string Description;
            public readonly MachineRole Role;
            public readonly double BasePurchaseCost;
            public readonly float BaseCycleSeconds;
            public readonly float OutputValueMultiplier;
            public readonly int InputCapacity;
            public readonly string BoundRecipeId;

            public MachineSeed(
                string machineId,
                string displayName,
                string description,
                MachineRole role,
                double basePurchaseCost,
                float baseCycleSeconds,
                float outputValueMultiplier,
                int inputCapacity,
                string boundRecipeId = null)
            {
                MachineId = machineId;
                DisplayName = displayName;
                Description = description;
                Role = role;
                BasePurchaseCost = basePurchaseCost;
                BaseCycleSeconds = baseCycleSeconds;
                OutputValueMultiplier = outputValueMultiplier;
                InputCapacity = inputCapacity;
                BoundRecipeId = boundRecipeId;
            }
        }

        /// <summary>Oak → Pine → Redwood → Ironwood progression species.</summary>
        public static readonly TreeSeed[] Trees =
        {
            new TreeSeed("oak", "Oak", TreeSpeciesTier.Oak, 1, 45f, 15f, 3, 20f, 12d, 1.6f, 3d),
            new TreeSeed("pine", "Pine", TreeSpeciesTier.Pine, 2, 70f, 22f, 4, 28f, 28d, 1.7f, 5d),
            new TreeSeed("redwood", "Redwood", TreeSpeciesTier.Redwood, 3, 130f, 35f, 5, 42f, 85d, 1.85f, 12d),
            new TreeSeed("ironwood", "Ironwood", TreeSpeciesTier.Ironwood, 4, 220f, 50f, 6, 60f, 250d, 2.1f, 30d)
        };

        /// <summary>
        /// Transport + tree-fell fleet. Hand Cart stays in the camp shop; the rest unlock in the garage
        /// after depositing enough log stems into the sell pad.
        /// </summary>
        public static readonly VehicleSeed[] Vehicles =
        {
            // Camp shop starter transport (not sold in garage) — tow hitch, not seated drive.
            new VehicleSeed("hand_cart", "Hand Cart", "Push cart for hauling a couple of logs from the clearing.", 50d, 4f, 1f, 2, 3.5f, VehicleRole.Transport, soldInGarage: false, driveable: false),

            // Garage — transport (board + drive + haul). Always faster than tree-fell; price ↑ ⇒ speed ↑.
            new VehicleSeed("pickup_truck", "Pickup Truck", "Light hauler for early depot runs.", 100d, 6f, 1.5f, 4, 9f, VehicleRole.Transport, driveable: true),
            new VehicleSeed("flatbed_hauler", "Flatbed Hauler", "Open bed for stacking longer stems.", 450d, 7f, 2f, 8, 11f, VehicleRole.Transport, driveable: true),
            new VehicleSeed("heavy_logging_truck", "Heavy Logging Truck", "High-capacity trunk hauler.", 2000d, 10f, 2.5f, 16, 13.5f, VehicleRole.Transport, driveable: true),

            // Garage — tree-fell (board + drive + auto chop). Slower than any transport; price ↑ ⇒ speed ↑.
            new VehicleSeed("chainsaw_skidder", "Chainsaw Skidder", "Fells nearby stands then skids logs home.", 350d, 7f, 1.8f, 4, 5f, VehicleRole.TreeFell, driveable: true, fellPower: 28f, fellRadius: 5f, fellIntervalSeconds: 0.55f, fellTargetsPerPulse: 1, fellToolTier: 1),
            new VehicleSeed("forest_harvester", "Forest Harvester", "Chops and loads mid-tier stands.", 500d, 8f, 2f, 8, 6f, VehicleRole.TreeFell, driveable: true, fellPower: 42f, fellRadius: 6f, fellIntervalSeconds: 0.48f, fellTargetsPerPulse: 1, fellToolTier: 2),
            new VehicleSeed("feller_buncher", "Feller Buncher", "Multi-tree fell and bunch for bigger clears.", 3500d, 9f, 2.2f, 12, 7f, VehicleRole.TreeFell, driveable: true, fellPower: 85f, fellRadius: 7.5f, fellIntervalSeconds: 0.4f, fellTargetsPerPulse: 3, fellToolTier: 3),
            new VehicleSeed("mega_saw_crawler", "Mega Saw-Crawler", "End-game crawler with onboard saws.", 10000d, 12f, 3f, 32, 8f, VehicleRole.TreeFell, driveable: true, fellPower: 160f, fellRadius: 10f, fellIntervalSeconds: 0.32f, fellTargetsPerPulse: 5, fellToolTier: 4)
        };

        /// <summary>
        /// Raw Log (base) plus Firewood, Planks, Paper, Furniture, Bio-Fuel with Step 1 timings/values.
        /// </summary>
        public static readonly RecipeSeed[] Recipes =
        {
            new RecipeSeed("raw_log", "Raw Log", "Base resource; sold raw or fed into other recipes.", 0f, RecipeInputKind.None, 0, 0d),
            new RecipeSeed("firewood", "Firewood", "Split logs for quick cash.", 1.5f, RecipeInputKind.RawLog, 1, 3d),
            new RecipeSeed("planks", "Planks", "Milled boards from raw logs.", 2f, RecipeInputKind.RawLog, 2, 10d),
            new RecipeSeed("paper", "Paper", "Pulped planks pressed into paper.", 3.5f, RecipeInputKind.Plank, 2, 30d),
            new RecipeSeed("furniture", "Furniture", "Finished goods from quality planks.", 5f, RecipeInputKind.Plank, 3, 95d),
            new RecipeSeed("bio_fuel", "Bio-Fuel", "Refined fuel distilled from raw logs.", 6f, RecipeInputKind.RawLog, 4, 40d)
        };

        /// <summary>
        /// Factory / automation machines. Cycle times for recipe-bound units match Step 1 craft times.
        /// </summary>
        public static readonly MachineSeed[] Machines =
        {
            new MachineSeed("auto_debarker_mk1", "Auto-Debarker Mk.1", "Automatically strips bark off raw logs.", MachineRole.AutoDebarker, 150d, 4f, 1f, 4),
            new MachineSeed("sawmill_mk1", "Sawmill Mk.1", "Mills raw logs into planks (2s / 2 logs / $10).", MachineRole.Sawmill, 400d, 2f, 1f, 4, "planks"),
            new MachineSeed("conveyor_straight", "Conveyor", "Moves logs between machines.", MachineRole.Conveyor, 75d, 1f, 1f, 1),
            new MachineSeed("wood_chipper", "Wood Chipper", "Splits raw logs into firewood (1.5s / 1 log / $3).", MachineRole.WoodChipper, 250d, 1.5f, 1f, 3, "firewood"),
            new MachineSeed("paper_press", "Paper Press", "Presses planks into paper (3.5s / 2 planks / $30).", MachineRole.Sawmill, 900d, 3.5f, 1f, 2, "paper"),
            new MachineSeed("furniture_workshop", "Furniture Workshop", "Builds furniture from planks (5s / 3 planks / $95).", MachineRole.Sawmill, 1800d, 5f, 1f, 3, "furniture"),
            new MachineSeed("bio_fuel_refinery", "Bio-Fuel Refinery", "Distills raw logs into bio-fuel (6s / 4 logs / $40).", MachineRole.WoodChipper, 2200d, 6f, 1f, 4, "bio_fuel"),
            new MachineSeed("processing_bay", "Processing Bay", "Unload / staging bay (1.45 cost growth with vehicles).", MachineRole.Bay, 500d, 3f, 1f, 8)
        };
    }
}
