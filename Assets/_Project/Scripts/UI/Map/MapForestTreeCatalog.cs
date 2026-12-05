using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.UI.Map
{
    /// <summary>
    /// Shared forest-stand data for world map + minimap: representative tree clusters
    /// (from <c>world_tree_clusters.bytes</c> or biome scatter) with live culling when
    /// trees are felled via <see cref="ChopableTree"/> / <see cref="ForestZoneStreamer"/>.
    /// </summary>
    public static class MapForestTreeCatalog
    {
        public const float CullRadiusMeters = 16f;

        public struct TreeStand
        {
            public float Wx;
            public float Wz;
            public float Wy;
            public float Scale;
            public byte Species;
            public bool Culled;
        }

        private static readonly List<TreeStand> Stands = new List<TreeStand>(7000);
        private static readonly HashSet<long> CulledCells = new HashSet<long>();
        private static bool _loaded;
        private static bool _listening;
        private static int _visibleCount;
        private static int _totalCount;

        public static event Action OnChanged;

        public static int TotalCount
        {
            get
            {
                EnsureLoaded();
                return _totalCount;
            }
        }

        public static int VisibleCount
        {
            get
            {
                EnsureLoaded();
                return _visibleCount;
            }
        }

        public static int CulledCount
        {
            get
            {
                EnsureLoaded();
                return _totalCount - _visibleCount;
            }
        }

        public static IReadOnlyList<TreeStand> StandsReadonly
        {
            get
            {
                EnsureLoaded();
                return Stands;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            Stands.Clear();
            CulledCells.Clear();
            LoadFromClusterBytes();
            if (Stands.Count == 0)
            {
                LoadProceduralFallback();
            }

            _totalCount = Stands.Count;
            _visibleCount = _totalCount;
            EnsureListening();
            SyncFromForestStreamer();
        }

        public static void EnsureListening()
        {
            if (_listening)
            {
                return;
            }

            _listening = true;
            ChopableTree.AnyTreeFelled += HandleTreeFelled;
            if (ForestZoneStreamer.Instance != null)
            {
                ForestZoneStreamer.Instance.OnFelledCountChanged += HandleFelledCountChanged;
            }
        }

        public static void SyncFromForestStreamer()
        {
            EnsureLoaded();
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (streamer == null)
            {
                return;
            }

            int[] felled = streamer.GetFelledTerrainIndices();
            if (felled == null || felled.Length == 0)
            {
                return;
            }

            bool any = false;
            for (int i = 0; i < felled.Length; i++)
            {
                if (streamer.TryGetInstanceWorldXZ(felled[i], out float wx, out float wz))
                {
                    if (CullNearInternal(wx, wz, CullRadiusMeters))
                    {
                        any = true;
                    }
                }
            }

            if (any)
            {
                RecountVisible();
                OnChanged?.Invoke();
            }
        }

        public static void CullNear(float wx, float wz, float radiusMeters = CullRadiusMeters)
        {
            EnsureLoaded();
            if (CullNearInternal(wx, wz, radiusMeters))
            {
                RecountVisible();
                OnChanged?.Invoke();
            }
        }

        public static void CollectVisibleInRadius(float centerX, float centerZ, float radiusMeters, List<TreeStand> results, int maxResults = 1200)
        {
            EnsureLoaded();
            results.Clear();
            float r2 = radiusMeters * radiusMeters;
            for (int i = 0; i < Stands.Count && results.Count < maxResults; i++)
            {
                TreeStand s = Stands[i];
                if (s.Culled)
                {
                    continue;
                }

                float dx = s.Wx - centerX;
                float dz = s.Wz - centerZ;
                if (dx * dx + dz * dz <= r2)
                {
                    results.Add(s);
                }
            }
        }

        private static void HandleTreeFelled(ChopableTree tree)
        {
            if (tree == null)
            {
                return;
            }

            Vector3 p = tree.transform.position;
            CullNear(p.x, p.z, CullRadiusMeters);
        }

        private static void HandleFelledCountChanged(int _)
        {
            // Save/load paths update indices without always raising AnyTreeFelled for each.
            SyncFromForestStreamer();
        }

        private static bool CullNearInternal(float wx, float wz, float radiusMeters)
        {
            long cell = CellKey(wx, wz);
            if (!CulledCells.Add(cell))
            {
                // Still cull stands — same cell may need wider pass on first hit only skipped if already processed
            }

            float r2 = radiusMeters * radiusMeters;
            bool any = false;
            for (int i = 0; i < Stands.Count; i++)
            {
                TreeStand s = Stands[i];
                if (s.Culled)
                {
                    continue;
                }

                float dx = s.Wx - wx;
                float dz = s.Wz - wz;
                if (dx * dx + dz * dz <= r2)
                {
                    s.Culled = true;
                    Stands[i] = s;
                    any = true;
                }
            }

            return any;
        }

        private static void RecountVisible()
        {
            int v = 0;
            for (int i = 0; i < Stands.Count; i++)
            {
                if (!Stands[i].Culled)
                {
                    v++;
                }
            }

            _visibleCount = v;
        }

        private static long CellKey(float wx, float wz)
        {
            int cx = Mathf.FloorToInt(wx / 12f);
            int cz = Mathf.FloorToInt(wz / 12f);
            return ((long)cx << 32) ^ (uint)cz;
        }

        private static void LoadFromClusterBytes()
        {
            TextAsset ta = Resources.Load<TextAsset>(WorldMapConfigLoader.TreeClustersResourcePath);
            if (ta == null || ta.bytes == null || ta.bytes.Length < 12)
            {
                return;
            }

            byte[] b = ta.bytes;
            int count = BitConverter.ToInt32(b, 8);
            for (int i = 0; i < count && 12 + (i + 1) * 8 <= b.Length; i++)
            {
                int off = 12 + i * 8;
                short wx = BitConverter.ToInt16(b, off);
                short wz = BitConverter.ToInt16(b, off + 2);
                ushort yu = BitConverter.ToUInt16(b, off + 4);
                byte rdm = b[off + 6];
                byte sp = b[off + 7];
                float wy = (yu / 65535f) * 320f - 40f;
                float sc = (rdm / 10f) * 1.50f;
                Stands.Add(new TreeStand
                {
                    Wx = wx,
                    Wz = wz,
                    Wy = wy,
                    Scale = Mathf.Max(0.35f, sc),
                    Species = sp,
                    Culled = false
                });
            }
        }

        private static void LoadProceduralFallback()
        {
            int step = 22;
            float half = 700f * 0.48f;
            int seed = 17;
            for (float wz = -half; wz <= half; wz += step)
            {
                for (float wx = -half; wx <= half; wx += step)
                {
                    seed = (seed * 1664525 + 1013904223) & 0x7fffffff;
                    float jx = wx + ((seed & 255) / 255f - 0.5f) * step * 0.8f;
                    float jz = wz + (((seed >> 8) & 255) / 255f - 0.5f) * step * 0.8f;
                    if (WorldBiomeMap.TrySampleWaterSurface(jx, jz, out _))
                    {
                        continue;
                    }

                    if (WorldBiomeMap.ForestRoadDistance(jx, jz) < 8f)
                    {
                        continue;
                    }

                    BiomeType b = WorldBiomeMap.SamplePrimaryBiome(jx, jz);
                    if (b == BiomeType.StarterClearing || b == BiomeType.StonyRocky)
                    {
                        continue;
                    }

                    float wy = WorldBiomeMap.SampleHeightMeters(jx, jz);
                    if (wy <= -3.5f || wy >= 29f)
                    {
                        continue;
                    }

                    byte sp = b == BiomeType.AncientForest ? (byte)7 : (b == BiomeType.BurntForest ? (byte)1 : (byte)2);
                    float sc = 4.5f + ((seed >> 16) & 7) * 0.5f;
                    Stands.Add(new TreeStand
                    {
                        Wx = jx,
                        Wz = jz,
                        Wy = wy,
                        Scale = sc,
                        Species = sp,
                        Culled = false
                    });
                }
            }
        }
    }
}
