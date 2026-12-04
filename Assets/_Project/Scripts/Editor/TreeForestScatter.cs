using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Deterministic weighted scatter of the 9 Tripo tree types x 4 palettes over the jungle terrain.
    /// Prototype index = treeIndex * 4 + paletteIndex, which ForestZoneStreamer.chopTreePrefabs mirrors.
    /// </summary>
    internal static class TreeForestScatter
    {
        private const int MaxTrees = 100000;
        private const int Seed = 20260804;
        private const int SequoiaLandmarks = 26;
        private const float SpacingCell = 5f;

        // Palette share when a tree does not follow its regional palette.
        private static readonly float[] PaletteMix = { 0.40f, 0.15f, 0.15f, 0.30f };

        public static readonly StringBuilder LastSummary = new StringBuilder();

        public static bool TryScatter(TerrainData data, float terrainSize, Vector2 clearingCenter, float clearingFlatRadius)
        {
            TreeVariantBuilder.EnsureAll(false);
            string[] ids = TreeVariantCatalog.TreeIds;
            string[] palettes = TreeVariantCatalog.Palettes;
            TreePrototype[] prototypes = new TreePrototype[ids.Length * palettes.Length];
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
                        heights[t] = prefab.GetComponent<DeforestTheForest.TreesAndLogs.TreeVariantInfo>().HeightMeters;
                    }
                }
            }

            data.treePrototypes = prototypes;

            System.Random random = new System.Random(Seed);
            List<TreeInstance> instances = new List<TreeInstance>(MaxTrees);
            Spacing spacing = new Spacing(terrainSize, SpacingCell);
            int[] perType = new int[ids.Length];
            int[] perPalette = new int[palettes.Length];

            float totalWeight = 0f;
            for (int t = 0; t < ids.Length; t++)
            {
                totalWeight += TreeVariantCatalog.Weights[t];
            }

            Context ctx = new Context
            {
                Data = data,
                TerrainSize = terrainSize,
                ClearingCenter = clearingCenter,
                ClearingRadius = clearingFlatRadius + 6f,
                Instances = instances,
                Random = random,
                Spacing = spacing,
                Heights = heights,
                PerType = perType,
                PerPalette = perPalette
            };

            PlaceSequoiaLandmarks(ctx);

            float[] steps = { 11f, 7f, 5.2f };
            for (int s = 0; s < steps.Length; s++)
            {
                float step = steps[s];
                int cells = Mathf.FloorToInt(terrainSize / step);
                for (int cz = 0; cz < cells; cz++)
                {
                    for (int cx = 0; cx < cells; cx++)
                    {
                        if (instances.Count >= MaxTrees)
                        {
                            break;
                        }

                        float wx = -terrainSize * 0.5f + (cx + 0.5f) * step + ((float)random.NextDouble() - 0.5f) * step * 0.55f;
                        float wz = -terrainSize * 0.5f + (cz + 0.5f) * step + ((float)random.NextDouble() - 0.5f) * step * 0.55f;
                        TryAdd(ctx, PickType(random, totalWeight), wx, wz);
                    }
                }
            }

            int guard = 0;
            while (instances.Count < MaxTrees && guard < 420000)
            {
                guard++;
                float wx = Mathf.Lerp(-terrainSize * 0.48f, terrainSize * 0.48f, (float)random.NextDouble());
                float wz = Mathf.Lerp(-terrainSize * 0.48f, terrainSize * 0.48f, (float)random.NextDouble());
                TryAdd(ctx, PickType(random, totalWeight), wx, wz);
            }

            data.SetTreeInstances(instances.ToArray(), true);

            LastSummary.Clear();
            LastSummary.AppendLine($"Tripo forest: {instances.Count} trees");
            for (int t = 0; t < ids.Length; t++)
            {
                LastSummary.AppendLine($"  {ids[t]}: {perType[t]} ({100f * perType[t] / Mathf.Max(1, instances.Count):0.0}%)");
            }

            for (int p = 0; p < palettes.Length; p++)
            {
                LastSummary.AppendLine($"  palette {palettes[p]}: {perPalette[p]} ({100f * perPalette[p] / Mathf.Max(1, instances.Count):0.0}%)");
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
        }

        private static int PickType(System.Random random, float totalWeight)
        {
            float target = (float)random.NextDouble() * totalWeight;
            float acc = 0f;
            int last = 0;
            for (int t = 0; t < TreeVariantCatalog.Weights.Length; t++)
            {
                if (TreeVariantCatalog.Weights[t] <= 0f)
                {
                    continue;
                }

                last = t;
                acc += TreeVariantCatalog.Weights[t];
                if (target <= acc)
                {
                    return t;
                }
            }

            return last;
        }

        private static int PickPalette(Context ctx, System.Random random, float wx, float wz)
        {
            if (random.NextDouble() < 0.30)
            {
                float roll = (float)random.NextDouble();
                float acc = 0f;
                for (int p = 0; p < PaletteMix.Length; p++)
                {
                    acc += PaletteMix[p];
                    if (roll <= acc)
                    {
                        return p;
                    }
                }

                return 0;
            }

            // Large regional patches: dark evergreen lowlands, summer green belts, autumn pockets.
            float n = Noise(wx, wz, 1f / 85f, 2, 31f);
            if (n < 0.43f) return 3;
            if (n < 0.545f) return 0;
            if (n < 0.62f) return 1;
            return 2;
        }

        private static void PlaceSequoiaLandmarks(Context ctx)
        {
            List<Vector2> placed = new List<Vector2>();
            int guard = 0;
            while (placed.Count < SequoiaLandmarks && guard < 6000)
            {
                guard++;
                float wx = Mathf.Lerp(-ctx.TerrainSize * 0.42f, ctx.TerrainSize * 0.42f, (float)ctx.Random.NextDouble());
                float wz = Mathf.Lerp(-ctx.TerrainSize * 0.42f, ctx.TerrainSize * 0.42f, (float)ctx.Random.NextDouble());
                Vector2 pos = new Vector2(wx, wz);
                if (Vector2.Distance(pos, ctx.ClearingCenter) < 110f)
                {
                    continue;
                }

                bool far = true;
                for (int i = 0; i < placed.Count && far; i++)
                {
                    far = Vector2.Distance(placed[i], pos) > 85f;
                }

                if (far && TryAdd(ctx, TreeVariantCatalog.SequoiaIndex, wx, wz, 13f, maxSlope: 28f))
                {
                    placed.Add(pos);
                }
            }
        }

        private static bool TryAdd(Context ctx, int type, float wx, float wz, float gapOverride = 0f, float maxSlope = 42f)
        {
            if (ctx.Instances.Count >= MaxTrees)
            {
                return false;
            }

            if (Vector2.Distance(new Vector2(wx, wz), ctx.ClearingCenter) < ctx.ClearingRadius)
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

            float gap = gapOverride > 0f ? gapOverride : Mathf.Clamp(ctx.Heights[type] * 0.55f, 4.5f, 7f);
            if (!ctx.Spacing.Fits(wx, wz, gap))
            {
                return false;
            }

            int palette = PickPalette(ctx, ctx.Random, wx, wz);
            float scale = Mathf.Lerp(0.85f, 1.2f, (float)ctx.Random.NextDouble());
            ctx.Instances.Add(new TreeInstance
            {
                position = new Vector3(u, 0f, v),
                prototypeIndex = TreeVariantCatalog.PrototypeIndex(type, palette),
                widthScale = scale,
                heightScale = scale,
                rotation = (float)ctx.Random.NextDouble() * Mathf.PI * 2f,
                color = Color.white,
                lightmapColor = Color.white
            });
            ctx.Spacing.Add(wx, wz, gap);
            ctx.PerType[type]++;
            ctx.PerPalette[palette]++;
            return true;
        }

        private static float Noise(float x, float z, float frequency, int octaves, float seed)
        {
            float sum = 0f;
            float amplitude = 1f;
            float norm = 0f;
            float f = frequency;
            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x * f + seed + 500f, z * f + seed + 500f) * amplitude;
                norm += amplitude;
                amplitude *= 0.5f;
                f *= 2f;
            }

            return sum / norm;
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
                            float need = Mathf.Max(gap, _gaps[id]) > 12f ? Mathf.Max(gap, _gaps[id]) * 0.8f : Mathf.Max(3.2f, Mathf.Min(gap, _gaps[id]));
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
