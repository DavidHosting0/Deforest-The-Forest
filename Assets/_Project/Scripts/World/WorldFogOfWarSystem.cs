using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;

namespace DeforestTheForest.World
{
    public enum FogCellState : byte
    {
        Unexplored = 0,
        Explored = 1,
        Active = 2
    }

    /// <summary>
    /// 128x128 fog-of-war grid over the whole world. Emitters (player, vehicles, factory machines) reveal cells at 4 Hz;
    /// the grid is published as <c>_DeforestFogTex</c> together with <c>_DeforestTerrainBounds</c> for the veil shader,
    /// the minimap and the world map. Explored cells and discovered biomes persist through <see cref="ExportState"/>.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public sealed class WorldFogOfWarSystem : MonoBehaviour
    {
        public const int GridResolution = 128;
        public const string SaveKey = "world_fog_v1";
        public const string VeilShaderName = "Deforest/FogOfWarOverlay";

        private const byte FormatVersion = 1;
        private const int BitsetBytes = GridResolution * GridResolution / 8;

        private static readonly int FogTexId = Shader.PropertyToID("_DeforestFogTex");
        private static readonly int BoundsId = Shader.PropertyToID("_DeforestTerrainBounds");

        [SerializeField] private WorldBiomeConfigSO config;
        [SerializeField] private Material veilMaterial;
        [SerializeField] private bool awardExplorationXp;
        [Tooltip("Grey unexplored veil / fog overlay. Off so the full open world stays visible.")]
        [SerializeField] private bool enableVisualVeil;

        private readonly byte[] _explored = new byte[GridResolution * GridResolution];
        private readonly byte[] _active = new byte[GridResolution * GridResolution];
        private readonly byte[] _activeNext = new byte[GridResolution * GridResolution];
        private readonly byte[] _pixels = new byte[GridResolution * GridResolution];
        private readonly bool[] _biomeDiscovered = new bool[9];

        private Texture2D _texture;
        private GameObject _veil;
        private Mesh _veilMesh;
        private FirstPersonController _player;
        private VehicleAgent[] _vehicles = new VehicleAgent[0];
        private FactoryManager _factory;
        private float _tick;
        private float _vehicleScan;
        private float _lookupTimer;
        private bool _saveDirty;
        private bool _textureDirty = true;
        private int _exploredCount;

        public static WorldFogOfWarSystem Instance { get; private set; }

        /// <summary>Raised the first time a biome is entered. HUD shows a toast; XP is optional via <see cref="GetDiscoveryXp"/>.</summary>
        public static event Action<BiomeType> OnBiomeDiscovered;

        public Texture2D FogTexture => _texture;
        public bool HasUnsavedChanges => _saveDirty;
        public float ExploredFraction => _exploredCount / (float)_explored.Length;

        private WorldFogParams Fog => (config != null ? config : WorldBiomeConfigSO.Active).fog;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            _texture = new Texture2D(GridResolution, GridResolution, TextureFormat.R8, false, true)
            {
                name = "DeforestFogTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            PublishGlobals();
            // Full-world visibility: no grey unexplored veil. Grid stays fully explored so shaders/map overlays stay clear.
            RevealEntireWorld();
            MarkBiomeDiscovered(BiomeType.StarterClearing, false);
            MarkBiomeDiscovered(BiomeType.SoftwoodLowlands, false);
        }

        private void Start()
        {
            StripVeilVisual();
            if (enableVisualVeil && Fog.buildVeilMesh)
            {
                BuildVeil();
            }

            UploadTexture();
        }

        /// <summary>Marks every fog cell explored/active and destroys any existing veil mesh.</summary>
        public void DisableVisualFogOfWar()
        {
            enableVisualVeil = false;
            RevealEntireWorld();
            StripVeilVisual();
            UploadTexture();
        }

        private void RevealEntireWorld()
        {
            for (int i = 0; i < _explored.Length; i++)
            {
                _explored[i] = 1;
                _active[i] = 1;
            }

            _exploredCount = _explored.Length;
            _textureDirty = true;
        }

        private void StripVeilVisual()
        {
            if (_veil != null)
            {
                Destroy(_veil);
                _veil = null;
            }

            Transform existing = transform.Find("FogOfWarVeil");
            if (existing != null)
            {
                Destroy(existing.gameObject);
            }

            if (_veilMesh != null)
            {
                Destroy(_veilMesh);
                _veilMesh = null;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            if (_texture != null)
            {
                Destroy(_texture);
            }

            if (_veilMesh != null)
            {
                Destroy(_veilMesh);
            }
        }

        private void Update()
        {
            _tick += Time.deltaTime;
            float interval = 1f / Mathf.Max(1f, Fog.updateHz);
            if (_tick >= interval)
            {
                _tick = 0f;
                Tick(interval);
            }
        }

        // ---------------------------------------------------------------- public API

        public FogCellState GetCellState(float wx, float wz)
        {
            int index = CellIndex(wx, wz);
            if (index < 0)
            {
                return FogCellState.Unexplored;
            }

            if (_active[index] != 0)
            {
                return FogCellState.Active;
            }

            return _explored[index] != 0 ? FogCellState.Explored : FogCellState.Unexplored;
        }

        public bool IsExplored(float wx, float wz)
        {
            return GetCellState(wx, wz) != FogCellState.Unexplored;
        }

        public bool IsBiomeDiscovered(BiomeType biome)
        {
            int i = (int)biome;
            return i >= 0 && i < _biomeDiscovered.Length && _biomeDiscovered[i];
        }

        public int DiscoveredBiomeCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _biomeDiscovered.Length; i++)
                {
                    if (_biomeDiscovered[i])
                    {
                        n++;
                    }
                }

                return n;
            }
        }

        public int GetDiscoveryXp(BiomeType biome)
        {
            WorldFogParams f = Fog;
            switch (biome)
            {
                case BiomeType.SoftwoodLowlands: return f.xpLowlands;
                case BiomeType.HillyHardwood: return f.xpHilly;
                case BiomeType.SwampMoor: return f.xpSwamp;
                case BiomeType.StonyRocky: return f.xpStony;
                case BiomeType.AncientForest: return f.xpAncient;
                case BiomeType.BurntForest: return f.xpBurnt;
                case BiomeType.ElevatedPlateau: return f.xpPlateau;
                case BiomeType.RiverChannel: return f.xpRiver;
                default: return 0;
            }
        }

        /// <summary>Permanently reveals a disc (cutscenes, map items, save import helpers).</summary>
        public void RevealCircle(Vector2 centerXz, float radius)
        {
            RevealInternal(_explored, centerXz.x, centerXz.y, radius, true);
        }

        public string ExportState()
        {
            byte[] raw = new byte[1 + 2 + BitsetBytes];
            raw[0] = FormatVersion;
            int mask = 0;
            for (int i = 0; i < _biomeDiscovered.Length; i++)
            {
                if (_biomeDiscovered[i])
                {
                    mask |= 1 << i;
                }
            }

            raw[1] = (byte)(mask & 0xFF);
            raw[2] = (byte)((mask >> 8) & 0xFF);
            for (int i = 0; i < _explored.Length; i++)
            {
                if (_explored[i] != 0)
                {
                    raw[3 + (i >> 3)] |= (byte)(1 << (i & 7));
                }
            }

            _saveDirty = false;
            return Convert.ToBase64String(raw);
        }

        public bool ImportState(string base64)
        {
            if (string.IsNullOrEmpty(base64))
            {
                return false;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                return false;
            }

            if (raw.Length != 1 + 2 + BitsetBytes || raw[0] != FormatVersion)
            {
                Debug.LogWarning("[WorldFogOfWarSystem] Unsupported fog save data; ignoring.");
                return false;
            }

            int mask = raw[1] | (raw[2] << 8);
            for (int i = 0; i < _biomeDiscovered.Length; i++)
            {
                _biomeDiscovered[i] = (mask & (1 << i)) != 0;
            }

            _exploredCount = 0;
            for (int i = 0; i < _explored.Length; i++)
            {
                bool on = (raw[3 + (i >> 3)] & (1 << (i & 7))) != 0;
                _explored[i] = on ? (byte)1 : (byte)0;
                if (on)
                {
                    _exploredCount++;
                }
            }

            _textureDirty = true;
            _saveDirty = false;
            UploadTexture();
            return true;
        }

        public void ResetAll()
        {
            Array.Clear(_explored, 0, _explored.Length);
            Array.Clear(_active, 0, _active.Length);
            Array.Clear(_biomeDiscovered, 0, _biomeDiscovered.Length);
            _exploredCount = 0;
            RevealCircle(WorldBiomeMap.ClearingCenter, Fog.startingRevealRadius);
            MarkBiomeDiscovered(BiomeType.StarterClearing, false);
            MarkBiomeDiscovered(BiomeType.SoftwoodLowlands, false);
            _saveDirty = true;
            _textureDirty = true;
        }

        // ---------------------------------------------------------------- update

        private void Tick(float dt)
        {
            WorldFogParams f = Fog;
            Array.Clear(_activeNext, 0, _activeNext.Length);

            _lookupTimer -= dt;
            if (_lookupTimer <= 0f)
            {
                _lookupTimer = 1f;
                if (_player == null)
                {
                    _player = FindFirstObjectByType<FirstPersonController>();
                }

                if (_factory == null)
                {
                    _factory = FindFirstObjectByType<FactoryManager>();
                }
            }

            if (_player != null)
            {
                Vector3 p = _player.transform.position;
                float radius = f.playerRadius;
                if (WorldBiomeMap.SamplePlateauBlend(p.x, p.z) >= 0.5f)
                {
                    radius += f.plateauHeightBonus;
                }

                Emit(p.x, p.z, radius);
                BiomeType here = WorldBiomeMap.SamplePrimaryBiome(p.x, p.z);
                MarkBiomeDiscovered(here, true);
            }

            _vehicleScan -= dt;
            if (_vehicleScan <= 0f)
            {
                _vehicleScan = 2f;
                _vehicles = FindObjectsByType<VehicleAgent>(FindObjectsSortMode.None);
            }

            for (int i = 0; i < _vehicles.Length; i++)
            {
                VehicleAgent v = _vehicles[i];
                if (v != null && v.isActiveAndEnabled)
                {
                    Vector3 p = v.transform.position;
                    Emit(p.x, p.z, f.vehicleRadius);
                }
            }

            if (_factory != null)
            {
                IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
                for (int i = 0; i < machines.Count; i++)
                {
                    ProcessingMachine m = machines[i];
                    if (m != null)
                    {
                        Vector3 p = m.transform.position;
                        Emit(p.x, p.z, f.machineRadius);
                    }
                }
            }

            bool activeChanged = false;
            for (int i = 0; i < _active.Length; i++)
            {
                if (_active[i] != _activeNext[i])
                {
                    _active[i] = _activeNext[i];
                    activeChanged = true;
                }
            }

            if (activeChanged)
            {
                _textureDirty = true;
            }

            if (_textureDirty)
            {
                UploadTexture();
            }
        }

        private void Emit(float wx, float wz, float radius)
        {
            RevealInternal(_activeNext, wx, wz, radius, false);
            RevealInternal(_explored, wx, wz, radius, true);
        }

        private void RevealInternal(byte[] target, float wx, float wz, float radius, bool countExplored)
        {
            float cell = WorldBiomeMap.TerrainSize / GridResolution;
            float half = WorldBiomeMap.HalfSize;
            int minX = Mathf.Max(0, Mathf.FloorToInt((wx - radius + half) / cell));
            int maxX = Mathf.Min(GridResolution - 1, Mathf.FloorToInt((wx + radius + half) / cell));
            int minZ = Mathf.Max(0, Mathf.FloorToInt((wz - radius + half) / cell));
            int maxZ = Mathf.Min(GridResolution - 1, Mathf.FloorToInt((wz + radius + half) / cell));
            float r2 = radius * radius;
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                float pz = -half + (cz + 0.5f) * cell - wz;
                for (int cx = minX; cx <= maxX; cx++)
                {
                    float px = -half + (cx + 0.5f) * cell - wx;
                    if (px * px + pz * pz > r2)
                    {
                        continue;
                    }

                    int idx = cz * GridResolution + cx;
                    if (target[idx] != 0)
                    {
                        continue;
                    }

                    target[idx] = 1;
                    if (countExplored)
                    {
                        _exploredCount++;
                        _saveDirty = true;
                        _textureDirty = true;
                    }
                }
            }
        }

        private void MarkBiomeDiscovered(BiomeType biome, bool announce)
        {
            int i = (int)biome;
            if (i < 0 || i >= _biomeDiscovered.Length || _biomeDiscovered[i])
            {
                return;
            }

            _biomeDiscovered[i] = true;
            _saveDirty = true;
            if (!announce)
            {
                return;
            }

            if (awardExplorationXp)
            {
                GameManager gm = FindFirstObjectByType<GameManager>();
                int xp = GetDiscoveryXp(biome);
                if (gm != null && xp > 0)
                {
                    gm.AddXp(xp);
                }
            }

            OnBiomeDiscovered?.Invoke(biome);
        }

        private static int CellIndex(float wx, float wz)
        {
            float half = WorldBiomeMap.HalfSize;
            int cx = Mathf.FloorToInt((wx + half) / WorldBiomeMap.TerrainSize * GridResolution);
            int cz = Mathf.FloorToInt((wz + half) / WorldBiomeMap.TerrainSize * GridResolution);
            if (cx < 0 || cz < 0 || cx >= GridResolution || cz >= GridResolution)
            {
                return -1;
            }

            return cz * GridResolution + cx;
        }

        // ---------------------------------------------------------------- texture and veil

        private void PublishGlobals()
        {
            Shader.SetGlobalTexture(FogTexId, _texture);
            Shader.SetGlobalVector(BoundsId, new Vector4(-WorldBiomeMap.HalfSize, -WorldBiomeMap.HalfSize, WorldBiomeMap.TerrainSize, WorldBiomeMap.TerrainSize));
        }

        private void UploadTexture()
        {
            if (_texture == null)
            {
                return;
            }

            for (int i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = _active[i] != 0 ? (byte)255 : (_explored[i] != 0 ? (byte)128 : (byte)0);
            }

            _texture.SetPixelData(_pixels, 0);
            _texture.Apply(false);
            _textureDirty = false;
            PublishGlobals();
        }

        private void BuildVeil()
        {
            Shader shader = Shader.Find(VeilShaderName);
            Material material = veilMaterial;
            if (material == null && shader != null)
            {
                material = new Material(shader) { name = "FogOfWarVeil (runtime)", hideFlags = HideFlags.HideAndDontSave };
            }

            if (material == null)
            {
                Debug.LogWarning("[WorldFogOfWarSystem] Shader '" + VeilShaderName + "' not found; fog veil mesh skipped.");
                return;
            }

            WorldFogParams f = Fog;
            material.SetColor("_FogColor", f.veilColor);
            material.SetFloat("_MaxAlpha", f.veilMaxAlpha);

            int cells = Mathf.Clamp(f.veilGridCells, 16, 128);
            int verts = cells + 1;
            const float veilExtent = 1200f;
            float veilHalf = veilExtent * 0.5f;
            float step = veilExtent / cells;
            Vector3[] positions = new Vector3[verts * verts];
            for (int z = 0; z < verts; z++)
            {
                for (int x = 0; x < verts; x++)
                {
                    float wx = -veilHalf + x * step;
                    float wz = -veilHalf + z * step;
                    float y = Mathf.Max(WorldBiomeMap.SampleHeightMeters(wx, wz), WorldBiomeMap.WaterY) + f.veilHeightAboveTerrain;
                    positions[z * verts + x] = new Vector3(wx, y, wz);
                }
            }

            int[] tris = new int[cells * cells * 6];
            int t = 0;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int i0 = z * verts + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + verts;
                    int i3 = i2 + 1;
                    tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                    tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
                }
            }

            _veilMesh = new Mesh { name = "FogOfWarVeil", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _veilMesh.vertices = positions;
            _veilMesh.triangles = tris;
            _veilMesh.RecalculateBounds();

            _veil = new GameObject("FogOfWarVeil");
            _veil.transform.SetParent(transform, false);
            MeshFilter mf = _veil.AddComponent<MeshFilter>();
            mf.sharedMesh = _veilMesh;
            MeshRenderer mr = _veil.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }
    }
}
