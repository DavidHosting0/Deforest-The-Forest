using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Tools;
using DeforestTheForest.UI.Vehicle;
using DeForest.Factory;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Shared German labels + fallback icons for player inventory / hotbar.
    /// Keeps ToolDefinition / FactoryItemIds English asset ids while the HUD speaks German.
    /// </summary>
    public static class InventoryPresentation
    {
        public static string ToolNameDe(ToolDefinition tool)
        {
            if (tool == null)
            {
                return "Freie Haende";
            }

            string id = tool.ToolId;
            if (!string.IsNullOrEmpty(id))
            {
                switch (id)
                {
                    case "bare_hands": return "Freie Haende";
                    case "starter_axe": return "Starter-Axt";
                    case "iron_axe": return "Eisen-Axt";
                    case "debarking_spud": return "Entrindungseisen";
                    case "chainsaw_mk1": return "Kettensaege Mk.1";
                    case "chainsaw_mk2": return "Profi-Kettensaege Mk.2";
                    case "chainsaw_mk3": return "Schwerlast-Kettensaege Mk.3";
                }
            }

            return CategoryNameDe(tool.Category);
        }

        public static string ToolShortNameDe(ToolDefinition tool)
        {
            if (tool == null)
            {
                return "Haende";
            }

            string id = tool.ToolId;
            if (!string.IsNullOrEmpty(id))
            {
                switch (id)
                {
                    case "bare_hands": return "Haende";
                    case "starter_axe": return "Axt T1";
                    case "iron_axe": return "Axt T2";
                    case "debarking_spud": return "Entrinder";
                    case "chainsaw_mk1": return "Saege 1";
                    case "chainsaw_mk2": return "Saege 2";
                    case "chainsaw_mk3": return "Saege 3";
                }
            }

            return CategoryNameDe(tool.Category);
        }

        public static string CategoryNameDe(ToolCategory category)
        {
            switch (category)
            {
                case ToolCategory.Axe: return "Axt";
                case ToolCategory.Saw: return "Saege";
                case ToolCategory.Debarker: return "Entrinder";
                case ToolCategory.Hands: return "Haende";
                default: return category.ToString();
            }
        }

        public static Sprite ToolIcon(ToolDefinition tool)
        {
            if (tool != null && tool.Icon != null)
            {
                return tool.Icon;
            }

            return GarageUiKit.Icon(ToolIconKind(tool != null ? tool.Category : ToolCategory.Hands));
        }

        public static Color ToolIconTint(ToolDefinition tool, bool selected)
        {
            if (tool != null && tool.Icon != null)
            {
                return Color.white;
            }

            return selected ? GarageUiKit.Gold : GarageUiKit.TextSecondary;
        }

        public static GarageIcon ToolIconKind(ToolCategory category)
        {
            switch (category)
            {
                case ToolCategory.Axe: return GarageIcon.Axe;
                case ToolCategory.Saw: return GarageIcon.Saw;
                case ToolCategory.Debarker: return GarageIcon.Bolt;
                case ToolCategory.Hands: return GarageIcon.Person;
                default: return GarageIcon.Bolt;
            }
        }

        public static string ResourceNameDe(string resourceId)
        {
            FactoryItemType type = FactoryItemIds.FromResourceId(resourceId);
            switch (type)
            {
                case FactoryItemType.RawLog: return "Rohholz";
                case FactoryItemType.DebarkedLog: return "Entrindetes Holz";
                case FactoryItemType.Firewood: return "Brennholz";
                case FactoryItemType.Planks: return "Bretter";
                case FactoryItemType.Paper: return "Papier";
                case FactoryItemType.Furniture: return "Moebel";
                case FactoryItemType.BioFuel: return "Biokraftstoff";
                case FactoryItemType.WoodChips: return "Hackschnitzel";
                case FactoryItemType.Stone: return "Stein";
                case FactoryItemType.ResinSap: return "Harz";
                case FactoryItemType.PeatBiomass: return "Torf-Biomasse";
                case FactoryItemType.BranchesBark: return "Aeste & Rinde";
                case FactoryItemType.CharcoalWood: return "Holzkohle";
                case FactoryItemType.MushroomsMoss: return "Pilze & Moos";
                case FactoryItemType.WoodPellets: return "Holzpellets";
                case FactoryItemType.Chipboard: return "Spanplatte";
                case FactoryItemType.DieselFuel: return "Diesel";
                default:
                    return string.IsNullOrEmpty(resourceId) ? "Unbekannt" : resourceId;
            }
        }

        public static GarageIcon ResourceIconKind(string resourceId)
        {
            switch (FactoryItemIds.FromResourceId(resourceId))
            {
                case FactoryItemType.RawLog:
                case FactoryItemType.DebarkedLog:
                case FactoryItemType.Firewood:
                case FactoryItemType.CharcoalWood:
                    return GarageIcon.Log;
                case FactoryItemType.Planks:
                case FactoryItemType.Chipboard:
                case FactoryItemType.Furniture:
                    return GarageIcon.Board;
                case FactoryItemType.WoodChips:
                case FactoryItemType.WoodPellets:
                case FactoryItemType.Paper:
                    return GarageIcon.Box;
                case FactoryItemType.Stone:
                    return GarageIcon.Stone;
                case FactoryItemType.ResinSap:
                case FactoryItemType.BioFuel:
                case FactoryItemType.DieselFuel:
                    return GarageIcon.Drop;
                case FactoryItemType.PeatBiomass:
                case FactoryItemType.BranchesBark:
                case FactoryItemType.MushroomsMoss:
                    return GarageIcon.Leaf;
                default:
                    return GarageIcon.Box;
            }
        }

        public static Color ResourceIconColor(string resourceId)
        {
            switch (FactoryItemIds.FromResourceId(resourceId))
            {
                case FactoryItemType.RawLog: return new Color(0.72f, 0.48f, 0.22f, 1f);
                case FactoryItemType.DebarkedLog: return new Color(0.86f, 0.72f, 0.48f, 1f);
                case FactoryItemType.Firewood: return new Color(0.78f, 0.42f, 0.20f, 1f);
                case FactoryItemType.Planks: return new Color(0.90f, 0.78f, 0.48f, 1f);
                case FactoryItemType.Paper: return new Color(0.92f, 0.92f, 0.88f, 1f);
                case FactoryItemType.Furniture: return new Color(0.62f, 0.38f, 0.20f, 1f);
                case FactoryItemType.BioFuel: return new Color(0.42f, 0.82f, 0.38f, 1f);
                case FactoryItemType.WoodChips: return new Color(0.80f, 0.62f, 0.34f, 1f);
                case FactoryItemType.Stone: return new Color(0.62f, 0.66f, 0.68f, 1f);
                case FactoryItemType.ResinSap: return new Color(0.92f, 0.68f, 0.18f, 1f);
                case FactoryItemType.PeatBiomass: return new Color(0.42f, 0.32f, 0.20f, 1f);
                case FactoryItemType.BranchesBark: return new Color(0.48f, 0.34f, 0.18f, 1f);
                case FactoryItemType.CharcoalWood: return new Color(0.28f, 0.28f, 0.30f, 1f);
                case FactoryItemType.MushroomsMoss: return new Color(0.42f, 0.72f, 0.38f, 1f);
                case FactoryItemType.WoodPellets: return new Color(0.70f, 0.52f, 0.28f, 1f);
                case FactoryItemType.Chipboard: return new Color(0.76f, 0.64f, 0.40f, 1f);
                case FactoryItemType.DieselFuel: return new Color(0.92f, 0.78f, 0.28f, 1f);
                default: return GarageUiKit.Gold;
            }
        }

        public static string FormatAmount(double amount)
        {
            if (amount >= 1000d)
            {
                return amount.ToString("N0");
            }

            if (System.Math.Abs(amount - System.Math.Round(amount)) < 0.001d)
            {
                return ((long)System.Math.Round(amount)).ToString();
            }

            return amount.ToString("0.##");
        }
    }
}
