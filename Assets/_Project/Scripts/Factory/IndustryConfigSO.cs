using System;
using UnityEngine;

namespace DeForest.Factory
{
    [Serializable]
    public struct FactoryMachineCatalogEntry
    {
        public string machineId;
        public string displayName;
        [TextArea(1, 3)] public string description;
        public string recipeId;
        public double basePurchaseCost;
        public double baseUpgradeCost;
        public double baseOverclockCost;
        public int inputBufferCapacity;
        public int outputBufferCapacity;
        public bool isAutoSeller;
        public Sprite icon;
    }

    [Serializable]
    public struct FactoryBeltCatalogEntry
    {
        public string beltId;
        public string displayName;
        [TextArea(1, 3)] public string description;
        public ConveyorBeltTier tier;
        public double basePurchaseCost;
        public float speedUnitsPerSecond;
        public float itemSpacing;
        public int maxItemsOnBelt;
        public Sprite icon;
    }

    [Serializable]
    public struct FactoryItemSaleEntry
    {
        public FactoryItemType itemType;
        public double saleValue;
    }

    /// <summary>
    /// Master industry config: unlock threshold, recipes, machine/belt catalogs, and sale table.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Deforest The Forest/Factory/Industry Config",
        fileName = "IndustryConfig")]
    public class IndustryConfigSO : ScriptableObject
    {
        public const int DefaultUnlockRequiredLogs = 50;

        [Header("Unlock")]
        [Tooltip("Raw logs sold/deposited at the SellZone (sell wagon) required before the Industry Shop unlocks.")]
        [Min(1)]
        [SerializeField] private int unlockRequiredLogs = DefaultUnlockRequiredLogs;

        [Header("Simulation")]
        [Min(0.05f)]
        [SerializeField] private float tickIntervalSeconds = 0.1f;
        [SerializeField] private bool autoSellEnabled = true;
        [Tooltip("Seconds between auto-sell sweeps of machine output buffers marked for sale.")]
        [Min(0.1f)]
        [SerializeField] private float autoSellIntervalSeconds = 1f;

        [Header("Catalog")]
        [SerializeField] private MachineRecipeSO[] recipes = Array.Empty<MachineRecipeSO>();
        [SerializeField] private FactoryMachineCatalogEntry[] machines = Array.Empty<FactoryMachineCatalogEntry>();
        [SerializeField] private FactoryBeltCatalogEntry[] belts = Array.Empty<FactoryBeltCatalogEntry>();
        [SerializeField] private FactoryItemSaleEntry[] itemSaleValues = Array.Empty<FactoryItemSaleEntry>();

        public int UnlockRequiredLogs => Mathf.Max(1, unlockRequiredLogs);
        public float TickIntervalSeconds => Mathf.Max(0.05f, tickIntervalSeconds);
        public bool AutoSellEnabled => autoSellEnabled;
        public float AutoSellIntervalSeconds => Mathf.Max(0.1f, autoSellIntervalSeconds);
        public MachineRecipeSO[] Recipes => recipes;
        public FactoryMachineCatalogEntry[] Machines => machines;
        public FactoryBeltCatalogEntry[] Belts => belts;
        public FactoryItemSaleEntry[] ItemSaleValues => itemSaleValues;

        public MachineRecipeSO FindRecipe(string recipeId)
        {
            if (string.IsNullOrEmpty(recipeId) || recipes == null)
            {
                return null;
            }

            for (int i = 0; i < recipes.Length; i++)
            {
                if (recipes[i] != null &&
                    string.Equals(recipes[i].RecipeId, recipeId, StringComparison.Ordinal))
                {
                    return recipes[i];
                }
            }

            return null;
        }

        public MachineRecipeSO FindRecipeForMachine(string machineId)
        {
            if (string.IsNullOrEmpty(machineId) || recipes == null)
            {
                return null;
            }

            for (int i = 0; i < recipes.Length; i++)
            {
                if (recipes[i] != null &&
                    string.Equals(recipes[i].PreferredMachineId, machineId, StringComparison.Ordinal))
                {
                    return recipes[i];
                }
            }

            return null;
        }

        public bool TryGetMachine(string machineId, out FactoryMachineCatalogEntry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(machineId) || machines == null)
            {
                return false;
            }

            for (int i = 0; i < machines.Length; i++)
            {
                if (string.Equals(machines[i].machineId, machineId, StringComparison.Ordinal))
                {
                    entry = machines[i];
                    return true;
                }
            }

            return false;
        }

        public bool TryGetBelt(string beltId, out FactoryBeltCatalogEntry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(beltId) || belts == null)
            {
                return false;
            }

            for (int i = 0; i < belts.Length; i++)
            {
                if (string.Equals(belts[i].beltId, beltId, StringComparison.Ordinal))
                {
                    entry = belts[i];
                    return true;
                }
            }

            return false;
        }

        public double GetSaleValue(FactoryItemType itemType)
        {
            if (itemSaleValues != null)
            {
                for (int i = 0; i < itemSaleValues.Length; i++)
                {
                    if (itemSaleValues[i].itemType == itemType)
                    {
                        return Math.Max(0d, itemSaleValues[i].saleValue);
                    }
                }
            }

            // Fallback: look up a recipe that outputs this item.
            if (recipes != null)
            {
                for (int i = 0; i < recipes.Length; i++)
                {
                    if (recipes[i] != null && recipes[i].OutputType == itemType)
                    {
                        return recipes[i].SaleValuePerOutput;
                    }
                }
            }

            return 0d;
        }

        public void SetRecipes(MachineRecipeSO[] nextRecipes) => recipes = nextRecipes ?? Array.Empty<MachineRecipeSO>();
        public void SetMachines(FactoryMachineCatalogEntry[] next) => machines = next ?? Array.Empty<FactoryMachineCatalogEntry>();
        public void SetBelts(FactoryBeltCatalogEntry[] next) => belts = next ?? Array.Empty<FactoryBeltCatalogEntry>();
        public void SetItemSaleValues(FactoryItemSaleEntry[] next) => itemSaleValues = next ?? Array.Empty<FactoryItemSaleEntry>();
        public void SetUnlockRequiredLogs(int value) => unlockRequiredLogs = Mathf.Max(1, value);

        /// <summary>
        /// Builds an in-memory industry config with all Step-1 recipes/machines/belts when no asset is assigned.
        /// Recipes are CreateInstance clones (not persisted) — prefer Data/Factory assets in the Editor.
        /// </summary>
        public static IndustryConfigSO CreateRuntimeDefault()
        {
            IndustryConfigSO config = CreateInstance<IndustryConfigSO>();
            config.name = "IndustryConfig_RuntimeDefault";
            config.unlockRequiredLogs = DefaultUnlockRequiredLogs;
            config.tickIntervalSeconds = 0.1f;
            config.autoSellEnabled = true;
            config.autoSellIntervalSeconds = 1f;

            MachineRecipeSO[] bakedRecipes = new MachineRecipeSO[IndustryCatalog.RecipeSeeds.Length];
            for (int i = 0; i < IndustryCatalog.RecipeSeeds.Length; i++)
            {
                IndustryCatalog.RecipeSeed seed = IndustryCatalog.RecipeSeeds[i];
                MachineRecipeSO recipe = CreateInstance<MachineRecipeSO>();
                recipe.name = $"Recipe_{seed.id}";
                recipe.ApplySeed(
                    seed.id,
                    seed.displayName,
                    seed.description,
                    seed.input,
                    seed.inputAmount,
                    seed.output,
                    seed.outputAmount,
                    seed.processSeconds,
                    seed.salePerOutput,
                    seed.machineId);
                bakedRecipes[i] = recipe;
            }

            config.recipes = bakedRecipes;
            config.machines = IndustryCatalog.BuildMachineEntries();
            config.belts = IndustryCatalog.BuildBeltEntries();
            config.itemSaleValues = IndustryCatalog.BuildSaleEntries();
            return config;
        }

        private void OnValidate()
        {
            if (unlockRequiredLogs < 1) unlockRequiredLogs = 1;
            if (tickIntervalSeconds < 0.05f) tickIntervalSeconds = 0.05f;
            if (autoSellIntervalSeconds < 0.1f) autoSellIntervalSeconds = 0.1f;
        }
    }

    /// <summary>Authoring seeds mirrored from GameDataCatalog factory recipes/machines plus belt tiers.</summary>
    public static class IndustryCatalog
    {
        public readonly struct RecipeSeed
        {
            public readonly string id;
            public readonly string displayName;
            public readonly string description;
            public readonly FactoryItemType input;
            public readonly int inputAmount;
            public readonly FactoryItemType output;
            public readonly int outputAmount;
            public readonly float processSeconds;
            public readonly double salePerOutput;
            public readonly string machineId;

            public RecipeSeed(
                string id,
                string displayName,
                string description,
                FactoryItemType input,
                int inputAmount,
                FactoryItemType output,
                int outputAmount,
                float processSeconds,
                double salePerOutput,
                string machineId)
            {
                this.id = id;
                this.displayName = displayName;
                this.description = description;
                this.input = input;
                this.inputAmount = inputAmount;
                this.output = output;
                this.outputAmount = outputAmount;
                this.processSeconds = processSeconds;
                this.salePerOutput = salePerOutput;
                this.machineId = machineId;
            }
        }

        public static readonly RecipeSeed[] RecipeSeeds =
        {
            new RecipeSeed("debark", "Debark", "Strip bark from raw logs (debarked log + bark pile).",
                FactoryItemType.RawLog, 1, FactoryItemType.DebarkedLog, 1, 4f, 8d, "entrinder"),
            // Platzhalter bis LogPiece-Items (P2): Stamm → 4 „Stücke“ als Firewood-Stand-in, Takt 6s (Fichte).
            new RecipeSeed("buck", "Buck", "Ablängen: Stamm → 4 Stammstücke (Platzhalter bis LogPiece).",
                FactoryItemType.RawLog, 1, FactoryItemType.Firewood, 4, 6f, 3d, "stammzerteiler"),
            new RecipeSeed("firewood", "Firewood", "Hydraulic split: thick logs into firewood pieces.",
                FactoryItemType.RawLog, 1, FactoryItemType.Firewood, 1, 1.5f, 3d, "holzspalter"),
            new RecipeSeed("planks", "Planks", "Circular saw: milled boards from raw logs.",
                FactoryItemType.RawLog, 2, FactoryItemType.Planks, 1, 2f, 10d, "kreissaege_station"),
            new RecipeSeed("paper", "Paper", "Pulped planks pressed into paper.",
                FactoryItemType.Planks, 2, FactoryItemType.Paper, 1, 3.5f, 30d, "paper_press"),
            new RecipeSeed("furniture", "Furniture", "Finished goods from quality planks.",
                FactoryItemType.Planks, 3, FactoryItemType.Furniture, 1, 5f, 95d, "furniture_workshop"),
            new RecipeSeed("bio_fuel", "Bio-Fuel", "Refined fuel distilled from raw logs.",
                FactoryItemType.RawLog, 4, FactoryItemType.BioFuel, 1, 6f, 40d, "bio_fuel_refinery"),
            new RecipeSeed("wood_chips", "Wood Chips", "Chip branches and bark scrap into wood chips.",
                FactoryItemType.RawLog, 1, FactoryItemType.WoodChips, 2, 1.2f, 1.5d, "haecksler")
        };

        /// <summary>
        /// Industry shop machine catalog (FactoryShopUI). Add new Carlo machines here —
        /// they appear in the existing Industry shop only (no separate booth).
        /// </summary>
        public static FactoryMachineCatalogEntry[] BuildMachineEntries()
        {
            return new[]
            {
                // Stylized factory pack (Blender low-poly) — first in shop.
                Entry("kreissaege_station", "Kreissäge-Station", "Circular saw station: raw logs → boards/planks (2s / 2 logs / $10).", "planks", 400d, 160d, 220d, 4, 4, false),
                Entry("holzspalter", "Holzspalter", "Hydraulic wood splitter: thick logs → firewood (1.5s / 1 log / $3).", "firewood", 250d, 100d, 150d, 3, 4, false),
                Entry("haecksler", "Häcksler", "Wood chipper: branches/bark scrap → wood chips (1.2s / 1 scrap / $1.5).", "wood_chips", 350d, 120d, 180d, 6, 8, false),
                Entry("entrinder", "Entrindungsmaschine", "Entrindet Stämme/Stücke; Nebenprodukt Rinde (Design $450 / 18 kW).", "debark", 450d, 80d, 120d, 4, 4, false),
                Entry("stammzerteiler", "Stammzerteiler", "Ablängen: Trunk → N Stücke (Design $800 / 22 kW / 6×3×3).", "buck", 800d, 200d, 280d, 2, 8, false),
                Entry("paper_press", "Paper Press", "Presses planks into paper (3.5s / 2 planks / $30).", "paper", 900d, 300d, 400d, 2, 3, false),
                Entry("furniture_workshop", "Furniture Workshop", "Builds furniture from planks (5s / 3 planks / $95).", "furniture", 1800d, 500d, 700d, 3, 2, false),
                Entry("bio_fuel_refinery", "Bio-Fuel Refinery", "Distills raw logs into bio-fuel (6s / 4 logs / $40).", "bio_fuel", 2200d, 650d, 900d, 4, 3, false),
                Entry("auto_seller", "Auto-Seller", "Sells buffered factory goods for currency.", string.Empty, 500d, 200d, 250d, 8, 0, true)
            };
        }

        public static FactoryBeltCatalogEntry[] BuildBeltEntries()
        {
            return new[]
            {
                // Stylized modular conveyors (Blender low-poly) — FactoryShopUI belt cards only.
                Belt("belt_standard", "Conveyor Straight", "Modular straight belt with hazard rails + lamp.", ConveyorBeltTier.Standard, 75d, 1.5f, 0.75f, 8),
                Belt("belt_curve_90", "Conveyor Curve 90°", "Modular 90° curve belt section.", ConveyorBeltTier.Curve, 95d, 1.4f, 0.75f, 8),
                Belt("belt_high_speed", "High-Speed Belt", "Faster belt with tighter spacing.", ConveyorBeltTier.HighSpeed, 220d, 3.5f, 0.45f, 12),
                Belt("belt_splitter", "Splitter Belt", "Splits one input line into two outputs.", ConveyorBeltTier.Splitter, 300d, 1.8f, 0.7f, 10),
                Belt("belt_merger", "Merger Belt", "Merges two inputs onto one output lane.", ConveyorBeltTier.Merger, 300d, 1.8f, 0.7f, 10),
                Belt("belt_sorter", "Sorter Belt", "Filters a single item type forward; rejects the rest.", ConveyorBeltTier.Sorter, 450d, 2f, 0.65f, 10),
                Belt("belt_overflow", "Overflow Belt", "Accepts jammed items when the primary line is full.", ConveyorBeltTier.Overflow, 280d, 2.2f, 0.55f, 14)
            };
        }

        public static FactoryItemSaleEntry[] BuildSaleEntries()
        {
            return new[]
            {
                new FactoryItemSaleEntry { itemType = FactoryItemType.RawLog, saleValue = 5d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.DebarkedLog, saleValue = 8d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.Firewood, saleValue = 3d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.Planks, saleValue = 10d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.Paper, saleValue = 30d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.Furniture, saleValue = 95d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.BioFuel, saleValue = 40d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.WoodChips, saleValue = 1.5d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.Stone, saleValue = 6d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.ResinSap, saleValue = 14d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.PeatBiomass, saleValue = 12d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.BranchesBark, saleValue = 3d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.CharcoalWood, saleValue = 18d },
                new FactoryItemSaleEntry { itemType = FactoryItemType.MushroomsMoss, saleValue = 10d }
            };
        }

        private static FactoryMachineCatalogEntry Entry(
            string id,
            string name,
            string description,
            string recipeId,
            double purchase,
            double upgrade,
            double overclock,
            int inputCap,
            int outputCap,
            bool autoSeller)
        {
            return new FactoryMachineCatalogEntry
            {
                machineId = id,
                displayName = name,
                description = description,
                recipeId = recipeId,
                basePurchaseCost = purchase,
                baseUpgradeCost = upgrade,
                baseOverclockCost = overclock,
                inputBufferCapacity = inputCap,
                outputBufferCapacity = outputCap,
                isAutoSeller = autoSeller
            };
        }

        private static FactoryBeltCatalogEntry Belt(
            string id,
            string name,
            string description,
            ConveyorBeltTier tier,
            double purchase,
            float speed,
            float spacing,
            int maxItems)
        {
            return new FactoryBeltCatalogEntry
            {
                beltId = id,
                displayName = name,
                description = description,
                tier = tier,
                basePurchaseCost = purchase,
                speedUnitsPerSecond = speed,
                itemSpacing = spacing,
                maxItemsOnBelt = maxItems
            };
        }
    }
}
