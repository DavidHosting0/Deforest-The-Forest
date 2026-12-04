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
        WoodChips = 8,
        Stone = 9,
        ResinSap = 10,
        PeatBiomass = 11,
        BranchesBark = 12,
        CharcoalWood = 13,
        MushroomsMoss = 14,
        WoodPellets = 15,
        Chipboard = 16,
        DieselFuel = 17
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
        public const string Stone = "stone";
        public const string ResinSap = "resin_sap";
        public const string PeatBiomass = "peat_biomass";
        public const string BranchesBark = "branches_bark";
        public const string CharcoalWood = "charcoal_wood";
        public const string MushroomsMoss = "mushrooms_moss";
        public const string WoodPellets = "wood_pellets";
        public const string Chipboard = "chipboard";
        public const string DieselFuel = "diesel_fuel";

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
                case FactoryItemType.Stone: return Stone;
                case FactoryItemType.ResinSap: return ResinSap;
                case FactoryItemType.PeatBiomass: return PeatBiomass;
                case FactoryItemType.BranchesBark: return BranchesBark;
                case FactoryItemType.CharcoalWood: return CharcoalWood;
                case FactoryItemType.MushroomsMoss: return MushroomsMoss;
                case FactoryItemType.WoodPellets: return WoodPellets;
                case FactoryItemType.Chipboard: return Chipboard;
                case FactoryItemType.DieselFuel: return DieselFuel;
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
                case Stone: return FactoryItemType.Stone;
                case ResinSap: return FactoryItemType.ResinSap;
                case PeatBiomass: return FactoryItemType.PeatBiomass;
                case BranchesBark: return FactoryItemType.BranchesBark;
                case CharcoalWood: return FactoryItemType.CharcoalWood;
                case MushroomsMoss: return FactoryItemType.MushroomsMoss;
                case WoodPellets: return FactoryItemType.WoodPellets;
                case Chipboard: return FactoryItemType.Chipboard;
                case DieselFuel: return FactoryItemType.DieselFuel;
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
                case FactoryItemType.Stone: return "Stone";
                case FactoryItemType.ResinSap: return "Resin Sap";
                case FactoryItemType.PeatBiomass: return "Peat Biomass";
                case FactoryItemType.BranchesBark: return "Branches & Bark";
                case FactoryItemType.CharcoalWood: return "Charcoal Wood";
                case FactoryItemType.MushroomsMoss: return "Mushrooms & Moss";
                case FactoryItemType.WoodPellets: return "Wood Pellets";
                case FactoryItemType.Chipboard: return "Chipboard";
                case FactoryItemType.DieselFuel: return "Diesel Fuel";
                default: return "None";
            }
        }
    }
}
