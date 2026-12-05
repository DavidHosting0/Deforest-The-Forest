using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.World
{
    public enum BiomeType
    {
        StarterClearing = 0,
        SoftwoodLowlands = 1,
        HillyHardwood = 2,
        SwampMoor = 3,
        StonyRocky = 4,
        AncientForest = 5,
        BurntForest = 6,
        ElevatedPlateau = 7,
        RiverChannel = 8
    }

    /// <summary>Tunables that feed the deterministic map. Defaults match <c>world-map-design.md</c>.</summary>
    [Serializable]
    public class WorldBiomeParams
    {
        [Header("Biome borders")]
        public float warpAmplitude = 28f;
        public float biomeBlendMeters = 26f;

        [Header("Rivers")]
        public float timberWaterDepth = 3.0f;
        public float moorWaterDepth = 1.7f;
        public float ashWaterDepth = 1.1f;
        public float bankRise = 1.3f;
        public float valleyWallSlope = 0.35f;
        public int riverSubdivisions = 14;

        [Header("Crossings")]
        public float fordWaterDepth = 0.3f;
        public float footCrossingWaterDepth = 1.05f;
        public float crossingDeckAboveWater = 0.6f;
        public float crossingFlatRadius = 13f;
        public float crossingBlendRadius = 30f;

        [Header("Cascade (W2)")]
        public float upperShelfWaterY = 12f;
        public float cascadeHalfLength = 24f;

        [Header("Plateaus")]
        public float plateauRimBlend = 22f;
        public float plateauRimWobble = 8f;
        public float rampAngleDegrees = 10f;
        public float rampWidth = 12f;
        public float rampSideBlend = 10f;
        public float plateauRelief = 10f;
        public float plateauMoatRadius = 110f;

        [Header("Swamp pools")]
        public int swampPoolCount = 24;
        public float swampPoolDepth = 1.2f;

        [Header("Perimeter rim")]
        public float rimHeight = 6f;
    }

    public struct BiomeSample
    {
        public BiomeType Primary;
        public float[] Weights;
        public float RiverSignedDist;
        public float PlateauBlend;
        public float RoadDist;
    }

    public sealed class RiverInfo
    {
        public string Id;
        public string Name;
        public Vector2[] Points;
        public float[] HalfWidth;
        public float[] Arc;
        public float[] SurfaceY;
        public float[] BedY;
        public float[] FlowSpeed;
        public float[] LagoonBump;
        public float Length;
        public int[] ControlIndex;
        public float WaterDepth;
        public int Index;

        public int Count => Points.Length;
    }

    public sealed class CrossingInfo
    {
        public string Id;
        public string Name;
        public Vector2 Position;
        public int RiverIndex;
        public Vector2 Tangent;
        public float RiverHalfWidth;
        public bool IsFord;
        public float WaterDepth;
        public float BedY;
        public float SurfaceY;
        public float DeckY;
        public float DeckWidth = 5.2f;
        public float SpanLength = 12f;
        public int SpanCount;
        /// <summary>Unity yaw (degrees) of the deck forward axis, i.e. perpendicular to the river flow.</summary>
        public float Yaw;
    }

    public sealed class WaterSpotInfo
    {
        public string Id;
        public string Name;
        public Vector2 Position;
        public float Radius;
        public int RiverIndex;
        public float SurfaceY;
        public float HeadDrop;
        public Vector2 FlowDirection;
    }

    public sealed class PlateauInfo
    {
        public string Id;
        public string Name;
        public Vector2 Center;
        public float Radius;
        public float TopY;
        public float Relief;
        public Vector2 RampStart;
        public Vector2 RampDir;
        public float RampLength;
        public float RampFootY;
        public float RampSlopeDegrees;
        public string RampTargetCrossingId;
    }

    public sealed class SwampPoolInfo
    {
        public Vector2 Center;
        public float Radius;
    }

    /// <summary>
    /// Single deterministic source of truth for terrain height, biomes, rivers, plateaus, crossings and water spots.
    /// Pure C# on top of Vector2/Mathf, identical at editor bake time and runtime. Own gradient noise (no
    /// Mathf.PerlinNoise) so results never change between Unity versions or platforms.
    /// </summary>
    public static class WorldBiomeMap
    {
        /// <summary>Playable open-world extent from Blender export (was 1400 m valley slice).</summary>
        public const float TerrainSize = 6144f;
        public const float HalfSize = 3072f;
        public const float TerrainHeight = 320f;
        public const float BaseOffset = 40f;
        public const int HeightmapResolution = 2049;
        public const int AlphamapResolution = 1024;
        public const float WaterY = -4.5f;

        public const float ClearingFlatRadius = 28f;
        public const float ClearingBlendRadius = 78f;
        public static readonly Vector2 ClearingCenter = new Vector2(3f, -6f);

        public static readonly Vector2 StarterHouseXz = new Vector2(-6f, 4f);
        public const float StarterHouseFloorPad = 1.0f;
        private const float HouseLocalMinX = -12.4f;
        private const float HouseLocalMaxX = 7.4f;
        private const float HouseLocalMinZ = -10f;
        private const float HouseLocalMaxZ = 10.5f;

        /// <summary>Existing ForestRoad spline, extended straight south to Crossing C1.</summary>
        public static readonly Vector2[] ForestRoad =
        {
            new Vector2(-4.5f, -3f), new Vector2(-8f, -12f), new Vector2(-16f, -26f), new Vector2(-28f, -44f),
            new Vector2(-44f, -66f), new Vector2(-70f, -100f), new Vector2(-100f, -140f), new Vector2(-100f, -188f)
        };

        private const int BoxCount = 5;
        private const int BiomeCount = 9;

        private static readonly Vector2[] BoxMin =
        {
            new Vector2(-240f, -185f), new Vector2(-165f, 175f), new Vector2(-630f, 120f),
            new Vector2(165f, -375f), new Vector2(-630f, -630f)
        };

        private static readonly Vector2[] BoxMax =
        {
            new Vector2(145f, 175f), new Vector2(590f, 625f), new Vector2(-175f, 625f),
            new Vector2(625f, 115f), new Vector2(185f, -200f)
        };

        private static readonly BiomeType[] BoxBiome =
        {
            BiomeType.SoftwoodLowlands, BiomeType.HillyHardwood, BiomeType.SwampMoor,
            BiomeType.StonyRocky, BiomeType.AncientForest
        };

        private static readonly Vector2[] BurntCenter = { new Vector2(420f, 140f), new Vector2(310f, -455f) };
        private static readonly float[] BurntRadius = { 115f, 135f };

        private static readonly object InitLock = new object();
        private static bool _built;
        private static WorldBiomeParams _params = new WorldBiomeParams();
        private static RiverInfo[] _rivers;
        private static CrossingInfo[] _crossings;
        private static WaterSpotInfo[] _spots;
        private static PlateauInfo[] _plateaus;
        private static SwampPoolInfo[] _pools;

        [ThreadStatic] private static float[] _scratchWeights;

        public static WorldBiomeParams Params => _params;

        public static void Configure(WorldBiomeParams parameters)
        {
            lock (InitLock)
            {
                _params = parameters ?? new WorldBiomeParams();
                _built = false;
            }
        }

        public static IReadOnlyList<RiverInfo> Rivers { get { EnsureBuilt(); return _rivers; } }
        public static IReadOnlyList<CrossingInfo> Crossings { get { EnsureBuilt(); return _crossings; } }
        public static IReadOnlyList<WaterSpotInfo> WaterSpots { get { EnsureBuilt(); return _spots; } }
        public static IReadOnlyList<PlateauInfo> Plateaus { get { EnsureBuilt(); return _plateaus; } }
        public static IReadOnlyList<SwampPoolInfo> SwampPools { get { EnsureBuilt(); return _pools; } }

        public static CrossingInfo FindCrossing(string id)
        {
            EnsureBuilt();
            return FindCrossingRaw(id);
        }

        private static CrossingInfo FindCrossingRaw(string id)
        {
            for (int i = 0; i < _crossings.Length; i++)
            {
                if (string.Equals(_crossings[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return _crossings[i];
                }
            }

            return null;
        }

        public static string BiomeDisplayName(BiomeType biome)
        {
            switch (biome)
            {
                case BiomeType.StarterClearing: return "Starter Clearing";
                case BiomeType.SoftwoodLowlands: return "Softwood Lowlands";
                case BiomeType.HillyHardwood: return "Hilly Hardwood";
                case BiomeType.SwampMoor: return "Swamp & Moor";
                case BiomeType.StonyRocky: return "Stony Barrens";
                case BiomeType.AncientForest: return "Ancient Forest";
                case BiomeType.BurntForest: return "Burnt Forest";
                case BiomeType.ElevatedPlateau: return "Elevated Plateau";
                default: return "River Channel";
            }
        }

        public static string BiomeDisplayNameDe(BiomeType biome)
        {
            switch (biome)
            {
                case BiomeType.StarterClearing: return "Startlichtung";
                case BiomeType.SoftwoodLowlands: return "Nadelwald-Tiefland";
                case BiomeType.HillyHardwood: return "Huegelland";
                case BiomeType.SwampMoor: return "Sumpf / Moor";
                case BiomeType.StonyRocky: return "Felsgebiet";
                case BiomeType.AncientForest: return "Urwald";
                case BiomeType.BurntForest: return "Verbrannter Wald";
                case BiomeType.ElevatedPlateau: return "Hochebene";
                default: return "Flusslauf";
            }
        }

        // ------------------------------------------------------------------ public sampling API

        public static float SampleNormalizedHeight(float wx, float wz)
        {
            return Mathf.Clamp01((SampleHeightMeters(wx, wz) + BaseOffset) / TerrainHeight);
        }

        public static float SampleHeightMeters(float wx, float wz)
        {
            EnsureBuilt();
            float h = NaturalHeight(wx, wz);
            h = ApplyWater(h, wx, wz);
            h = ApplyPlateaus(h, wx, wz);
            h += RimMeters(wx, wz);
            return h;
        }

        /// <summary>Slope in degrees from central differences of the analytic height (step in metres).</summary>
        public static float SampleSlopeDegrees(float wx, float wz, float step = 2.5f)
        {
            float dx = (SampleHeightMeters(wx + step, wz) - SampleHeightMeters(wx - step, wz)) / (2f * step);
            float dz = (SampleHeightMeters(wx, wz + step) - SampleHeightMeters(wx, wz - step)) / (2f * step);
            return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
        }

        public static BiomeSample SampleBiome(float wx, float wz)
        {
            float[] weights = new float[BiomeCount];
            BiomeSample sample = default(BiomeSample);
            sample.Weights = weights;
            SampleBiomeNonAlloc(wx, wz, ref sample);
            return sample;
        }

        /// <summary>Fills <paramref name="sample"/>; allocates its Weights array only if missing or too short.</summary>
        public static void SampleBiomeNonAlloc(float wx, float wz, ref BiomeSample sample)
        {
            EnsureBuilt();
            if (sample.Weights == null || sample.Weights.Length < BiomeCount)
            {
                sample.Weights = new float[BiomeCount];
            }

            float[] w = sample.Weights;
            RiverHit river = NearestRiver(wx, wz);
            float signed = river.SignedDist;
            float plateau = PlateauBlendAt(wx, wz);

            float[] boxes = ScratchWeights;
            BoxWeights(wx, wz, boxes);

            float oRiver = 1f - SS(-1f, 6f, signed);
            float oPlateau = plateau;
            float dClear = Distance(wx, wz, ClearingCenter.x, ClearingCenter.y);
            float oClear = 1f - SS(48f, 82f, dClear);
            float oBurnt = BurntMembership(wx, wz);

            float rem = 1f - oRiver;
            float wPlateau = oPlateau * rem;
            rem *= 1f - oPlateau;
            float wClear = oClear * rem;
            rem *= 1f - oClear;
            float wBurnt = oBurnt * rem;
            rem *= 1f - oBurnt;

            for (int i = 0; i < BiomeCount; i++)
            {
                w[i] = 0f;
            }

            w[(int)BiomeType.RiverChannel] = oRiver;
            w[(int)BiomeType.ElevatedPlateau] = wPlateau;
            w[(int)BiomeType.StarterClearing] = wClear;
            w[(int)BiomeType.BurntForest] = wBurnt;
            for (int i = 0; i < BoxCount; i++)
            {
                w[(int)BoxBiome[i]] += boxes[i] * rem;
            }

            int best = 0;
            for (int i = 1; i < BiomeCount; i++)
            {
                if (w[i] > w[best])
                {
                    best = i;
                }
            }

            BiomeType primary = (BiomeType)best;
            if (signed < 1f)
            {
                primary = BiomeType.RiverChannel;
            }
            else if (plateau >= 0.5f)
            {
                primary = BiomeType.ElevatedPlateau;
            }

            sample.Primary = primary;
            sample.RiverSignedDist = signed;
            sample.PlateauBlend = plateau;
            sample.RoadDist = ForestRoadDistance(wx, wz);
        }

        /// <summary>Allocation-free primary biome lookup (thread-static scratch).</summary>
        public static BiomeType SamplePrimaryBiome(float wx, float wz)
        {
            BiomeSample s = default(BiomeSample);
            s.Weights = ScratchOutWeights;
            SampleBiomeNonAlloc(wx, wz, ref s);
            return s.Primary;
        }

        public static float SamplePlateauBlend(float wx, float wz)
        {
            EnsureBuilt();
            return PlateauBlendAt(wx, wz);
        }

        /// <summary>Index of the plateau whose flat top contains the point (blend &gt;= 0.5), or -1.</summary>
        public static int SamplePlateauIndex(float wx, float wz)
        {
            EnsureBuilt();
            int best = -1;
            float bestBlend = 0.5f;
            for (int i = 0; i < _plateaus.Length; i++)
            {
                float b = PlateauBlendFor(_plateaus[i], i, wx, wz);
                if (b >= bestBlend)
                {
                    bestBlend = b;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>Signed distance (metres) to the nearest water edge: negative inside the water body.</summary>
        public static float SampleRiverSignedDist(float wx, float wz)
        {
            EnsureBuilt();
            return NearestRiver(wx, wz).SignedDist;
        }

        /// <summary>Signed distance to the water edge of one river only (negative inside).</summary>
        public static float SampleRiverSignedDist(int riverIndex, float wx, float wz)
        {
            EnsureBuilt();
            return HitForRiver(_rivers[riverIndex], wx, wz).SignedDist;
        }

        /// <summary>0..1 weight of the drivable plateau ramps (corridor plus side blend), used to paint packed earth.</summary>
        public static float SampleRampMask(float wx, float wz)
        {
            EnsureBuilt();
            WorldBiomeParams p = _params;
            float best = 0f;
            for (int i = 0; i < _plateaus.Length; i++)
            {
                PlateauInfo pl = _plateaus[i];
                float rx = wx - pl.RampStart.x;
                float rz = wz - pl.RampStart.y;
                float s = rx * pl.RampDir.x + rz * pl.RampDir.y;
                float lat = Mathf.Abs(-rx * pl.RampDir.y + rz * pl.RampDir.x);
                if (s < -2f || s > pl.RampLength + 4f)
                {
                    continue;
                }

                best = Mathf.Max(best, 1f - SS(p.rampWidth * 0.5f, p.rampWidth * 0.5f + 2.5f, lat));
            }

            return best;
        }

        /// <summary>True when the point lies inside a river, lagoon or swamp pool; returns the flat water surface.</summary>
        public static bool TrySampleWaterSurface(float wx, float wz, out float surfaceY)
        {
            EnsureBuilt();
            RiverHit hit = NearestRiver(wx, wz);
            if (hit.SignedDist <= 0f)
            {
                surfaceY = hit.Surface;
                return true;
            }

            for (int i = 0; i < _pools.Length; i++)
            {
                float dx = wx - _pools[i].Center.x;
                float dz = wz - _pools[i].Center.y;
                if (dx * dx + dz * dz <= _pools[i].Radius * _pools[i].Radius)
                {
                    surfaceY = WaterY;
                    return true;
                }
            }

            surfaceY = WaterY;
            return false;
        }

        /// <summary>Analytic water depth in metres (0 on dry land).</summary>
        public static float SampleWaterDepth(float wx, float wz)
        {
            if (!TrySampleWaterSurface(wx, wz, out float surface))
            {
                return 0f;
            }

            return Mathf.Max(0f, surface - SampleHeightMeters(wx, wz));
        }

        public static float ForestRoadDistance(float wx, float wz)
        {
            float best = float.MaxValue;
            for (int i = 0; i < ForestRoad.Length - 1; i++)
            {
                Vector2 a = ForestRoad[i];
                Vector2 b = ForestRoad[i + 1];
                float abx = b.x - a.x;
                float abz = b.y - a.y;
                float t = Mathf.Clamp01(((wx - a.x) * abx + (wz - a.y) * abz) / (abx * abx + abz * abz));
                best = Mathf.Min(best, Distance(wx, wz, a.x + abx * t, a.y + abz * t));
            }

            return best;
        }

        /// <summary>1 inside the raised house pad, feathering to 0 outside (copied verbatim from JungleEnvironmentBuilder).</summary>
        public static float StarterHousePadWeight(float wx, float wz)
        {
            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.y;
            float dxWest = Mathf.Max(HouseLocalMinX - lx, 0f);
            float dxEast = Mathf.Max(lx - HouseLocalMaxX, 0f);
            float dz = Mathf.Max(Mathf.Max(HouseLocalMinZ - lz, 0f), Mathf.Max(lz - HouseLocalMaxZ, 0f));
            float tx = dxWest / 12f + dxEast / 5f;
            float tz = dz / 12f;
            float t = Mathf.Sqrt(tx * tx + tz * tz);
            return 1f - Smooth01(Mathf.Clamp01(t));
        }

        public static bool InStarterHouseArea(float wx, float wz, float margin)
        {
            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.y;
            return lx > HouseLocalMinX - margin && lx < HouseLocalMaxX + 6f + margin
                && lz > HouseLocalMinZ - margin && lz < HouseLocalMaxZ + margin;
        }

        /// <summary>Distance to the closest crossing corridor centre (metres), and the crossing index (or -1).</summary>
        public static float DistanceToNearestCrossing(float wx, float wz, out int crossingIndex)
        {
            EnsureBuilt();
            float best = float.MaxValue;
            crossingIndex = -1;
            for (int i = 0; i < _crossings.Length; i++)
            {
                float d = Distance(wx, wz, _crossings[i].Position.x, _crossings[i].Position.y);
                if (d < best)
                {
                    best = d;
                    crossingIndex = i;
                }
            }

            return best;
        }

        /// <summary>Dry, flat-enough ground suitable for props/machines (not water, not channel bank).</summary>
        public static bool IsDryBuildable(float wx, float wz, float maxSlopeDegrees = 14f)
        {
            if (TrySampleWaterSurface(wx, wz, out _))
            {
                return false;
            }

            if (NearestRiver(wx, wz).SignedDist < 3f)
            {
                return false;
            }

            return SampleHeightMeters(wx, wz) > WaterY + 0.9f && SampleSlopeDegrees(wx, wz) <= maxSlopeDegrees;
        }

        // ------------------------------------------------------------------ construction

        private static float[] ScratchWeights
        {
            get
            {
                if (_scratchWeights == null)
                {
                    _scratchWeights = new float[BoxCount];
                }

                return _scratchWeights;
            }
        }

        [ThreadStatic] private static float[] _scratchOut;

        private static float[] ScratchOutWeights
        {
            get
            {
                if (_scratchOut == null)
                {
                    _scratchOut = new float[BiomeCount];
                }

                return _scratchOut;
            }
        }

        private static void EnsureBuilt()
        {
            if (_built)
            {
                return;
            }

            lock (InitLock)
            {
                if (_built)
                {
                    return;
                }

                BuildRivers();
                BuildCrossingsAndSpots();
                BuildPlateaus();
                BuildPools();
                _built = true;
            }
        }

        private struct RiverSpec
        {
            public string Id;
            public string Name;
            public float[] X;
            public float[] Z;
            public float[] HalfWidth;
            public float Depth;
        }

        private static void BuildRivers()
        {
            WorldBiomeParams p = _params;
            RiverSpec[] specs =
            {
                new RiverSpec
                {
                    Id = "Timber", Name = "Timber River", Depth = p.timberWaterDepth,
                    X = new[] { 650f, 510f, 385f, 255f, 145f, 152f, 95f, -15f, -100f, -225f, -365f, -505f, -650f },
                    Z = new[] { 440f, 360f, 295f, 195f, 95f, -18f, -145f, -195f, -188f, -180f, -260f, -400f, -530f },
                    HalfWidth = new[] { 11f, 11f, 10f, 11f, 12f, 12f, 12f, 11f, 11f, 11f, 13f, 12f, 11f }
                },
                new RiverSpec
                {
                    Id = "Moor", Name = "Moor Creek", Depth = p.moorWaterDepth,
                    X = new[] { -470f, -355f, -250f, -145f, -55f, 55f, 145f },
                    Z = new[] { 440f, 345f, 255f, 200f, 178f, 150f, 95f },
                    HalfWidth = new[] { 6f, 6f, 5.5f, 6f, 6f, 6.5f, 7f }
                },
                new RiverSpec
                {
                    Id = "Ash", Name = "Ash Creek", Depth = p.ashWaterDepth,
                    X = new[] { 510f, 380f, 260f, 152f },
                    Z = new[] { -275f, -205f, -125f, -18f },
                    HalfWidth = new[] { 4f, 4.5f, 5f, 5f }
                }
            };

            _rivers = new RiverInfo[specs.Length];
            for (int r = 0; r < specs.Length; r++)
            {
                _rivers[r] = DensifyRiver(specs[r], r, Mathf.Max(4, p.riverSubdivisions));
            }

        }

        private static RiverInfo DensifyRiver(RiverSpec spec, int index, int sub)
        {
            int n = spec.X.Length;
            int count = (n - 1) * sub + 1;
            Vector2[] pts = new Vector2[count];
            float[] half = new float[count];
            int[] ctrl = new int[n];

            for (int k = 0; k < n - 1; k++)
            {
                Vector2 p0 = new Vector2(spec.X[Mathf.Max(0, k - 1)], spec.Z[Mathf.Max(0, k - 1)]);
                Vector2 p1 = new Vector2(spec.X[k], spec.Z[k]);
                Vector2 p2 = new Vector2(spec.X[k + 1], spec.Z[k + 1]);
                Vector2 p3 = new Vector2(spec.X[Mathf.Min(n - 1, k + 2)], spec.Z[Mathf.Min(n - 1, k + 2)]);
                ctrl[k] = k * sub;
                for (int j = 0; j < sub; j++)
                {
                    float t = j / (float)sub;
                    int idx = k * sub + j;
                    pts[idx] = CatmullRom(p0, p1, p2, p3, t);
                    half[idx] = Mathf.Lerp(spec.HalfWidth[k], spec.HalfWidth[k + 1], Smooth01(t));
                }
            }

            pts[count - 1] = new Vector2(spec.X[n - 1], spec.Z[n - 1]);
            half[count - 1] = spec.HalfWidth[n - 1];
            ctrl[n - 1] = count - 1;

            float[] arc = new float[count];
            for (int i = 1; i < count; i++)
            {
                arc[i] = arc[i - 1] + Distance(pts[i].x, pts[i].y, pts[i - 1].x, pts[i - 1].y);
            }

            RiverInfo river = new RiverInfo
            {
                Id = spec.Id,
                Name = spec.Name,
                Points = pts,
                HalfWidth = half,
                Arc = arc,
                ControlIndex = ctrl,
                Length = arc[count - 1],
                WaterDepth = spec.Depth,
                Index = index,
                SurfaceY = new float[count],
                BedY = new float[count],
                FlowSpeed = new float[count],
                LagoonBump = new float[count]
            };

            for (int i = 0; i < count; i++)
            {
                river.SurfaceY[i] = WaterY;
            }

            if (spec.Id == "Timber")
            {
                ApplyTimberFeatures(river);
            }

            for (int i = 0; i < count; i++)
            {
                river.BedY[i] = river.SurfaceY[i] - spec.Depth;
                float flow = Mathf.Lerp(0.55f, 0.2f, river.LagoonBump[i]);
                int a = Mathf.Max(0, i - 1);
                int b = Mathf.Min(count - 1, i + 1);
                float ds = Mathf.Max(0.01f, arc[b] - arc[a]);
                float slope = Mathf.Abs(river.SurfaceY[b] - river.SurfaceY[a]) / ds;
                flow = Mathf.Max(flow, SS(0.02f, 0.25f, slope));
                river.FlowSpeed[i] = Mathf.Clamp(flow, 0.2f, 1f);
            }

            return river;
        }

        private static void ApplyTimberFeatures(RiverInfo river)
        {
            WorldBiomeParams p = _params;
            float arcW2 = river.Arc[river.ControlIndex[2]];
            float arcW1 = river.Arc[river.ControlIndex[4]];
            float arcW3 = river.Arc[river.ControlIndex[10]];
            const float w1Radius = 38f;
            const float w3Radius = 46f;
            float cascade = Mathf.Max(4f, p.cascadeHalfLength);

            for (int i = 0; i < river.Count; i++)
            {
                float s = river.Arc[i];
                float bump1 = 1f - SS(w1Radius * 0.35f, w1Radius * 1.45f, Mathf.Abs(s - arcW1));
                float bump3 = 1f - SS(w3Radius * 0.35f, w3Radius * 1.45f, Mathf.Abs(s - arcW3));
                float bump = Mathf.Max(bump1, bump3);
                float lagoonHalf = bump1 >= bump3 ? w1Radius : w3Radius;
                river.HalfWidth[i] = Mathf.Max(river.HalfWidth[i], Mathf.Lerp(river.HalfWidth[i], lagoonHalf, bump));
                river.LagoonBump[i] = bump;
                float shelf = 1f - SS(arcW2 - cascade, arcW2 + cascade, s);
                river.SurfaceY[i] = WaterY + (p.upperShelfWaterY - WaterY) * shelf;
            }
        }

        private static void BuildCrossingsAndSpots()
        {
            WorldBiomeParams p = _params;
            RiverInfo timber = _rivers[0];

            _crossings = new[]
            {
                MakeCrossing("C1", "South Ford", new Vector2(-100f, -188f), 0, true, p),
                MakeCrossing("C2", "East Shallows", new Vector2(152f, -18f), 0, false, p),
                MakeCrossing("C3", "North Creek Ford", new Vector2(-55f, 178f), 1, true, p),
                MakeCrossing("C4", "Moor Causeway", new Vector2(-250f, 255f), 1, false, p)
            };

            _spots = new[]
            {
                new WaterSpotInfo
                {
                    Id = "W1", Name = "Mill Bend Basin", Position = new Vector2(145f, 95f), Radius = 38f, RiverIndex = 0,
                    SurfaceY = WaterY, HeadDrop = 0f
                },
                new WaterSpotInfo
                {
                    Id = "W2", Name = "Cascade Gorge", Position = new Vector2(385f, 295f), Radius = 30f, RiverIndex = 0,
                    SurfaceY = WaterY, HeadDrop = p.upperShelfWaterY - WaterY
                },
                new WaterSpotInfo
                {
                    Id = "W3", Name = "Delta Lagoon", Position = new Vector2(-365f, -260f), Radius = 46f, RiverIndex = 0,
                    SurfaceY = WaterY, HeadDrop = 0f
                }
            };

            for (int i = 0; i < _spots.Length; i++)
            {
                RiverHitForRiver(timber, _spots[i].Position.x, _spots[i].Position.y, out int seg, out _, out _);
                _spots[i].FlowDirection = Tangent(timber, seg);
            }
        }

        private static CrossingInfo MakeCrossing(string id, string name, Vector2 pos, int riverIndex, bool ford, WorldBiomeParams p)
        {
            RiverInfo river = _rivers[riverIndex];
            RiverHitForRiver(river, pos.x, pos.y, out int seg, out float t, out float dist);
            Vector2 tangent = Tangent(river, seg);
            float halfW = Mathf.Lerp(river.HalfWidth[seg], river.HalfWidth[Mathf.Min(seg + 1, river.Count - 1)], t);
            float surface = Mathf.Lerp(river.SurfaceY[seg], river.SurfaceY[Mathf.Min(seg + 1, river.Count - 1)], t);
            float depth = ford ? p.fordWaterDepth : p.footCrossingWaterDepth;
            float spanLen = 12f;
            CrossingInfo c = new CrossingInfo
            {
                Id = id,
                Name = name,
                Position = pos,
                RiverIndex = riverIndex,
                Tangent = tangent,
                RiverHalfWidth = halfW,
                IsFord = ford,
                WaterDepth = depth,
                SurfaceY = surface,
                BedY = surface - depth,
                DeckY = surface + p.crossingDeckAboveWater,
                SpanLength = spanLen,
                SpanCount = Mathf.Max(1, Mathf.CeilToInt((halfW * 2f + 6f) / spanLen)),
                Yaw = Mathf.Atan2(-tangent.y, tangent.x) * Mathf.Rad2Deg
            };

            return c;
        }

        private static void BuildPlateaus()
        {
            WorldBiomeParams p = _params;
            _plateaus = new[]
            {
                new PlateauInfo
                {
                    Id = "P1", Name = "East Industrial Mesa", Center = new Vector2(270f, 25f), Radius = 55f, TopY = 16f,
                    RampTargetCrossingId = "C2"
                },
                new PlateauInfo
                {
                    Id = "P2", Name = "North Overlook", Center = new Vector2(70f, 395f), Radius = 60f, TopY = 28f,
                    RampTargetCrossingId = "C3"
                },
                new PlateauInfo
                {
                    Id = "P3", Name = "South Timber Mesa", Center = new Vector2(-40f, -415f), Radius = 52f, TopY = 20f,
                    RampTargetCrossingId = "C1"
                }
            };

            float tan = Mathf.Tan(Mathf.Clamp(p.rampAngleDegrees, 4f, 16f) * Mathf.Deg2Rad);
            for (int i = 0; i < _plateaus.Length; i++)
            {
                PlateauInfo pl = _plateaus[i];
                pl.Relief = p.plateauRelief;
                CrossingInfo target = FindCrossingRaw(pl.RampTargetCrossingId);
                Vector2 preferred = (target.Position - pl.Center).normalized;
                bool placed = false;
                for (int k = 0; k < 37 && !placed; k++)
                {
                    float offset = ((k + 1) / 2) * 10f * ((k & 1) == 1 ? 1f : -1f);
                    Vector2 dir = RotateDeg(preferred, offset);
                    placed = TryPlaceRamp(pl, dir, tan, 26f);
                }

                if (!placed)
                {
                    TryPlaceRamp(pl, preferred, tan, -1000f);
                }
            }
        }

        private static bool TryPlaceRamp(PlateauInfo pl, Vector2 dir, float tan, float minWaterClearance)
        {
            WorldBiomeParams p = _params;
            Vector2 start = pl.Center + dir * (pl.Radius + p.plateauRimWobble);
            float length = 60f;
            float foot = pl.TopY;
            for (int it = 0; it < 8; it++)
            {
                Vector2 end = start + dir * length;
                foot = MoatHeight(pl, ApplyWater(NaturalHeight(end.x, end.y), end.x, end.y), end.x, end.y);
                length = Mathf.Clamp((pl.TopY - foot) / tan, 28f, 150f);
            }

            float clearance = float.MaxValue;
            for (float s = 0f; s <= length + 12f; s += 6f)
            {
                Vector2 q = start + dir * s;
                clearance = Mathf.Min(clearance, NearestRiver(q.x, q.y).SignedDist);
            }

            if (clearance < minWaterClearance)
            {
                return false;
            }

            Vector2 finalEnd = start + dir * length;
            pl.RampDir = dir;
            pl.RampStart = start;
            pl.RampLength = length;
            pl.RampFootY = MoatHeight(pl, ApplyWater(NaturalHeight(finalEnd.x, finalEnd.y), finalEnd.x, finalEnd.y), finalEnd.x, finalEnd.y);
            pl.RampSlopeDegrees = Mathf.Atan((pl.TopY - pl.RampFootY) / length) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>Lowers the surroundings of a plateau so it reads as a mesa with the configured relief.</summary>
        private static float MoatHeight(PlateauInfo pl, float h, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            float d = Distance(wx, wz, pl.Center.x, pl.Center.y);
            float inner = pl.Radius + p.plateauRimWobble + p.plateauRimBlend + 30f;
            float w = 1f - SS(inner, inner + p.plateauMoatRadius, d);
            if (w <= 0f)
            {
                return h;
            }

            return Mathf.Lerp(h, SmoothMin(h, pl.TopY - pl.Relief, 2f), w);
        }

        private static void BuildPools()
        {
            WorldBiomeParams p = _params;
            List<SwampPoolInfo> pools = new List<SwampPoolInfo>();
            int attempts = 0;
            while (pools.Count < p.swampPoolCount && attempts < 900)
            {
                int i = attempts++;
                float x = Mathf.Lerp(-600f, -205f, Hash01(i, 11));
                float z = Mathf.Lerp(150f, 605f, Hash01(i, 23));
                float r = Mathf.Lerp(6f, 16f, Hash01(i, 37));
                if (SwampBoxSdf(x, z) > -40f)
                {
                    continue;
                }

                if (NearestRiver(x, z).SignedDist < r + 30f)
                {
                    continue;
                }

                bool near = false;
                for (int c = 0; c < _crossings.Length; c++)
                {
                    if (Distance(x, z, _crossings[c].Position.x, _crossings[c].Position.y) < r + 50f)
                    {
                        near = true;
                        break;
                    }
                }

                for (int k = 0; k < pools.Count && !near; k++)
                {
                    if (Distance(x, z, pools[k].Center.x, pools[k].Center.y) < r + pools[k].Radius + 18f)
                    {
                        near = true;
                    }
                }

                if (near || NaturalHeight(x, z) > 0.6f)
                {
                    continue;
                }

                pools.Add(new SwampPoolInfo { Center = new Vector2(x, z), Radius = r });
            }

            _pools = pools.ToArray();
        }

        // ------------------------------------------------------------------ height pipeline

        private static float NaturalHeight(float wx, float wz)
        {
            float[] boxes = ScratchWeights;
            BoxWeights(wx, wz, boxes);

            float macro = Fbm(wx, wz, 1f / 320f, 4, 11f);
            float mid = Fbm(wx, wz, 1f / 90f, 3, 19f);
            float ridge = 1f - Mathf.Abs(2f * Fbm(wx, wz, 1f / 55f, 3, 37f) - 1f);
            float micro = Fbm(wx, wz, 1f / 6.5f, 2, 143f);
            float mA = SS(0.28f, 0.72f, macro);

            float lowlands = Mathf.Clamp(4f + (macro - 0.5f) * 10f + (mid - 0.5f) * 5f, 0.2f, 8.5f);
            float hilly = 10f + 22f * mA + 6f * ridge;
            float swamp = Mathf.Clamp(-1f + (mid - 0.5f) * 5.6f + (macro - 0.5f) * 2.4f, -3.8f, 1.8f);
            float stonyRaw = 8f + 24f * mA;
            float step = stonyRaw / 6f;
            float stepBase = Mathf.Floor(step);
            float stony = (stepBase + SS(0.55f, 0.9f, step - stepBase)) * 6f + (ridge - 0.5f) * 1.5f;
            float ancientNoise = SS(0.25f, 0.75f, Fbm(wx, wz, 1f / 160f, 3, 53f));
            float ancient = 4f + 18f * ancientNoise + 4f * ridge;
            float burntNoise = SS(0.3f, 0.7f, Fbm(wx, wz, 1f / 120f, 3, 67f));
            float burnt = 6f + 16f * burntNoise;

            float biomeHeight = boxes[0] * lowlands + boxes[1] * hilly + boxes[2] * swamp + boxes[3] * stony + boxes[4] * ancient;
            float burntW = BurntMembership(wx, wz);
            biomeHeight = Mathf.Lerp(biomeHeight, burnt, burntW);
            biomeHeight += (micro - 0.5f) * 0.9f;

            float distance = Distance(wx, wz, ClearingCenter.x, ClearingCenter.y);
            float blend = Smooth01(Mathf.InverseLerp(ClearingFlatRadius, ClearingBlendRadius, distance));
            float height = biomeHeight * blend;
            height = Mathf.Lerp(height, StarterHouseFloorPad, StarterHousePadWeight(wx, wz));
            return height;
        }

        private static float RimMeters(float wx, float wz)
        {
            float edge = Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz));
            float rim = Smooth01(Mathf.InverseLerp(TerrainSize * 0.478f, TerrainSize * 0.5f - 4f, edge));
            return rim * _params.rimHeight;
        }

        private static float ApplyPlateaus(float h, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            for (int i = 0; i < _plateaus.Length; i++)
            {
                PlateauInfo pl = _plateaus[i];
                h = MoatHeight(pl, h, wx, wz);
                float blend = PlateauBlendFor(pl, i, wx, wz);
                if (blend > 0f)
                {
                    float micro = (Fbm(wx, wz, 1f / 9f, 2, 301f) - 0.5f) * 0.10f;
                    h = Mathf.Lerp(h, pl.TopY + micro, blend);
                }

                float dc = Distance(wx, wz, pl.Center.x, pl.Center.y);
                if (dc > pl.Radius + p.plateauRimWobble + pl.RampLength + p.rampWidth + p.rampSideBlend + 20f)
                {
                    continue;
                }

                h = ApplyRamp(h, pl, wx, wz);
            }

            return h;
        }

        private static float ApplyRamp(float h, PlateauInfo pl, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            float rx = wx - pl.RampStart.x;
            float rz = wz - pl.RampStart.y;
            float s = rx * pl.RampDir.x + rz * pl.RampDir.y;
            float lat = Mathf.Abs(-rx * pl.RampDir.y + rz * pl.RampDir.x);
            float half = p.rampWidth * 0.5f;
            if (lat > half + p.rampSideBlend || s < -2f || s > pl.RampLength + 8f)
            {
                return h;
            }

            float wLat = 1f - SS(half, half + p.rampSideBlend, lat);
            float wEnd = 1f - SS(pl.RampLength - 28f, pl.RampLength + 8f, s);
            float wStart = SS(-2f, 2f, s);
            float t = Mathf.Clamp01(s / pl.RampLength);
            float rampHeight = Mathf.Lerp(pl.TopY, pl.RampFootY, t);
            float weight = wLat * Mathf.Min(wEnd, wStart);
            return Mathf.Lerp(h, rampHeight, weight);
        }

        private static float PlateauBlendFor(PlateauInfo pl, int index, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            float d = Distance(wx, wz, pl.Center.x, pl.Center.y);
            if (d > pl.Radius + p.plateauRimWobble + p.plateauRimBlend + 2f)
            {
                return 0f;
            }

            float wobble = Fbm(wx, wz, 1f / 38f, 2, 401f + index * 17f) * p.plateauRimWobble;
            return 1f - SS(pl.Radius, pl.Radius + p.plateauRimBlend, d - wobble);
        }

        private static float PlateauBlendAt(float wx, float wz)
        {
            float best = 0f;
            for (int i = 0; i < _plateaus.Length; i++)
            {
                best = Mathf.Max(best, PlateauBlendFor(_plateaus[i], i, wx, wz));
            }

            return best;
        }

        private static float ApplyWater(float hNat, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            float result = hNat;
            for (int r = 0; r < _rivers.Length; r++)
            {
                RiverInfo river = _rivers[r];
                RiverHit hit = HitForRiver(river, wx, wz);
                float c = CarveBasin(hNat, hit.Dist, hit.HalfWidth, hit.Bed, hit.Surface, hit.BankRise, p.valleyWallSlope);
                result = Mathf.Min(result, c);
            }

            if (wx < -190f && wx > -625f && wz > 130f && wz < 625f)
            {
                for (int i = 0; i < _pools.Length; i++)
                {
                    SwampPoolInfo pool = _pools[i];
                    float dx = wx - pool.Center.x;
                    float dz = wz - pool.Center.y;
                    float reach = pool.Radius + 40f;
                    if (dx * dx + dz * dz > reach * reach)
                    {
                        continue;
                    }

                    float d = Mathf.Sqrt(dx * dx + dz * dz);
                    float c = CarveBasin(hNat, d, pool.Radius, WaterY - p.swampPoolDepth, WaterY, 0.5f, 0.6f);
                    result = Mathf.Min(result, c);
                }
            }

            return result;
        }

        private static float CarveBasin(float hNat, float d, float halfW, float bedY, float surf, float bankRise, float wallSlope)
        {
            float rise = surf + bankRise;
            float corridor = 1f - SS(halfW + 4f, halfW + 26f, d);
            float raised = Mathf.Lerp(hNat, Mathf.Max(hNat, rise), corridor);
            float target = rise + Mathf.Max(0f, d - halfW - 3f) * wallSlope;
            float valley = SmoothMin(raised, target, 1.5f);
            float bank = bedY + (surf - bedY) * SS(0.35f * halfW, halfW, d) + bankRise * SS(halfW, halfW + 3.5f, d);
            float w = SS(halfW + 3.5f, halfW + 10f, d);
            return Mathf.Lerp(bank, valley, w);
        }

        // ------------------------------------------------------------------ rivers

        private struct RiverHit
        {
            public int River;
            public float Dist;
            public float SignedDist;
            public float HalfWidth;
            public float Surface;
            public float Bed;
            public float BankRise;
            public float Arc;
        }

        private static RiverHit NearestRiver(float wx, float wz)
        {
            RiverHit best = default(RiverHit);
            best.SignedDist = float.MaxValue;
            for (int r = 0; r < _rivers.Length; r++)
            {
                RiverHit hit = HitForRiver(_rivers[r], wx, wz);
                if (hit.SignedDist < best.SignedDist)
                {
                    best = hit;
                }
            }

            return best;
        }

        private static RiverHit HitForRiver(RiverInfo river, float wx, float wz)
        {
            WorldBiomeParams p = _params;
            RiverHitForRiver(river, wx, wz, out int seg, out float t, out float dist);
            int next = Mathf.Min(seg + 1, river.Count - 1);
            float halfW = Mathf.Lerp(river.HalfWidth[seg], river.HalfWidth[next], t);
            float surface = Mathf.Lerp(river.SurfaceY[seg], river.SurfaceY[next], t);
            float bed = Mathf.Lerp(river.BedY[seg], river.BedY[next], t);
            float bankRise = p.bankRise;

            for (int c = 0; c < _crossings.Length; c++)
            {
                CrossingInfo crossing = _crossings[c];
                if (crossing.RiverIndex != river.Index)
                {
                    continue;
                }

                float dc = Distance(wx, wz, crossing.Position.x, crossing.Position.y);
                float w = 1f - SS(p.crossingFlatRadius, p.crossingBlendRadius, dc);
                if (w <= 0f)
                {
                    continue;
                }

                bed = Mathf.Lerp(bed, crossing.BedY, w);
                bankRise = Mathf.Lerp(bankRise, p.crossingDeckAboveWater, w);
            }

            return new RiverHit
            {
                River = river.Index,
                Dist = dist,
                SignedDist = dist - halfW,
                HalfWidth = halfW,
                Surface = surface,
                Bed = Mathf.Min(bed, surface - 0.05f),
                BankRise = bankRise,
                Arc = Mathf.Lerp(river.Arc[seg], river.Arc[next], t)
            };
        }

        private static void RiverHitForRiver(RiverInfo river, float wx, float wz, out int segment, out float t, out float dist)
        {
            Vector2[] pts = river.Points;
            float bestSq = float.MaxValue;
            int bestSeg = 0;
            float bestT = 0f;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                float ax = pts[i].x;
                float az = pts[i].y;
                float abx = pts[i + 1].x - ax;
                float abz = pts[i + 1].y - az;
                float lenSq = abx * abx + abz * abz;
                float tt = lenSq > 1e-6f ? Mathf.Clamp01(((wx - ax) * abx + (wz - az) * abz) / lenSq) : 0f;
                float dx = wx - (ax + abx * tt);
                float dz = wz - (az + abz * tt);
                float sq = dx * dx + dz * dz;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestSeg = i;
                    bestT = tt;
                }
            }

            segment = bestSeg;
            t = bestT;
            dist = Mathf.Sqrt(bestSq);
        }

        public static Vector2 Tangent(RiverInfo river, int segment)
        {
            int a = Mathf.Clamp(segment, 0, river.Count - 2);
            Vector2 d = river.Points[a + 1] - river.Points[a];
            return d.normalized;
        }

        /// <summary>Resamples a river at an arc-length position (used by water mesh baking).</summary>
        public static void SampleRiverAt(RiverInfo river, float arc, out Vector2 position, out Vector2 tangent,
            out float halfWidth, out float surfaceY, out float flowSpeed, out float lagoonBump)
        {
            arc = Mathf.Clamp(arc, 0f, river.Length);
            int seg = 0;
            while (seg < river.Count - 2 && river.Arc[seg + 1] < arc)
            {
                seg++;
            }

            float span = Mathf.Max(0.001f, river.Arc[seg + 1] - river.Arc[seg]);
            float t = Mathf.Clamp01((arc - river.Arc[seg]) / span);
            position = Vector2.Lerp(river.Points[seg], river.Points[seg + 1], t);
            tangent = Tangent(river, seg);
            halfWidth = Mathf.Lerp(river.HalfWidth[seg], river.HalfWidth[seg + 1], t);
            surfaceY = Mathf.Lerp(river.SurfaceY[seg], river.SurfaceY[seg + 1], t);
            flowSpeed = Mathf.Lerp(river.FlowSpeed[seg], river.FlowSpeed[seg + 1], t);
            lagoonBump = Mathf.Lerp(river.LagoonBump[seg], river.LagoonBump[seg + 1], t);
        }

        // ------------------------------------------------------------------ biome weights

        private static float SwampBoxSdf(float wx, float wz)
        {
            WarpCoords(wx, wz, out float px, out float pz);
            return BoxSdf(px, pz, BoxMin[2], BoxMax[2]);
        }

        private static void WarpCoords(float wx, float wz, out float px, out float pz)
        {
            float amp = _params.warpAmplitude;
            px = wx + (Fbm(wx, wz, 1f / 140f, 2, 301f) - 0.5f) * 2f * amp;
            pz = wz + (Fbm(wx, wz, 1f / 140f, 2, 577f) - 0.5f) * 2f * amp;
        }

        private static void BoxWeights(float wx, float wz, float[] output)
        {
            WarpCoords(wx, wz, out float px, out float pz);
            float blend = Mathf.Max(4f, _params.biomeBlendMeters);
            float minS = float.MaxValue;
            float[] s = output;
            for (int i = 0; i < BoxCount; i++)
            {
                s[i] = BoxSdf(px, pz, BoxMin[i], BoxMax[i]);
                if (s[i] < minS)
                {
                    minS = s[i];
                }
            }

            float sum = 0f;
            for (int i = 0; i < BoxCount; i++)
            {
                s[i] = Mathf.Exp(-(s[i] - minS) / blend);
                sum += s[i];
            }

            float inv = 1f / sum;
            for (int i = 0; i < BoxCount; i++)
            {
                s[i] *= inv;
            }
        }

        private static float BurntMembership(float wx, float wz)
        {
            WarpCoords(wx, wz, out float px, out float pz);
            float best = 0f;
            for (int i = 0; i < BurntCenter.Length; i++)
            {
                float sdf = Distance(px, pz, BurntCenter[i].x, BurntCenter[i].y) - BurntRadius[i];
                best = Mathf.Max(best, 1f - SS(-18f, 18f, sdf));
            }

            return best;
        }

        private static float BoxSdf(float px, float pz, Vector2 min, Vector2 max)
        {
            float dx = Mathf.Max(min.x - px, px - max.x);
            float dz = Mathf.Max(min.y - pz, pz - max.y);
            if (dx < 0f && dz < 0f)
            {
                return Mathf.Max(dx, dz);
            }

            float ox = Mathf.Max(dx, 0f);
            float oz = Mathf.Max(dz, 0f);
            return Mathf.Sqrt(ox * ox + oz * oz);
        }

        // ------------------------------------------------------------------ math helpers

        private static float Distance(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx;
            float dz = az - bz;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Hermite smoothstep between edges a and b (a &lt; b), clamped.</summary>
        private static float SS(float a, float b, float x)
        {
            if (b - a < 1e-5f)
            {
                return x >= b ? 1f : 0f;
            }

            return Smooth01((x - a) / (b - a));
        }

        private static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        private static Vector2 RotateDeg(Vector2 v, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(r);
            float s = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            float x = 0.5f * ((2f * p1.x) + (-p0.x + p2.x) * t + (2f * p0.x - 5f * p1.x + 4f * p2.x - p3.x) * t2 + (-p0.x + 3f * p1.x - 3f * p2.x + p3.x) * t3);
            float y = 0.5f * ((2f * p1.y) + (-p0.y + p2.y) * t + (2f * p0.y - 5f * p1.y + 4f * p2.y - p3.y) * t2 + (-p0.y + 3f * p1.y - 3f * p2.y + p3.y) * t3);
            return new Vector2(x, y);
        }

        private static float Hash01(int i, int salt)
        {
            unchecked
            {
                uint h = (uint)(i * 374761393 + salt * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        // ------------------------------------------------------------------ deterministic gradient noise

        private static readonly int[] Perm = BuildPermutation();

        private static int[] BuildPermutation()
        {
            int[] p = new int[512];
            int[] source = new int[256];
            for (int i = 0; i < 256; i++)
            {
                source[i] = i;
            }

            uint state = 2463534242u;
            for (int i = 255; i > 0; i--)
            {
                unchecked
                {
                    state ^= state << 13;
                    state ^= state >> 17;
                    state ^= state << 5;
                }

                int j = (int)(state % (uint)(i + 1));
                int tmp = source[i];
                source[i] = source[j];
                source[j] = tmp;
            }

            for (int i = 0; i < 512; i++)
            {
                p[i] = source[i & 255];
            }

            return p;
        }

        private static float Gradient(int hash, float x, float y)
        {
            switch (hash & 7)
            {
                case 0: return x + y;
                case 1: return -x + y;
                case 2: return x - y;
                case 3: return -x - y;
                case 4: return x;
                case 5: return -x;
                case 6: return y;
                default: return -y;
            }
        }

        private static float Perlin(float x, float y)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float xf = x - xi;
            float yf = y - yi;
            xi &= 255;
            yi &= 255;
            float u = xf * xf * xf * (xf * (xf * 6f - 15f) + 10f);
            float v = yf * yf * yf * (yf * (yf * 6f - 15f) + 10f);
            int aa = Perm[Perm[xi] + yi];
            int ab = Perm[Perm[xi] + yi + 1];
            int ba = Perm[Perm[xi + 1] + yi];
            int bb = Perm[Perm[xi + 1] + yi + 1];
            float x1 = Mathf.Lerp(Gradient(aa, xf, yf), Gradient(ba, xf - 1f, yf), u);
            float x2 = Mathf.Lerp(Gradient(ab, xf, yf - 1f), Gradient(bb, xf - 1f, yf - 1f), u);
            return Mathf.Lerp(x1, x2, v);
        }

        /// <summary>Fractal noise remapped to roughly 0..1 (mean 0.5).</summary>
        public static float Fbm(float x, float z, float frequency, int octaves, float seed)
        {
            float sum = 0f;
            float amplitude = 1f;
            float norm = 0f;
            float f = frequency;
            for (int i = 0; i < octaves; i++)
            {
                sum += Perlin(x * f + seed * 1.37f + 500.17f, z * f + seed * 0.91f + 500.43f) * amplitude;
                norm += amplitude;
                amplitude *= 0.5f;
                f *= 2f;
            }

            return Mathf.Clamp01(0.5f + 0.62f * sum / norm);
        }
    }
}
