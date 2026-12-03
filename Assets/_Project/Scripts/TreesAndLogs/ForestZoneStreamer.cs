using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Streams any of the 100,000 terrain trees near the player into real choppable ChopableTree
    /// GameObjects via a fast 2D spatial grid, keeps TerrainCollider in sync, and persists felled trees.
    /// </summary>
    public class ForestZoneStreamer : MonoBehaviour
    {
        private struct LiveChop
        {
            public int Index;
            public GameObject Object;
            public bool Felled;
            public float Width;
            public float Height;
        }

        private const float PromoteRadius = 18f;
        private const float ReleaseRadius = 26f;
        private const int MaxLive = 48;
        private const float RefreshInterval = 0.15f;
        private const float GridCellSize = 20f;

        public static ForestZoneStreamer Instance { get; private set; }

        [SerializeField] private GameObject cedarPrefab;
        [SerializeField] private GameObject mahoganyPrefab;
        [SerializeField] private Terrain terrain;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private Transform player;
        [SerializeField] private double xpPerFelledTree = 18d;

        public const int ClearGoal = 100000;

        private readonly List<LiveChop> _live = new List<LiveChop>();
        private readonly HashSet<int> _liveIds = new HashSet<int>();
        private readonly HashSet<int> _felledTerrainIndices = new HashSet<int>();
        private readonly Dictionary<long, List<int>> _spatialGrid = new Dictionary<long, List<int>>();
        private readonly List<int> _queryBuffer = new List<int>(64);

        private TreeInstance[] _instances;
        private Material _windLeaf;
        private Transform _folder;
        private int _felled;
        private int _logs;
        private float _refreshTimer;
        private bool _runtimeTerrainReady;

        public int TreesFelled => _felled;
        public int LogsBuckled => _logs;
        public int ZonesUnlocked => 1;

        public event Action<int, int, string> OnProgressChanged;
        public event Action<int> OnFelledCountChanged;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void OnEnable()
        {
            ChopableTree.AnyTreeFelled += HandleAnyFelled;
            ChopableTree.AnyTreeBucked += HandleAnyBucked;
        }

        private void OnDisable()
        {
            ChopableTree.AnyTreeFelled -= HandleAnyFelled;
            ChopableTree.AnyTreeBucked -= HandleAnyBucked;
        }

        private void Start()
        {
            EnsureRuntimeTerrain();
            _folder = new GameObject("TreesInReach").transform;
            _folder.SetParent(transform, false);
            if (player != null)
            {
                RefreshPromotion();
            }

            OnProgressChanged?.Invoke(_felled, _logs, null);
        }

        private void Update()
        {
            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f || player == null)
            {
                return;
            }

            _refreshTimer = RefreshInterval;
            RefreshPromotion();
        }

        /// <summary>
        /// Instant on-demand promotion if the player aims at a terrain tree before the periodic tick runs.
        /// </summary>
        public bool TryPromoteNearRay(Ray ray, float maxDistance)
        {
            EnsureRuntimeTerrain();
            if (_instances == null || terrain == null || terrain.terrainData == null)
            {
                return false;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            Vector3 probeCenter = ray.origin + ray.direction * (maxDistance * 0.5f);
            float searchRadius = maxDistance + 3.5f;

            QueryGrid(probeCenter.x, probeCenter.z, searchRadius, _queryBuffer);
            bool promotedAny = false;
            for (int i = 0; i < _queryBuffer.Count; i++)
            {
                int idx = _queryBuffer[i];
                if (_liveIds.Contains(idx) || _felledTerrainIndices.Contains(idx))
                {
                    continue;
                }

                TreeInstance inst = _instances[idx];
                if (inst.widthScale < 0.01f)
                {
                    continue;
                }

                float wx = origin.x + inst.position.x * size.x;
                float wz = origin.z + inst.position.z * size.z;
                float dx = wx - probeCenter.x;
                float dz = wz - probeCenter.z;
                if (dx * dx + dz * dz > searchRadius * searchRadius)
                {
                    continue;
                }

                if (Promote(idx, origin, size))
                {
                    promotedAny = true;
                }
            }

            if (promotedAny)
            {
                terrain.terrainData.SetTreeInstances(_instances, false);
            }

            return promotedAny;
        }

        public int[] GetFelledTerrainIndices()
        {
            int[] result = new int[_felledTerrainIndices.Count];
            _felledTerrainIndices.CopyTo(result);
            Array.Sort(result);
            return result;
        }

        public void ApplyLoadedState(int[] felledIndices, int totalFelled, int totalLogs)
        {
            EnsureRuntimeTerrain();
            ReleaseAllLiveTrees(restoreStanding: true);
            _felledTerrainIndices.Clear();

            if (_instances != null && felledIndices != null)
            {
                for (int i = 0; i < felledIndices.Length; i++)
                {
                    int idx = felledIndices[i];
                    if (idx < 0 || idx >= _instances.Length)
                    {
                        continue;
                    }

                    _felledTerrainIndices.Add(idx);
                    TreeInstance inst = _instances[idx];
                    inst.widthScale = 0f;
                    inst.heightScale = 0f;
                    _instances[idx] = inst;
                }

                terrain.terrainData.SetTreeInstances(_instances, false);
            }

            _felled = Mathf.Clamp(Mathf.Max(totalFelled, _felledTerrainIndices.Count), 0, ClearGoal);
            _logs = Mathf.Max(0, totalLogs);

            if (player != null)
            {
                RefreshPromotion();
            }

            OnProgressChanged?.Invoke(_felled, _logs, null);
        }

        private void HandleAnyFelled(ChopableTree tree)
        {
            _felled++;
            if (_felled > ClearGoal)
            {
                _felled = ClearGoal;
            }

            if (gameManager != null)
            {
                float xpMult = tree != null ? tree.XpMultiplier : 1f;
                double awardedXp = Math.Max(1d, Math.Round(xpPerFelledTree * xpMult));
                gameManager.AddXp(awardedXp);
            }

            if (tree != null)
            {
                for (int i = 0; i < _live.Count; i++)
                {
                    LiveChop live = _live[i];
                    if (live.Object == tree.gameObject)
                    {
                        live.Felled = true;
                        _live[i] = live;
                        _felledTerrainIndices.Add(live.Index);
                        break;
                    }
                }
            }

            OnProgressChanged?.Invoke(_felled, _logs, null);
            OnFelledCountChanged?.Invoke(_felled);
        }

        private void HandleAnyBucked(ChopableTree tree)
        {
            int segments = 1;
            if (tree != null)
            {
                segments = Mathf.Max(1, tree.ScaledLogCount);
            }

            _logs += segments;
            OnProgressChanged?.Invoke(_felled, _logs, null);
        }

        private void RefreshPromotion()
        {
            EnsureRuntimeTerrain();
            if (_instances == null || terrain == null || terrain.terrainData == null)
            {
                return;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            Vector3 playerPos = player.position;
            bool dirty = ReleaseFarTrees(origin, size);

            if (_live.Count < MaxLive)
            {
                QueryGrid(playerPos.x, playerPos.z, PromoteRadius, _queryBuffer);
                float maxSqr = PromoteRadius * PromoteRadius;

                // Sort nearby candidates by squared distance so closest trees always promote first.
                List<(int index, float sqr)> candidates = new List<(int, float)>();
                for (int i = 0; i < _queryBuffer.Count; i++)
                {
                    int idx = _queryBuffer[i];
                    if (_liveIds.Contains(idx) || _felledTerrainIndices.Contains(idx))
                    {
                        continue;
                    }

                    TreeInstance inst = _instances[idx];
                    if (inst.widthScale < 0.01f)
                    {
                        continue;
                    }

                    float x = origin.x + inst.position.x * size.x;
                    float z = origin.z + inst.position.z * size.z;
                    float dx = x - playerPos.x;
                    float dz = z - playerPos.z;
                    float sqr = dx * dx + dz * dz;
                    if (sqr <= maxSqr)
                    {
                        candidates.Add((idx, sqr));
                    }
                }

                candidates.Sort((a, b) => a.sqr.CompareTo(b.sqr));
                int slots = MaxLive - _live.Count;
                int limit = Mathf.Min(slots, candidates.Count);
                for (int i = 0; i < limit; i++)
                {
                    if (Promote(candidates[i].index, origin, size))
                    {
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                terrain.terrainData.SetTreeInstances(_instances, false);
            }
        }

        private bool ReleaseFarTrees(Vector3 origin, Vector3 size)
        {
            bool dirty = false;
            float limit = ReleaseRadius * ReleaseRadius;
            Vector2 playerFlat = new Vector2(player.position.x, player.position.z);
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                LiveChop live = _live[i];
                float x = origin.x + _instances[live.Index].position.x * size.x;
                float z = origin.z + _instances[live.Index].position.z * size.z;
                float sqr = (new Vector2(x, z) - playerFlat).sqrMagnitude;
                if (sqr <= limit)
                {
                    continue;
                }

                if (!live.Felled && !_felledTerrainIndices.Contains(live.Index) && live.Index >= 0 && live.Index < _instances.Length)
                {
                    TreeInstance inst = _instances[live.Index];
                    inst.widthScale = live.Width;
                    inst.heightScale = live.Height;
                    _instances[live.Index] = inst;
                    dirty = true;
                }

                if (live.Object != null)
                {
                    Destroy(live.Object);
                }

                _liveIds.Remove(live.Index);
                _live.RemoveAt(i);
            }

            return dirty;
        }

        private void ReleaseAllLiveTrees(bool restoreStanding)
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                LiveChop live = _live[i];
                if (restoreStanding && _instances != null && live.Index >= 0 && live.Index < _instances.Length)
                {
                    TreeInstance inst = _instances[live.Index];
                    inst.widthScale = live.Width;
                    inst.heightScale = live.Height;
                    _instances[live.Index] = inst;
                }

                if (live.Object != null)
                {
                    Destroy(live.Object);
                }
            }

            _live.Clear();
            _liveIds.Clear();
        }

        private bool Promote(int index, Vector3 origin, Vector3 size)
        {
            TreeInstance inst = _instances[index];
            TreePrototype[] prototypes = terrain.terrainData.treePrototypes;
            GameObject visualPrefab = prototypes != null && inst.prototypeIndex >= 0 && inst.prototypeIndex < prototypes.Length
                ? prototypes[inst.prototypeIndex].prefab
                : null;
            if (visualPrefab == null)
            {
                return false;
            }

            float x = origin.x + inst.position.x * size.x;
            float z = origin.z + inst.position.z * size.z;
            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + origin.y;
            bool twisted = visualPrefab.name.IndexOf("Twisted", StringComparison.OrdinalIgnoreCase) >= 0;
            GameObject templateObject = twisted ? mahoganyPrefab : cedarPrefab;
            ChopableTree template = templateObject != null ? templateObject.GetComponent<ChopableTree>() : null;

            GameObject root = new GameObject(visualPrefab.name);
            root.layer = templateObject != null ? templateObject.layer : 0;
            root.transform.SetParent(_folder, false);
            root.transform.position = new Vector3(x, y, z);
            root.transform.rotation = Quaternion.Euler(0f, inst.rotation * Mathf.Rad2Deg, 0f);

            GameObject stump = null;
            if (template != null)
            {
                Transform stumpSource = template.transform.Find("Stump");
                if (stumpSource != null)
                {
                    stump = Instantiate(stumpSource.gameObject, root.transform);
                    float stumpScale = Mathf.Clamp(inst.widthScale / 11f, 0.65f, 1.8f);
                    stump.transform.localScale = Vector3.Scale(stumpSource.localScale, new Vector3(stumpScale, stumpScale, stumpScale));
                    stump.SetActive(false);
                }
            }

            GameObject pivot = new GameObject("TrunkPivot");
            pivot.transform.SetParent(root.transform, false);
            Rigidbody body = pivot.AddComponent<Rigidbody>();
            body.mass = 80f;
            body.isKinematic = true;

            GameObject visual = Instantiate(visualPrefab, pivot.transform);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = new Vector3(inst.widthScale, inst.heightScale, inst.widthScale);
            SetLayer(visual, root.layer);
            ApplyWind(visual);

            ChopableTree chop = root.AddComponent<ChopableTree>();
            chop.Bind(template, pivot.transform, body, stump, inst.heightScale);

            float width = inst.widthScale;
            float height = inst.heightScale;
            inst.widthScale = 0f;
            inst.heightScale = 0f;
            _instances[index] = inst;

            _live.Add(new LiveChop
            {
                Index = index,
                Object = root,
                Width = width,
                Height = height
            });
            _liveIds.Add(index);
            return true;
        }

        private void ApplyWind(GameObject visual)
        {
            Shader shader = Shader.Find("Deforest/FoliageWind");
            if (shader == null)
            {
                return;
            }

            if (_windLeaf == null)
            {
                _windLeaf = new Material(shader) { name = "Mat_FoliageWindRuntime" };
            }

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] shared = renderers[i].sharedMaterials;
                bool changed = false;
                for (int m = 0; m < shared.Length; m++)
                {
                    Material source = shared[m];
                    if (source == null || source.shader == null || source.shader.name.IndexOf("Leaves", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    if (_windLeaf.mainTexture == null)
                    {
                        _windLeaf.mainTexture = source.mainTexture;
                        _windLeaf.color = source.color;
                        if (source.HasProperty("_Cutoff"))
                        {
                            _windLeaf.SetFloat("_Cutoff", source.GetFloat("_Cutoff"));
                        }
                    }

                    shared[m] = _windLeaf;
                    changed = true;
                }

                if (changed)
                {
                    renderers[i].sharedMaterials = shared;
                }
            }
        }

        private void EnsureRuntimeTerrain()
        {
            if (_runtimeTerrainReady || terrain == null || terrain.terrainData == null)
            {
                return;
            }

            TerrainData runtimeData = Instantiate(terrain.terrainData);
            terrain.terrainData = runtimeData;
            TerrainCollider tc = terrain.GetComponent<TerrainCollider>();
            if (tc != null)
            {
                tc.terrainData = runtimeData;
            }

            _instances = runtimeData.treeInstances;
            BuildSpatialGrid();
            _runtimeTerrainReady = true;
        }

        private void BuildSpatialGrid()
        {
            _spatialGrid.Clear();
            if (_instances == null || terrain == null || terrain.terrainData == null)
            {
                return;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            for (int i = 0; i < _instances.Length; i++)
            {
                float wx = origin.x + _instances[i].position.x * size.x;
                float wz = origin.z + _instances[i].position.z * size.z;
                long key = CellKey(Mathf.FloorToInt(wx / GridCellSize), Mathf.FloorToInt(wz / GridCellSize));
                if (!_spatialGrid.TryGetValue(key, out List<int> bucket))
                {
                    bucket = new List<int>(8);
                    _spatialGrid[key] = bucket;
                }

                bucket.Add(i);
            }
        }

        private void QueryGrid(float wx, float wz, float radius, List<int> results)
        {
            results.Clear();
            int minCx = Mathf.FloorToInt((wx - radius) / GridCellSize);
            int maxCx = Mathf.FloorToInt((wx + radius) / GridCellSize);
            int minCz = Mathf.FloorToInt((wz - radius) / GridCellSize);
            int maxCz = Mathf.FloorToInt((wz + radius) / GridCellSize);

            for (int cz = minCz; cz <= maxCz; cz++)
            {
                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    if (_spatialGrid.TryGetValue(CellKey(cx, cz), out List<int> bucket))
                    {
                        results.AddRange(bucket);
                    }
                }
            }
        }

        private static long CellKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayer(t.GetChild(i).gameObject, layer);
            }
        }
    }
}
