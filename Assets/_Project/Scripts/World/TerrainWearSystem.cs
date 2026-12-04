using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;

namespace DeforestTheForest.World
{
    /// <summary>
    /// Hands out the one runtime-cloned <see cref="TerrainData"/> so the shared project asset is never modified.
    /// <c>ForestZoneStreamer</c> and <see cref="TerrainWearSystem"/> must both go through <see cref="GetOrCreate"/>.
    /// </summary>
    public static class RuntimeTerrainProvider
    {
        private static readonly HashSet<TerrainData> Clones = new HashSet<TerrainData>();

        public static bool IsRuntimeClone(TerrainData data)
        {
            return data != null && (Clones.Contains(data) || data.name.EndsWith("(Clone)", StringComparison.Ordinal));
        }

        /// <summary>Marks a clone created elsewhere (for example by the zone streamer) as the shared runtime clone.</summary>
        public static void RegisterExternalClone(TerrainData data)
        {
            if (data != null)
            {
                Clones.Add(data);
            }
        }

        public static TerrainData GetOrCreate(Terrain terrain)
        {
            if (terrain == null || terrain.terrainData == null)
            {
                return null;
            }

            TerrainData current = terrain.terrainData;
            if (IsRuntimeClone(current))
            {
                Clones.Add(current);
                return current;
            }

            TerrainData clone = UnityEngine.Object.Instantiate(current);
            terrain.terrainData = clone;
            TerrainCollider collider = terrain.GetComponent<TerrainCollider>();
            if (collider != null)
            {
                collider.terrainData = clone;
            }

            Clones.Add(clone);
            return clone;
        }
    }

    /// <summary>
    /// Persistent trail wear (foot and vehicle traffic) and permanent cleared-ground exposure on a 256x256 grid,
    /// painted onto the runtime terrain alphamap in small dirty chunks. Layer order: 0 ForestFloor, 1 Moss,
    /// 2 BareEarth, 3 PackedTrail, 4 Rock, 5 SwampPeat, 6 Riverbed, 7 CharredAsh.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public sealed class TerrainWearSystem : MonoBehaviour
    {
        public const int GridResolution = 256;
        public const int ChunkTexels = 8;
        public const string SaveKey = "world_trails_v1";

        private const int LayerBare = 2;
        private const int LayerPacked = 3;
        private const int LayerRock = 4;
        private const int LayerRiverbed = 6;
        private const int CellCount = GridResolution * GridResolution;
        private const int LargeBacklog = 64;
        private const int BacklogChunksPerFrame = 24;

        private static TerrainWearSystem _instance;

        [SerializeField] private Terrain terrain;
        [SerializeField] private bool autoTrackActors = true;
        [SerializeField] private WorldBiomeConfigSO config;

        private readonly float[] _wear = new float[CellCount];
        private readonly float[] _cleared = new float[CellCount];
        private readonly HashSet<int> _dirtySet = new HashSet<int>();
        private readonly Queue<int> _dirtyQueue = new Queue<int>();
        private readonly Dictionary<int, byte[]> _baseline = new Dictionary<int, byte[]>();
        private readonly Dictionary<VehicleAgent, Vector3> _vehicleLast = new Dictionary<VehicleAgent, Vector3>();
        private readonly List<VehicleAgent> _vehicleStale = new List<VehicleAgent>();

        private float[,,] _patch;
        private float _originX = -WorldBiomeMap.HalfSize;
        private float _originZ = -WorldBiomeMap.HalfSize;
        private float _sizeX = WorldBiomeMap.TerrainSize;
        private float _sizeZ = WorldBiomeMap.TerrainSize;
        private int _alphaRes = WorldBiomeMap.AlphamapResolution;
        private bool _saveDirty;
        private float _bindTimer;
        private float _trackTimer;
        private float _vehicleScanTimer;
        private float _lastTrackTime;
        private FirstPersonController _player;
        private VehicleAgent[] _vehicles = new VehicleAgent[0];
        private bool _loggedUnsupported;

        public static TerrainWearSystem Instance => _instance;
        public bool HasUnsavedChanges => _saveDirty;
        public int PendingChunks => _dirtyQueue.Count;

        private WorldTrailParams Trail => (config != null ? config : WorldBiomeConfigSO.Active).trail;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }

            _instance = this;
            if (terrain == null)
            {
                terrain = Terrain.activeTerrain;
            }

