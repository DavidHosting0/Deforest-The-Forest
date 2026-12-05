using System;
using UnityEngine;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.World
{
    /// <summary>Finite, non-regrowing world resource nodes. Values double as default catalog definition indices.</summary>
    public enum ResourceNodeType
    {
        StoneBoulder = 0,
        FallenDeadLog = 1,
        UndergrowthBush = 2,
        SwampPeatMound = 3,
        MushroomMoss = 4,
        DebrisBarkPile = 5,
        TimberRiverBridge = 6
    }

    /// <summary>How the player harvests a node.</summary>
    public enum NodeHarvestMode
    {
        /// <summary>Tool hits only (IChoppable).</summary>
        Chop = 0,
        /// <summary>[E] gather only (IInteractable); instant.</summary>
        Interact = 1,
        /// <summary>Either tool hits or an instant [E] gather.</summary>
        ChopOrInteract = 2
    }

    public enum NodeDropMode
    {
        /// <summary>Added straight to GameManager resources.</summary>
        DirectInventory = 0,
        /// <summary>Spawned as a physical object (LogPiece for raw_log, auto-collect pickup otherwise).</summary>
        PhysicalDrop = 1
    }

    public enum NodeFallbackShape
    {
        Cube = 0,
        Sphere = 1,
        Capsule = 2,
        Cylinder = 3
    }

    /// <summary>Resource ids used by world nodes. Match FactoryItemIds / GameManager resource keys.</summary>
    public static class ResourceNodeItemIds
    {
        public const string Stone = "stone";
        public const string ResinSap = "resin_sap";
        public const string PeatBiomass = "peat_biomass";
        public const string BranchesBark = "branches_bark";
        public const string CharcoalWood = "charcoal_wood";
        public const string MushroomsMoss = "mushrooms_moss";
        public const string WoodChips = "wood_chips";
        public const string RawLog = "raw_log";
    }

    [Serializable]
    public struct ResourceYield
    {
        public string itemId;
        [Min(0)] public int minAmount;
        [Min(0)] public int maxAmount;
        public NodeDropMode dropMode;

        public ResourceYield(string itemId, int minAmount, int maxAmount, NodeDropMode dropMode = NodeDropMode.DirectInventory)
        {
            this.itemId = itemId;
            this.minAmount = minAmount;
            this.maxAmount = maxAmount;
            this.dropMode = dropMode;
        }

        public int Roll(System.Random random)
        {
            int lo = Mathf.Max(0, minAmount);
            int hi = Mathf.Max(lo, maxAmount);
            if (hi <= lo || random == null)
            {
                return lo;
            }

            return random.Next(lo, hi + 1);
        }
    }

    /// <summary>One visual variant of a node prop (Tripo prop prefab, or null for the primitive fallback).</summary>
    [Serializable]
    public struct NodeVisualVariant
    {
        [Tooltip("PascalCase variant key, e.g. GreyGranite. Prefab convention: Prop_<AssetName>_<Variant>.")]
        public string variantKey;
        public GameObject prefab;
        [Tooltip("Primitive fallback tint (used when prefab is null).")]
        public Color fallbackColor;
    }

    /// <summary>Extra yields applied only to one visual variant (e.g. charcoal from CharredBlack logs).</summary>
    [Serializable]
    public struct VariantYieldBonus
    {
        public string variantKey;
        public ResourceYield[] extraYields;
    }

    /// <summary>Config for one resource node type: tool tier, HP, harvest mode, yields and prop visuals.</summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/World/Resource Node Definition", fileName = "NodeDef_New")]
    public class ResourceNodeDefinition : ScriptableObject
    {
        public const string PropPrefabFolder = "Assets/_Project/Prefabs/Environment/Props";

        [Header("Identity")]
        [SerializeField] private ResourceNodeType nodeType = ResourceNodeType.StoneBoulder;
        [SerializeField] private string nodeId = "stone_boulder";
        [SerializeField] private string displayName = "Stone Boulder";

        [Header("Harvest")]
        [SerializeField] private NodeHarvestMode harvestMode = NodeHarvestMode.Chop;
        [Min(1)]
        [SerializeField] private int requiredToolTier = 1;
        [Min(1f)]
        [SerializeField] private float maxHealth = 60f;
        [Tooltip("Bare-hands punches may damage this node.")]
        [SerializeField] private bool allowHands;
        [Tooltip("Extra hit power per tool tier above the required tier (0.5 = +50% per tier).")]
        [Range(0f, 2f)]
        [SerializeField] private float tierPowerBonus = 0.5f;
        [Tooltip("Standing HP scales with node scale to this exponent.")]
        [Range(0f, 2f)]
        [SerializeField] private float healthScaleExponent = 1.1f;
        [SerializeField] private double xpReward = 4d;

        [Header("Yields")]
        [SerializeField] private ResourceYield[] yields = new ResourceYield[0];
        [SerializeField] private VariantYieldBonus[] variantBonuses = new VariantYieldBonus[0];
        [Tooltip("LogPiece prefab used when a PhysicalDrop yield is raw_log. Empty = raw_log drops straight to inventory.")]
        [SerializeField] private GameObject logPiecePrefab;
        [Tooltip("TreeDefinition handed to the spawned LogPiece (value/debark data).")]
        [SerializeField] private TreeDefinition logTreeDefinition;
        [Tooltip("Scale applied to spawned LogPiece objects.")]
        [Min(0.2f)]
        [SerializeField] private float logPieceScale = 0.9f;

        [Header("Visuals")]
        [Tooltip("Tripo prop asset name (PascalCase), e.g. RockBoulderCluster.")]
        [SerializeField] private string propAssetName = "RockBoulderCluster";
        [SerializeField] private NodeVisualVariant[] variants = new NodeVisualVariant[0];
        [Tooltip("Visual height at scale 1 in metres (primitive fallback + collider sizing).")]
        [Min(0.1f)]
        [SerializeField] private float visualHeight = 1.4f;
        [Tooltip("Visual footprint radius at scale 1 in metres.")]
        [Min(0.1f)]
        [SerializeField] private float visualRadius = 1.2f;
        [SerializeField] private NodeFallbackShape fallbackShape = NodeFallbackShape.Sphere;
        [Tooltip("Instanced-render bounding radius multiplier used for frustum culling.")]
        [Min(0.5f)]
        [SerializeField] private float cullRadiusMultiplier = 1.3f;

        [Header("Feedback")]
        [SerializeField] private float shakeAngle = 4f;
        [SerializeField] private float shakeDuration = 0.18f;
        [Range(0f, 0.3f)]
        [SerializeField] private float hitSquash = 0.07f;
        [SerializeField] private float depleteDuration = 0.22f;

        [Header("World Impact")]
        [Tooltip("Radius in metres stamped as permanently cleared ground when the node is depleted.")]
        [Min(0f)]
        [SerializeField] private float clearedGroundRadius = 2.4f;

        public ResourceNodeType NodeType => nodeType;
        public string NodeId => nodeId;
        public string DisplayName => displayName;
        public NodeHarvestMode HarvestMode => harvestMode;
        public int RequiredToolTier => requiredToolTier;
        public float MaxHealth => maxHealth;
        public bool AllowHands => allowHands;
        public float TierPowerBonus => tierPowerBonus;
        public double XpReward => xpReward;
        public ResourceYield[] Yields => yields;
        public VariantYieldBonus[] VariantBonuses => variantBonuses;
        public GameObject LogPiecePrefab => logPiecePrefab;
        public TreeDefinition LogTreeDefinition => logTreeDefinition;
        public float LogPieceScale => logPieceScale;
        public string PropAssetName => propAssetName;
        public NodeVisualVariant[] Variants => variants;
        public float VisualHeight => visualHeight;
        public float VisualRadius => visualRadius;
        public NodeFallbackShape FallbackShape => fallbackShape;
        public float CullRadiusMultiplier => cullRadiusMultiplier;
        public float ShakeAngle => shakeAngle;
        public float ShakeDuration => shakeDuration;
        public float HitSquash => hitSquash;
        public float DepleteDuration => depleteDuration;
        public float ClearedGroundRadius => clearedGroundRadius;

        public bool AllowsChop => harvestMode == NodeHarvestMode.Chop || harvestMode == NodeHarvestMode.ChopOrInteract;
        public bool AllowsInteract => harvestMode == NodeHarvestMode.Interact || harvestMode == NodeHarvestMode.ChopOrInteract;
        public int VariantCount => variants != null ? variants.Length : 0;

        public string GetVariantKey(int variantIndex)
        {
            if (variants == null || variants.Length == 0)
            {
                return string.Empty;
            }

            return variants[Mathf.Clamp(variantIndex, 0, variants.Length - 1)].variantKey ?? string.Empty;
        }

        public float EvaluateHealth(float nodeScale)
        {
            float s = Mathf.Clamp(nodeScale, 0.4f, 3f);
            return Mathf.Max(1f, Mathf.Round(maxHealth * Mathf.Pow(s, healthScaleExponent)));
        }

        /// <summary>Hit power multiplier for a tool of the given tier (1 at the required tier).</summary>
        public float EvaluateTierPower(int toolTier)
        {
            int over = Mathf.Max(0, toolTier - requiredToolTier);
            return 1f + over * tierPowerBonus;
        }

        public static string PropPrefabPath(string propAssetName, string variantKey)
        {
            return $"{PropPrefabFolder}/Prop_{propAssetName}_{variantKey}.prefab";
        }

        /// <summary>Applies catalog seed values. Used by editor tooling (WorldNodeScatterBuilder).</summary>
        public void ApplySeed(
            ResourceNodeType type,
            string id,
            string name,
            NodeHarvestMode mode,
            int toolTier,
            float health,
            bool hands,
            double xp,
            string propName,
            float height,
            float radius,
            NodeFallbackShape shape,
            float clearRadius,
            ResourceYield[] baseYields,
            VariantYieldBonus[] bonuses)
        {
            nodeType = type;
            nodeId = id;
            displayName = name;
            harvestMode = mode;
            requiredToolTier = Mathf.Max(1, toolTier);
            maxHealth = Mathf.Max(1f, health);
            allowHands = hands;
            xpReward = xp;
            propAssetName = propName;
            visualHeight = height;
            visualRadius = radius;
            fallbackShape = shape;
            clearedGroundRadius = clearRadius;
            yields = baseYields ?? new ResourceYield[0];
            variantBonuses = bonuses ?? new VariantYieldBonus[0];
        }

        public void SetVariants(NodeVisualVariant[] newVariants)
        {
            variants = newVariants ?? new NodeVisualVariant[0];
        }

        public void SetLogDrop(GameObject prefab, TreeDefinition treeDefinition)
        {
            logPiecePrefab = prefab;
            logTreeDefinition = treeDefinition;
        }

        private void OnValidate()
        {
            if (maxHealth < 1f) maxHealth = 1f;
            if (requiredToolTier < 1) requiredToolTier = 1;
        }
    }
}
