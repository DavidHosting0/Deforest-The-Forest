using System.Collections.Generic;
using System.Text;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Deterministic biome-weighted finite scatter of the 9 Tripo tree types x 4 palettes + 4 charred_dead variants.
    /// Prototype index matches ForestZoneStreamer.chopTreePrefabs:
    /// 0..35 = regular (treeIndex * 4 + paletteIndex), 36..39 = charred_dead.
    /// </summary>
    internal static class TreeForestScatter
    {
        public const int TargetFiniteTrees = 61000;
        private const int Seed = 20260804;
        private const int SequoiaLandmarks = 26;
        private const float SpacingCell = 5f;

        public static readonly StringBuilder LastSummary = new StringBuilder();

        public static bool TryScatter(TerrainData data, float terrainSize, Vector2 clearingCenter, float clearingFlatRadius)
        {
            TreeVariantBuilder.EnsureAll(false);
            string[] ids = TreeVariantCatalog.TreeIds;
            string[] palettes = TreeVariantCatalog.Palettes;
            TreePrototype[] prototypes = new TreePrototype[TreeVariantCatalog.TotalPrototypeCount];
            float[] heights = new float[ids.Length];

            for (int t = 0; t < ids.Length; t++)
            {
                for (int p = 0; p < palettes.Length; p++)
                {
                    GameObject prefab = TreeVariantBuilder.LoadVariantPrefab(ids[t], palettes[p]);
                    if (prefab == null)
                    {
                        Debug.LogWarning($"[Deforest] Tripo tree prefab {ids[t]}_{palettes[p]} missing; using the legacy forest.");
                        return false;
                    }

                    prototypes[TreeVariantCatalog.PrototypeIndex(t, p)] = new TreePrototype { prefab = prefab, bendFactor = 0f };
                    if (p == 0)
                    {
                        TreeVariantInfo info = prefab.GetComponent<TreeVariantInfo>();
                        heights[t] = info != null ? info.HeightMeters : 12f;
                    }
                }
            }

            for (int c = 0; c < TreeVariantCatalog.CharredTreeIds.Length; c++)
            {
                string id = TreeVariantCatalog.CharredTreeIds[c];
                GameObject prefab = TreeVariantBuilder.LoadVariantPrefab(id, TreeVariantCatalog.CharredPalette);
                if (prefab == null)
                {
                    Debug.LogWarning($"[Deforest] Tripo charred prefab {id}_{TreeVariantCatalog.CharredPalette} missing; falling back to regular palette.");
                    prefab = TreeVariantBuilder.LoadVariantPrefab(id, palettes[0]);
                }

                if (prefab == null)
                {
                    return false;
                }

                prototypes[TreeVariantCatalog.RegularPrototypeCount + c] = new TreePrototype { prefab = prefab, bendFactor = 0f };
            }

            data.treePrototypes = prototypes;

            System.Random random = new System.Random(Seed);
            List<TreeInstance> instances = new List<TreeInstance>(TargetFiniteTrees);
            Spacing spacing = new Spacing(terrainSize, SpacingCell);
            int[] perType = new int[ids.Length];
            int[] perPalette = new int[palettes.Length + 1];
            int[] perBiome = new int[BiomeWorldTreeUtility.BiomeCount];

            Context ctx = new Context
            {
                Data = data,
                TerrainSize = terrainSize,
                ClearingCenter = clearingCenter,
                ClearingRadius = clearingFlatRadius + 9f,
                Instances = instances,
                Random = random,
                Spacing = spacing,
                Heights = heights,
                PerType = perType,
                PerPalette = perPalette,
                PerBiome = perBiome
            };

            PlaceAncientSequoiaLandmarks(ctx);

            float[] steps = { 10f, 6.2f, 4.4f, 3.5f };
            for (int s = 0; s < steps.Length; s++)
            {
                float step = steps[s];
                int cells = Mathf.FloorToInt(terrainSize / step);
                for (int cz = 0; cz < cells; cz++)
                {
                    for (int cx = 0; cx < cells; cx++)
                    {
                        if (instances.Count >= TargetFiniteTrees)
                        {
                            break;
                        }

                        float wx = -terrainSize * 0.5f + (cx + 0.5f) * step + ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                        float wz = -terrainSize * 0.5f + (cz + 0.5f) * step + ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                        TryAddBiomeWeighted(ctx, wx, wz);
                    }
                }
            }

            int guard = 0;
            while (instances.Count < TargetFiniteTrees && guard < 900000)
            {
                guard++;
                float wx = Mathf.Lerp(-terrainSize * 0.485f, terrainSize * 0.485f, (float)random.NextDouble());
                float wz = Mathf.Lerp(-terrainSize * 0.485f, terrainSize * 0.485f, (float)random.NextDouble());
                TryAddBiomeWeighted(ctx, wx, wz);
            }

            data.SetTreeInstances(instances.ToArray(), true);

            LastSummary.Clear();
            LastSummary.AppendLine($"Tripo biome forest: {instances.Count} finite trees");
            for (int t = 0; t < ids.Length; t++)
            {
                LastSummary.AppendLine($"  {ids[t]}: {perType[t]} ({100f * perType[t] / Mathf.Max(1, instances.Count):0.0}%)");
            }

            for (int p = 0; p < palettes.Length; p++)
            {
                LastSummary.AppendLine($"  palette {palettes[p]}: {perPalette[p]} ({100f * perPalette[p] / Mathf.Max(1, instances.Count):0.0}%)");
            }

            LastSummary.AppendLine($"  palette {TreeVariantCatalog.CharredPalette}: {perPalette[palettes.Length]} ({100f * perPalette[palettes.Length] / Mathf.Max(1, instances.Count):0.0}%)");
            for (int b = 0; b < perBiome.Length; b++)
            {
                LastSummary.AppendLine($"  biome {(BiomeType)b}: {perBiome[b]}");
            }

            Debug.Log("[Deforest] " + LastSummary);
            return true;
        }

        private sealed class Context
        {
            public TerrainData Data;
            public float TerrainSize;
            public Vector2 ClearingCenter;
            public float ClearingRadius;
            public List<TreeInstance> Instances;
            public System.Random Random;
            public Spacing Spacing;
            public float[] Heights;
            public int[] PerType;
            public int[] PerPalette;
            public int[] PerBiome;
        }

        private static bool IsExcluded(Context ctx, float wx, float wz)
        {
            if (Vector2.Distance(new Vector2(wx, wz), ctx.ClearingCenter) < ctx.ClearingRadius)
            {
                return true;
            }

            if (WorldBiomeMap.InStarterHouseArea(wx, wz, 6f))
            {
                return true;
            }

            if (Vector2.Distance(new Vector2(wx, wz), new Vector2(JungleEnvironmentBuilder.ShopSellWagonXz.x, JungleEnvironmentBuilder.ShopSellWagonXz.z)) < 8f
                || Vector2.Distance(new Vector2(wx, wz), new Vector2(JungleEnvironmentBuilder.ShopIndustryXz.x, JungleEnvironmentBuilder.ShopIndustryXz.z)) < 8f
                || Vector2.Distance(new Vector2(wx, wz), new Vector2(JungleEnvironmentBuilder.ShopGarageXz.x, JungleEnvironmentBuilder.ShopGarageXz.z)) < 8f
                || Vector2.Distance(new Vector2(wx, wz), new Vector2(JungleEnvironmentBuilder.ShopSellBoothXz.x, JungleEnvironmentBuilder.ShopSellBoothXz.z)) < 8f)
            {
                return true;
            }

            if (WorldBiomeMap.ForestRoadDistance(wx, wz) < 5.5f)
            {
                return true;
            }

            if (WorldBiomeMap.TrySampleWaterSurface(wx, wz, out _) || WorldBiomeMap.SampleRiverSignedDist(wx, wz) < 3.5f)
            {
                return true;
            }

            if (WorldBiomeMap.DistanceToNearestCrossing(wx, wz, out _) < 22f)
            {
                return true;
            }

            if (WorldBiomeMap.SamplePlateauBlend(wx, wz) > 0.55f || WorldBiomeMap.SampleRampMask(wx, wz) > 0.2f)
            {
                return true;
            }

            return false;
        }

        private static void PlaceAncientSequoiaLandmarks(Context ctx)
        {
            List<Vector2> placed = new List<Vector2>();
            int guard = 0;
            while (placed.Count < SequoiaLandmarks && guard < 12000)
            {
                guard++;
                float wx = Mathf.Lerp(-ctx.TerrainSize * 0.44f, ctx.TerrainSize * 0.44f, (float)ctx.Random.NextDouble());
                float wz = Mathf.Lerp(-ctx.TerrainSize * 0.44f, ctx.TerrainSize * 0.44f, (float)ctx.Random.NextDouble());
                Vector2 pos = new Vector2(wx, wz);
                if (Vector2.Distance(pos, ctx.ClearingCenter) < 110f)
                {
                    continue;
                }

                if (WorldBiomeMap.SamplePrimaryBiome(wx, wz) != BiomeType.AncientForest)
                {
                    continue;
                }

                bool far = true;
                for (int i = 0; i < placed.Count && far; i++)
                {
                    far = Vector2.Distance(placed[i], pos) > 75f;
                }

                if (far)
                {
                    BiomeTreeChoice choice = new BiomeTreeChoice
                    {
                        Group = BiomeTreeGroup.AncientSequoia,
                        TreeId = "sequoia_tall",
                        Palette = "deep_dark_green",
                        Weight = 1f
                    };
                    if (TryAddChoice(ctx, choice, BiomeType.AncientForest, wx, wz, 13f, maxSlope: 28f))
                    {
                        placed.Add(pos);
                    }
                }
            }
        }

        private static bool TryAddBiomeWeighted(Context ctx, float wx, float wz)
        {
            if (ctx.Instances.Count >= TargetFiniteTrees)
            {
                return false;
            }

            float density = BiomeWorldTreeUtility.SampleDensityAt(wx, wz);
            if (density <= 0.02f)
            {
                return false;
            }

            float acceptProb = Mathf.Clamp01(density / 1.1f);
            if ((float)ctx.Random.NextDouble() > acceptProb)
            {
                return false;
            }

            BiomeType primary = WorldBiomeMap.SamplePrimaryBiome(wx, wz);
            BiomeTreeChoice choice = BiomeWorldTreeUtility.PickChoiceAt(
                wx,
                wz,
                (float)ctx.Random.NextDouble(),
                (float)ctx.Random.NextDouble());

            return TryAddChoice(ctx, choice, primary, wx, wz);
        }

        private static bool TryAddChoice(
            Context ctx,
            BiomeTreeChoice choice,
            BiomeType biome,
            float wx,
            float wz,
            float gapOverride = 0f,
            float maxSlope = 40f)
        {
            if (ctx.Instances.Count >= TargetFiniteTrees || IsExcluded(ctx, wx, wz))
            {
                return false;
            }

            float u = (wx + ctx.TerrainSize * 0.5f) / ctx.TerrainSize;
            float v = (wz + ctx.TerrainSize * 0.5f) / ctx.TerrainSize;
            if (u <= 0.012f || u >= 0.988f || v <= 0.012f || v >= 0.988f)
            {
                return false;
            }

            if (ctx.Data.GetSteepness(u, v) > maxSlope)
            {
                return false;
            }

            int proto = TreeVariantCatalog.PrototypeIndexFor(choice.TreeId, choice.Palette);
            if (proto < 0)
            {
                return false;
            }

            int treeIdx = TreeVariantCatalog.TreeIndexFromPrototype(proto);
            float baseGap = gapOverride > 0f
                ? gapOverride
                : Mathf.Clamp(ctx.Heights[treeIdx] * 0.34f, 3.0f, 4.8f);
            if (biome == BiomeType.SwampMoor || biome == BiomeType.StonyRocky)
            {
                baseGap = Mathf.Max(baseGap, 4.6f);
            }

            if (!ctx.Spacing.Fits(wx, wz, baseGap))
            {
                return false;
            }

            float scale = BiomeWorldTreeUtility.RollScale(choice, (float)ctx.Random.NextDouble());
            ctx.Instances.Add(new TreeInstance
            {
                position = new Vector3(u, 0f, v),
                prototypeIndex = proto,
                widthScale = scale,
                heightScale = scale,
                rotation = (float)ctx.Random.NextDouble() * Mathf.PI * 2f,
                color = Color.white,
                lightmapColor = Color.white
            });

            ctx.Spacing.Add(wx, wz, baseGap);
            ctx.PerType[treeIdx]++;
            if (TreeVariantCatalog.IsCharredPrototype(proto))
            {
                ctx.PerPalette[TreeVariantCatalog.Palettes.Length]++;
            }
            else
            {
                ctx.PerPalette[proto % TreeVariantCatalog.Palettes.Length]++;
            }

            int bIdx = Mathf.Clamp((int)biome, 0, ctx.PerBiome.Length - 1);
            ctx.PerBiome[bIdx]++;
            return true;
        }

        private sealed class Spacing
        {
            private readonly float _size;
            private readonly float _cell;
            private readonly int _width;
            private readonly List<int>[] _cells;
            private readonly List<Vector2> _points = new List<Vector2>();
            private readonly List<float> _gaps = new List<float>();

            public Spacing(float terrainSize, float cell)
            {
                _size = terrainSize;
                _cell = cell;
                _width = Mathf.CeilToInt(terrainSize / cell) + 2;
                _cells = new List<int>[_width * _width];
            }

            public bool Fits(float x, float z, float gap)
            {
                int cx = Cell(x);
                int cz = Cell(z);
                for (int oz = -3; oz <= 3; oz++)
                {
                    for (int ox = -3; ox <= 3; ox++)
                    {
                        int ix = cx + ox;
                        int iz = cz + oz;
                        if (ix < 0 || iz < 0 || ix >= _width || iz >= _width)
                        {
                            continue;
                        }

                        List<int> bucket = _cells[iz * _width + ix];
                        if (bucket == null)
                        {
                            continue;
                        }

                        for (int i = 0; i < bucket.Count; i++)
                        {
                            int id = bucket[i];
                            float need = Mathf.Max(gap, _gaps[id]) > 12f
                                ? Mathf.Max(gap, _gaps[id]) * 0.8f
                                : Mathf.Max(2.6f, Mathf.Min(gap, _gaps[id]));
                            if ((new Vector2(x, z) - _points[id]).sqrMagnitude < need * need)
                            {
                                return false;
                            }
                        }
                    }
                }

                return true;
            }

            public void Add(float x, float z, float gap)
            {
                int id = _points.Count;
                _points.Add(new Vector2(x, z));
                _gaps.Add(gap);
                int index = Cell(z) * _width + Cell(x);
                if (_cells[index] == null)
                {
                    _cells[index] = new List<int>(4);
                }

                _cells[index].Add(id);
            }

            private int Cell(float value)
            {
                return Mathf.Clamp(Mathf.FloorToInt((value + _size * 0.5f) / _cell), 0, _width - 1);
            }
        }
    }
}
