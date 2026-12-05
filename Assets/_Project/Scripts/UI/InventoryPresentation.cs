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
                return "Freie Hände";
            }

            string id = tool.ToolId;
            if (!string.IsNullOrEmpty(id))
            {
                switch (id)
                {
                    case "bare_hands": return "Freie Hände";
                    case "starter_axe": return "Starter-Axt";
                    case "iron_axe": return "Eisen-Axt";
                    case "debarking_spud": return "Entrindungseisen";
                    case "chainsaw_mk1": return "Kettensäge Mk.1";
                    case "chainsaw_mk2": return "Profi-Kettensäge Mk.2";
                    case "chainsaw_mk3": return "Schwerlast-Kettensäge Mk.3";
                }
            }

            return CategoryNameDe(tool.Category);
        }

        public static string ToolShortNameDe(ToolDefinition tool)
        {
            if (tool == null)
            {
                return "Hände";
            }

            string id = tool.ToolId;
            if (!string.IsNullOrEmpty(id))
            {
                switch (id)
                {
                    case "bare_hands": return "Hände";
                    case "starter_axe": return "Axt T1";
                    case "iron_axe": return "Axt T2";
                    case "debarking_spud": return "Entrinder";
                    case "chainsaw_mk1": return "Säge 1";
                    case "chainsaw_mk2": return "Säge 2";
                    case "chainsaw_mk3": return "Säge 3";
                }
            }

            return CategoryNameDe(tool.Category);
        }

        public static string ToolDescriptionDe(ToolDefinition tool)
        {
            if (tool == null)
            {
                return "Ohne Werkzeug — greifen, tragen und einfache Arbeit im Wald.";
            }

            string id = tool.ToolId;
            if (!string.IsNullOrEmpty(id))
            {
                switch (id)
                {
                    case "bare_hands":
                        return "Ohne Werkzeug — greifen, tragen und einfache Arbeit im Wald.";
                    case "starter_axe":
                        return "Leichte Axt für den Einstieg. Gut für junge Stämme und Äste.";
                    case "iron_axe":
                        return "Robuste Eisen-Axt — mehr Durchschlagskraft bei größeren Bäumen.";
                    case "debarking_spud":
                        return "Entrindet liegendes Holz vor dem Weiterverkauf oder der Fabrik.";
                    case "chainsaw_mk1":
                        return "Motorisierte Säge für schnelles Fällen und Zuschneiden.";
                    case "chainsaw_mk2":
                        return "Leistungsstärkere Profi-Säge für dichtere Bestände.";
                    case "chainsaw_mk3":
                        return "Schwerlast-Kettensäge für die dicksten Stämme.";
                }
            }

            switch (tool.Category)
            {
                case ToolCategory.Axe: return "Handaxt zum Fällen und Spalten.";
                case ToolCategory.Saw: return "Säge für schnelles Fällen und Zuschneiden.";
                case ToolCategory.Debarker: return "Werkzeug zum Entrinden von Stämmen.";
                default: return "Werkzeug aus dem Forstinventar.";
            }
        }

        public static string CategoryNameDe(ToolCategory category)
        {
            switch (category)
            {
                case ToolCategory.Axe: return "Axt";
                case ToolCategory.Saw: return "Säge";
                case ToolCategory.Debarker: return "Entrinder";
                case ToolCategory.Hands: return "Hände";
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

            return selected ? GarageUiKit.Emerald : GarageUiKit.TextSecondary;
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
                case FactoryItemType.Furniture: return "Möbel";
                case FactoryItemType.BioFuel: return "Biokraftstoff";
                case FactoryItemType.WoodChips: return "Hackschnitzel";
                case FactoryItemType.Stone: return "Stein";
                case FactoryItemType.ResinSap: return "Harz";
                case FactoryItemType.PeatBiomass: return "Torf-Biomasse";
                case FactoryItemType.BranchesBark: return "Äste & Rinde";
                case FactoryItemType.CharcoalWood: return "Holzkohle";
                case FactoryItemType.MushroomsMoss: return "Pilze & Moos";
                case FactoryItemType.WoodPellets: return "Holzpellets";
                case FactoryItemType.Chipboard: return "Spanplatte";
                case FactoryItemType.DieselFuel: return "Diesel";
                default:
                    return string.IsNullOrEmpty(resourceId) ? "Unbekannt" : resourceId;
            }
        }

        public static string ResourceDescriptionDe(string resourceId)
        {
            switch (FactoryItemIds.FromResourceId(resourceId))
            {
                case FactoryItemType.RawLog:
                    return "Frisch gefällte Stämme — Basis für Entrinden und Weiterverarbeitung.";
                case FactoryItemType.DebarkedLog:
                    return "Entrindete Stämme, bereit für Sägewerk oder Verkauf.";
                case FactoryItemType.Firewood:
                    return "Gespaltenes Brennholz für Lager und Handel.";
                case FactoryItemType.Planks:
                    return "Gesägte Bretter aus der Fabrikproduktion.";
                case FactoryItemType.Paper:
                    return "Veredeltes Papier aus Holzstoff.";
                case FactoryItemType.Furniture:
                    return "Fertige Möbelstücke aus der Werkstattlinie.";
                case FactoryItemType.BioFuel:
                    return "Biokraftstoff aus forstlicher Biomasse.";
                case FactoryItemType.WoodChips:
                    return "Hackschnitzel für Energie und Spanplatten.";
                case FactoryItemType.Stone:
                    return "Stein aus dem Gelände — Bau und Beschwerung.";
                case FactoryItemType.ResinSap:
                    return "Harz und Saft aus Nadelholz.";
                case FactoryItemType.PeatBiomass:
                    return "Torf-Biomasse für Brennstoffmischungen.";
                case FactoryItemType.BranchesBark:
                    return "Äste und Rinde als Nebenprodukt der Ernte.";
                case FactoryItemType.CharcoalWood:
                    return "Holzkohle aus kontrollierter Verkohlung.";
                case FactoryItemType.MushroomsMoss:
                    return "Pilze und Moos — Sammelgut aus dem Unterholz.";
                case FactoryItemType.WoodPellets:
                    return "Presslinge aus Sägespänen und Hackschnitzeln.";
                case FactoryItemType.Chipboard:
                    return "Spanplatten aus Holzresten der Fabrik.";
                case FactoryItemType.DieselFuel:
                    return "Diesel für Fahrzeuge und Maschinen.";
                default:
                    return "Ressourcenstapel im Forstlager.";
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
