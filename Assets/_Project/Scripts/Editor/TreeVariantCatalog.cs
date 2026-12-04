using System;
using System.IO;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    [Serializable]
    internal sealed class TreeSegmentSpec
    {
        public float[] start;
        public float[] end;
        public float[] center;
        public float radius;
        public float height;
    }

    [Serializable]
    internal sealed class TreeBoundsSpec
    {
        public float[] center;
        public float[] size;
        public float[] min;
        public float[] max;
        public float sphere_radius;
    }

    /// <summary>Mirror of <TreeId>_collider.json (all lengths in model units unless noted).</summary>
    [Serializable]
    internal sealed class TreeColliderSpec
    {
        public string tree_id;
        public float recommended_ingame_height_m;
        public float model_units_height;
        public float scale_to_ingame_m;
        public int triangle_count;
        public float trunk_radius;
        public float trunk_height;
        public float[] trunk_base_xz;
        public float[] trunk_top_xz;
        public float[] trunk_center_offset_xz;
        public TreeSegmentSpec[] trunk_segments;
        public TreeBoundsSpec canopy_bounds;
        public TreeBoundsSpec total_bounds;

        public static TreeColliderSpec Load(string directory, string treeId)
        {
            string path = Path.Combine(directory, treeId + "_collider.json");
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonUtility.FromJson<TreeColliderSpec>(File.ReadAllText(path));
        }
    }

    /// <summary>Which trees exist, how often they spawn and what palettes they come in.</summary>
    internal static class TreeVariantCatalog
    {
        public const string Root = VerticalSliceBuilder.Root;
        public const string ModelsRoot = Root + "/Art/Models/Environment/Trees";
        public const string PrefabRoot = Root + "/Prefabs/Environment/Trees";
        public const string MaterialRoot = Root + "/Materials/Environment/Trees";

        public static readonly string[] TreeIds =
        {
            "oak_branching", "ball_round", "layered_cloud", "chunky_pointed", "broad_round",
            "sequoia_tall", "bushy_dense", "windswept_lean", "oval_tall"
        };

        // Spawn weights for the regular forest pass. Sequoias are placed separately as landmark giants.
        public static readonly float[] Weights = { 1.0f, 1.4f, 0.7f, 0.7f, 1.4f, 0f, 0.9f, 0.25f, 1.3f };

        public static readonly string[] Palettes = { "summer_green", "autumn_orange", "autumn_red_gold", "deep_dark_green" };
        public const string CharredPalette = "charred_dead";
        public static readonly int[] CharredTreeIndices = { 3, 7, 8, 0 }; // chunky_pointed, windswept_lean, oval_tall, oak_branching
        public static readonly string[] CharredTreeIds = { "chunky_pointed", "windswept_lean", "oval_tall", "oak_branching" };

        // Chop definition flavour: conifer-like silhouettes use the cedar definition, the rest mahogany.
        public static readonly bool[] UsesCedarDefinition = { false, false, true, true, false, true, false, true, false };

        public const int SequoiaIndex = 5;
        public static int RegularPrototypeCount => TreeIds.Length * Palettes.Length;
        public static int TotalPrototypeCount => RegularPrototypeCount + CharredTreeIndices.Length;

        public static int PrototypeIndex(int treeIndex, int paletteIndex)
        {
            return treeIndex * Palettes.Length + paletteIndex;
        }

        public static int PrototypeIndexFor(string treeId, string palette)
        {
            int treeIndex = Array.IndexOf(TreeIds, treeId);
            if (treeIndex < 0)
            {
                return -1;
            }

            if (string.Equals(palette, CharredPalette, StringComparison.Ordinal))
            {
                for (int c = 0; c < CharredTreeIndices.Length; c++)
                {
                    if (CharredTreeIndices[c] == treeIndex)
                    {
                        return RegularPrototypeCount + c;
                    }
                }

                return -1;
            }

            int paletteIndex = Array.IndexOf(Palettes, palette);
            return paletteIndex >= 0 ? PrototypeIndex(treeIndex, paletteIndex) : -1;
        }

        public static int TreeIndexFromPrototype(int prototypeIndex)
        {
            if (prototypeIndex >= 0 && prototypeIndex < RegularPrototypeCount)
            {
                return prototypeIndex / Palettes.Length;
            }

            int charredOffset = prototypeIndex - RegularPrototypeCount;
            if (charredOffset >= 0 && charredOffset < CharredTreeIndices.Length)
            {
                return CharredTreeIndices[charredOffset];
            }

            return 0;
        }

        public static string PaletteFromPrototype(int prototypeIndex)
        {
            if (prototypeIndex >= 0 && prototypeIndex < RegularPrototypeCount)
            {
                return Palettes[prototypeIndex % Palettes.Length];
            }

            int charredOffset = prototypeIndex - RegularPrototypeCount;
            if (charredOffset >= 0 && charredOffset < CharredTreeIndices.Length)
            {
                return CharredPalette;
            }

            return Palettes[0];
        }

        public static bool IsCharredPrototype(int prototypeIndex)
        {
            return prototypeIndex >= RegularPrototypeCount && prototypeIndex < TotalPrototypeCount;
        }

        public static string TreeDirectory(string id) => $"{ModelsRoot}/{id}";
        public static string FbxPath(string id) => $"{ModelsRoot}/{id}/{id}.fbx";
        public static string TexturePath(string id, string palette) => $"{ModelsRoot}/{id}/Variants/{id}_basecolor_{palette}.png";
        public static string MaterialPath(string id, string palette) => $"{MaterialRoot}/Mat_{id}_{palette}.mat";
        public static string LodMeshPath(string id, int lod) => $"{PrefabRoot}/{id}/LOD/{id}_LOD{lod}.asset";
        public static string VariantPrefabPath(string id, string palette) => $"{PrefabRoot}/{id}/{id}_{palette}.prefab";
        public static string ChopTemplateRelative(string id) => $"Environment/Trees/{id}/ChopTree_{id}";
    }
}