            RefreshBounds();
        }

        private void OnEnable()
        {
            ResourceNodeStreamer.AnyNodeCleared += HandleNodeCleared;
        }

        private void OnDisable()
        {
            ResourceNodeStreamer.AnyNodeCleared -= HandleNodeCleared;
        }

        private void HandleNodeCleared(Vector3 worldPosition, float clearedRadius, int nodeIndex)
        {
            float r = clearedRadius > 0.05f ? clearedRadius : Trail.clearedStampRadius;
            StampClearedGround(worldPosition, r, Trail.clearedExposureStrength);
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _bindTimer += dt;
            if (terrain == null && _bindTimer > 1f)
            {
                _bindTimer = 0f;
                terrain = Terrain.activeTerrain;
                RefreshBounds();
            }

            if (autoTrackActors)
            {
                _trackTimer += dt;
                if (_trackTimer >= 0.1f)
                {
                    TrackActors(Time.time - _lastTrackTime);
                    _lastTrackTime = Time.time;
                    _trackTimer = 0f;
                }
            }

            FlushDirtyChunks();
        }

        // ---------------------------------------------------------------- public API

        /// <summary>Static helper for tree-felling code: marks permanently exposed ground around a stump.</summary>
        public static void NotifyTreeCleared(Vector3 worldPosition)
        {
            if (_instance != null)
            {
                _instance.StampClearedGround(worldPosition, _instance.Trail.clearedStampRadius, _instance.Trail.clearedExposureStrength);
            }
        }

        /// <summary>Adds trail wear (0..255 scale) around a world position with smooth radial falloff.</summary>
        public void StampTrail(Vector3 worldPosition, float radius, float amount)
        {
            StampGrid(_wear, worldPosition.x, worldPosition.z, radius, amount, false);
        }

        /// <summary>Stamps wear along a segment so fast vehicles leave a continuous track.</summary>
        public void StampTrailSegment(Vector3 from, Vector3 to, float radius, float amount)
        {
            float cell = _sizeX / GridResolution;
            float dist = Vector2.Distance(new Vector2(from.x, from.z), new Vector2(to.x, to.z));
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / Mathf.Max(0.5f, cell * 0.5f)));
            float each = amount / steps;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 p = Vector3.Lerp(from, to, i / (float)steps);
                StampGrid(_wear, p.x, p.z, radius, each, false);
            }
        }

        /// <summary>Raises permanent cleared-ground exposure (0..255 scale), never decays.</summary>
        public void StampClearedGround(Vector3 worldPosition, float radius, float strength)
        {
            StampGrid(_cleared, worldPosition.x, worldPosition.z, radius, strength, true);
        }

        public float SampleTrailWear(float wx, float wz)
        {
            return SampleGrid(_wear, wx, wz);
        }

        public float SampleTrailWear01(float wx, float wz)
        {
            return SampleGrid(_wear, wx, wz) / 255f;
        }

        public float SampleClearedExposure01(float wx, float wz)
        {
            return SampleGrid(_cleared, wx, wz) / 255f;
        }

        /// <summary>Wear 0..1 for queries that must work even when no wear system is in the scene.</summary>
        public static float TrySampleWear01(float wx, float wz)
        {
            return _instance != null ? _instance.SampleTrailWear01(wx, wz) : 0f;
        }

        public static bool IsWornTrail(float wx, float wz)
        {
            if (_instance == null)
            {
                return false;
            }

            return _instance.SampleTrailWear(wx, wz) >= _instance.Trail.wornTrailThreshold;
        }

        public string ExportState()
        {
            byte[] raw = new byte[CellCount * 2];
            for (int i = 0; i < CellCount; i++)
            {
                raw[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(_wear[i]), 0, 255);
                raw[CellCount + i] = (byte)Mathf.Clamp(Mathf.RoundToInt(_cleared[i]), 0, 255);
            }

            using (MemoryStream ms = new MemoryStream())
            {
                using (DeflateStream deflate = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                {
                    deflate.Write(raw, 0, raw.Length);
                }

                _saveDirty = false;
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        public bool ImportState(string base64)
        {
            if (string.IsNullOrEmpty(base64))
            {
                return false;
            }

            byte[] raw = new byte[CellCount * 2];
            try
            {
                byte[] packed = Convert.FromBase64String(base64);
                using (MemoryStream ms = new MemoryStream(packed))
                using (DeflateStream inflate = new DeflateStream(ms, CompressionMode.Decompress))
                {
                    int read = 0;
                    while (read < raw.Length)
                    {
                        int n = inflate.Read(raw, read, raw.Length - read);
                        if (n <= 0)
                        {
                            break;
                        }

                        read += n;
                    }

                    if (read != raw.Length)
                    {
                        Debug.LogWarning("[TerrainWearSystem] Save data has an unexpected length; ignoring trails.");
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[TerrainWearSystem] Could not read trail save data: " + ex.Message);
                return false;
            }

            for (int i = 0; i < CellCount; i++)
            {
                _wear[i] = raw[i];
                _cleared[i] = raw[CellCount + i];
            }

            _dirtyQueue.Clear();
            _dirtySet.Clear();
            for (int cz = 0; cz < GridResolution; cz++)
            {
                for (int cx = 0; cx < GridResolution; cx++)
                {
                    int idx = cz * GridResolution + cx;
                    if (_wear[idx] > 0f || _cleared[idx] > 0f)
                    {
                        MarkCellDirty(cx, cz);
                    }
                }
            }

            _saveDirty = false;
            return true;
        }

        public void ResetAll()
        {
            Array.Clear(_wear, 0, _wear.Length);
            Array.Clear(_cleared, 0, _cleared.Length);
            foreach (int chunk in _baseline.Keys)
            {
                QueueChunk(chunk);
            }

            _saveDirty = true;
        }

        /// <summary>Flushes every queued chunk immediately (loading screens, tests).</summary>
        public void FlushAllNow()
        {
            while (_dirtyQueue.Count > 0)
            {
                int chunk = _dirtyQueue.Dequeue();
                _dirtySet.Remove(chunk);
                FlushChunk(chunk);
            }
        }

        // ---------------------------------------------------------------- grid helpers

        private void RefreshBounds()
        {
            if (terrain == null || terrain.terrainData == null)
            {
                return;
            }

            Vector3 pos = terrain.GetPosition();
            Vector3 size = terrain.terrainData.size;
            _originX = pos.x;
            _originZ = pos.z;
            _sizeX = Mathf.Max(1f, size.x);
            _sizeZ = Mathf.Max(1f, size.z);
        }

        private void StampGrid(float[] grid, float wx, float wz, float radius, float amount, bool permanentCap)
        {
            if (amount <= 0f || radius <= 0.01f)
            {
                return;
            }

            float cellX = _sizeX / GridResolution;
            float cellZ = _sizeZ / GridResolution;
            int minX = Mathf.Max(0, Mathf.FloorToInt((wx - radius - _originX) / cellX));
            int maxX = Mathf.Min(GridResolution - 1, Mathf.FloorToInt((wx + radius - _originX) / cellX));
            int minZ = Mathf.Max(0, Mathf.FloorToInt((wz - radius - _originZ) / cellZ));
            int maxZ = Mathf.Min(GridResolution - 1, Mathf.FloorToInt((wz + radius - _originZ) / cellZ));
            if (minX > maxX || minZ > maxZ)
            {
                return;
            }

            bool changed = false;
            float r2 = radius * radius;
            float sample = Mathf.Max(radius, cellX * 0.75f);
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                float pz = _originZ + (cz + 0.5f) * cellZ;
                for (int cx = minX; cx <= maxX; cx++)
                {
                    float px = _originX + (cx + 0.5f) * cellX;
                    float dx = px - wx;
                    float dz = pz - wz;
                    float d2 = dx * dx + dz * dz;
                    float falloff = d2 <= r2 ? 1f - d2 / r2 : Mathf.Max(0f, 1f - Mathf.Sqrt(d2) / (sample * 1.35f)) * 0.35f;
                    if (falloff <= 0f)
                    {
                        continue;
                    }

                    int idx = cz * GridResolution + cx;
                    float next = Mathf.Min(255f, grid[idx] + amount * falloff);
                    if (next > grid[idx] + 0.001f)
                    {
                        grid[idx] = next;
                        MarkCellDirty(cx, cz);
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                _saveDirty = true;
            }
        }

        private float SampleGrid(float[] grid, float wx, float wz)
        {
            float fx = (wx - _originX) / _sizeX * GridResolution - 0.5f;
            float fz = (wz - _originZ) / _sizeZ * GridResolution - 0.5f;
            int x0 = Mathf.FloorToInt(fx);
            int z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0;
            float tz = fz - z0;
            float a = Cell(grid, x0, z0);
            float b = Cell(grid, x0 + 1, z0);
            float c = Cell(grid, x0, z0 + 1);
            float d = Cell(grid, x0 + 1, z0 + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
        }

        private static float Cell(float[] grid, int cx, int cz)
        {
            cx = Mathf.Clamp(cx, 0, GridResolution - 1);
            cz = Mathf.Clamp(cz, 0, GridResolution - 1);
            return grid[cz * GridResolution + cx];
        }

        private void MarkCellDirty(int cx, int cz)
        {
            float cellX = _sizeX / GridResolution;
            float cellZ = _sizeZ / GridResolution;
            float chunkWorldX = _sizeX * ChunkTexels / _alphaRes;
            float chunkWorldZ = _sizeZ * ChunkTexels / _alphaRes;
            int chunksPerRow = Mathf.CeilToInt(_alphaRes / (float)ChunkTexels);
            // Include the neighbouring cells because bilinear sampling bleeds half a cell outward.
            int c0x = Mathf.Clamp(Mathf.FloorToInt((cx - 0.5f) * cellX / chunkWorldX), 0, chunksPerRow - 1);
            int c1x = Mathf.Clamp(Mathf.FloorToInt((cx + 1.5f) * cellX / chunkWorldX), 0, chunksPerRow - 1);
            int c0z = Mathf.Clamp(Mathf.FloorToInt((cz - 0.5f) * cellZ / chunkWorldZ), 0, chunksPerRow - 1);
            int c1z = Mathf.Clamp(Mathf.FloorToInt((cz + 1.5f) * cellZ / chunkWorldZ), 0, chunksPerRow - 1);
            for (int z = c0z; z <= c1z; z++)
            {
                for (int x = c0x; x <= c1x; x++)
                {
                    QueueChunk(z * chunksPerRow + x);
                }
            }
        }

        private void QueueChunk(int chunk)
        {
            if (_dirtySet.Add(chunk))
            {
                _dirtyQueue.Enqueue(chunk);
            }
        }

        // ---------------------------------------------------------------- terrain painting

        private TerrainData BindTerrain()
        {
            if (terrain == null)
            {
                return null;
            }

            TerrainData data = terrain.terrainData;
            if (data == null)
            {
                return null;
            }

            if (!RuntimeTerrainProvider.IsRuntimeClone(data))
            {
                // Give the zone streamer a moment to publish its clone before cloning ourselves.
                if (Time.timeSinceLevelLoad < Trail.cloneGraceSeconds)
                {
                    return null;
                }

                data = RuntimeTerrainProvider.GetOrCreate(terrain);
            }
            else
            {
                RuntimeTerrainProvider.RegisterExternalClone(data);
            }

            if (data == null)
            {
                return null;
            }

            if (data.alphamapLayers < 8)
            {
                if (!_loggedUnsupported)
                {
                    _loggedUnsupported = true;
                    Debug.LogWarning("[TerrainWearSystem] Terrain has fewer than 8 layers; trail painting disabled until the biome terrain is assigned.");
                }

                return null;
            }

            if (_alphaRes != data.alphamapResolution)
            {
                _alphaRes = data.alphamapResolution;
                _patch = null;
            }

            RefreshBounds();
            return data;
        }

        private void FlushDirtyChunks()
        {
            if (_dirtyQueue.Count == 0)
            {
                return;
            }

            int budget = _dirtyQueue.Count > LargeBacklog ? BacklogChunksPerFrame : Mathf.Max(1, Trail.maxChunksPerFrame);
            for (int i = 0; i < budget && _dirtyQueue.Count > 0; i++)
            {
                int chunk = _dirtyQueue.Peek();
                if (!FlushChunk(chunk))
                {
                    return;
                }

                _dirtyQueue.Dequeue();
                _dirtySet.Remove(chunk);
            }
        }

        /// <summary>Returns false when the terrain is not ready yet so the chunk stays queued.</summary>
        private bool FlushChunk(int chunk)
        {
            TerrainData td = BindTerrain();
            if (td == null)
            {
                return false;
            }

            int res = td.alphamapResolution;
            int layers = td.alphamapLayers;
            int chunksPerRow = Mathf.CeilToInt(res / (float)ChunkTexels);
            int cx = chunk % chunksPerRow;
            int cz = chunk / chunksPerRow;
            int x0 = cx * ChunkTexels;
            int z0 = cz * ChunkTexels;
            if (x0 >= res || z0 >= res)
            {
                return true;
            }

            int w = Mathf.Min(ChunkTexels, res - x0);
            int h = Mathf.Min(ChunkTexels, res - z0);

            if (!_baseline.TryGetValue(chunk, out byte[] baseline) || baseline.Length != w * h * layers)
            {
                float[,,] current = td.GetAlphamaps(x0, z0, w, h);
                baseline = new byte[w * h * layers];
                for (int ty = 0; ty < h; ty++)
                {
                    for (int tx = 0; tx < w; tx++)
                    {
                        for (int l = 0; l < layers; l++)
                        {
                            baseline[(ty * w + tx) * layers + l] = (byte)Mathf.Clamp(Mathf.RoundToInt(current[ty, tx, l] * 255f), 0, 255);
                        }
                    }
                }

                _baseline[chunk] = baseline;
            }

            float[,,] patch;
            if (w == ChunkTexels && h == ChunkTexels)
            {
                if (_patch == null || _patch.GetLength(2) != layers)
                {
                    _patch = new float[ChunkTexels, ChunkTexels, layers];
                }

                patch = _patch;
            }
            else
            {
                patch = new float[h, w, layers];
            }

            WorldTrailParams p = Trail;
            float[] a = new float[layers];
            for (int ty = 0; ty < h; ty++)
            {
                float wz = _originZ + (z0 + ty + 0.5f) / res * _sizeZ;
                for (int tx = 0; tx < w; tx++)
                {
                    float wx = _originX + (x0 + tx + 0.5f) / res * _sizeX;
                    int bi = (ty * w + tx) * layers;
                    for (int l = 0; l < layers; l++)
                    {
                        a[l] = baseline[bi + l] / 255f;
                    }

                    float wear01 = SampleGrid(_wear, wx, wz) / 255f;
                    float exposure01 = SampleGrid(_cleared, wx, wz) / 255f;
                    if (wear01 > 0.003f || exposure01 > 0.003f)
                    {
                        float protect = Mathf.Clamp01(1f - a[LayerRiverbed] - a[LayerRock] * 0.7f);
                        float bare = Mathf.Max(
                            p.maxBareEarthFromExposure * Smooth(0.04f, 0.9f, exposure01),
                            p.bareEarthWearBlend * Smooth(0.15f, 0.7f, wear01)) * protect;
                        float packed = p.maxPackedTrailFromWear * Smooth(0.12f, 0.95f, wear01) * protect;
                        Blend(a, LayerBare, bare);
                        Blend(a, LayerPacked, packed);
                    }

                    for (int l = 0; l < layers; l++)
                    {
                        patch[ty, tx, l] = a[l];
                    }
                }
            }

            td.SetAlphamaps(x0, z0, patch);
            return true;
        }

        private static void Blend(float[] a, int target, float amount)
        {
            if (amount <= 0f)
            {
                return;
            }

            for (int l = 0; l < a.Length; l++)
            {
                a[l] *= 1f - amount;
            }

            a[target] += amount;
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        // ---------------------------------------------------------------- automatic traffic tracking

        private void TrackActors(float dt)
        {
            if (dt <= 0f || dt > 1f)
            {
                return;
            }

            WorldTrailParams p = Trail;
            if (_player == null)
            {
                _player = FindFirstObjectByType<FirstPersonController>();
            }

            if (_player != null && _player.IsMoving && VehicleAgent.ActiveDriver == null)
            {
                Vector3 pos = _player.transform.position;
                if (IsStampable(pos))
                {
                    StampTrail(pos, p.footStampRadius, p.footWearPerSecond * dt);
                }
            }

            _vehicleScanTimer -= dt;
            if (_vehicleScanTimer <= 0f)
            {
                _vehicleScanTimer = 2f;
                _vehicles = FindObjectsByType<VehicleAgent>(FindObjectsSortMode.None);
            }

            _vehicleStale.Clear();
            foreach (VehicleAgent key in _vehicleLast.Keys)
            {
                _vehicleStale.Add(key);
            }

            for (int i = 0; i < _vehicles.Length; i++)
            {
                VehicleAgent v = _vehicles[i];
                if (v == null || !v.isActiveAndEnabled)
                {
                    continue;
                }

                _vehicleStale.Remove(v);
                Vector3 pos = v.transform.position;
                if (_vehicleLast.TryGetValue(v, out Vector3 last))
                {
                    float speed = Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(last.x, 0f, last.z)) / dt;
                    if (speed >= p.vehicleMinSpeed && IsStampable(pos))
                    {
                        float rate = v.HasCargo ? p.vehicleWearPerSecondLoaded : p.vehicleWearPerSecondEmpty;
                        StampTrailSegment(last, pos, p.vehicleStampRadius, rate * dt);
                    }
                }

                _vehicleLast[v] = pos;
            }

            for (int i = 0; i < _vehicleStale.Count; i++)
            {
                _vehicleLast.Remove(_vehicleStale[i]);
            }
        }

        private static bool IsStampable(Vector3 pos)
        {
            if (WorldTerrainQuery.IsOnBridge(pos, out _))
            {
                return false;
            }

            return WorldBiomeMap.SampleWaterDepth(pos.x, pos.z) < 0.12f;
        }
    }
}
