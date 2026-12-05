using UnityEngine;
using DeforestTheForest.Audio;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>Progression species for Step 1 data coverage (Oak → Pine → Redwood → Ironwood).</summary>
    public enum TreeSpeciesTier
    {
        Oak = 1,
        Pine = 2,
        Redwood = 3,
        Ironwood = 4
    }

    [CreateAssetMenu(menuName = "Deforest The Forest/Trees/Tree Definition", fileName = "TreeDef_New")]
    public class TreeDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string treeId = "jungle_cedar";
        [SerializeField] private string displayName = "Jungle Cedar";
        [Tooltip("Progression tier for catalog species (Oak=1 … Ironwood=4). 0 = unassigned / legacy.")]
        [SerializeField] private int speciesTier;
        [Tooltip("Minimum ToolDefinition.ToolTier required to chop this tree.")]
        [Min(1)]
        [SerializeField] private int requiredToolTier = 1;

        [Header("Durability & Bucking")]
        [Min(1f)]
        [SerializeField] private float maxHealth = 60f;
        [Tooltip("Chop work required per cut when bucking the fallen trunk into logs.")]
        [Min(1f)]
        [SerializeField] private float buckingHealthPerCut = 20f;
        [Tooltip("Number of physical LogPiece objects spawned when the fallen trunk is bucked (at Reference Height).")]
        [Range(1, 16)]
        [SerializeField] private int logSegmentCount = 3;
        [Tooltip("Fallback spacing in meters along the trunk when explicit buckCutPoints are not assigned.")]
        [Min(0.5f)]
        [SerializeField] private float logLength = 2.1f;

        [Header("Size Scaling")]
        [Tooltip("Tree world height (meters) where size factor equals 1.0 (uses base maxHealth and logSegmentCount).")]
        [Min(1f)]
        [SerializeField] private float referenceHeight = 10f;
        [Tooltip("Exponent applied to (height / referenceHeight) when scaling standing hit points.")]
        [Range(0.25f, 3f)]
        [SerializeField] private float healthSizeExponent = 1.35f;
        [Min(0.1f)]
        [SerializeField] private float minHealthMultiplier = 0.40f;
        [Min(1f)]
        [SerializeField] private float maxHealthMultiplier = 4.50f;
        [Tooltip("Trunk radius (metres) of a reference-height tree. Thicker trunks than this add hit points.")]
        [Min(0.1f)]
        [SerializeField] private float referenceTrunkRadius = 1.0f;
        [Tooltip("Exponent applied to (trunk radius / referenceTrunkRadius) on top of the height-based hit points.")]
        [Range(0f, 2f)]
        [SerializeField] private float girthHealthExponent = 0.6f;
        [Tooltip("Exponent applied to (height / referenceHeight) when scaling bucked log count.")]
        [Range(0.25f, 2.5f)]
        [SerializeField] private float logCountSizeExponent = 1.05f;
        [Range(1, 12)]
        [SerializeField] private int minLogSegments = WoodEconomyConstants.MinLogSegments;
        [Range(1, 16)]
        [SerializeField] private int maxLogSegments = WoodEconomyConstants.MaxLogSegments;
        [Tooltip("Exponent applied to (height / referenceHeight) when scaling felled XP.")]
        [Range(0.25f, 2.5f)]
        [SerializeField] private float xpSizeExponent = 1.25f;

        [Header("Species Physical & Economy Specs")]
        [SerializeField] private WoodRarity rarity = WoodRarity.Common;
        [Min(0.5f)]
        [SerializeField] private float trunkLengthMeters = 7.2f;
        [Min(0.1f)]
        [SerializeField] private float trunkDiameterMeters = 0.40f;
        [Min(50f)]
        [SerializeField] private float woodDensityKgPerM3 = 500f;
        [Min(0.5f)]
        [SerializeField] private float pieceLengthMeters = 1.8f;

        [Header("Debarking & Economy")]
        [Tooltip("Total debark work needed to fully strip a log of this wood type.")]
        [Min(1f)]
        [SerializeField] private float debarkWorkRequired = 30f;
        [SerializeField] private double wholeTrunkSaleValue = 40d;
        [SerializeField] private double baseLogValue = 15d;
        [Tooltip("Sale multiplier applied when a log has been fully debarked.")]
        [Min(1f)]
        [SerializeField] private float debarkedValueMultiplier = 1.8f;
        [SerializeField] private double barkScrapValue = 4d;
        [Min(1)]
        [SerializeField] private int planksPerPiece = 4;
        [Min(0f)]
        [SerializeField] private double plankUnitSaleValue = 5d;
        [Min(1)]
        [SerializeField] private int chipsPerPiece = 6;

        [Header("Physics & Prefabs")]
        [SerializeField] private GameObject wholeTrunkPrefab;
        [SerializeField] private GameObject logPiecePrefab;
        [Tooltip("Optional physical bark scrap spawned when debarking completes.")]
        [SerializeField] private GameObject barkScrapPrefab;
        [SerializeField] private float toppleForce = 8f;
        [SerializeField] private float toppleTorque = 18f;

        [Header("Visuals")]
        [SerializeField] private Material barkMaterial;
        [SerializeField] private Material debarkedWoodMaterial;
        [SerializeField] private Material cutEndsMaterial;
        [SerializeField] private Color barkAccentColor = new Color(0.48f, 0.33f, 0.21f, 1f);
        [SerializeField] private Color heartwoodAccentColor = new Color(0.78f, 0.62f, 0.42f, 1f);
        [SerializeField] private GameObject woodChipVfxPrefab;
        [SerializeField] private GameObject barkPeelVfxPrefab;

        [Header("Audio Cues")]
        [SerializeField] private AudioCueDefinition chopHitCue;
        [SerializeField] private AudioCueDefinition treeCreakCue;
        [SerializeField] private AudioCueDefinition treeFallCue;
        [SerializeField] private AudioCueDefinition buckSplitCue;
        [SerializeField] private AudioCueDefinition debarkScrapeCue;
        [SerializeField] private AudioCueDefinition debarkCompleteCue;

        public string TreeId => treeId;
        public string DisplayName => displayName;
        public int SpeciesTier => speciesTier;
        public int RequiredToolTier => requiredToolTier;
        public float MaxHealth => maxHealth;
        public float BuckingHealthPerCut => buckingHealthPerCut;
        public int LogSegmentCount => logSegmentCount;
        public float LogLength => logLength;
        public float DebarkWorkRequired => debarkWorkRequired;
        public WoodRarity Rarity => rarity;
        public float TrunkLengthMeters => trunkLengthMeters;
        public float TrunkDiameterMeters => trunkDiameterMeters;
        public float WoodDensityKgPerM3 => woodDensityKgPerM3;
        public float PieceLengthMeters => pieceLengthMeters > 0.1f ? pieceLengthMeters : logLength;
        public double WholeTrunkSaleValue => wholeTrunkSaleValue;
        public double BaseLogValue => baseLogValue;
        public float DebarkedValueMultiplier => debarkedValueMultiplier;
        public double BarkScrapValue => barkScrapValue;
        public int PlanksPerPiece => planksPerPiece;
        public double PlankUnitSaleValue => plankUnitSaleValue;
        public int ChipsPerPiece => chipsPerPiece;
        public GameObject WholeTrunkPrefab => wholeTrunkPrefab;
        public GameObject LogPiecePrefab => logPiecePrefab;
        public GameObject BarkScrapPrefab => barkScrapPrefab;
        public float ToppleForce => toppleForce;
        public float ToppleTorque => toppleTorque;
        public Material BarkMaterial => barkMaterial;
        public Material DebarkedWoodMaterial => debarkedWoodMaterial;
        public Material CutEndsMaterial => cutEndsMaterial;
        public Color BarkAccentColor => barkAccentColor;
        public Color HeartwoodAccentColor => heartwoodAccentColor;
        public GameObject WoodChipVfxPrefab => woodChipVfxPrefab;
        public GameObject BarkPeelVfxPrefab => barkPeelVfxPrefab;
        public AudioCueDefinition ChopHitCue => chopHitCue;
        public AudioCueDefinition TreeCreakCue => treeCreakCue;
        public AudioCueDefinition TreeFallCue => treeFallCue;
        public AudioCueDefinition BuckSplitCue => buckSplitCue;
        public AudioCueDefinition DebarkScrapeCue => debarkScrapeCue;
        public AudioCueDefinition DebarkCompleteCue => debarkCompleteCue;
        public float ReferenceHeight => referenceHeight > 0.5f ? referenceHeight : 10f;

        public float EvaluateSizeFactor(float worldHeight)
        {
            if (worldHeight <= 0.1f)
            {
                return 1f;
            }

            return Mathf.Clamp(worldHeight / ReferenceHeight, 0.35f, 3.0f);
        }

        public float EvaluateStandingHealth(float worldHeight)
        {
            return EvaluateStandingHealth(worldHeight, 0f);
        }

        /// <summary>
        /// Hit points from tree height and (when known) trunk radius: taller and thicker trees take more chops.
        /// A radius of 0 means "unknown" and leaves the height-only result untouched.
        /// </summary>
        public float EvaluateStandingHealth(float worldHeight, float trunkRadius)
        {
            float size = EvaluateSizeFactor(worldHeight);
            float exp = healthSizeExponent > 0.05f ? healthSizeExponent : 1.35f;
            float minMult = minHealthMultiplier > 0.05f ? minHealthMultiplier : 0.40f;
            float maxMult = maxHealthMultiplier >= minMult ? maxHealthMultiplier : 4.50f;
            float mult = Mathf.Clamp(Mathf.Pow(size, exp), minMult, maxMult);

            if (trunkRadius > 0.01f)
            {
                float refRadius = referenceTrunkRadius > 0.05f ? referenceTrunkRadius : 1.0f;
                float girth = Mathf.Pow(Mathf.Clamp(trunkRadius / refRadius, 0.35f, 3.5f), girthHealthExponent);
                mult = Mathf.Clamp(mult * girth, minMult, maxMult * 1.6f);
            }

            return Mathf.Max(10f, Mathf.Round(maxHealth * mult));
        }

        public int EvaluateLogCount(float worldHeight)
        {
            float size = EvaluateSizeFactor(worldHeight);
            float exp = logCountSizeExponent > 0.05f ? logCountSizeExponent : 1.05f;
            int minSeg = Mathf.Max(1, minLogSegments);
            int maxSeg = Mathf.Max(minSeg, maxLogSegments);
            int scaled = Mathf.RoundToInt(logSegmentCount * Mathf.Pow(size, exp));
            return Mathf.Clamp(scaled, minSeg, maxSeg);
        }

        public float EvaluateBuckingHealth(float worldHeight)
        {
            float size = EvaluateSizeFactor(worldHeight);
            int cuts = Mathf.Max(1, EvaluateLogCount(worldHeight) - 1);
            float sizeMult = Mathf.Lerp(0.75f, 1.45f, Mathf.InverseLerp(0.45f, 2.2f, size));
            return Mathf.Max(10f, Mathf.Round(buckingHealthPerCut * cuts * sizeMult));
        }

        public float EvaluateXpMultiplier(float worldHeight)
        {
            float size = EvaluateSizeFactor(worldHeight);
            float exp = xpSizeExponent > 0.05f ? xpSizeExponent : 1.25f;
            return Mathf.Clamp(Mathf.Pow(size, exp), 0.45f, 4.0f);
        }

        /// <summary>
        /// Applies catalog seed values (Oak/Pine/Redwood/Ironwood). Used by editor tooling.
        /// </summary>
        public void ApplySeed(
            string id,
            string name,
            TreeSpeciesTier tier,
            int toolTier,
            float health,
            float buckingPerCut,
            int segments,
            float debarkWork,
            double logValue,
            float debarkedMultiplier,
            double scrapValue)
        {
            treeId = id;
            displayName = name;
            speciesTier = (int)tier;
            requiredToolTier = toolTier;
            maxHealth = health;
            buckingHealthPerCut = buckingPerCut;
            logSegmentCount = segments;
            debarkWorkRequired = debarkWork;
            baseLogValue = logValue;
            debarkedValueMultiplier = debarkedMultiplier;
            barkScrapValue = scrapValue;
        }

        private void OnValidate()
        {
            if (baseLogValue < 1d) baseLogValue = 1d;
            if (wholeTrunkSaleValue < 1d) wholeTrunkSaleValue = 1d;
            if (plankUnitSaleValue < 0d) plankUnitSaleValue = 0d;
            if (barkScrapValue < 0d) barkScrapValue = 0d;
            if (speciesTier < 0) speciesTier = 0;
            if (trunkLengthMeters < 0.5f) trunkLengthMeters = 0.5f;
            if (trunkDiameterMeters < 0.1f) trunkDiameterMeters = 0.1f;
            if (woodDensityKgPerM3 < 50f) woodDensityKgPerM3 = 50f;
            if (pieceLengthMeters < 0.5f) pieceLengthMeters = 0.5f;
            if (planksPerPiece < 1) planksPerPiece = 1;
            if (chipsPerPiece < 1) chipsPerPiece = 1;
            if (WoodSpeciesCatalog.TryGet(treeId, out WoodSpeciesSpec spec))
            {
                if (logSegmentCount < WoodEconomyConstants.MinLogSegments)
                {
                    logSegmentCount = spec.PieceCount;
                }

                if (minLogSegments < WoodEconomyConstants.MinLogSegments)
                {
                    minLogSegments = WoodEconomyConstants.MinLogSegments;
                }
            }
        }
    }
}
