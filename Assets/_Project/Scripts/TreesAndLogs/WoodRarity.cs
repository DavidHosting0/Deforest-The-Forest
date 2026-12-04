using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>Rarity ladder of the 8 wood species (design doc table 2.1).</summary>
    public enum WoodRarity
    {
        LocalBurnt = 0,
        VeryCommon = 1,
        Common = 2,
        Standard = 3,
        Uncommon = 4,
        Rare = 5,
        VeryRare = 6,
        Legendary = 7
    }

    public static class WoodRarityExtensions
    {
        public static string DisplayNameDe(this WoodRarity rarity)
        {
            switch (rarity)
            {
                case WoodRarity.LocalBurnt: return "Lokal (Brandwald)";
                case WoodRarity.VeryCommon: return "Sehr haeufig";
                case WoodRarity.Common: return "Haeufig";
                case WoodRarity.Standard: return "Gewoehnlich";
                case WoodRarity.Uncommon: return "Ungewoehnlich";
                case WoodRarity.Rare: return "Selten";
                case WoodRarity.VeryRare: return "Sehr selten";
                case WoodRarity.Legendary: return "Legendaer";
                default: return rarity.ToString();
            }
        }

        public static string DisplayNameEn(this WoodRarity rarity)
        {
            switch (rarity)
            {
                case WoodRarity.LocalBurnt: return "Local (Burnt Forest)";
                case WoodRarity.VeryCommon: return "Very Common";
                case WoodRarity.Common: return "Common";
                case WoodRarity.Standard: return "Standard";
                case WoodRarity.Uncommon: return "Uncommon";
                case WoodRarity.Rare: return "Rare";
                case WoodRarity.VeryRare: return "Very Rare";
                case WoodRarity.Legendary: return "Legendary";
                default: return rarity.ToString();
            }
        }

        /// <summary>Badge colour for HUD labels (grey to gold ladder).</summary>
        public static Color BadgeColor(this WoodRarity rarity)
        {
            switch (rarity)
            {
                case WoodRarity.LocalBurnt: return new Color32(0x8E, 0x84, 0x79, 0xFF);
                case WoodRarity.VeryCommon: return new Color32(0xB8, 0xB8, 0xB0, 0xFF);
                case WoodRarity.Common: return new Color32(0xE8, 0xE8, 0xDC, 0xFF);
                case WoodRarity.Standard: return new Color32(0x7F, 0xC8, 0x6B, 0xFF);
                case WoodRarity.Uncommon: return new Color32(0x4F, 0xB0, 0xE0, 0xFF);
                case WoodRarity.Rare: return new Color32(0xC0, 0x7A, 0xF0, 0xFF);
                case WoodRarity.VeryRare: return new Color32(0xF0, 0x8A, 0x3C, 0xFF);
                case WoodRarity.Legendary: return new Color32(0xFF, 0xD7, 0x3A, 0xFF);
                default: return Color.white;
            }
        }
    }
}
