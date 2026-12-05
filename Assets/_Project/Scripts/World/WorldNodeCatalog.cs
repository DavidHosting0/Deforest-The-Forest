using System;
using System.Collections;
using UnityEngine;

namespace DeforestTheForest.World
{
    /// <summary>One baked, finite resource node. <see cref="DefinitionIndex"/> indexes <see cref="WorldNodeCatalog.Definitions"/>.</summary>
    [Serializable]
    public struct NodeRecord
    {
        public Vector3 Position;
        public float Yaw;
        public float Scale;
        public byte DefinitionIndex;
        public byte VariantIndex;
    }

    /// <summary>
    /// Baked, deterministic list of every resource node in the world (~4,000). Replaces thousands of static
    /// scene GameObjects; <see cref="ResourceNodeStreamer"/> renders and promotes them at runtime.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/World/World Node Catalog", fileName = "WorldNodeCatalog")]
    public class WorldNodeCatalog : ScriptableObject
    {
        /// <summary>Hard cap for catalog + harvested bitset (<c>world_nodes_v1</c>). Raised for full 6144 m open-world density.</summary>
        public const int MaxNodes = 12288;

        [SerializeField] private int bakeSeed;
        [SerializeField] private ResourceNodeDefinition[] definitions = new ResourceNodeDefinition[0];
        [SerializeField] private NodeRecord[] nodes = new NodeRecord[0];

        public int BakeSeed => bakeSeed;
        public ResourceNodeDefinition[] Definitions => definitions;
        public NodeRecord[] Nodes => nodes;
        public int Count => nodes != null ? nodes.Length : 0;

        public NodeRecord this[int index] => nodes[index];

        public ResourceNodeDefinition GetDefinition(int definitionIndex)
        {
            if (definitions == null || definitionIndex < 0 || definitionIndex >= definitions.Length)
            {
                return null;
            }

            return definitions[definitionIndex];
        }

        public void Configure(int seed, ResourceNodeDefinition[] newDefinitions, NodeRecord[] newNodes)
        {
            bakeSeed = seed;
            definitions = newDefinitions ?? new ResourceNodeDefinition[0];
            nodes = newNodes ?? new NodeRecord[0];
            if (nodes.Length > MaxNodes)
            {
                Array.Resize(ref nodes, MaxNodes);
            }
        }

        /// <summary>Planar bounds (x,z) of every node, for spatial grid sizing.</summary>
        public void GetPlanarBounds(out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            if (nodes == null || nodes.Length == 0)
            {
                min = Vector2.zero;
                max = Vector2.zero;
                return;
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                Vector3 p = nodes[i].Position;
                min.x = Mathf.Min(min.x, p.x);
                min.y = Mathf.Min(min.y, p.z);
                max.x = Mathf.Max(max.x, p.x);
                max.y = Mathf.Max(max.y, p.z);
            }
        }

        public int CountDefinitionUsage(int definitionIndex)
        {
            int count = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].DefinitionIndex == definitionIndex)
                {
                    count++;
                }
            }

            return count;
        }

        // ---- bitset serialization (world_nodes_v1) ----

        public static byte[] BitsToBytes(BitArray bits)
        {
            if (bits == null)
            {
                return new byte[0];
            }

            byte[] bytes = new byte[(bits.Length + 7) / 8];
            bits.CopyTo(bytes, 0);
            return bytes;
        }

        /// <summary>Rebuilds a bit set of exactly <paramref name="length"/> bits; extra bytes are ignored, missing bits are 0.</summary>
        public static BitArray BitsFromBytes(byte[] bytes, int length)
        {
            BitArray bits = new BitArray(Mathf.Max(0, length));
            if (bytes == null)
            {
                return bits;
            }

            int max = Mathf.Min(bits.Length, bytes.Length * 8);
            for (int i = 0; i < max; i++)
            {
                if ((bytes[i >> 3] & (1 << (i & 7))) != 0)
                {
                    bits[i] = true;
                }
            }

            return bits;
        }

        public static string BitsToBase64(BitArray bits)
        {
            return Convert.ToBase64String(BitsToBytes(bits));
        }

        public static BitArray BitsFromBase64(string base64, int length)
        {
            if (string.IsNullOrEmpty(base64))
            {
                return new BitArray(Mathf.Max(0, length));
            }

            try
            {
                return BitsFromBytes(Convert.FromBase64String(base64), length);
            }
            catch (FormatException)
            {
                return new BitArray(Mathf.Max(0, length));
            }
        }

        public static int CountSetBits(BitArray bits)
        {
            if (bits == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < bits.Length; i++)
            {
                if (bits[i])
                {
                    count++;
                }
            }

            return count;
        }
    }
}
