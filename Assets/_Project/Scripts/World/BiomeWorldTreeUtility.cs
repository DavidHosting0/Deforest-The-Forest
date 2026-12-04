using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.World
{
    /// <summary>The eight biome tree groups; each maps to one <c>TreeDef_&lt;Key&gt;</c> TreeDefinition asset.</summary>
    public enum BiomeTreeGroup
    {
        Softwood = 0,
        Hardwood = 1,
        ResinTree = 2,
        SwampCypress = 3,
        AncientSequoia = 4,
        CharredDead = 5,
        GoldenMaple = 6,
        Ironwood = 7
    }

    /// <summary>One weighted (tree shape, palette) outcome for a biome.</summary>
    public struct BiomeTreeChoice
    {
        public BiomeTreeGroup Group;
        public string TreeId;
        public string Palette;
        public float Weight;
    }

    /// <summary>Authoring values for one biome TreeDefinition asset (design doc section 4.1).</summary>
    public struct BiomeTreeSpec
    {
        public BiomeTreeGroup Group;
        public string Key;
        public string TreeId;
        public string DisplayName;
        public int SpeciesTier;
        public int ToolTier;
        public float MaxHealth;
        public int LogSegments;
        public double BaseLogValue;
        public float BuckingPerCut;
        public float DebarkWork;
        public float DebarkedMultiplier;
        public double BarkScrapValue;
    }

    /// <summary>
    /// Pure helper: maps <c>BiomeType</c> to biome tree groups, shape/palette weights, scale ranges,
    /// density, and the six biome TreeDefinition keys. No scene or asset access, so it works at editor bake time
    /// (TreeForestScatter) and at runtime (ForestZoneStreamer) identically.
    /// </summary>
    public static class BiomeWorldTreeUtility
    {
        public const int BiomeCount = 9;
        public const string CharredDeadPalette = "charred_dead";
        public const string TreeDefinitionFolder = "Assets/_Project/Data/Trees";

        /// <summary>The four regular palettes (indices 0..3) followed by the local charred palette (index 4).</summary>
        public static readonly string[] Palettes =
        {
            "summer_green", "autumn_orange", "autumn_red_gold", "deep_dark_green", CharredDeadPalette
        };

        /// <summary>Target finite tree count per biome (design doc section 2.3), indexed by biome id.</summary>
        private static readonly int[] TargetTrees =
        {
            0,      // StarterClearing
            13500,  // SoftwoodLowlands
            15000,  // HillyHardwood
            7500,   // SwampMoor
            4500,   // StonyRocky
            16500,  // AncientForest
            3500,   // BurntForest
            500,    // ElevatedPlateau (rim scrub only)
            0       // RiverChannel
        };

        /// <summary>Relative planting density multiplier per biome (1 = dense forest, 0 = open ground).</summary>
        private static readonly float[] Density =
        {
            0f, 1f, 1f, 0.85f, 0.38f, 1.1f, 0.5f, 0.12f, 0f
        };

        private static readonly BiomeTreeSpec[] Specs =
        {
            new BiomeTreeSpec { Group = BiomeTreeGroup.Softwood, Key = "Softwood", TreeId = "softwood", DisplayName = "Softwood", SpeciesTier = 1, ToolTier = 1, MaxHealth = 175f, LogSegments = 4, BaseLogValue = 12d, BuckingPerCut = 14f, DebarkWork = 20f, DebarkedMultiplier = 1.3333333f, BarkScrapValue = 2d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.Hardwood, Key = "Hardwood", TreeId = "hardwood", DisplayName = "Hill Oak", SpeciesTier = 2, ToolTier = 2, MaxHealth = 700f, LogSegments = 5, BaseLogValue = 32d, BuckingPerCut = 22f, DebarkWork = 30f, DebarkedMultiplier = 1.375f, BarkScrapValue = 5d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.ResinTree, Key = "ResinTree", TreeId = "resin_tree", DisplayName = "Resin Pine", SpeciesTier = 2, ToolTier = 2, MaxHealth = 550f, LogSegments = 5, BaseLogValue = 22d, BuckingPerCut = 18f, DebarkWork = 28f, DebarkedMultiplier = 1.3636364f, BarkScrapValue = 5d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.SwampCypress, Key = "SwampCypress", TreeId = "swamp_cypress", DisplayName = "Swamp Cypress", SpeciesTier = 2, ToolTier = 2, MaxHealth = 800f, LogSegments = 5, BaseLogValue = 38d, BuckingPerCut = 25f, DebarkWork = 32f, DebarkedMultiplier = 1.3684211f, BarkScrapValue = 6d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.AncientSequoia, Key = "AncientSequoia", TreeId = "ancient_sequoia", DisplayName = "Ancient Sequoia", SpeciesTier = 3, ToolTier = 3, MaxHealth = 3200f, LogSegments = 8, BaseLogValue = 115d, BuckingPerCut = 45f, DebarkWork = 60f, DebarkedMultiplier = 1.4f, BarkScrapValue = 14d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.CharredDead, Key = "CharredDead", TreeId = "charred_dead", DisplayName = "Charred Snag", SpeciesTier = 1, ToolTier = 1, MaxHealth = 125f, LogSegments = 4, BaseLogValue = 7d, BuckingPerCut = 10f, DebarkWork = 14f, DebarkedMultiplier = 1.2857143f, BarkScrapValue = 1d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.GoldenMaple, Key = "GoldenMaple", TreeId = "golden_maple", DisplayName = "Golden Maple", SpeciesTier = 2, ToolTier = 2, MaxHealth = 900f, LogSegments = 6, BaseLogValue = 56d, BuckingPerCut = 28f, DebarkWork = 30f, DebarkedMultiplier = 1.4107143f, BarkScrapValue = 5d },
            new BiomeTreeSpec { Group = BiomeTreeGroup.Ironwood, Key = "Ironwood", TreeId = "ironwood", DisplayName = "Ironwood", SpeciesTier = 4, ToolTier = 4, MaxHealth = 5880f, LogSegments = 6, BaseLogValue = 205d, BuckingPerCut = 60f, DebarkWork = 70f, DebarkedMultiplier = 1.4536585f, BarkScrapValue = 18d }
        };

        private static readonly List<BiomeTreeChoice>[] ChoicesByBiome;
        private static readonly float[] ChoiceTotals;

        static BiomeWorldTreeUtility()
        {
            ChoicesByBiome = BuildChoices();
            ChoiceTotals = new float[BiomeCount];
            for (int b = 0; b < BiomeCount; b++)
            {
                float sum = 0f;
                for (int i = 0; i < ChoicesByBiome[b].Count; i++)
                {
                    sum += ChoicesByBiome[b][i].Weight;
                }

                ChoiceTotals[b] = sum;
            }
        }

        private static List<BiomeTreeChoice>[] BuildChoices()
        {
            List<BiomeTreeChoice>[] table = new List<BiomeTreeChoice>[BiomeCount];
            for (int i = 0; i < BiomeCount; i++)
            {
                table[i] = new List<BiomeTreeChoice>();
            }

            string[] summer = { "summer_green" };
            float[] summerW = { 1f };
            string[] hardPal = { "autumn_orange", "autumn_red_gold", "summer_green" };
            float[] hardW = { 0.4f, 0.4f, 0.2f };
            string[] resinPal = { "autumn_red_gold", "deep_dark_green" };
            float[] resinW = { 0.45f, 0.55f };
            string[] deep = { "deep_dark_green" };
            string[] charred = { CharredDeadPalette };

            // Starter Clearing keeps density 0, but a valid Softwood table avoids special cases for callers.
            AddSoftwood(table[0], summer, summerW);
            AddSoftwood(table[1], summer, summerW);

            // Hilly Hardwood: ~75% hardwood, ~25% resin trees.
            Add(table[2], BiomeTreeGroup.Hardwood, "oak_branching", 0.75f * 1.0f, hardPal, hardW);
            Add(table[2], BiomeTreeGroup.Hardwood, "broad_round", 0.75f * 1.2f, hardPal, hardW);
            Add(table[2], BiomeTreeGroup.Hardwood, "oval_tall", 0.75f * 1.0f, hardPal, hardW);
            Add(table[2], BiomeTreeGroup.ResinTree, "layered_cloud", 0.25f * 1.4f, resinPal, resinW);
            Add(table[2], BiomeTreeGroup.ResinTree, "windswept_lean", 0.25f * 1.0f, resinPal, resinW);

            // Swamp / Moor: all deep_dark_green cypress.
            Add(table[3], BiomeTreeGroup.SwampCypress, "windswept_lean", 1.0f, deep, summerW);
            Add(table[3], BiomeTreeGroup.SwampCypress, "bushy_dense", 1.0f, deep, summerW);
            Add(table[3], BiomeTreeGroup.SwampCypress, "layered_cloud", 0.8f, deep, summerW);

            // Stony / Rocky Barrens: sparse hardy conifers.
            Add(table[4], BiomeTreeGroup.Softwood, "chunky_pointed", 0.6f, deep, summerW);
            Add(table[4], BiomeTreeGroup.ResinTree, "windswept_lean", 0.4f, deep, summerW);

            // Ancient Forest: sequoia landmarks (placed as landmarks by the scatter) + oversized broadleaf.
            Add(table[5], BiomeTreeGroup.AncientSequoia, "sequoia_tall", 0.021f, deep, summerW);
            Add(table[5], BiomeTreeGroup.AncientSequoia, "oak_branching", 1.0f, deep, summerW);
            Add(table[5], BiomeTreeGroup.AncientSequoia, "broad_round", 0.9f, deep, summerW);
            Add(table[5], BiomeTreeGroup.AncientSequoia, "layered_cloud", 0.9f, deep, summerW);

            // Burnt / Dead Forest Patches: charred snags with the local charred_dead palette.
            Add(table[6], BiomeTreeGroup.CharredDead, "chunky_pointed", 1.0f, charred, summerW);
            Add(table[6], BiomeTreeGroup.CharredDead, "windswept_lean", 0.6f, charred, summerW);
            Add(table[6], BiomeTreeGroup.CharredDead, "oval_tall", 0.9f, charred, summerW);
            Add(table[6], BiomeTreeGroup.CharredDead, "oak_branching", 0.7f, charred, summerW);

            // Elevated Plateaus: rim scrub only.
            Add(table[7], BiomeTreeGroup.Softwood, "bushy_dense", 1.0f, summer, summerW);
            Add(table[7], BiomeTreeGroup.Softwood, "ball_round", 0.7f, summer, summerW);

            // River channel: no trees, keep a harmless Softwood fallback.
            AddSoftwood(table[8], summer, summerW);

            return table;
        }

        private static void AddSoftwood(List<BiomeTreeChoice> list, string[] palettes, float[] paletteWeights)
        {
            Add(list, BiomeTreeGroup.Softwood, "chunky_pointed", 0.9f, palettes, paletteWeights);
            Add(list, BiomeTreeGroup.Softwood, "ball_round", 1.4f, palettes, paletteWeights);
            Add(list, BiomeTreeGroup.Softwood, "bushy_dense", 0.9f, palettes, paletteWeights);
        }

        private static void Add(List<BiomeTreeChoice> list, BiomeTreeGroup group, string treeId, float treeWeight, string[] palettes, float[] paletteWeights)
        {
            for (int p = 0; p < palettes.Length; p++)
            {
                list.Add(new BiomeTreeChoice
                {
                    Group = group,
                    TreeId = treeId,
                    Palette = palettes[p],
                    Weight = treeWeight * paletteWeights[p]
                });
            }
        }

        // ---- group / definition keys ----

        public static int GroupCount => Specs.Length;

        public static BiomeTreeSpec GetSpec(BiomeTreeGroup group)
        {
            return Specs[(int)group];
        }

        /// <summary>Short key, e.g. "ResinTree".</summary>
        public static string GetTreeDefinitionKey(BiomeTreeGroup group)
        {
            return Specs[(int)group].Key;
        }

        /// <summary>Asset name, e.g. "TreeDef_ResinTree".</summary>
        public static string GetTreeDefinitionAssetName(BiomeTreeGroup group)
        {
            return "TreeDef_" + Specs[(int)group].Key;
        }

        public static string GetTreeDefinitionAssetPath(BiomeTreeGroup group)
        {
            return TreeDefinitionFolder + "/" + GetTreeDefinitionAssetName(group) + ".asset";
        }

        public static bool TryParseGroup(string key, out BiomeTreeGroup group)
        {
            for (int i = 0; i < Specs.Length; i++)
            {
                if (string.Equals(Specs[i].Key, key, System.StringComparison.OrdinalIgnoreCase))
                {
                    group = Specs[i].Group;
                    return true;
                }
            }

            group = BiomeTreeGroup.Softwood;
            return false;
        }

        // ---- biome lookups ----

        public static IReadOnlyList<BiomeTreeChoice> GetChoices(BiomeType biome)
        {
            return ChoicesByBiome[ClampBiome(biome)];
        }

        public static float GetDensityMultiplier(BiomeType biome)
        {
            return Density[ClampBiome(biome)];
        }

        public static int GetTargetTreeCount(BiomeType biome)
        {
            return TargetTrees[ClampBiome(biome)];
        }

        /// <summary>The group that dominates a biome (first choice's group).</summary>
        public static BiomeTreeGroup GetDominantGroup(BiomeType biome)
        {
            List<BiomeTreeChoice> list = ChoicesByBiome[ClampBiome(biome)];
            BiomeTreeGroup best = list[0].Group;
            float bestWeight = 0f;
            float[] groupWeights = new float[Specs.Length];
            for (int i = 0; i < list.Count; i++)
            {
                groupWeights[(int)list[i].Group] += list[i].Weight;
            }

            for (int g = 0; g < groupWeights.Length; g++)
            {
                if (groupWeights[g] > bestWeight)
                {
                    bestWeight = groupWeights[g];
                    best = (BiomeTreeGroup)g;
                }
            }

            return best;
        }

        /// <summary>Picks a (tree, palette) for a biome from a uniform sample <paramref name="u"/> in [0,1).</summary>
        public static BiomeTreeChoice PickChoice(BiomeType biome, float u)
        {
            int b = ClampBiome(biome);
            List<BiomeTreeChoice> list = ChoicesByBiome[b];
            float target = Mathf.Clamp01(u) * ChoiceTotals[b];
            float acc = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                acc += list[i].Weight;
                if (target <= acc)
                {
                    return list[i];
                }
            }

            return list[list.Count - 1];
        }

        /// <summary>Samples <c>WorldBiomeMap.SampleBiome(wx, wz)</c>, picks a biome by blend weight, then a tree.</summary>
        public static BiomeTreeChoice PickChoiceAt(float wx, float wz, float uBiome, float uChoice)
        {
            var sample = WorldBiomeMap.SampleBiome(wx, wz);
            BiomeType biome = PickBiomeFromWeights(sample.Weights, uBiome, sample.Primary);
            return PickChoice(biome, uChoice);
        }

        /// <summary>Weighted biome pick from the 9-entry blend weights; falls back to <paramref name="fallback"/> when all weights are 0.</summary>
        public static BiomeType PickBiomeFromWeights(float[] weights, float u, BiomeType fallback)
        {
            if (weights == null || weights.Length == 0)
            {
                return fallback;
            }

            int n = Mathf.Min(weights.Length, BiomeCount);
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                total += Mathf.Max(0f, weights[i]);
            }

            if (total <= 0.0001f)
            {
                return fallback;
            }

            float target = Mathf.Clamp01(u) * total;
            float acc = 0f;
            for (int i = 0; i < n; i++)
            {
                acc += Mathf.Max(0f, weights[i]);
                if (target <= acc)
                {
                    return (BiomeType)i;
                }
            }

            return fallback;
        }

        /// <summary>Density at a point: blend-weighted biome density, so ecotones thin out smoothly.</summary>
        public static float SampleDensityAt(float wx, float wz)
        {
            var sample = WorldBiomeMap.SampleBiome(wx, wz);
            float[] weights = sample.Weights;
            if (weights == null || weights.Length == 0)
            {
                return GetDensityMultiplier(sample.Primary);
            }

            float total = 0f;
            float acc = 0f;
            int n = Mathf.Min(weights.Length, BiomeCount);
            for (int i = 0; i < n; i++)
            {
                float w = Mathf.Max(0f, weights[i]);
                total += w;
                acc += w * Density[i];
            }

            return total > 0.0001f ? acc / total : GetDensityMultiplier(sample.Primary);
        }

        // ---- palette / scale ----

        public static bool IsCharredPalette(string palette)
        {
            return string.Equals(palette, CharredDeadPalette, System.StringComparison.Ordinal);
        }

        public static bool IsCharredBiome(BiomeType biome)
        {
            return biome == BiomeType.BurntForest;
        }

        /// <summary>Palette index in <see cref="Palettes"/>: 0..3 regular, 4 = charred_dead. -1 when unknown.</summary>
        public static int PaletteIndex(string palette)
        {
            for (int i = 0; i < Palettes.Length; i++)
            {
                if (string.Equals(Palettes[i], palette, System.StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Prefab scale jitter (prefabs are authored in real metres, so this is a plain multiplier).</summary>
        public static Vector2 GetScaleRange(BiomeTreeGroup group, string treeId)
        {
            switch (group)
            {
                case BiomeTreeGroup.Softwood: return new Vector2(0.85f, 1.2f);
                case BiomeTreeGroup.Hardwood: return new Vector2(0.9f, 1.25f);
                case BiomeTreeGroup.ResinTree: return new Vector2(0.85f, 1.15f);
                case BiomeTreeGroup.SwampCypress: return new Vector2(0.8f, 1.15f);
                case BiomeTreeGroup.AncientSequoia:
                    return treeId == "sequoia_tall" ? new Vector2(1.0f, 1.35f) : new Vector2(1.15f, 1.5f);
                case BiomeTreeGroup.CharredDead: return new Vector2(0.75f, 1.05f);
                case BiomeTreeGroup.GoldenMaple: return new Vector2(0.95f, 1.25f);
                case BiomeTreeGroup.Ironwood: return new Vector2(1.0f, 1.35f);
                default: return new Vector2(0.85f, 1.2f);
            }
        }

        public static float RollScale(BiomeTreeChoice choice, float u)
        {
            Vector2 range = GetScaleRange(choice.Group, choice.TreeId);
            return Mathf.Lerp(range.x, range.y, Mathf.Clamp01(u));
        }

        // ---- fell bonuses (design doc section 4.1) ----

        /// <summary>Extra resources dropped when a tree of this group is felled/debarked.</summary>
        public static ResourceYield[] GetFellBonusYields(BiomeTreeGroup group)
        {
            switch (group)
            {
                case BiomeTreeGroup.ResinTree:
                    return new[] { new ResourceYield(ResourceNodeItemIds.ResinSap, 2, 2) };
                case BiomeTreeGroup.SwampCypress:
                    return new[] { new ResourceYield(ResourceNodeItemIds.PeatBiomass, 2, 2) };
                case BiomeTreeGroup.GoldenMaple:
                    return new[] { new ResourceYield(ResourceNodeItemIds.ResinSap, 1, 1) };
                case BiomeTreeGroup.Ironwood:
                    return new[] { new ResourceYield(ResourceNodeItemIds.ResinSap, 3, 3) };
                case BiomeTreeGroup.CharredDead:
                    return new[]
                    {
                        new ResourceYield(ResourceNodeItemIds.WoodChips, 4, 4),
                        new ResourceYield(ResourceNodeItemIds.CharcoalWood, 2, 2)
                    };
                default:
                    return new ResourceYield[0];
            }
        }

        /// <summary>Number of <c>DebrisBarkPile</c> nodes spawned when a tree of this group falls.</summary>
        public static int GetDebrisPilesOnFell(BiomeTreeGroup group)
        {
            return (group == BiomeTreeGroup.AncientSequoia || group == BiomeTreeGroup.Ironwood) ? 2 : 0;
        }

        private static int ClampBiome(BiomeType biome)
        {
            return Mathf.Clamp((int)biome, 0, BiomeCount - 1);
        }
    }
}
