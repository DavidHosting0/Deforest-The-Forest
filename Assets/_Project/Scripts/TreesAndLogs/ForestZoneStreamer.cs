using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.World;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Streams any of the 100,000 terrain trees near the player into real choppable ChopableTree
    /// GameObjects via a fast 2D spatial grid, keeps TerrainCollider in sync, and persists felled trees.
    /// Spawns are amortized across frames, recycled through a prototype pool, and distant colliders are culled.
    /// </summary>
    public class ForestZoneStreamer : MonoBehaviour
    {
        private struct LiveChop
        {
            public int Index;
            public int PrototypeIndex;
            public GameObject Object;
            public ChopableTree Chop;
            public bool Felled;
            public bool PhysicsEnabled;
            public float Width;
            public float Height;
            public float FlatX;
            public float FlatZ;
        }

        private const float PromoteRadius = 18f;
        private const float ReleaseRadius = 26f;
        private const float ColliderEnableRadius = 11f;
        private const int MaxLive = 48;
        /// <summary>Hard cap on sync Instantiate/Promote work per frame (was unbounded up to MaxLive).</summary>
        public const int PromoteBudgetPerFrame = 2;
        private const int MaxRayPromotePerCall = 1;
        private const int MaxPoolPerPrototype = 24;
        private const float RefreshInterval = 0.15f;
        private const float GridCellSize = 20f;
        private const float LodInterval = 0.2f;

        public static ForestZoneStreamer Instance { get; private set; }

        [SerializeField] private GameObject cedarPrefab;
        [SerializeField] private GameObject mahoganyPrefab;
        [Tooltip("Optional chop-tree prefabs aligned with TerrainData.treePrototypes order (low-poly pack).")]
        [SerializeField] private GameObject[] chopTreePrefabs;
        [Tooltip("8 TreeDefinition assets ordered by BiomeTreeGroup (Softwood, Hardwood, ResinTree, SwampCypress, AncientSequoia, CharredDead, GoldenMaple, Ironwood).")]
        [SerializeField] private TreeDefinition[] biomeTreeDefinitions;
        [SerializeField] private ResourceNodeStreamer resourceNodeStreamer;
        [SerializeField] private Terrain terrain;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private Transform player;
        [SerializeField] private double xpPerFelledTree = 18d;

        public const int DefaultClearGoal = 61000;
        public static int ClearGoal => Instance != null && Instance._instances != null && Instance._instances.Length > 0
            ? Instance._instances.Length
            : DefaultClearGoal;

        private readonly List<LiveChop> _live = new List<LiveChop>();
        private readonly HashSet<int> _liveIds = new HashSet<int>();
        private readonly HashSet<int> _felledTerrainIndices = new HashSet<int>();
        private readonly HashSet<int> _pendingSet = new HashSet<int>();
        private readonly List<int> _pendingPromote = new List<int>(64);
        private readonly Dictionary<long, List<int>> _spatialGrid = new Dictionary<long, List<int>>();
        private readonly List<int> _queryBuffer = new List<int>(64);
        private readonly List<(int index, float sqr)> _candidateScratch = new List<(int, float)>(64);
        private readonly Dictionary<int, Stack<GameObject>> _pools = new Dictionary<int, Stack<GameObject>>();

        private TreeInstance[] _instances;
        private Material _windLeaf;
        private Shader _windShader;
        private Transform _folder;
        private Transform _poolFolder;
        private int _felled;
        private int _logs;
        private float _refreshTimer;
        private float _lodTimer;
        private bool _runtimeTerrainReady;
        private bool _terrainDirty;
        private int _promotedThisFrame;
        private int _lastFrameCount = -1;

        public int TreesFelled => _felled;
        public int LogsBuckled => _logs;
        public int ZonesUnlocked => 1;
        public int LiveTreeCount => _live.Count;
        public int PendingPromoteCount => _pendingPromote.Count;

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
            LogTrunk.AnyPieceCut += HandleAnyTrunkPieceCut;
        }

        private void OnDisable()
        {
            ChopableTree.AnyTreeFelled -= HandleAnyFelled;
            ChopableTree.AnyTreeBucked -= HandleAnyBucked;
            LogTrunk.AnyPieceCut -= HandleAnyTrunkPieceCut;
        }

        private void Start()
        {
            EnsureFolders();
            EnsureRuntimeTerrain();

            if (player != null)
            {
                // Queue only — never dump MaxLive Instantiates on the first frame.
                SchedulePromotions();
            }

            OnProgressChanged?.Invoke(_felled, _logs, null);
        }

        private void EnsureFolders()
        {
            if (_folder == null)
            {
                _folder = new GameObject("TreesInReach").transform;
                _folder.SetParent(transform, false);
            }

            if (_poolFolder == null)
            {
                _poolFolder = new GameObject("TreePool").transform;
                _poolFolder.SetParent(transform, false);
                _poolFolder.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            BeginFrameBudget();

            if (player != null)
            {
                DrainPromoteBudget(PromoteBudgetPerFrame);
                FlushTerrainIfDirty();

                _lodTimer -= Time.deltaTime;
                if (_lodTimer <= 0f)
                {
                    _lodTimer = LodInterval;
                    UpdateProximityLod();
                }
            }

            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f || player == null)
            {
                return;
            }

            _refreshTimer = RefreshInterval;
            SchedulePromotions();
            DrainPromoteBudget(PromoteBudgetPerFrame);
            FlushTerrainIfDirty();
        }

        /// <summary>
        /// Enables trunk colliders on live streamed trees within <paramref name="radius"/> of
        /// <paramref name="worldPos"/> (vehicles / harvester heads that sit away from the player LOD).
        /// Does not promote new trees — call <see cref="TryPromoteNearRay"/> first when needed.
        /// </summary>
        public void EnsurePhysicsNear(Vector3 worldPos, float radius)
        {
            if (_live.Count == 0 || radius <= 0.01f)
            {
                return;
            }

            float enableSqr = radius * radius;
            for (int i = 0; i < _live.Count; i++)
            {
                LiveChop live = _live[i];
                if (live.Felled || live.Chop == null || live.PhysicsEnabled)
                {
                    continue;
                }

                float dx = live.FlatX - worldPos.x;
                float dz = live.FlatZ - worldPos.z;
                if ((dx * dx + dz * dz) > enableSqr)
                {
                    continue;
                }

                live.Chop.SetPhysicsEnabled(true);
                live.PhysicsEnabled = true;
                _live[i] = live;
            }
        }

        /// <summary>
        /// Instant on-demand promotion if the player aims at a terrain tree before the periodic tick runs.
        /// Cap at one closest candidate so aiming cannot sync-Instantiate a whole stand.
        /// </summary>
        public bool TryPromoteNearRay(Ray ray, float maxDistance)
        {
            EnsureRuntimeTerrain();
            if (_instances == null || terrain == null || terrain.terrainData == null)
            {
                return false;
            }

            BeginFrameBudget();

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            Vector3 probeCenter = ray.origin + ray.direction * (maxDistance * 0.5f);
            float searchRadius = maxDistance + 3.5f;

            QueryGrid(probeCenter.x, probeCenter.z, searchRadius, _queryBuffer);

            int bestIdx = -1;
            float bestDist = float.MaxValue;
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
                float sqr = dx * dx + dz * dz;
                if (sqr > searchRadius * searchRadius)
                {
                    continue;
                }

                // Prefer trees near the aim ray, not just the midpoint blob.
                Vector3 treePos = new Vector3(wx, ray.origin.y, wz);
                float rayDist = DistancePointToRay(treePos, ray);
                float score = sqr + rayDist * rayDist * 4f;
                if (score < bestDist)
                {
                    bestDist = score;
                    bestIdx = idx;
                }
            }

            bool promotedAny = false;
            if (bestIdx >= 0 && _promotedThisFrame < MaxRayPromotePerCall)
            {
                if (Promote(bestIdx, origin, size))
                {
                    promotedAny = true;
                }
            }
            else if (bestIdx >= 0)
            {
                EnqueuePromote(bestIdx);
            }

            FlushTerrainIfDirty();
            return promotedAny;
        }

        public int[] GetFelledTerrainIndices()
        {
            int[] result = new int[_felledTerrainIndices.Count];
            _felledTerrainIndices.CopyTo(result);
            Array.Sort(result);
            return result;
        }

        /// <summary>World XZ of a terrain tree instance (for map live-progress culling).</summary>
        public bool TryGetInstanceWorldXZ(int index, out float wx, out float wz)
        {
            EnsureRuntimeTerrain();
            wx = 0f;
            wz = 0f;
            if (_instances == null || terrain == null || index < 0 || index >= _instances.Length)
            {
                return false;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            TreeInstance inst = _instances[index];
            wx = origin.x + inst.position.x * size.x;
            wz = origin.z + inst.position.z * size.z;
            return true;
        }

        public bool IsTerrainTreeFelled(int index) => _felledTerrainIndices.Contains(index);

        public void ApplyLoadedState(int[] felledIndices, int totalFelled, int totalLogs)
        {
            EnsureRuntimeTerrain();
            ReleaseAllLiveTrees(restoreStanding: true);
            ClearPending();
            _felledTerrainIndices.Clear();

            if (_instances != null && felledIndices != null)
            {
                ForestRenderOptimizer optimizer = ForestRenderOptimizer.Instance;
                optimizer?.ResetAllHidden();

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
                    optimizer?.SetTreeHidden(idx, true);
                }

                if (optimizer == null || !optimizer.Settings.useZoneInstancedTreeRenderer)
                {
                    terrain.terrainData.SetTreeInstances(_instances, false);
                }

                _terrainDirty = false;
            }

            _felled = Mathf.Clamp(Mathf.Max(totalFelled, _felledTerrainIndices.Count), 0, ClearGoal);
            _logs = Mathf.Max(0, totalLogs);

            if (player != null)
            {
                SchedulePromotions();
            }

            OnProgressChanged?.Invoke(_felled, _logs, null);
            OnFelledCountChanged?.Invoke(_felled);
        }

        /// <summary>
        /// Editor/smoke helper: schedule nearby promotes then drain up to <paramref name="frames"/> budgets.
        /// Reports worst single-frame promote cost so hitch regression is measurable.
        /// </summary>
        public bool SmokeMeasurePromoteHitch(int frames, out int promoted, out float worstFrameMs, out float totalMs)
        {
            EnsureFolders();
            EnsureRuntimeTerrain();
            promoted = 0;
            worstFrameMs = 0f;
            totalMs = 0f;
            if (_instances == null || player == null)
            {
                return false;
            }

            SchedulePromotions();
            var swTotal = Stopwatch.StartNew();
            for (int f = 0; f < frames; f++)
            {
                _promotedThisFrame = 0;
                _lastFrameCount = -1;
                var sw = Stopwatch.StartNew();
                int before = _live.Count;
                DrainPromoteBudget(PromoteBudgetPerFrame);
                FlushTerrainIfDirty();
                sw.Stop();
                float ms = (float)sw.Elapsed.TotalMilliseconds;
                if (ms > worstFrameMs)
                {
                    worstFrameMs = ms;
                }

                promoted += _live.Count - before;
            }

            swTotal.Stop();
            totalMs = (float)swTotal.Elapsed.TotalMilliseconds;
            return true;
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
                int matchedProto = -1;
                for (int i = 0; i < _live.Count; i++)
                {
                    LiveChop live = _live[i];
                    if (live.Object == tree.gameObject)
                    {
                        live.Felled = true;
                        matchedProto = live.PrototypeIndex;
                        _live[i] = live;
                        _felledTerrainIndices.Add(live.Index);
                        break;
                    }
                }

                Vector3 treePos = tree.transform.position;
                TerrainWearSystem.NotifyTreeCleared(treePos);

                if (matchedProto >= 0)
                {
                    BiomeTreeGroup group = ResolveBiomeTreeGroup(matchedProto, treePos.x, treePos.z);
                    if (gameManager != null)
                    {
                        ResourceYield[] bonuses = BiomeWorldTreeUtility.GetFellBonusYields(group);
                        for (int b = 0; b < bonuses.Length; b++)
                        {
                            int amount = Mathf.Max(1, bonuses[b].minAmount);
                            gameManager.AddResource(bonuses[b].itemId, amount);
                        }
                    }

                    int debrisCount = BiomeWorldTreeUtility.GetDebrisPilesOnFell(group);
                    if (debrisCount > 0)
                    {
                        ResourceNodeStreamer streamer = resourceNodeStreamer != null ? resourceNodeStreamer : ResourceNodeStreamer.Instance;
                        if (streamer != null)
                        {
                            streamer.SpawnRuntimeDebrisPiles(treePos, debrisCount);
                        }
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

        private void HandleAnyTrunkPieceCut(LogTrunk trunk, LogPiece piece)
        {
            _logs++;
            OnProgressChanged?.Invoke(_felled, _logs, null);
        }

        private void BeginFrameBudget()
        {
            int frame = Time.frameCount;
            if (frame != _lastFrameCount)
            {
                _lastFrameCount = frame;
                _promotedThisFrame = 0;
            }
        }

        private void SchedulePromotions()
        {
            EnsureRuntimeTerrain();
            if (_instances == null || terrain == null || terrain.terrainData == null || player == null)
            {
                return;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            Vector3 playerPos = player.position;
            ReleaseFarTrees(origin, size);

            if (_live.Count + _pendingPromote.Count >= MaxLive)
            {
                return;
            }

            QueryGrid(playerPos.x, playerPos.z, PromoteRadius, _queryBuffer);
            float maxSqr = PromoteRadius * PromoteRadius;
            _candidateScratch.Clear();

            for (int i = 0; i < _queryBuffer.Count; i++)
            {
                int idx = _queryBuffer[i];
                if (_liveIds.Contains(idx) || _felledTerrainIndices.Contains(idx) || _pendingSet.Contains(idx))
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
                    _candidateScratch.Add((idx, sqr));
                }
            }

            _candidateScratch.Sort((a, b) => a.sqr.CompareTo(b.sqr));
            int slots = MaxLive - _live.Count - _pendingPromote.Count;
            int limit = Mathf.Min(slots, _candidateScratch.Count);
            for (int i = 0; i < limit; i++)
            {
                EnqueuePromote(_candidateScratch[i].index);
            }
        }

        private void EnqueuePromote(int index)
        {
            if (_pendingSet.Add(index))
            {
                _pendingPromote.Add(index);
            }
        }

        private void DrainPromoteBudget(int budget)
        {
            if (_instances == null || terrain == null || terrain.terrainData == null || budget <= 0)
            {
                return;
            }

            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;

            while (_promotedThisFrame < budget && _pendingPromote.Count > 0 && _live.Count < MaxLive)
            {
                int idx = _pendingPromote[0];
                _pendingPromote.RemoveAt(0);
                _pendingSet.Remove(idx);

                if (_liveIds.Contains(idx) || _felledTerrainIndices.Contains(idx))
                {
                    continue;
                }

                if (Promote(idx, origin, size))
                {
                    _promotedThisFrame++;
                }
            }
        }

        private void FlushTerrainIfDirty()
        {
            if (!_terrainDirty || terrain == null || terrain.terrainData == null || _instances == null)
            {
                return;
            }

            ForestRenderOptimizer optimizer = ForestRenderOptimizer.Instance;
            if (optimizer != null && optimizer.Settings.useZoneInstancedTreeRenderer)
            {
                _terrainDirty = false;
                return;
            }

            terrain.terrainData.SetTreeInstances(_instances, false);
            _terrainDirty = false;
        }

        private void UpdateProximityLod()
        {
            if (player == null || _live.Count == 0)
            {
                return;
            }

            Vector2 playerFlat = new Vector2(player.position.x, player.position.z);
            float enableSqr = ColliderEnableRadius * ColliderEnableRadius;
            for (int i = 0; i < _live.Count; i++)
            {
                LiveChop live = _live[i];
                if (live.Felled || live.Chop == null)
                {
                    continue;
                }

                float dx = live.FlatX - playerFlat.x;
                float dz = live.FlatZ - playerFlat.y;
                bool wantPhysics = (dx * dx + dz * dz) <= enableSqr;
                if (wantPhysics == live.PhysicsEnabled)
                {
                    continue;
                }

                live.Chop.SetPhysicsEnabled(wantPhysics);
                live.PhysicsEnabled = wantPhysics;
                _live[i] = live;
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
                    ForestRenderOptimizer.Instance?.SetTreeHidden(live.Index, false);
                    dirty = true;
                    _terrainDirty = true;
                }

                if (live.Object != null)
                {
                    if (!live.Felled)
                    {
                        ReturnToPool(live);
                    }
                    else
                    {
                        Destroy(live.Object);
                    }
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
                    ForestRenderOptimizer.Instance?.SetTreeHidden(live.Index, false);
                    _terrainDirty = true;
                }

                if (live.Object != null)
                {
                    if (!live.Felled && restoreStanding)
                    {
                        ReturnToPool(live);
                    }
                    else
                    {
                        Destroy(live.Object);
                    }
                }
            }

            _live.Clear();
            _liveIds.Clear();
        }

        private void ClearPending()
        {
            _pendingPromote.Clear();
            _pendingSet.Clear();
        }

        private bool Promote(int index, Vector3 origin, Vector3 size)
        {
            TreeInstance inst = _instances[index];
            TreePrototype[] prototypes = terrain.terrainData.treePrototypes;
            int prototypeIndex = inst.prototypeIndex;
            GameObject visualPrefab = prototypes != null && prototypeIndex >= 0 && prototypeIndex < prototypes.Length
                ? prototypes[prototypeIndex].prefab
                : null;
            if (visualPrefab == null)
            {
                return false;
            }

            float x = origin.x + inst.position.x * size.x;
            float z = origin.z + inst.position.z * size.z;
            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + origin.y;
            Quaternion worldRot = Quaternion.Euler(0f, inst.rotation * Mathf.Rad2Deg, 0f);

            GameObject root;
            ChopableTree chop;
            bool fromPool = TryRentFromPool(prototypeIndex, out root);
            if (fromPool)
            {
                root.transform.SetParent(_folder, false);
                root.transform.SetPositionAndRotation(new Vector3(x, y, z), worldRot);
                root.SetActive(true);
                ApplyInstanceScale(root, inst.widthScale, inst.heightScale, visualPrefab.GetComponent<TreeVariantInfo>() != null);
                Transform pivotVisual = root.transform.Find("TrunkPivot");
                if (pivotVisual != null && pivotVisual.childCount > 0)
                {
                    GameObject pooledVisual = pivotVisual.GetChild(0).gameObject;
                    DisableOutlineRenderers(pooledVisual);
                    SnapVisualFootToGround(pooledVisual);
                }

                chop = root.GetComponent<ChopableTree>();
                if (chop != null)
                {
                    chop.PrepareForReuse();
                    // Re-bind keeps template definition / height stats in sync with this instance.
                    Transform pivot = root.transform.Find("TrunkPivot");
                    Rigidbody body = pivot != null ? pivot.GetComponent<Rigidbody>() : null;
                    Transform stumpT = root.transform.Find("Stump");
                    GameObject stump = stumpT != null ? stumpT.gameObject : null;
                    ChopableTree template = ResolveTemplate(visualPrefab, prototypeIndex);
                    TreeDefinition biomeDef = ResolveBiomeDefinition(prototypeIndex, x, z);
                    ResolveInstanceMetrics(visualPrefab, inst, out float worldHeight, out float trunkRadius);
                    if (stump != null)
                    {
                        float stumpScale = StumpScaleFor(visualPrefab.GetComponent<TreeVariantInfo>() != null, inst.widthScale);
                        SanitizeAndFitStump(stump, trunkRadius, stumpScale);
                        stump.SetActive(false);
                    }

                    chop.Bind(template, pivot, body, stump, worldHeight, trunkRadius, biomeDef);
                    chop.SetPhysicsEnabled(false);
                }
            }
            else
            {
                root = BuildFreshTree(visualPrefab, inst, prototypeIndex, x, y, z, worldRot, out chop);
            }

            if (root == null)
            {
                return false;
            }

            float width = inst.widthScale;
            float height = inst.heightScale;
            inst.widthScale = 0f;
            inst.heightScale = 0f;
            _instances[index] = inst;
            ForestRenderOptimizer.Instance?.SetTreeHidden(index, true);
            _terrainDirty = true;

            _live.Add(new LiveChop
            {
                Index = index,
                PrototypeIndex = prototypeIndex,
                Object = root,
                Chop = chop,
                Width = width,
                Height = height,
                FlatX = x,
                FlatZ = z,
                PhysicsEnabled = false,
                Felled = false
            });
            _liveIds.Add(index);
            return true;
        }

        private GameObject BuildFreshTree(GameObject visualPrefab, TreeInstance inst, int prototypeIndex, float x, float y, float z, Quaternion worldRot, out ChopableTree chop)
        {
            ChopableTree template = ResolveTemplate(visualPrefab, prototypeIndex);
            GameObject templateObject = template != null ? template.gameObject : null;

            GameObject root = new GameObject(visualPrefab.name);
            root.layer = templateObject != null ? templateObject.layer : 0;
            root.transform.SetParent(_folder, false);
            root.transform.SetPositionAndRotation(new Vector3(x, y, z), worldRot);

            GameObject stump = null;
            ResolveInstanceMetrics(visualPrefab, inst, out float worldHeight, out float trunkRadius);
            if (template != null)
            {
                Transform stumpSource = template.transform.Find("Stump");
                if (stumpSource != null)
                {
                    stump = Instantiate(stumpSource.gameObject, root.transform);
                    stump.name = "Stump";
                    float stumpScale = StumpScaleFor(visualPrefab.GetComponent<TreeVariantInfo>() != null, inst.widthScale);
                    SanitizeAndFitStump(stump, trunkRadius, stumpScale);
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
            DisableOutlineRenderers(visual);
            SnapVisualFootToGround(visual);

            chop = root.AddComponent<ChopableTree>();
            TreeDefinition biomeDef = ResolveBiomeDefinition(prototypeIndex, x, z);
            chop.Bind(template, pivot.transform, body, stump, worldHeight, trunkRadius, biomeDef);
            chop.SetPhysicsEnabled(false);
            return root;
        }

        private TreeDefinition ResolveBiomeDefinition(int prototypeIndex, float wx, float wz)
        {
            if (biomeTreeDefinitions == null || biomeTreeDefinitions.Length == 0)
            {
                return null;
            }

            BiomeTreeGroup group = ResolveBiomeTreeGroup(prototypeIndex, wx, wz);
            int idx = (int)group;
            if (idx >= 0 && idx < biomeTreeDefinitions.Length && biomeTreeDefinitions[idx] != null)
            {
                return biomeTreeDefinitions[idx];
            }

            if (group == BiomeTreeGroup.GoldenMaple && (int)BiomeTreeGroup.Hardwood < biomeTreeDefinitions.Length)
            {
                return biomeTreeDefinitions[(int)BiomeTreeGroup.Hardwood];
            }

            if (group == BiomeTreeGroup.Ironwood && (int)BiomeTreeGroup.AncientSequoia < biomeTreeDefinitions.Length)
            {
                return biomeTreeDefinitions[(int)BiomeTreeGroup.AncientSequoia];
            }

            return biomeTreeDefinitions[0];
        }

        private static BiomeTreeGroup ResolveBiomeTreeGroup(int prototypeIndex, float wx, float wz)
        {
            if (prototypeIndex >= 36)
            {
                return BiomeTreeGroup.CharredDead;
            }

            int treeIdx = prototypeIndex >= 0 ? prototypeIndex / 4 : 0;
            int paletteIdx = prototypeIndex >= 0 ? prototypeIndex % 4 : 0;
            BiomeType biome = WorldBiomeMap.SamplePrimaryBiome(wx, wz);
            switch (biome)
            {
                case BiomeType.BurntForest:
                    return BiomeTreeGroup.CharredDead;
                case BiomeType.SwampMoor:
                    return BiomeTreeGroup.SwampCypress;
                case BiomeType.AncientForest:
                    return DeterministicHash01(wx, wz, 0x49524F4Eu) < 0.05f
                        ? BiomeTreeGroup.Ironwood
                        : BiomeTreeGroup.AncientSequoia;
                case BiomeType.HillyHardwood:
                    // layered_cloud (4) and windswept_lean (7) yield resin in hilly hardwood
                    if (treeIdx == 4 || treeIdx == 7)
                    {
                        return BiomeTreeGroup.ResinTree;
                    }

                    // ~12% of autumn_red_gold (palette 2) hardwoods spawn as rare Golden Maple.
                    if (paletteIdx == 2 && DeterministicHash01(wx, wz, 0x474F4C44u) < 0.12f)
                    {
                        return BiomeTreeGroup.GoldenMaple;
                    }

                    return BiomeTreeGroup.Hardwood;
                case BiomeType.StonyRocky:
                    return treeIdx == 7 ? BiomeTreeGroup.ResinTree : BiomeTreeGroup.Softwood;
                default:
                    return BiomeTreeGroup.Softwood;
            }
        }

        private static float DeterministicHash01(float wx, float wz, uint salt)
        {
            unchecked
            {
                uint hx = (uint)Mathf.RoundToInt(wx * 10f);
                uint hz = (uint)Mathf.RoundToInt(wz * 10f);
                uint h = hx * 374761393u + hz * 668265263u + salt * 2147483647u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777216f;
            }
        }

        /// <summary>
        /// Legacy prototypes encode world height in heightScale; Tripo variants are authored in metres, so
        /// their height/trunk radius come from TreeVariantInfo times the instance scale.
        /// </summary>
        private static void ResolveInstanceMetrics(GameObject visualPrefab, TreeInstance inst, out float worldHeight, out float trunkRadius)
        {
            TreeVariantInfo info = visualPrefab != null ? visualPrefab.GetComponent<TreeVariantInfo>() : null;
            if (info == null)
            {
                worldHeight = inst.heightScale;
                trunkRadius = 0f;
                return;
            }

            worldHeight = info.HeightMeters * inst.heightScale;
            trunkRadius = info.TrunkRadiusMeters * inst.widthScale;
        }

        private static float StumpScaleFor(bool variant, float widthScale)
        {
            return variant ? Mathf.Max(0.3f, widthScale) : Mathf.Clamp(widthScale / 11f, 0.65f, 1.8f);
        }

        /// <summary>
        /// Hides Blender inverted-hull Outline children (broken URP silhouette → black shards).
        /// </summary>
        public static void DisableOutlineRenderers(GameObject visual)
        {
            if (visual == null)
            {
                return;
            }

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Transform walk = renderers[i].transform;
                bool outline = false;
                while (walk != null)
                {
                    if (walk.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        outline = true;
                        break;
                    }

                    walk = walk.parent;
                }

                if (outline)
                {
                    renderers[i].enabled = false;
                    renderers[i].gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Strips leftover Outline shards on a felled-tree stump and fits the mesh to the trunk radius.
        /// Old ChopTree prefabs baked scales for <c>Stump_LowPoly</c>; this re-fits after swapping to Kenney stump art.
        /// </summary>
        public static void SanitizeAndFitStump(GameObject stump, float trunkRadiusMeters, float streamerScale = 1f)
        {
            if (stump == null)
            {
                return;
            }

            DisableOutlineRenderers(stump);
            RemapStumpOutlineMaterials(stump);
            RepairStumpMaterials(stump);

            Transform fitRoot = stump.transform.childCount > 0 ? stump.transform.GetChild(0) : stump.transform;
            float targetRadius = Mathf.Max(0.12f, trunkRadiusMeters > 0.01f ? trunkRadiusMeters * 0.95f : 0.35f);

            bool wasActive = stump.activeSelf;
            stump.transform.localScale = Vector3.one;
            if (fitRoot != stump.transform)
            {
                fitRoot.localPosition = Vector3.zero;
                fitRoot.localRotation = Quaternion.identity;
                fitRoot.localScale = Vector3.one;
            }

            stump.SetActive(true);

            if (TryMeasureStumpRadius(stump.transform, out float measuredRadius) && measuredRadius > 0.001f)
            {
                float k = targetRadius / measuredRadius;
                if (fitRoot != stump.transform)
                {
                    fitRoot.localScale = Vector3.one * k;
                }
                else
                {
                    stump.transform.localScale = Vector3.one * k * Mathf.Max(0.01f, streamerScale);
                    stump.SetActive(wasActive);
                    return;
                }
            }

            stump.transform.localScale = Vector3.one * Mathf.Max(0.01f, streamerScale);
            stump.SetActive(wasActive);
        }

        private static void RemapStumpOutlineMaterials(GameObject stump)
        {
            Renderer[] renderers = stump.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled)
                {
                    continue;
                }

                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0)
                {
                    continue;
                }

                bool dirty = false;
                for (int m = 0; m < shared.Length; m++)
                {
                    Material mat = shared[m];
                    if (mat == null)
                    {
                        continue;
                    }

                    string n = mat.name;
                    if (n.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("LP_Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // Prefer an already-good bark slot on the same renderer; otherwise drop the slot.
                        Material replacement = null;
                        for (int s = 0; s < shared.Length; s++)
                        {
                            if (shared[s] == null)
                            {
                                continue;
                            }

                            string sn = shared[s].name;
                            if (sn.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                continue;
                            }

                            if (sn.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                                || sn.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0
                                || sn.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                replacement = shared[s];
                                break;
                            }
                        }

                        shared[m] = replacement != null ? replacement : shared[m];
                        dirty = replacement != null;
                    }
                }

                if (dirty)
                {
                    r.sharedMaterials = shared;
                }
            }
        }

        /// <summary>
        /// Fills missing material slots on felled-tree stumps (broken GUID → pink/magenta hexagonal cut face).
        /// Slot 0 prefers bark; remaining slots prefer a cream wood-inner so cut tops are never error-pink.
        /// </summary>
        private static void RepairStumpMaterials(GameObject stump)
        {
            Renderer[] renderers = stump.GetComponentsInChildren<Renderer>(true);
            Material bark = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || IsOutlineTransform(r.transform))
                {
                    continue;
                }

                Material[] shared = r.sharedMaterials;
                if (shared == null)
                {
                    continue;
                }

                for (int m = 0; m < shared.Length; m++)
                {
                    Material mat = shared[m];
                    if (mat == null)
                    {
                        continue;
                    }

                    string n = mat.name;
                    if (n.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    if (n.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bark = mat;
                        break;
                    }
                }

                if (bark != null)
                {
                    break;
                }
            }

            Material inner = RuntimeStumpWoodInner();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || IsOutlineTransform(r.transform))
                {
                    continue;
                }

                if (!r.enabled)
                {
                    r.enabled = true;
                }

                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0)
                {
                    r.sharedMaterials = new[] { bark != null ? bark : inner, inner };
                    continue;
                }

                bool dirty = false;
                for (int m = 0; m < shared.Length; m++)
                {
                    if (shared[m] != null)
                    {
                        continue;
                    }

                    shared[m] = m == 0 && bark != null ? bark : inner;
                    dirty = true;
                }

                if (dirty)
                {
                    r.sharedMaterials = shared;
                }
            }
        }

        private static Material _runtimeStumpWoodInner;

        private static Material RuntimeStumpWoodInner()
        {
            if (_runtimeStumpWoodInner != null)
            {
                return _runtimeStumpWoodInner;
            }

            Shader shader = Shader.Find("Standard")
                            ?? Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Unlit/Color")
                            ?? Shader.Find("Sprites/Default");
            Color cream = new Color(0.62f, 0.47f, 0.30f, 1f);
            if (shader != null)
            {
                _runtimeStumpWoodInner = new Material(shader) { name = "Mat_StumpWoodInner_Runtime" };
                if (_runtimeStumpWoodInner.HasProperty("_Color"))
                {
                    _runtimeStumpWoodInner.SetColor("_Color", cream);
                }

                if (_runtimeStumpWoodInner.HasProperty("_BaseColor"))
                {
                    _runtimeStumpWoodInner.SetColor("_BaseColor", cream);
                }
            }
            else
            {
                _runtimeStumpWoodInner = new Material(Shader.Find("Hidden/InternalErrorShader") ?? Shader.Find("Sprites/Default"))
                {
                    name = "Mat_StumpWoodInner_Runtime",
                    color = cream
                };
            }

            return _runtimeStumpWoodInner;
        }

        private static bool TryMeasureStumpRadius(Transform root, out float radius)
        {
            radius = 0f;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            Bounds total = new Bounds();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled || IsOutlineTransform(r.transform))
                {
                    continue;
                }

                if (!any)
                {
                    total = r.bounds;
                    any = true;
                }
                else
                {
                    total.Encapsulate(r.bounds);
                }
            }

            if (!any)
            {
                return false;
            }

            radius = Mathf.Max(total.extents.x, total.extents.z);
            return radius > 0.001f;
        }

        /// <summary>
        /// Shifts the visual so the trunk/bark foot sits on the pivot.
        /// Ignores Outline and prefers Trunk/Bark meshes so low foliage tips cannot lift the pivot.
        /// </summary>
        public static void SnapVisualFootToGround(GameObject visual)
        {
            if (visual == null)
            {
                return;
            }

            if (!TryMeasureFootY(visual, trunkPreferred: true, out float footWorldY)
                && !TryMeasureFootY(visual, trunkPreferred: false, out footWorldY))
            {
                return;
            }

            // Move so foot sits slightly into the terrain (2cm) relative to the visual's parent (pivot).
            Transform parent = visual.transform.parent;
            float pivotWorldY = parent != null ? parent.position.y : visual.transform.position.y;
            float delta = pivotWorldY - footWorldY - 0.02f;
            if (Mathf.Abs(delta) > 0.001f)
            {
                visual.transform.position += new Vector3(0f, delta, 0f);
            }
        }

        private static bool TryMeasureFootY(GameObject visual, bool trunkPreferred, out float footWorldY)
        {
            footWorldY = 0f;
            bool any = false;
            float minY = 0f;
            MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                Transform t = filters[i].transform;
                if (!t.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (IsOutlineTransform(t))
                {
                    continue;
                }

                MeshRenderer mr = filters[i].GetComponent<MeshRenderer>();
                if (mr != null && !mr.enabled)
                {
                    continue;
                }

                if (trunkPreferred && !LooksLikeTrunk(t, mr))
                {
                    continue;
                }

                Mesh mesh = filters[i].sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                Bounds mb = mesh.bounds;
                Vector3[] corners =
                {
                    new Vector3(mb.min.x, mb.min.y, mb.min.z),
                    new Vector3(mb.min.x, mb.min.y, mb.max.z),
                    new Vector3(mb.max.x, mb.min.y, mb.min.z),
                    new Vector3(mb.max.x, mb.min.y, mb.max.z)
                };
                for (int c = 0; c < corners.Length; c++)
                {
                    float y = t.TransformPoint(corners[c]).y;
                    if (!any || y < minY)
                    {
                        minY = y;
                        any = true;
                    }
                }
            }

            if (!any)
            {
                return false;
            }

            footWorldY = minY;
            return true;
        }

        private static bool IsOutlineTransform(Transform t)
        {
            while (t != null)
            {
                if (t.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                t = t.parent;
            }

            return false;
        }

        private static bool LooksLikeTrunk(Transform t, MeshRenderer mr)
        {
            Transform walk = t;
            while (walk != null)
            {
                string n = walk.name;
                if (n.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Stem", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                walk = walk.parent;
            }

            if (mr == null)
            {
                return false;
            }

            Material[] mats = mr.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                {
                    continue;
                }

                string mn = mats[i].name;
                if (mn.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                    || mn.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0
                    || mn.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private ChopableTree ResolveTemplate(GameObject visualPrefab, int prototypeIndex = -1)
        {
            if (chopTreePrefabs != null && prototypeIndex >= 0 && prototypeIndex < chopTreePrefabs.Length
                && chopTreePrefabs[prototypeIndex] != null)
            {
                ChopableTree mapped = chopTreePrefabs[prototypeIndex].GetComponent<ChopableTree>();
                if (mapped != null)
                {
                    return mapped;
                }
            }

            if (visualPrefab != null && chopTreePrefabs != null)
            {
                string key = visualPrefab.name.Replace("BgTree_", string.Empty);
                for (int i = 0; i < chopTreePrefabs.Length; i++)
                {
                    GameObject candidate = chopTreePrefabs[i];
                    if (candidate == null)
                    {
                        continue;
                    }

                    if (candidate.name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        ChopableTree named = candidate.GetComponent<ChopableTree>();
                        if (named != null)
                        {
                            return named;
                        }
                    }
                }
            }

            bool twisted = visualPrefab != null &&
                           (visualPrefab.name.IndexOf("Twisted", StringComparison.OrdinalIgnoreCase) >= 0
                            || visualPrefab.name.IndexOf("Dark", StringComparison.OrdinalIgnoreCase) >= 0
                            || visualPrefab.name.IndexOf("Deciduous", StringComparison.OrdinalIgnoreCase) >= 0);
            GameObject templateObject = twisted ? mahoganyPrefab : cedarPrefab;
            if (templateObject == null)
            {
                templateObject = cedarPrefab != null ? cedarPrefab : mahoganyPrefab;
            }

            return templateObject != null ? templateObject.GetComponent<ChopableTree>() : null;
        }

        private static void ApplyInstanceScale(GameObject root, float widthScale, float heightScale, bool variant)
        {
            Transform pivot = root.transform.Find("TrunkPivot");
            if (pivot != null && pivot.childCount > 0)
            {
                pivot.GetChild(0).localScale = new Vector3(widthScale, heightScale, widthScale);
            }

            Transform stump = root.transform.Find("Stump");
            if (stump != null)
            {
                float stumpScale = StumpScaleFor(variant, widthScale);
                stump.localScale = new Vector3(stumpScale, stumpScale, stumpScale);
            }
        }

        private bool TryRentFromPool(int prototypeIndex, out GameObject root)
        {
            root = null;
            if (!_pools.TryGetValue(prototypeIndex, out Stack<GameObject> stack) || stack.Count == 0)
            {
                return false;
            }

            while (stack.Count > 0)
            {
                root = stack.Pop();
                if (root != null)
                {
                    return true;
                }
            }

            return false;
        }

        private void ReturnToPool(LiveChop live)
        {
            GameObject root = live.Object;
            if (root == null)
            {
                return;
            }

            if (live.Chop != null)
            {
                live.Chop.PrepareForReuse();
            }

            if (!_pools.TryGetValue(live.PrototypeIndex, out Stack<GameObject> stack))
            {
                stack = new Stack<GameObject>(MaxPoolPerPrototype);
                _pools[live.PrototypeIndex] = stack;
            }

            if (stack.Count >= MaxPoolPerPrototype)
            {
                Destroy(root);
                return;
            }

            root.SetActive(false);
            root.transform.SetParent(_poolFolder, false);
            stack.Push(root);
        }

        private void ApplyWind(GameObject visual)
        {
            if (_windShader == null)
            {
                _windShader = Shader.Find("Deforest/FoliageWind");
            }

            if (_windShader == null)
            {
                return;
            }

            if (_windLeaf == null)
            {
                _windLeaf = new Material(_windShader) { name = "Mat_FoliageWindRuntime" };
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

                    if (source == _windLeaf)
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

            TerrainData runtimeData = RuntimeTerrainProvider.GetOrCreate(terrain);
            if (runtimeData == null)
            {
                return;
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

        private static float DistancePointToRay(Vector3 point, Ray ray)
        {
            Vector3 toPoint = point - ray.origin;
            float along = Vector3.Dot(toPoint, ray.direction);
            Vector3 closest = ray.origin + ray.direction * Mathf.Max(0f, along);
            return Vector3.Distance(point, closest);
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
