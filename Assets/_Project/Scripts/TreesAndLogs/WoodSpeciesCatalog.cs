using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>Stable id of the 8 wood species. Order is the save-file index (never reorder).</summary>
    public enum WoodSpeciesId
    {
        CharredDead = 0,
        Softwood = 1,
        ResinTree = 2,
        Hardwood = 3,
        SwampCypress = 4,
        GoldenMaple = 5,
        AncientSequoia = 6,
        Ironwood = 7
    }

    /// <summary>Resource granted when a tree of the species is felled (resource id, amount).</summary>
    public readonly struct WoodBonusDrop
    {
        public readonly string ResourceId;
        public readonly int Amount;

        public WoodBonusDrop(string resourceId, int amount)
        {
            ResourceId = resourceId;
            Amount = amount;
        }
    }

    /// <summary>
    /// Immutable per-species data of design doc tables 2.1, 2.2, 3.1 and 4.1. Single source of truth for trunk/piece
    /// physics, economy and visuals until <c>TreeDefinition</c> carries the same fields (Stream E).
    /// </summary>
    public readonly struct WoodSpeciesSpec
    {
        public readonly WoodSpeciesId Id;
        public readonly string TreeId;
        public readonly string LegacyTreeId;
        public readonly string NameDe;
        public readonly string NameEn;
        public readonly WoodRarity Rarity;

        public readonly int RequiredToolTier;
        public readonly float MaxHealth;
        public readonly float FellSeconds;
        public readonly float TreeHeightMeters;
        public readonly float TrunkDiameterMeters;
        public readonly float TrunkLengthMeters;
        public readonly int PieceCount;
        public readonly float PieceLengthMeters;
        public readonly float DensityKgPerM3;
        public readonly int PieceWeightKg;
        public readonly int TotalWeightKg;
        public readonly float CutSecondsPerCut;

        public readonly double WholeTrunkSaleValue;
        public readonly double PieceSaleValue;
        public readonly double TotalBuckedSaleValue;
        public readonly double DebarkedPieceSaleValue;
        public readonly double TotalDebarkedSaleValue;
        public readonly int PlanksPerPiece;
        public readonly double PlankUnitSaleValue;
        public readonly double TotalPlanksRawValue;
        public readonly double TotalPlanksDebarkedValue;
        public readonly int ChipsPerPiece;

        public readonly int DebrisBarkPileCount;
        public readonly WoodBonusDrop[] FellBonusDrops;

        public readonly Color32 BarkColor;
        public readonly Color32 BarkShadeColor;
        public readonly Color32 BarkAccentColor;
        public readonly Color32 DebarkedColor;
        public readonly Color32 SapwoodColor;
        public readonly Color32 HeartwoodColor;
        public readonly Color32 RingColor;

        public WoodSpeciesSpec(
            WoodSpeciesId id, string treeId, string legacyTreeId, string nameDe, string nameEn, WoodRarity rarity,
            int requiredToolTier, float maxHealth, float fellSeconds, float treeHeight, float trunkDiameter,
            float trunkLength, int pieceCount, float pieceLength, float density, int pieceWeightKg, int totalWeightKg,
            float cutSecondsPerCut,
            double wholeTrunkValue, double pieceValue, double totalBuckedValue, double debarkedPieceValue,
            double totalDebarkedValue, int planksPerPiece, double plankUnitValue, double totalPlanksRaw,
            double totalPlanksDebarked, int chipsPerPiece,
            int debrisBarkPiles, WoodBonusDrop[] bonusDrops,
            uint bark, uint barkShade, uint barkAccent, uint debarked, uint sapwood, uint heartwood, uint ring)
        {
            Id = id;
            TreeId = treeId;
            LegacyTreeId = legacyTreeId;
            NameDe = nameDe;
            NameEn = nameEn;
            Rarity = rarity;
            RequiredToolTier = requiredToolTier;
            MaxHealth = maxHealth;
            FellSeconds = fellSeconds;
            TreeHeightMeters = treeHeight;
            TrunkDiameterMeters = trunkDiameter;
            TrunkLengthMeters = trunkLength;
            PieceCount = pieceCount;
            PieceLengthMeters = pieceLength;
            DensityKgPerM3 = density;
            PieceWeightKg = pieceWeightKg;
            TotalWeightKg = totalWeightKg;
            CutSecondsPerCut = cutSecondsPerCut;
            WholeTrunkSaleValue = wholeTrunkValue;
            PieceSaleValue = pieceValue;
            TotalBuckedSaleValue = totalBuckedValue;
            DebarkedPieceSaleValue = debarkedPieceValue;
            TotalDebarkedSaleValue = totalDebarkedValue;
            PlanksPerPiece = planksPerPiece;
            PlankUnitSaleValue = plankUnitValue;
            TotalPlanksRawValue = totalPlanksRaw;
            TotalPlanksDebarkedValue = totalPlanksDebarked;
            ChipsPerPiece = chipsPerPiece;
            DebrisBarkPileCount = debrisBarkPiles;
            FellBonusDrops = bonusDrops ?? Array.Empty<WoodBonusDrop>();
            BarkColor = WoodSpeciesCatalog.Hex(bark);
            BarkShadeColor = WoodSpeciesCatalog.Hex(barkShade);
            BarkAccentColor = WoodSpeciesCatalog.Hex(barkAccent);
            DebarkedColor = WoodSpeciesCatalog.Hex(debarked);
            SapwoodColor = WoodSpeciesCatalog.Hex(sapwood);
            HeartwoodColor = WoodSpeciesCatalog.Hex(heartwood);
            RingColor = WoodSpeciesCatalog.Hex(ring);
        }

        public bool IsValid => PieceCount > 0;
        public string SpeciesKey => TreeId;
        public int TrunkAssetIndex => (int)Id;

        public float PieceVolumeM3 => Mathf.PI * (TrunkDiameterMeters * 0.5f) * (TrunkDiameterMeters * 0.5f) * PieceLengthMeters;
        public float TotalVolumeM3 => PieceVolumeM3 * PieceCount;
        public float StumpAndCrownMeters => TreeHeightMeters - TrunkLengthMeters;
        public bool IsHandCarryable => PieceWeightKg <= WoodEconomyConstants.MaxHandCarryKg;
        public int BuckCuts => PieceCount - 1;
        public float TotalBuckSeconds => BuckCuts * CutSecondsPerCut;
        public float BuckHealthPerCut => CutSecondsPerCut * WoodEconomyConstants.ReferenceBuckDps;
        public bool RequiresSawForTrunk => RequiredToolTier >= WoodEconomyConstants.HeavyTrunkMinToolTier;
        public double TotalChipsValue => ChipsPerPiece * PieceCount * WoodEconomyConstants.WoodChipUnitValue;
        public double PlankUnitSaleValueDebarked => TotalPlanksDebarkedValue / Math.Max(1, PlanksPerPiece * PieceCount);

        /// <summary>
        /// Value of a debarked piece divided by a raw piece, rounded down to float precision so that
        /// <c>Math.Ceiling(baseLogValue * multiplier)</c> returns exactly <see cref="DebarkedPieceSaleValue"/>.
        /// </summary>
        public float DebarkedValueMultiplier
        {
            get
            {
                double exact = DebarkedPieceSaleValue / PieceSaleValue;
                float f = (float)exact;
                if ((double)f > exact)
                {
                    f = BitDecrement(f);
                }

                return f;
            }
        }

        /// <summary>Piece weight (kg) for a piece of this species with a scaled radius / length (design 2.3, law 4).</summary>
        public int ComputePieceWeightKg(float radiusScale = 1f, float lengthScale = 1f)
        {
            if (Mathf.Approximately(radiusScale, 1f) && Mathf.Approximately(lengthScale, 1f))
            {
                return PieceWeightKg;
            }

            double w = PieceWeightKg * (double)radiusScale * radiusScale * lengthScale;
            return Math.Max(1, (int)Math.Round(w, MidpointRounding.AwayFromZero));
        }

        private static float BitDecrement(float value)
        {
            int bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
            bits += value > 0f ? -1 : 1;
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }
    }

    /// <summary>
    /// Authoritative data table of the 8 wood species plus the math self-test required by gate G4.
    /// Lookup by <see cref="WoodSpeciesId"/>, by tree id (including legacy GameDataCatalog aliases) or by <see cref="TreeDefinition"/>.
    /// </summary>
    public static class WoodSpeciesCatalog
    {
        public const int SpeciesCount = 8;

        private static readonly WoodSpeciesSpec[] Specs =
        {
            new WoodSpeciesSpec(
                WoodSpeciesId.CharredDead, "charred_dead", string.Empty, "Verkohltes Brandholz", "Charred Snag", WoodRarity.LocalBurnt,
                1, 125f, 5.0f, 8.0f, 0.34f, 6.0f, 4, 1.50f, 420f, 57, 228, 1.0f,
                22d, 7d, 28d, 9d, 36d, 1, 11d, 44d, 52d, 6,
                0, new[] { new WoodBonusDrop("wood_chips", 4), new WoodBonusDrop("charcoal_wood", 2) },
                0x262322, 0x3D3835, 0x5B5550, 0x6A635D, 0x8E8479, 0x4C423B, 0x342E2A),
            new WoodSpeciesSpec(
                WoodSpeciesId.Softwood, "softwood", "jungle_cedar", "Tiefland-Fichte", "Softwood", WoodRarity.VeryCommon,
                1, 175f, 7.0f, 10.0f, 0.40f, 7.2f, 4, 1.80f, 500f, 113, 452, 1.4f,
                36d, 12d, 48d, 16d, 64d, 2, 10d, 80d, 92d, 5,
                0, null,
                0x7B5436, 0x5D3E26, 0x966A46, 0xE2C69B, 0xE9CFA6, 0xC89D6C, 0x9B6E43),
            new WoodSpeciesSpec(
                WoodSpeciesId.ResinTree, "resin_tree", "pine", "Harz-Kiefer", "Resin Pine", WoodRarity.Common,
                2, 550f, 11.0f, 13.0f, 0.48f, 9.5f, 5, 1.90f, 580f, 199, 995, 1.8f,
                85d, 22d, 110d, 30d, 150d, 2, 18d, 180d, 205d, 7,
                0, new[] { new WoodBonusDrop("resin_sap", 2) },
                0x8A4E2B, 0x5B311B, 0xE8A628, 0xDCA964, 0xF1D18A, 0xC9823C, 0x9A5622),
            new WoodSpeciesSpec(
                WoodSpeciesId.Hardwood, "hardwood", "oak", "Huegel-Eiche", "Hill Oak", WoodRarity.Standard,
                2, 700f, 14.0f, 14.0f, 0.56f, 10.0f, 5, 2.00f, 780f, 384, 1920, 2.2f,
                125d, 32d, 160d, 44d, 220d, 3, 18d, 270d, 310d, 9,
                0, null,
                0x5C493A, 0x3F3126, 0x75604E, 0xB98B57, 0xD4B483, 0x9C6D3F, 0x6E4826),
            new WoodSpeciesSpec(
                WoodSpeciesId.SwampCypress, "swamp_cypress", string.Empty, "Moor-Zypresse", "Swamp Cypress", WoodRarity.Uncommon,
                2, 800f, 16.0f, 15.0f, 0.60f, 10.5f, 5, 2.10f, 720f, 428, 2140, 2.5f,
                150d, 38d, 190d, 52d, 260d, 3, 21d, 315d, 360d, 10,
                0, new[] { new WoodBonusDrop("peat_biomass", 2) },
                0x463E34, 0x2C2822, 0x4A6638, 0xA66F52, 0xC9A482, 0x8A523B, 0x5C3424),
            new WoodSpeciesSpec(
                WoodSpeciesId.GoldenMaple, "golden_maple", "jungle_mahogany", "Gold-Ahorn", "Golden Maple", WoodRarity.Rare,
                2, 900f, 18.0f, 16.5f, 0.64f, 12.0f, 6, 2.00f, 740f, 476, 2856, 2.8f,
                265d, 56d, 336d, 79d, 474d, 3, 32d, 576d, 660d, 11,
                0, new[] { new WoodBonusDrop("resin_sap", 1) },
                0x7C4128, 0x552A18, 0xC88A32, 0xD98C3B, 0xF5CF7E, 0xD4722A, 0x9B4116),
            new WoodSpeciesSpec(
                WoodSpeciesId.AncientSequoia, "ancient_sequoia", "redwood", "Urwald-Mammutbaum", "Ancient Sequoia", WoodRarity.VeryRare,
                3, 3200f, 32.0f, 28.0f, 1.10f, 20.0f, 8, 2.50f, 560f, 1330, 10640, 4.5f,
                720d, 115d, 920d, 161d, 1288d, 5, 39d, 1560d, 1792d, 22,
                2, null,
                0x7D3324, 0x4B1C14, 0x9E4834, 0xB85138, 0xE2B595, 0xA83B28, 0x6E2016),
            new WoodSpeciesSpec(
                WoodSpeciesId.Ironwood, "ironwood", "ironwood", "Urwald-Eisenholz", "Ironwood", WoodRarity.Legendary,
                4, 5880f, 42.0f, 21.0f, 0.88f, 15.0f, 6, 2.50f, 1050f, 1597, 9582, 6.0f,
                960d, 205d, 1230d, 298d, 1788d, 4, 90d, 2160d, 2484d, 24,
                2, new[] { new WoodBonusDrop("resin_sap", 3) },
                0x2B211E, 0x191311, 0x4E3A2F, 0x6E472B, 0xB99158, 0xD9A438, 0x3B2618),
        };

        private static readonly Dictionary<string, int> IndexByTreeId = BuildIndex();

        public static IReadOnlyList<WoodSpeciesSpec> All => Specs;

        public static WoodSpeciesSpec Get(WoodSpeciesId id)
        {
            return Specs[(int)id];
        }

        public static bool TryGet(WoodSpeciesId id, out WoodSpeciesSpec spec)
        {
            int i = (int)id;
            if (i < 0 || i >= Specs.Length)
            {
                spec = default;
                return false;
            }

            spec = Specs[i];
            return true;
        }

        /// <summary>Resolves a tree id (new id or legacy alias such as <c>jungle_cedar</c>, <c>pine</c>, <c>oak</c>).</summary>
        public static bool TryGet(string treeId, out WoodSpeciesSpec spec)
        {
            if (!string.IsNullOrEmpty(treeId) && IndexByTreeId.TryGetValue(treeId, out int idx))
            {
                spec = Specs[idx];
                return true;
            }

            spec = default;
            return false;
        }

        public static bool TryGet(TreeDefinition definition, out WoodSpeciesSpec spec)
        {
            if (definition == null)
            {
                spec = default;
                return false;
            }

            return TryGet(definition.TreeId, out spec);
        }

        public static bool TryGetByIndex(int index, out WoodSpeciesSpec spec)
        {
            if (index < 0 || index >= Specs.Length)
            {
                spec = default;
                return false;
            }

            spec = Specs[index];
            return true;
        }

        /// <summary>Asset names such as <c>Softwood</c> (== enum name) used for <c>TreeDef_*</c>, <c>LogTrunk_*</c>, <c>LogPiece_*</c>.</summary>
        public static string AssetSuffix(WoodSpeciesId id)
        {
            return id.ToString();
        }

        internal static Color32 Hex(uint rgb)
        {
            return new Color32((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF), 0xFF);
        }

        private static Dictionary<string, int> BuildIndex()
        {
            Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < Specs.Length; i++)
            {
                map[Specs[i].TreeId] = i;
                if (!string.IsNullOrEmpty(Specs[i].LegacyTreeId))
                {
                    map[Specs[i].LegacyTreeId] = i;
                }
            }

            return map;
        }

        /// <summary>
        /// G4 self-test. Verifies for every species: N &gt;= 4, N * L_piece == L_trunk, W_piece * N == W_total,
        /// P_piece * N == P_total, and the strictly monotonic chain P_trunk &lt; P_total &lt; Debarked &lt; PlanksRaw &lt; PlanksDebarked,
        /// plus the cross-checks of design section 2.3 (cylinder weight, crown ratio, fell time, plank/chip totals).
        /// </summary>
        public static bool ValidateAllSpeciesMath()
        {
            bool ok = ValidateAllSpeciesMath(out string report);
            if (ok)
            {
                Debug.Log(report);
            }
            else
            {
                Debug.LogError(report);
            }

            return ok;
        }

        public static bool ValidateAllSpeciesMath(out string report)
        {
            StringBuilder sb = new StringBuilder();
            int errors = 0;
            if (Specs.Length != SpeciesCount)
            {
                sb.AppendLine("FAIL: expected " + SpeciesCount + " species, found " + Specs.Length);
                errors++;
            }

            for (int i = 0; i < Specs.Length; i++)
            {
                WoodSpeciesSpec s = Specs[i];
                string tag = s.Id + ": ";
                List<string> speciesErrors = new List<string>();

                if ((int)s.Id != i)
                {
                    speciesErrors.Add("table index does not match enum value");
                }

                if (s.PieceCount < WoodEconomyConstants.MinLogSegments)
                {
                    speciesErrors.Add("N=" + s.PieceCount + " < " + WoodEconomyConstants.MinLogSegments);
                }

                if (s.PieceCount > WoodEconomyConstants.MaxLogSegments)
                {
                    speciesErrors.Add("N=" + s.PieceCount + " > " + WoodEconomyConstants.MaxLogSegments);
                }

                double lengthSum = s.PieceCount * (double)s.PieceLengthMeters;
                if (Math.Abs(lengthSum - s.TrunkLengthMeters) > 1e-4)
                {
                    speciesErrors.Add("N*L_piece=" + lengthSum.ToString("0.####") + " != L_trunk=" + s.TrunkLengthMeters);
                }

                if (s.TrunkLengthMeters >= s.TreeHeightMeters)
                {
                    speciesErrors.Add("L_trunk >= tree height");
                }
                else
                {
                    double ratio = s.TrunkLengthMeters / (double)s.TreeHeightMeters;
                    if (ratio < 0.69 - 1e-9 || ratio > 0.75 + 1e-9)
                    {
                        speciesErrors.Add("usable trunk ratio " + ratio.ToString("0.000") + " outside 0.69..0.75");
                    }
                }

                double radius = s.TrunkDiameterMeters * 0.5;
                double volume = Math.PI * radius * radius * s.PieceLengthMeters;
                long computedWeight = (long)Math.Round(volume * s.DensityKgPerM3, MidpointRounding.AwayFromZero);
                if (computedWeight != s.PieceWeightKg)
                {
                    speciesErrors.Add("round(V*rho)=" + computedWeight + " != W_piece=" + s.PieceWeightKg);
                }

                double effectiveDensity = Math.Round(s.PieceWeightKg / volume, MidpointRounding.AwayFromZero);
                if (Math.Abs(effectiveDensity - s.DensityKgPerM3) / s.DensityKgPerM3 > 0.003)
                {
                    speciesErrors.Add("effective density " + effectiveDensity + " deviates > 0.3% from " + s.DensityKgPerM3);
                }

                if ((long)s.PieceWeightKg * s.PieceCount != s.TotalWeightKg)
                {
                    speciesErrors.Add("W_piece*N=" + (s.PieceWeightKg * s.PieceCount) + " != W_total=" + s.TotalWeightKg);
                }

                if (!Equal(s.PieceSaleValue * s.PieceCount, s.TotalBuckedSaleValue))
                {
                    speciesErrors.Add("P_piece*N=" + (s.PieceSaleValue * s.PieceCount) + " != P_total=" + s.TotalBuckedSaleValue);
                }

                if (!(s.WholeTrunkSaleValue < s.TotalBuckedSaleValue))
                {
                    speciesErrors.Add("P_trunk !< P_total");
                }

                if (!(s.TotalBuckedSaleValue < s.TotalDebarkedSaleValue))
                {
                    speciesErrors.Add("P_total !< Debarked");
                }

                if (!(s.TotalDebarkedSaleValue < s.TotalPlanksRawValue))
                {
                    speciesErrors.Add("Debarked !< PlanksRaw");
                }

                if (!(s.TotalPlanksRawValue < s.TotalPlanksDebarkedValue))
                {
                    speciesErrors.Add("PlanksRaw !< PlanksDebarked");
                }

                if (!Equal(s.DebarkedPieceSaleValue * s.PieceCount, s.TotalDebarkedSaleValue))
                {
                    speciesErrors.Add("debarked piece*N != debarked total");
                }

                if (!Equal(s.PlanksPerPiece * s.PieceCount * s.PlankUnitSaleValue, s.TotalPlanksRawValue))
                {
                    speciesErrors.Add("planks*unit != raw plank total");
                }

                double plankBonus = s.TotalPlanksDebarkedValue / s.TotalPlanksRawValue;
                if (plankBonus < 1.10 || plankBonus > 1.20)
                {
                    speciesErrors.Add("debarked plank bonus " + plankBonus.ToString("0.000") + " outside 1.10..1.20");
                }

                double ceilCheck = Math.Ceiling(s.PieceSaleValue * s.DebarkedValueMultiplier);
                if (!Equal(ceilCheck, s.DebarkedPieceSaleValue))
                {
                    speciesErrors.Add("ceil(baseLogValue*debarkedValueMultiplier)=" + ceilCheck + " != " + s.DebarkedPieceSaleValue);
                }

                float referenceDps = s.RequiredToolTier >= 4 ? 140f : s.RequiredToolTier == 3 ? 100f : s.RequiredToolTier == 2 ? 50f : 25f;
                if (Math.Abs(s.MaxHealth / referenceDps - s.FellSeconds) > 1e-3)
                {
                    speciesErrors.Add("HP/DPS=" + (s.MaxHealth / referenceDps) + " != fell seconds " + s.FellSeconds);
                }

                if (s.IsHandCarryable != (s.PieceWeightKg <= WoodEconomyConstants.MaxHandCarryKg))
                {
                    speciesErrors.Add("hand-carry flag inconsistent");
                }

                if (s.ChipsPerPiece <= 0 || s.PlanksPerPiece <= 0)
                {
                    speciesErrors.Add("planks/chips per piece must be > 0");
                }

                if (speciesErrors.Count == 0)
                {
                    sb.AppendLine("OK   " + tag + "N=" + s.PieceCount + " L=" + s.TrunkLengthMeters.ToString("0.0")
                                  + "m W=" + s.PieceWeightKg + "x" + s.PieceCount + "=" + s.TotalWeightKg
                                  + "kg $" + s.WholeTrunkSaleValue + " < $" + s.TotalBuckedSaleValue + " < $" + s.TotalDebarkedSaleValue
                                  + " < $" + s.TotalPlanksRawValue + " < $" + s.TotalPlanksDebarkedValue);
                }
                else
                {
                    for (int e = 0; e < speciesErrors.Count; e++)
                    {
                        sb.AppendLine("FAIL " + tag + speciesErrors[e]);
                        errors++;
                    }
                }
            }

            sb.Insert(0, errors == 0
                ? "[WoodSpeciesCatalog] ValidateAllSpeciesMath PASS (8/8 species, 0 violations)\n"
                : "[WoodSpeciesCatalog] ValidateAllSpeciesMath FAIL (" + errors + " violations)\n");
            report = sb.ToString();
            return errors == 0;
        }

        /// <summary>
        /// Checks the already-existing <see cref="TreeDefinition"/> fields of a species asset against this table.
        /// Used by <c>WoodAssetBuilder</c> to confirm the TreeDef_* assets carry the exact catalog values.
        /// </summary>
        public static bool ValidateTreeDefinition(TreeDefinition def, StringBuilder errors)
        {
            if (def == null)
            {
                errors?.AppendLine("TreeDefinition is null");
                return false;
            }

            if (!TryGet(def, out WoodSpeciesSpec s))
            {
                errors?.AppendLine(def.name + ": tree id '" + def.TreeId + "' is not a catalog species");
                return false;
            }

            bool ok = true;
            ok &= Check(def.RequiredToolTier == s.RequiredToolTier, errors, def.name, "requiredToolTier", def.RequiredToolTier, s.RequiredToolTier);
            ok &= Check(Mathf.Approximately(def.MaxHealth, s.MaxHealth), errors, def.name, "maxHealth", def.MaxHealth, s.MaxHealth);
            ok &= Check(def.LogSegmentCount == s.PieceCount, errors, def.name, "logSegmentCount", def.LogSegmentCount, s.PieceCount);
            ok &= Check(Mathf.Approximately(def.LogLength, s.PieceLengthMeters), errors, def.name, "logLength", def.LogLength, s.PieceLengthMeters);
            ok &= Check(Mathf.Approximately(def.ReferenceHeight, s.TreeHeightMeters), errors, def.name, "referenceHeight", def.ReferenceHeight, s.TreeHeightMeters);
            ok &= Check(Math.Abs(def.BaseLogValue - s.PieceSaleValue) < 1e-6, errors, def.name, "baseLogValue", def.BaseLogValue, s.PieceSaleValue);
            ok &= Check(Mathf.Approximately(def.BuckingHealthPerCut, s.BuckHealthPerCut), errors, def.name, "buckingHealthPerCut", def.BuckingHealthPerCut, s.BuckHealthPerCut);
            double debarkedValue = Math.Ceiling(def.BaseLogValue * def.DebarkedValueMultiplier);
            ok &= Check(Math.Abs(debarkedValue - s.DebarkedPieceSaleValue) < 1e-6, errors, def.name, "ceil(baseLogValue*debarkedValueMultiplier)", debarkedValue, s.DebarkedPieceSaleValue);
            ok &= Check(def.EvaluateLogCount(s.TreeHeightMeters) >= WoodEconomyConstants.MinLogSegments, errors, def.name, "EvaluateLogCount(refHeight) >= 4", def.EvaluateLogCount(s.TreeHeightMeters), WoodEconomyConstants.MinLogSegments);
            return ok;
        }

        private static bool Check(bool condition, StringBuilder errors, string asset, string field, object actual, object expected)
        {
            if (!condition)
            {
                errors?.AppendLine(asset + ": " + field + " = " + actual + ", expected " + expected);
            }

            return condition;
        }

        private static bool Equal(double a, double b)
        {
            return Math.Abs(a - b) < 1e-6;
        }
    }
}
