using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI
{
    public enum WoodPromptLanguage
    {
        German = 0,
        English = 1
    }

    /// <summary>What the player currently holds / drives; drives the actionable hint of an inspect prompt.</summary>
    public struct WoodInspectContext
    {
        /// <summary>Category of the equipped tool (<see cref="ToolCategory.Hands"/> when nothing is equipped).</summary>
        public ToolCategory Tool;
        /// <summary>Tier of the equipped tool (1-4). A chainsaw Mk3 is Saw tier 4.</summary>
        public int ToolTier;
        /// <summary>True while the player already carries something (suppresses "pick up" style hints).</summary>
        public bool IsCarrying;

        public static WoodInspectContext BareHands => new WoodInspectContext { Tool = ToolCategory.Hands, ToolTier = 0 };

        public static WoodInspectContext Saw(int tier) => new WoodInspectContext { Tool = ToolCategory.Saw, ToolTier = tier };

        public static WoodInspectContext Axe(int tier) => new WoodInspectContext { Tool = ToolCategory.Axe, ToolTier = tier };
    }

    /// <summary>Structured result so the HUD can lay out the lines itself or use <see cref="ToRichText"/> / <see cref="ToPlainText"/>.</summary>
    public readonly struct WoodInspectPrompt
    {
        public readonly bool Valid;
        public readonly string Title;
        public readonly string RarityBadge;
        public readonly Color RarityColor;
        public readonly string Dimensions;
        public readonly string State;
        public readonly string Value;
        public readonly string Hint;
        public readonly bool HintIsWarning;

        public WoodInspectPrompt(string title, string rarityBadge, Color rarityColor, string dimensions, string state,
            string value, string hint, bool hintIsWarning)
        {
            Valid = true;
            Title = title ?? string.Empty;
            RarityBadge = rarityBadge ?? string.Empty;
            RarityColor = rarityColor;
            Dimensions = dimensions ?? string.Empty;
            State = state ?? string.Empty;
            Value = value ?? string.Empty;
            Hint = hint ?? string.Empty;
            HintIsWarning = hintIsWarning;
        }

        public static WoodInspectPrompt Empty => default;

        /// <summary>TextMeshPro rich text: rarity badge in its colour, hint in warning orange when it blocks the action.</summary>
        public string ToRichText()
        {
            if (!Valid)
            {
                return string.Empty;
            }

            string badgeHex = ColorUtility.ToHtmlStringRGB(RarityColor);
            StringBuilder sb = new StringBuilder(160);
            sb.Append("<color=#").Append(badgeHex).Append('>').Append('[').Append(RarityBadge).Append("]</color> <b>")
                .Append(Title).Append("</b>");
            AppendLine(sb, Dimensions);
            AppendLine(sb, State);
            AppendLine(sb, Value);
            if (Hint.Length > 0)
            {
                sb.Append('\n').Append(HintIsWarning ? "<color=#FFB347>" : "<color=#9FE08A>").Append(Hint).Append("</color>");
            }

            return sb.ToString();
        }

        public string ToPlainText()
        {
            if (!Valid)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(160);
            sb.Append('[').Append(RarityBadge).Append("] ").Append(Title);
            AppendLine(sb, Dimensions);
            AppendLine(sb, State);
            AppendLine(sb, Value);
            AppendLine(sb, Hint);
            return sb.ToString();
        }

        private static void AppendLine(StringBuilder sb, string line)
        {
            if (!string.IsNullOrEmpty(line))
            {
                sb.Append('\n').Append(line);
            }
        }

        public override string ToString() => ToPlainText();
    }

    /// <summary>
    /// German / English HUD prompt text for <see cref="LogTrunk"/> and <see cref="LogPiece"/> (design doc 5.3 / plan Stream D).
    /// Shows species name, rarity badge colour, dimensions, exact kilograms, remaining pieces or debarked state, sale value and a plank
    /// value preview, plus an actionable hint ("Zu schwer (1.330 kg) — Kran/Forwarder/Skycrane nutzen!", "Kettensäge Tier 3+ benötigt").
    /// Stateless; allocates only the result strings.
    /// </summary>
    public static class WoodInspectPromptFormatter
    {
        /// <summary>Language used by the overloads that take no explicit language. German is the game's default.</summary>
        public static WoodPromptLanguage DefaultLanguage = WoodPromptLanguage.German;

        #region Trunk

        public static string FormatTrunk(LogTrunk trunk, WoodInspectContext context)
        {
            return BuildTrunk(trunk, context, DefaultLanguage).ToRichText();
        }

        public static string FormatTrunk(LogTrunk trunk, WoodInspectContext context, WoodPromptLanguage language)
        {
            return BuildTrunk(trunk, context, language).ToRichText();
        }

        public static WoodInspectPrompt BuildTrunk(LogTrunk trunk, WoodInspectContext context, WoodPromptLanguage language)
        {
            if (trunk == null || !trunk.HasSpec)
            {
                return WoodInspectPrompt.Empty;
            }

            bool de = language == WoodPromptLanguage.German;
            WoodSpeciesSpec spec = trunk.Spec;
            int remaining = trunk.RemainingPieces;
            float kg = trunk.CurrentWeightKg;

            string title = (de ? spec.NameDe : spec.NameEn) + (de ? "-Stamm" : " trunk");
            string dims = FormatLength(trunk.CurrentLengthMeters, de) + " · Ø " + FormatLength(trunk.DiameterMeters, de) + " · "
                          + WoodVehicleCompatibility.FormatWeightKg(kg, de) + " kg";
            string state = de
                ? remaining + (remaining == 1 ? " Stück übrig" : " Stücke übrig") + " (von " + trunk.TotalPieces + ")"
                : remaining + (remaining == 1 ? " piece left" : " pieces left") + " (of " + trunk.TotalPieces + ")";

            double sale = trunk.GetSaleValue(1f);
            WoodValueQuote quote = WoodValueLedger.Quote(spec, false);
            string value = de
                ? "Verkauf " + FormatMoney(sale, true) + " · Bretter ca. " + FormatMoney(quote.PlankValue * remaining, true)
                : "Sale " + FormatMoney(sale, false) + " · Planks approx. " + FormatMoney(quote.PlankValue * remaining, false);

            string hint = TrunkHint(spec, kg, trunk.CurrentLengthMeters, context, de, out bool warning);
            return new WoodInspectPrompt(title, RarityName(spec.Rarity, de), spec.Rarity.BadgeColor(), dims, state, value, hint, warning);
        }

        private static string TrunkHint(in WoodSpeciesSpec spec, float kg, float lengthMeters, WoodInspectContext ctx, bool de, out bool warning)
        {
            warning = true;
            if (spec.RequiresSawForTrunk && !(ctx.Tool == ToolCategory.Saw && ctx.ToolTier >= spec.RequiredToolTier))
            {
                return SawTierHint(spec.RequiredToolTier, de) + (de ? " oder Harvester / Trunk Cutter" : " or Harvester / Trunk Cutter");
            }

            if (!WoodEconomyConstants.IsHandCarryable(kg))
            {
                string haulers = WoodVehicleCompatibility.DescribeTrunkHaulers(kg, lengthMeters, de);
                string weight = WoodVehicleCompatibility.FormatWeightKg(kg, de);
                if (haulers.Length == 0)
                {
                    haulers = de ? "Skycrane" : "Skycrane";
                }

                return de
                    ? "Zu schwer (" + weight + " kg) — absägen oder " + haulers + " nutzen!"
                    : "Too heavy (" + weight + " kg) - buck it or use " + haulers + "!";
            }

            warning = false;
            return de ? "Zum Zersägen schlagen / sägen" : "Hit or saw to buck";
        }

        #endregion

        #region Piece

        public static string FormatPiece(LogPiece piece, WoodInspectContext context)
        {
            return BuildPiece(piece, context, DefaultLanguage).ToRichText();
        }

        public static string FormatPiece(LogPiece piece, WoodInspectContext context, WoodPromptLanguage language)
        {
            return BuildPiece(piece, context, language).ToRichText();
        }

        public static WoodInspectPrompt BuildPiece(LogPiece piece, WoodInspectContext context, WoodPromptLanguage language)
        {
            if (piece == null)
            {
                return WoodInspectPrompt.Empty;
            }

            bool de = language == WoodPromptLanguage.German;
            if (!WoodSpeciesCatalog.TryGet(piece.Definition, out WoodSpeciesSpec spec))
            {
                return BuildGenericPiece(piece, de);
            }

            bool debarked = piece.IsDebarked;
            float kg = WoodVehicleCompatibility.ResolvePieceWeightKg(piece);
            float length = WoodVehicleCompatibility.ResolvePieceLengthMeters(piece);
            float diameter = WoodVehicleCompatibility.ResolvePieceDiameterMeters(piece);

            string title = (de ? spec.NameDe : spec.NameEn) + (de ? "-Stück" : " log piece");
            string dims = FormatLength(length, de) + " · Ø " + FormatLength(diameter, de) + " · "
                          + WoodVehicleCompatibility.FormatWeightKg(kg, de) + " kg";
            string state = debarked ? (de ? "Entrindet (+15 % Brettwert)" : "Debarked (+15% plank value)") : (de ? "Mit Rinde" : "Bark on");

            double sale = piece.GetSaleValue(1f);
            WoodValueQuote quote = WoodValueLedger.Quote(spec, debarked);
            string planks = de
                ? "Verkauf " + FormatMoney(sale, true) + " · Bretter " + quote.PlankUnits + " × " + FormatMoney(quote.PlankUnitValue, true)
                  + " = " + FormatMoney(quote.PlankValue, true)
                : "Sale " + FormatMoney(sale, false) + " · Planks " + quote.PlankUnits + " × " + FormatMoney(quote.PlankUnitValue, false)
                  + " = " + FormatMoney(quote.PlankValue, false);

            string hint = PieceHint(piece, spec, kg, context, de, out bool warning);
            return new WoodInspectPrompt(title, RarityName(spec.Rarity, de), spec.Rarity.BadgeColor(), dims, state, planks, hint, warning);
        }

        private static WoodInspectPrompt BuildGenericPiece(LogPiece piece, bool de)
        {
            string name = piece.Definition != null ? piece.Definition.DisplayName : (de ? "Holz" : "Wood");
            string state = piece.IsDebarked ? (de ? "Entrindet" : "Debarked") : (de ? "Mit Rinde" : "Bark on");
            string value = (de ? "Verkauf " : "Sale ") + FormatMoney(piece.GetSaleValue(1f), de);
            return new WoodInspectPrompt(name, RarityName(WoodRarity.Standard, de), WoodRarity.Standard.BadgeColor(), string.Empty, state, value, string.Empty, false);
        }

        private static string PieceHint(LogPiece piece, in WoodSpeciesSpec spec, float kg, WoodInspectContext ctx, bool de, out bool warning)
        {
            warning = true;
            if (kg > 0f && !WoodEconomyConstants.IsHandCarryable(kg))
            {
                return WoodVehicleCompatibility.FormatHeavyPieceHint(kg, de);
            }

            if (!piece.IsDebarked && ctx.Tool != ToolCategory.Debarker)
            {
                warning = false;
                return de ? "Entrinden für +15 % Brettwert" : "Debark for +15% plank value";
            }

            warning = false;
            if (ctx.IsCarrying)
            {
                return string.Empty;
            }

            return de ? "[E] Aufheben" : "[E] Pick up";
        }

        #endregion

        #region Shared helpers

        /// <summary>"Kettensäge Tier 3+ benötigt" / "Chainsaw tier 3+ required".</summary>
        public static string SawTierHint(int tier, bool german)
        {
            return german ? "Kettensäge Tier " + tier + "+ benötigt" : "Chainsaw tier " + tier + "+ required";
        }

        public static string RarityName(WoodRarity rarity, bool german)
        {
            switch (rarity)
            {
                case WoodRarity.LocalBurnt: return german ? "Lokal" : "Local";
                case WoodRarity.VeryCommon: return german ? "Sehr häufig" : "Very Common";
                case WoodRarity.Common: return german ? "Häufig" : "Common";
                case WoodRarity.Standard: return german ? "Gewöhnlich" : "Standard";
                case WoodRarity.Uncommon: return german ? "Ungewöhnlich" : "Uncommon";
                case WoodRarity.Rare: return german ? "Selten" : "Rare";
                case WoodRarity.VeryRare: return german ? "Sehr selten" : "Very Rare";
                case WoodRarity.Legendary: return german ? "Legendär" : "Legendary";
                default: return rarity.ToString();
            }
        }

        /// <summary>"12,0 m" (German) / "12.0 m" (English).</summary>
        public static string FormatLength(float meters, bool german)
        {
            string text = meters.ToString("0.0", CultureInfo.InvariantCulture);
            return (german ? text.Replace('.', ',') : text) + " m";
        }

        /// <summary>"$195" / "$44,85" (German) / "$1,330" (English). Whole amounts drop the decimals.</summary>
        public static string FormatMoney(double value, bool german)
        {
            double rounded = Math.Round(value);
            if (Math.Abs(value - rounded) < 0.005d)
            {
                return "$" + WoodVehicleCompatibility.FormatWeightKg((float)rounded, german);
            }

            string text = value.ToString("0.00", CultureInfo.InvariantCulture);
            string[] parts = text.Split('.');
            string whole = WoodVehicleCompatibility.FormatWeightKg(float.Parse(parts[0], CultureInfo.InvariantCulture), german);
            return "$" + whole + (german ? "," : ".") + parts[1];
        }

        #endregion

        #region Self test

        /// <summary>Engine-free checks of the string helpers (rarity names, money / length formatting, hints).</summary>
        public static bool RunSelfTest(out string report)
        {
            StringBuilder sb = new StringBuilder();
            int errors = 0;

            void Expect(bool ok, string message)
            {
                if (!ok)
                {
                    errors++;
                    sb.AppendLine("FAIL " + message);
                }
            }

            Expect(FormatMoney(195d, true) == "$195", "money whole " + FormatMoney(195d, true));
            Expect(FormatMoney(1330d, true) == "$1.330" && FormatMoney(1330d, false) == "$1,330", "money grouping");
            Expect(FormatMoney(44.85d, true) == "$44,85" && FormatMoney(44.85d, false) == "$44.85", "money decimals");
            Expect(FormatLength(12f, true) == "12,0 m" && FormatLength(12f, false) == "12.0 m", "length");
            Expect(SawTierHint(3, true) == "Kettensäge Tier 3+ benötigt", "saw hint de");
            Expect(WoodVehicleCompatibility.FormatHeavyPieceHint(1330f, true) == "Zu schwer (1.330 kg) — Kran/Forwarder/Skycrane nutzen!", "heavy hint de");

            foreach (WoodSpeciesSpec spec in WoodSpeciesCatalog.All)
            {
                Expect(RarityName(spec.Rarity, true).Length > 0, "rarity name " + spec.Id);
            }

            WoodInspectPrompt prompt = new WoodInspectPrompt("Test", "Selten", Color.white, "1 m", "state", "value", "hint", true);
            Expect(prompt.ToRichText().Contains("<color=#FFFFFF>[Selten]</color>"), "rich text badge");
            Expect(prompt.ToPlainText().StartsWith("[Selten] Test"), "plain text");

            sb.Insert(0, errors == 0 ? "[WoodInspectPromptFormatter] RunSelfTest PASS\n" : "[WoodInspectPromptFormatter] RunSelfTest FAIL (" + errors + ")\n");
            report = sb.ToString();
            return errors == 0;
        }

        #endregion
    }
}
