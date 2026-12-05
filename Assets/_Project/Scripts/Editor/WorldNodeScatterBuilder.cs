using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Editor bake for Stream 3 (finite resource nodes + biome flora):
    /// biome TreeDefinition assets, NodeDef_* assets and the open-world WorldNodeCatalog
    /// (dense props across the full 6144 m map, plus TimberRiverBridge at river crossings).
    /// Placement is deterministic via <c>WorldBiomeMap.SampleBiome</c>; the Starter Clearing,
    /// StarterHouse and ForestRoad stay clear. Crossing corridors clear other props but host bridges.
    /// </summary>
    public static class WorldNodeScatterBuilder
    {
        public const string Root = "Assets/_Project";
        public const string TreeFolder = Root + "/Data/Trees";
        public const string WorldDataFolder = Root + "/Data/World";
        public const string CatalogPath = WorldDataFolder + "/WorldNodeCatalog.asset";
        public const string TerrainDataPath = Root + "/Data/Terrain/JungleTerrainData.asset";

        public const int Seed = 20260805;
        public const int TargetNodeCount = 11000;

        private const float TerrainSize = BlenderOpenWorldTerrainBuilder.MapSize;
        private const float TerrainBaseOffset = 40f;
        /// <summary>Half-extent for prop scatter on the 6144 m open world (leave a small rim).</summary>
        private const float PlayableHalfExtent = 3000f;
        private const float WaterSurfaceY = -4.5f;
        private const float MinShoreY = -3.9f;

        private static readonly Vector2 ClearingCenter = new Vector2(3f, -6f);
        private const float ClearingFlatRadius = 28f;
        private const float ClearingKeepOut = ClearingFlatRadius + 9f;

        private static readonly Vector3 StarterHouseXz = new Vector3(-6f, 0f, 4f);
        private const float HouseLocalMinX = -12.4f;
        private const float HouseLocalMaxX = 7.4f;
        private const float HouseLocalMinZ = -10f;
        private const float HouseLocalMaxZ = 10.5f;
        private const float HouseKeepOutMargin = 8f;

        private static readonly Vector2[] ForestRoad =
        {
            new Vector2(-4.5f, -3f), new Vector2(-8f, -12f), new Vector2(-16f, -26f), new Vector2(-28f, -44f),
            new Vector2(-44f, -66f), new Vector2(-70f, -100f), new Vector2(-100f, -140f), new Vector2(-100f, -188f)
        };

        private const float RoadKeepOut = 6.5f;

        // Crossings C1..C4 (14 m clear corridor + approach banks).
        private static readonly Vector2[] Crossings =
        {
            new Vector2(-100f, -188f), new Vector2(152f, -18f), new Vector2(-55f, 178f), new Vector2(-250f, 255f)
        };

        private const float CrossingKeepOut = 24f;

        private struct NodeSeed
        {
            public ResourceNodeType Type;
            public string Id;
            public string Name;
            public NodeHarvestMode Mode;
            public int ToolTier;
            public float Health;
            public bool Hands;
            public double Xp;
            public string PropName;
            public float Height;
            public float Radius;
            public NodeFallbackShape Shape;
            public float ClearRadius;
            public ResourceYield[] Yields;
            public VariantYieldBonus[] Bonuses;
            public string[] VariantKeys;
            public Color[] VariantColors;
            public int Target;
            public float MaxSlopeDeg;
            public float MinSpacing;
            public Vector2 ScaleRange;
            // Affinity per biome id (0..8): StarterClearing, Softwood, Hilly, Swamp, Stony, Ancient, Burnt, Plateau, River.
            public float[] Affinity;
        }

        private static NodeSeed[] BuildSeeds()
        {
            return new[]
            {
                new NodeSeed
                {
                    Type = ResourceNodeType.StoneBoulder, Id = "stone_boulder", Name = "Stone Boulder",
                    Mode = NodeHarvestMode.Chop, ToolTier = 1, Health = 60f, Hands = false, Xp = 6d,
                    PropName = "RockBoulderCluster", Height = 2.2f, Radius = 1.6f, Shape = NodeFallbackShape.Sphere, ClearRadius = 3.2f,
                    Yields = new[] { new ResourceYield(ResourceNodeItemIds.Stone, 3, 6) },
                    Bonuses = new VariantYieldBonus[0],
                    VariantKeys = new[] { "GreyGranite", "MossyForest", "CharredBasalt" },
                    VariantColors = new[] { new Color(0.55f, 0.56f, 0.58f), new Color(0.42f, 0.5f, 0.36f), new Color(0.2f, 0.2f, 0.22f) },
                    Target = 2200, MaxSlopeDeg = 55f, MinSpacing = 7f, ScaleRange = new Vector2(0.8f, 1.6f),
                    Affinity = new[] { 0f, 0.2f, 0.45f, 0.08f, 1f, 0.25f, 0.35f, 0.3f, 0.5f }
                },
                new NodeSeed
                {
                    Type = ResourceNodeType.FallenDeadLog, Id = "fallen_dead_log", Name = "Fallen Dead Log",
                    Mode = NodeHarvestMode.Chop, ToolTier = 1, Health = 40f, Hands = false, Xp = 5d,
                    PropName = "FallenDeadLog", Height = 0.9f, Radius = 1.2f, Shape = NodeFallbackShape.Cube, ClearRadius = 2.6f,
                    Yields = new[]
                    {
                        new ResourceYield(ResourceNodeItemIds.RawLog, 2, 2, NodeDropMode.PhysicalDrop),
                        new ResourceYield(ResourceNodeItemIds.WoodChips, 3, 3)
                    },
                    Bonuses = new[]
                    {
                        new VariantYieldBonus { variantKey = "CharredBlack", extraYields = new[] { new ResourceYield(ResourceNodeItemIds.CharcoalWood, 2, 2) } }
                    },
                    VariantKeys = new[] { "WeatheredBrown", "MossySwamp", "CharredBlack" },
                    VariantColors = new[] { new Color(0.4f, 0.3f, 0.2f), new Color(0.3f, 0.36f, 0.22f), new Color(0.1f, 0.09f, 0.09f) },
                    Target = 1800, MaxSlopeDeg = 28f, MinSpacing = 6f, ScaleRange = new Vector2(0.85f, 1.2f),
                    Affinity = new[] { 0f, 0.25f, 0.25f, 0.65f, 0.08f, 0.85f, 1f, 0.08f, 0.05f }
                },
                new NodeSeed
                {
                    Type = ResourceNodeType.UndergrowthBush, Id = "undergrowth_bush", Name = "Undergrowth Bush",
                    Mode = NodeHarvestMode.Chop, ToolTier = 1, Health = 18f, Hands = true, Xp = 2d,
                    PropName = "UndergrowthBush", Height = 1.4f, Radius = 0.9f, Shape = NodeFallbackShape.Sphere, ClearRadius = 1.6f,
                    Yields = new[] { new ResourceYield(ResourceNodeItemIds.BranchesBark, 2, 3) },
                    Bonuses = new VariantYieldBonus[0],
                    VariantKeys = new[] { "SummerGreen", "AutumnDry", "SwampDark" },
                    VariantColors = new[] { new Color(0.2f, 0.45f, 0.15f), new Color(0.6f, 0.42f, 0.14f), new Color(0.14f, 0.26f, 0.16f) },
                    Target = 3800, MaxSlopeDeg = 34f, MinSpacing = 4.2f, ScaleRange = new Vector2(0.8f, 1.3f),
                    Affinity = new[] { 0f, 1f, 0.7f, 0.2f, 0.08f, 0.4f, 0.08f, 0.15f, 0.05f }
                },
                new NodeSeed
                {
                    Type = ResourceNodeType.SwampPeatMound, Id = "swamp_peat_mound", Name = "Peat Mound",
                    Mode = NodeHarvestMode.ChopOrInteract, ToolTier = 1, Health = 30f, Hands = true, Xp = 4d,
                    PropName = "SwampStumpReeds", Height = 1.8f, Radius = 1.0f, Shape = NodeFallbackShape.Cylinder, ClearRadius = 2.2f,
                    Yields = new[] { new ResourceYield(ResourceNodeItemIds.PeatBiomass, 3, 5) },
                    Bonuses = new VariantYieldBonus[0],
                    VariantKeys = new[] { "MoorGreen", "DryReed" },
                    VariantColors = new[] { new Color(0.24f, 0.3f, 0.15f), new Color(0.55f, 0.5f, 0.3f) },
                    Target = 1200, MaxSlopeDeg = 20f, MinSpacing = 5f, ScaleRange = new Vector2(0.85f, 1.25f),
                    Affinity = new[] { 0f, 0.04f, 0.04f, 1f, 0.04f, 0.04f, 0f, 0f, 0.3f }
                },
                new NodeSeed
                {
                    Type = ResourceNodeType.MushroomMoss, Id = "mushroom_moss", Name = "Mushrooms & Moss",
                    Mode = NodeHarvestMode.Interact, ToolTier = 1, Health = 10f, Hands = true, Xp = 2d,
                    PropName = "MushroomMossCluster", Height = 0.7f, Radius = 0.55f, Shape = NodeFallbackShape.Sphere, ClearRadius = 1.0f,
                    Yields = new[] { new ResourceYield(ResourceNodeItemIds.MushroomsMoss, 2, 4) },
                    Bonuses = new VariantYieldBonus[0],
                    VariantKeys = new[] { "RedCap", "AmberCap", "GlowSwamp" },
                    VariantColors = new[] { new Color(0.75f, 0.2f, 0.18f), new Color(0.8f, 0.55f, 0.2f), new Color(0.3f, 0.8f, 0.55f) },
                    Target = 1200, MaxSlopeDeg = 32f, MinSpacing = 3.5f, ScaleRange = new Vector2(0.8f, 1.4f),
                    Affinity = new[] { 0f, 0.2f, 0.35f, 0.75f, 0f, 0.95f, 0f, 0f, 0.08f }
                },
                new NodeSeed
                {
                    Type = ResourceNodeType.DebrisBarkPile, Id = "debris_bark_pile", Name = "Debris Pile",
                    Mode = NodeHarvestMode.ChopOrInteract, ToolTier = 1, Health = 20f, Hands = true, Xp = 3d,
                    PropName = "DebrisBarkPile", Height = 0.9f, Radius = 0.9f, Shape = NodeFallbackShape.Cube, ClearRadius = 1.8f,
                    Yields = new[]
                    {
                        new ResourceYield(ResourceNodeItemIds.WoodChips, 3, 3),
                        new ResourceYield(ResourceNodeItemIds.BranchesBark, 2, 2)
                    },
                    Bonuses = new[]
                    {
                        new VariantYieldBonus { variantKey = "BurntAsh", extraYields = new[] { new ResourceYield(ResourceNodeItemIds.CharcoalWood, 1, 1) } }
                    },
                    VariantKeys = new[] { "FreshChips", "BurntAsh", "PeatMulch" },
                    VariantColors = new[] { new Color(0.7f, 0.55f, 0.35f), new Color(0.18f, 0.17f, 0.17f), new Color(0.28f, 0.22f, 0.14f) },
                    Target = 700, MaxSlopeDeg = 30f, MinSpacing = 4.5f, ScaleRange = new Vector2(0.8f, 1.2f),
                    Affinity = new[] { 0f, 0.15f, 0.15f, 0.08f, 0f, 0.45f, 1f, 0f, 0f }
                },
                // Placed explicitly at river crossings / fords — Target 0 skips random scatter.
                new NodeSeed
                {
                    Type = ResourceNodeType.TimberRiverBridge, Id = "timber_river_bridge", Name = "Timber River Bridge",
                    Mode = NodeHarvestMode.Interact, ToolTier = 1, Health = 80f, Hands = false, Xp = 0d,
                    PropName = "TimberRiverBridge", Height = 3.2f, Radius = 4.5f, Shape = NodeFallbackShape.Cube, ClearRadius = 8f,
                    Yields = new[] { new ResourceYield(ResourceNodeItemIds.WoodChips, 1, 2) },
                    Bonuses = new VariantYieldBonus[0],
                    VariantKeys = new[] { "FreshTimber", "WeatheredPlank" },
                    VariantColors = new[] { new Color(0.55f, 0.4f, 0.22f), new Color(0.4f, 0.34f, 0.26f) },
                    Target = 0, MaxSlopeDeg = 18f, MinSpacing = 70f, ScaleRange = new Vector2(0.95f, 1.15f),
                    Affinity = new[] { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f }
                }
            };
        }

        // ---- menu / batch entry points ----

        [MenuItem("Tools/Deforest/World/Build Biome Tree Definitions")]
        public static void BuildTreeDefinitionsMenu()
        {
            EnsureTreeDefinitions();
            Debug.Log("[Deforest] Biome TreeDefinition assets are up to date.");
        }

        [MenuItem("Tools/Deforest/World/Build Node Definitions")]
        public static void BuildNodeDefinitionsMenu()
        {
            EnsureNodeDefinitions(EnsureTreeDefinitions());
            Debug.Log("[Deforest] Resource NodeDef assets are up to date.");
        }

        [MenuItem("Tools/Deforest/World/Bake Resource Node Catalog")]
        public static void BakeCatalogMenu()
        {
            BakeCatalog(null);
        }

        /// <summary>Batch entry: -executeMethod DeforestTheForest.EditorTools.WorldNodeScatterBuilder.RunBatch</summary>
        public static void RunBatch()
        {
            WorldNodeCatalog catalog = BakeCatalog(null);
            if (catalog == null)
            {
                EditorApplication.Exit(1);
            }
        }

        // ---- TreeDefinition assets ----

        /// <summary>Creates or refreshes the six biome TreeDef_* assets (Softwood ... CharredDead).</summary>
        public static TreeDefinition[] EnsureTreeDefinitions()
        {
            EnsureFolder(TreeFolder);
            TreeDefinition reference = LoadReferenceTree();
            TreeDefinition[] result = new TreeDefinition[BiomeWorldTreeUtility.GroupCount];
            for (int i = 0; i < result.Length; i++)
            {
                BiomeTreeSpec spec = BiomeWorldTreeUtility.GetSpec((BiomeTreeGroup)i);
                string path = BiomeWorldTreeUtility.GetTreeDefinitionAssetPath(spec.Group);
                TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(path);
                if (def == null)
                {
                    def = ScriptableObject.CreateInstance<TreeDefinition>();
                    AssetDatabase.CreateAsset(def, path);
                }

                def.ApplySeed(
                    spec.TreeId,
                    spec.DisplayName,
                    (TreeSpeciesTier)spec.SpeciesTier,
                    spec.ToolTier,
                    spec.MaxHealth,
                    spec.BuckingPerCut,
                    spec.LogSegments,
                    spec.DebarkWork,
                    spec.BaseLogValue,
                    spec.DebarkedMultiplier,
                    spec.BarkScrapValue);

                if (reference != null)
                {
                    CopyReferencesIfNull(def, reference);
                }

                EditorUtility.SetDirty(def);
                result[i] = def;
            }

            AssetDatabase.SaveAssets();
            return result;
        }

        private static readonly string[] CopiedReferenceFields =
        {
            "logPiecePrefab", "barkScrapPrefab", "barkMaterial", "debarkedWoodMaterial", "woodChipVfxPrefab", "barkPeelVfxPrefab",
            "chopHitCue", "treeCreakCue", "treeFallCue", "buckSplitCue", "debarkScrapeCue", "debarkCompleteCue"
        };

        private static void CopyReferencesIfNull(TreeDefinition target, TreeDefinition source)
        {
            SerializedObject targetSo = new SerializedObject(target);
            SerializedObject sourceSo = new SerializedObject(source);
            bool changed = false;
            for (int i = 0; i < CopiedReferenceFields.Length; i++)
            {
                SerializedProperty dst = targetSo.FindProperty(CopiedReferenceFields[i]);
                SerializedProperty src = sourceSo.FindProperty(CopiedReferenceFields[i]);
                if (dst == null || src == null || dst.propertyType != SerializedPropertyType.ObjectReference)
                {
                    continue;
                }

                if (dst.objectReferenceValue == null && src.objectReferenceValue != null)
                {
                    dst.objectReferenceValue = src.objectReferenceValue;
                    changed = true;
                }
            }

            if (changed)
            {
                targetSo.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static TreeDefinition LoadReferenceTree()
        {
            string[] candidates = { "TreeDef_JungleCedar", "TreeDef_Mahogany", "TreeDef_Oak", "TreeDef_Pine" };
            for (int i = 0; i < candidates.Length; i++)
            {
                TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(TreeFolder + "/" + candidates[i] + ".asset");
                if (def != null && def.LogPiecePrefab != null)
                {
                    return def;
                }
            }

            return AssetDatabase.LoadAssetAtPath<TreeDefinition>(TreeFolder + "/TreeDef_JungleCedar.asset");
        }

        // ---- NodeDef assets ----

        /// <summary>Creates or refreshes NodeDef_* assets. Order matches <see cref="ResourceNodeType"/> (= catalog DefinitionIndex).</summary>
        public static ResourceNodeDefinition[] EnsureNodeDefinitions(TreeDefinition[] biomeTrees)
        {
            EnsureFolder(WorldDataFolder);
            NodeSeed[] seeds = BuildSeeds();
            ResourceNodeDefinition[] result = new ResourceNodeDefinition[seeds.Length];
            TreeDefinition reference = LoadReferenceTree();
            GameObject logPrefab = reference != null ? reference.LogPiecePrefab : null;
            TreeDefinition logTree = biomeTrees != null && biomeTrees.Length > (int)BiomeTreeGroup.Softwood
                ? biomeTrees[(int)BiomeTreeGroup.Softwood]
                : null;

            for (int i = 0; i < seeds.Length; i++)
            {
                NodeSeed s = seeds[i];
                string path = WorldDataFolder + "/NodeDef_" + s.Type + ".asset";
                ResourceNodeDefinition def = AssetDatabase.LoadAssetAtPath<ResourceNodeDefinition>(path);
                if (def == null)
                {
                    def = ScriptableObject.CreateInstance<ResourceNodeDefinition>();
                    AssetDatabase.CreateAsset(def, path);
                }

                NodeVisualVariant[] previous = def.Variants;
                def.ApplySeed(s.Type, s.Id, s.Name, s.Mode, s.ToolTier, s.Health, s.Hands, s.Xp, s.PropName,
                    s.Height, s.Radius, s.Shape, s.ClearRadius, s.Yields, s.Bonuses);

                NodeVisualVariant[] variants = new NodeVisualVariant[s.VariantKeys.Length];
                for (int v = 0; v < variants.Length; v++)
                {
                    string key = s.VariantKeys[v];
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResourceNodeDefinition.PropPrefabPath(s.PropName, key));
                    if (prefab == null && previous != null)
                    {
                        for (int p = 0; p < previous.Length; p++)
                        {
                            if (previous[p].variantKey == key && previous[p].prefab != null)
                            {
                                prefab = previous[p].prefab;
                                break;
                            }
                        }
                    }

                    variants[v] = new NodeVisualVariant { variantKey = key, prefab = prefab, fallbackColor = s.VariantColors[v] };
                }

                def.SetVariants(variants);
                if (s.Type == ResourceNodeType.FallenDeadLog)
                {
                    def.SetLogDrop(logPrefab, logTree);
                }

                EditorUtility.SetDirty(def);
                result[i] = def;
            }

            AssetDatabase.SaveAssets();
            return result;
        }

        // ---- catalog bake ----

        /// <summary>Bakes WorldNodeCatalog.asset. Pass the terrain data used for heights, or null to load JungleTerrainData.asset.</summary>
        public static WorldNodeCatalog BakeCatalog(TerrainData data)
        {
            if (data == null)
            {
                data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            }

            if (data == null)
            {
                Debug.LogError("[Deforest] WorldNodeScatterBuilder: no TerrainData found at " + TerrainDataPath);
                return null;
            }

            TreeDefinition[] trees = EnsureTreeDefinitions();
            ResourceNodeDefinition[] defs = EnsureNodeDefinitions(trees);
            NodeSeed[] seeds = BuildSeeds();

            Vector3 origin = TerrainOrigin();
            List<NodeRecord> records = new List<NodeRecord>(TargetNodeCount + 64);
            System.Random random = new System.Random(Seed);
            Dictionary<long, List<Vector2>> spacing = new Dictionary<long, List<Vector2>>();
            int[] perType = new int[seeds.Length];
            int[] perBiome = new int[WorldBiomeCount];
            int rejectedReserved = 0;

            for (int t = 0; t < seeds.Length; t++)
            {
                NodeSeed seed = seeds[t];
                int placed = 0;
                int attempts = 0;
                int maxAttempts = seed.Target * 600;
                while (placed < seed.Target && attempts < maxAttempts && records.Count < WorldNodeCatalog.MaxNodes)
                {
                    attempts++;
                    float wx = Mathf.Lerp(-PlayableHalfExtent, PlayableHalfExtent, (float)random.NextDouble());
                    float wz = Mathf.Lerp(-PlayableHalfExtent, PlayableHalfExtent, (float)random.NextDouble());
                    if (IsReserved(wx, wz))
                    {
                        rejectedReserved++;
                        continue;
                    }

                    var sample = WorldBiomeMap.SampleBiome(wx, wz);
                    int primary = (int)sample.Primary;
                    float[] weights = sample.Weights;
                    if (sample.Primary == BiomeType.StarterClearing
                        || sample.Primary == BiomeType.RiverChannel
                        || (sample.Primary == BiomeType.ElevatedPlateau && sample.PlateauBlend > 0.5f)
                        || (weights != null && weights.Length > (int)BiomeType.RiverChannel
                            && weights[(int)BiomeType.RiverChannel] > 0.6f))
                    {
                        continue;
                    }

                    float affinity = BlendedAffinity(seed.Affinity, weights, primary);
                    float clump = 0.35f + 0.65f * Mathf.PerlinNoise(wx * 0.011f + 31f * t, wz * 0.011f + 17f);
                    if ((float)random.NextDouble() > affinity * clump)
                    {
                        continue;
                    }

                    if (!SampleTerrain(data, origin, wx, wz, out float wy, out float slopeDeg)
                        || slopeDeg > seed.MaxSlopeDeg
                        || wy < MinShoreY)
                    {
                        continue;
                    }

                    if (!CheckSpacing(spacing, wx, wz, seed.MinSpacing))
                    {
                        continue;
                    }

                    int variant = PickVariant(seed.Type, sample.Primary, random);
                    records.Add(new NodeRecord
                    {
                        Position = new Vector3(wx, wy - 0.04f, wz),
                        Yaw = (float)random.NextDouble() * 360f,
                        Scale = Mathf.Lerp(seed.ScaleRange.x, seed.ScaleRange.y, (float)random.NextDouble()),
                        DefinitionIndex = (byte)t,
                        VariantIndex = (byte)variant
                    });
                    RegisterSpacing(spacing, wx, wz);
                    placed++;
                    perType[t]++;
                    perBiome[Mathf.Clamp(primary, 0, WorldBiomeCount - 1)]++;
                }

                if (seed.Target > 0 && placed < seed.Target)
                {
                    Debug.LogWarning($"[Deforest] Node scatter: only placed {placed}/{seed.Target} {seed.Type} nodes.");
                }
            }

            int bridgeDef = IndexOfSeed(seeds, ResourceNodeType.TimberRiverBridge);
            int bridges = PlaceTimberRiverBridges(records, data, origin, random, bridgeDef, spacing, perType, perBiome);
            if (bridgeDef >= 0)
            {
                perType[bridgeDef] += bridges;
            }

            ValidateClearance(records, bridgeDef);

            EnsureFolder(WorldDataFolder);
            WorldNodeCatalog catalog = AssetDatabase.LoadAssetAtPath<WorldNodeCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<WorldNodeCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            catalog.Configure(Seed, defs, records.ToArray());
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            catalog.GetPlanarBounds(out Vector2 bMin, out Vector2 bMax);
            StringBuilder summary = new StringBuilder();
            summary.AppendLine($"[Deforest] Baked WorldNodeCatalog: {records.Count} nodes (reserved-zone rejects: {rejectedReserved}, bridges={bridges})");
            summary.AppendLine($"  playableHalfExtent={PlayableHalfExtent:0} planarBounds=({bMin.x:0},{bMin.y:0})..({bMax.x:0},{bMax.y:0})");
            for (int t = 0; t < seeds.Length; t++)
            {
                summary.AppendLine($"  {seeds[t].Type}: {perType[t]}");
            }

            for (int b = 0; b < WorldBiomeCount; b++)
            {
                summary.AppendLine($"  biome {(BiomeType)b}: {perBiome[b]}");
            }

            Debug.Log(summary.ToString());
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/world-node-catalog-bake-report.txt", summary.ToString());
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-world-node-catalog-bake-report.txt"), summary.ToString());
            return catalog;
        }

        private static int IndexOfSeed(NodeSeed[] seeds, ResourceNodeType type)
        {
            for (int i = 0; i < seeds.Length; i++)
            {
                if (seeds[i].Type == type)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Places TimberRiverBridge props on named crossings C1..C4 plus additional river fords
        /// sampled across the open-world playable extent.
        /// </summary>
        private static int PlaceTimberRiverBridges(
            List<NodeRecord> records,
            TerrainData data,
            Vector3 origin,
            System.Random random,
            int bridgeDefIndex,
            Dictionary<long, List<Vector2>> spacing,
            int[] perType,
            int[] perBiome)
        {
            if (bridgeDefIndex < 0 || data == null)
            {
                return 0;
            }

            int placed = 0;
            const float bridgeSpacing = 85f;

            // Named playtest crossings first (yaw faces along river tangent when available).
            for (int i = 0; i < Crossings.Length; i++)
            {
                if (TryAddBridge(records, data, origin, Crossings[i].x, Crossings[i].y, bridgeDefIndex,
                        yawDegrees: i * 35f, scale: 1.05f, spacing, bridgeSpacing, random, perBiome))
                {
                    placed++;
                }
            }

            // Extra fords / shore spans across the full open world.
            const float step = 140f;
            for (float wx = -PlayableHalfExtent + 80f; wx <= PlayableHalfExtent - 80f; wx += step)
            {
                for (float wz = -PlayableHalfExtent + 80f; wz <= PlayableHalfExtent - 80f; wz += step)
                {
                    if (records.Count >= WorldNodeCatalog.MaxNodes)
                    {
                        return placed;
                    }

                    // Jitter so the grid is not perfectly regular.
                    float jx = wx + (float)(random.NextDouble() * 40.0 - 20.0);
                    float jz = wz + (float)(random.NextDouble() * 40.0 - 20.0);
                    if (IsHubOrRoadReserved(jx, jz))
                    {
                        continue;
                    }

                    var sample = WorldBiomeMap.SampleBiome(jx, jz);
                    float riverW = sample.Weights != null && sample.Weights.Length > (int)BiomeType.RiverChannel
                        ? sample.Weights[(int)BiomeType.RiverChannel]
                        : 0f;
                    // Shore band: near river but not deep channel.
                    if (riverW < 0.28f || riverW > 0.82f)
                    {
                        continue;
                    }

                    if (!SampleTerrain(data, origin, jx, jz, out float wy, out float slopeDeg)
                        || slopeDeg > 16f
                        || wy < MinShoreY - 0.5f)
                    {
                        continue;
                    }

                    float yaw = (float)random.NextDouble() * 360f;
                    if (TryAddBridge(records, data, origin, jx, jz, bridgeDefIndex, yaw, 1f, spacing, bridgeSpacing, random, perBiome))
                    {
                        placed++;
                    }
                }
            }

            return placed;
        }

        private static bool TryAddBridge(
            List<NodeRecord> records,
            TerrainData data,
            Vector3 origin,
            float wx,
            float wz,
            int bridgeDefIndex,
            float yawDegrees,
            float scale,
            Dictionary<long, List<Vector2>> spacing,
            float minSpacing,
            System.Random random,
            int[] perBiome)
        {
            if (records.Count >= WorldNodeCatalog.MaxNodes)
            {
                return false;
            }

            if (!SampleTerrain(data, origin, wx, wz, out float wy, out _))
            {
                return false;
            }

            if (!CheckSpacing(spacing, wx, wz, minSpacing))
            {
                return false;
            }

            var sample = WorldBiomeMap.SampleBiome(wx, wz);
            int primary = (int)sample.Primary;
            int variant = random.NextDouble() < 0.45 ? 1 : 0;
            records.Add(new NodeRecord
            {
                Position = new Vector3(wx, wy - 0.02f, wz),
                Yaw = yawDegrees,
                Scale = scale,
                DefinitionIndex = (byte)bridgeDefIndex,
                VariantIndex = (byte)variant
            });
            RegisterSpacing(spacing, wx, wz);
            if (perBiome != null && primary >= 0 && primary < perBiome.Length)
            {
                perBiome[primary]++;
            }

            return true;
        }

        /// <summary>Hub/house/road only — crossings stay clear of bushes/rocks but receive bridges.</summary>
        private static bool IsHubOrRoadReserved(float wx, float wz)
        {
            Vector2 p = new Vector2(wx, wz);
            if (Vector2.Distance(p, ClearingCenter) < ClearingKeepOut)
            {
                return true;
            }

            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.z;
            if (lx > HouseLocalMinX - HouseKeepOutMargin && lx < HouseLocalMaxX + 6f + HouseKeepOutMargin
                && lz > HouseLocalMinZ - HouseKeepOutMargin && lz < HouseLocalMaxZ + HouseKeepOutMargin)
            {
                return true;
            }

            return RoadDistance(p) < RoadKeepOut;
        }

        private const int WorldBiomeCount = 9;

        private static Vector3 TerrainOrigin()
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                return terrain.transform.position;
            }

            return new Vector3(-TerrainSize * 0.5f, -TerrainBaseOffset, -TerrainSize * 0.5f);
        }

        private static bool SampleTerrain(TerrainData data, Vector3 origin, float wx, float wz, out float worldY, out float slopeDeg)
        {
            Vector3 size = data.size;
            float sx = size.x > 1f ? size.x : TerrainSize;
            float sz = size.z > 1f ? size.z : TerrainSize;
            float nx = (wx - origin.x) / sx;
            float nz = (wz - origin.z) / sz;
            worldY = 0f;
            slopeDeg = 0f;
            if (nx < 0f || nx > 1f || nz < 0f || nz > 1f)
            {
                return false;
            }

            worldY = origin.y + data.GetInterpolatedHeight(nx, nz);
            Vector3 normal = data.GetInterpolatedNormal(nx, nz);
            slopeDeg = Mathf.Acos(Mathf.Clamp01(normal.y)) * Mathf.Rad2Deg;
            return true;
        }

        private static float BlendedAffinity(float[] affinity, float[] weights, int primary)
        {
            if (weights == null || weights.Length == 0)
            {
                return affinity[Mathf.Clamp(primary, 0, affinity.Length - 1)];
            }

            float total = 0f;
            float acc = 0f;
            int n = Mathf.Min(weights.Length, affinity.Length);
            for (int i = 0; i < n; i++)
            {
                float w = Mathf.Max(0f, weights[i]);
                total += w;
                acc += w * affinity[i];
            }

            return total > 0.0001f ? acc / total : affinity[Mathf.Clamp(primary, 0, affinity.Length - 1)];
        }

        private static int PickVariant(ResourceNodeType type, BiomeType biome, System.Random random)
        {
            double r = random.NextDouble();
            switch (type)
            {
                case ResourceNodeType.StoneBoulder:
                    if (biome == BiomeType.BurntForest) return 2;
                    if (biome == BiomeType.HillyHardwood || biome == BiomeType.AncientForest || biome == BiomeType.SwampMoor)
                        return r < 0.6 ? 1 : 0;
                    return r < 0.12 ? 1 : 0;
                case ResourceNodeType.FallenDeadLog:
                    if (biome == BiomeType.BurntForest) return 2;
                    if (biome == BiomeType.SwampMoor) return 1;
                    return r < 0.2 ? 1 : 0;
                case ResourceNodeType.UndergrowthBush:
                    if (biome == BiomeType.SwampMoor) return 2;
                    if (biome == BiomeType.HillyHardwood) return r < 0.6 ? 1 : 0;
                    return r < 0.1 ? 1 : 0;
                case ResourceNodeType.SwampPeatMound:
                    return r < 0.25 ? 1 : 0;
                case ResourceNodeType.MushroomMoss:
                    if (biome == BiomeType.SwampMoor) return 2;
                    if (biome == BiomeType.AncientForest) return r < 0.5 ? 1 : 0;
                    return r < 0.3 ? 1 : 0;
                case ResourceNodeType.TimberRiverBridge:
                    return r < 0.45 ? 1 : 0;
                default:
                    if (biome == BiomeType.BurntForest) return 1;
                    if (biome == BiomeType.SwampMoor) return 2;
                    return 0;
            }
        }

        // ---- reserved zones ----

        /// <summary>True inside the Starter Clearing, StarterHouse footprint, ForestRoad corridor or a river crossing approach.</summary>
        public static bool IsReserved(float wx, float wz)
        {
            Vector2 p = new Vector2(wx, wz);
            if (Vector2.Distance(p, ClearingCenter) < ClearingKeepOut)
            {
                return true;
            }

            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.z;
            if (lx > HouseLocalMinX - HouseKeepOutMargin && lx < HouseLocalMaxX + 6f + HouseKeepOutMargin
                && lz > HouseLocalMinZ - HouseKeepOutMargin && lz < HouseLocalMaxZ + HouseKeepOutMargin)
            {
                return true;
            }

            if (RoadDistance(p) < RoadKeepOut)
            {
                return true;
            }

            for (int i = 0; i < Crossings.Length; i++)
            {
                if (Vector2.Distance(p, Crossings[i]) < CrossingKeepOut)
                {
                    return true;
                }
            }

            return false;
        }

        private static float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < ForestRoad.Length - 1; i++)
            {
                Vector2 a = ForestRoad[i];
                Vector2 ab = ForestRoad[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }

            return best;
        }

        private static void ValidateClearance(List<NodeRecord> records, int bridgeDefIndex)
        {
            int bad = 0;
            for (int i = 0; i < records.Count; i++)
            {
                // Bridges are allowed on crossing corridors; everything else must stay clear.
                if (bridgeDefIndex >= 0 && records[i].DefinitionIndex == bridgeDefIndex)
                {
                    continue;
                }

                Vector3 p = records[i].Position;
                if (IsReserved(p.x, p.z))
                {
                    bad++;
                }
            }

            if (bad > 0)
            {
                Debug.LogError($"[Deforest] Node scatter: {bad} nodes landed inside reserved hub/road/crossing zones.");
            }
        }

        // ---- spacing hash ----

        private const float SpacingCell = 6f;

        private static long CellId(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        private static bool CheckSpacing(Dictionary<long, List<Vector2>> grid, float wx, float wz, float minDistance)
        {
            int cx = Mathf.FloorToInt(wx / SpacingCell);
            int cz = Mathf.FloorToInt(wz / SpacingCell);
            float minSqr = minDistance * minDistance;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!grid.TryGetValue(CellId(cx + dx, cz + dz), out List<Vector2> list))
                    {
                        continue;
                    }

                    for (int i = 0; i < list.Count; i++)
                    {
                        float ex = list[i].x - wx;
                        float ez = list[i].y - wz;
                        if (ex * ex + ez * ez < minSqr)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static void RegisterSpacing(Dictionary<long, List<Vector2>> grid, float wx, float wz)
        {
            long id = CellId(Mathf.FloorToInt(wx / SpacingCell), Mathf.FloorToInt(wz / SpacingCell));
            if (!grid.TryGetValue(id, out List<Vector2> list))
            {
                list = new List<Vector2>(4);
                grid[id] = list;
            }

            list.Add(new Vector2(wx, wz));
        }

        // ---- asset helpers ----

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }
    }
}
