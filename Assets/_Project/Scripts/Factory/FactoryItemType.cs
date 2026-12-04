namespace DeForest.Factory
{
    /// <summary>
    /// All raw and processed goods that can move on belts, sit in machine buffers, or auto-sell.
    /// Ids map to <see cref="DeforestTheForest.EconomyAndUpgrades.GameManager"/> resource keys via
    /// <see cref="FactoryItemIds"/>.
    /// </summary>
    public enum FactoryItemType
    {
        None = 0,
        RawLog = 1,
        DebarkedLog = 2,
        Firewood = 3,
        Planks = 4,
        Paper = 5,
        Furniture = 6,
        BioFuel = 7,
        WoodChips = 8
    }

    /// <summary>Stable string ids shared with GameManager resource inventory.</summary>
    public static class FactoryItemIds
    {
        public const string RawLog = "raw_log";
        public const string DebarkedLog = "debarked_log";
        public const string Firewood = "firewood";
        public const string Planks = "planks";
        public const string Paper = "paper";
        public const string Furniture = "furniture";
        public const string BioFuel = "bio_fuel";
        public const string WoodChips = "wood_chips";

        public static string ToResourceId(FactoryItemType type)
        {
            switch (type)
            {
                case FactoryItemType.RawLog: return RawLog;
                case FactoryItemType.DebarkedLog: return DebarkedLog;
                case FactoryItemType.Firewood: return Firewood;
                case FactoryItemType.Planks: return Planks;
                case FactoryItemType.Paper: return Paper;
                case FactoryItemType.Furniture: return Furniture;
                case FactoryItemType.BioFuel: return BioFuel;
                case FactoryItemType.WoodChips: return WoodChips;
                default: return string.Empty;
            }
        }

        public static FactoryItemType FromResourceId(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId))
            {
                return FactoryItemType.None;
            }

            switch (resourceId)
            {
                case RawLog: return FactoryItemType.RawLog;
                case DebarkedLog: return FactoryItemType.DebarkedLog;
                case Firewood: return FactoryItemType.Firewood;
                case Planks: return FactoryItemType.Planks;
                case Paper: return FactoryItemType.Paper;
                case Furniture: return FactoryItemType.Furniture;
                case BioFuel: return FactoryItemType.BioFuel;
                case WoodChips: return FactoryItemType.WoodChips;
                default: return FactoryItemType.None;
            }
        }

        public static string DisplayName(FactoryItemType type)
        {
            switch (type)
            {
                case FactoryItemType.RawLog: return "Raw Log";
                case FactoryItemType.DebarkedLog: return "Debarked Log";
                case FactoryItemType.Firewood: return "Firewood";
                case FactoryItemType.Planks: return "Planks";
                case FactoryItemType.Paper: return "Paper";
                case FactoryItemType.Furniture: return "Furniture";
                case FactoryItemType.BioFuel: return "Bio-Fuel";
                case FactoryItemType.WoodChips: return "Wood Chips";
                default: return "None";
            }
        }
    }
}
