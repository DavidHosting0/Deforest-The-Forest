using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;

namespace DeforestTheForest.World
{
    /// <summary>
    /// Streams the baked, finite <see cref="WorldNodeCatalog"/> (~4,000 resource nodes).
    /// Far nodes are drawn with <see cref="Graphics.DrawMeshInstanced"/> (zero GameObjects, culled at 120 m);
    /// nodes near the player are promoted into pooled <see cref="HarvestableNode"/> objects. A harvested node is
    /// recorded in a permanent bit set and never returns (no respawn anywhere).
    /// </summary>
    public class ResourceNodeStreamer : MonoBehaviour
    {
        public const string SaveCustomStateKey = "world_nodes_v1";

        // Open-world: planar XZ render radius (altitude-stable for heli). Promote stays ahead of pop-in on foot.
        public const float RenderDistance = 900f;
        public const float PromoteRadius = 55f;
        public const float ReleaseRadius = 72f;
        public const float ColliderEnableRadius = 32f;
        public const float ColliderDisableRadius = 40f;
        public const int PromoteBudgetPerFrame = 10;
        public const int MaxLive = 220;
        public const int InstanceBatchSize = 1023;

        private const float RefreshInterval = 0.15f;
        private const float ResolveInterval = 1f;
        private const float GridCellSize = 24f;
        private const int MaxPoolPerKey = 16;

        private const byte StateDistant = 0;
        private const byte StateLive = 1;
        private const byte StateHarvested = 2;
        private const byte StateInvalid = 3;

        private sealed class RenderPart
        {
            public Mesh Mesh;
            public Material[] Materials;
            public Matrix4x4 Local;
        }

        private sealed class VisualSet
        {
            public ResourceNodeDefinition Definition;
            public int VariantIndex;
            public GameObject Template;
            public bool TemplateIsPrefab;
            public readonly List<RenderPart> Parts = new List<RenderPart>();
        }

        private sealed class DrawGroup
        {
            public RenderPart Part;
            public int[] NodeIndices;
            public Matrix4x4[] Matrices;
        }

        private sealed class LiveEntry
        {
            public int Index;
            public int Key;
            public HarvestableNode Node;
            public bool PhysicsOn;
        }

        public static ResourceNodeStreamer Instance { get; private set; }

        [SerializeField] private WorldNodeCatalog catalog;
        [SerializeField] private Transform player;
        [SerializeField] private Camera renderCamera;
        [SerializeField] private GameManager gameManager;
        [Tooltip("Draw far nodes with GPU instancing. Turn off only for debugging.")]
        [SerializeField] private bool drawDistant = true;

        private readonly Dictionary<int, VisualSet> _visuals = new Dictionary<int, VisualSet>();
        private readonly List<DrawGroup> _groups = new List<DrawGroup>();
        private readonly Dictionary<int, List<int>> _grid = new Dictionary<int, List<int>>();
        private readonly Dictionary<int, LiveEntry> _liveByIndex = new Dictionary<int, LiveEntry>();
        private readonly List<LiveEntry> _liveList = new List<LiveEntry>();
        private readonly Dictionary<int, Stack<HarvestableNode>> _pools = new Dictionary<int, Stack<HarvestableNode>>();
        private readonly Dictionary<Material, Material> _instancedMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<NodeFallbackShape, Mesh> _primitiveMeshes = new Dictionary<NodeFallbackShape, Mesh>();
        private readonly List<Material> _ownedMaterials = new List<Material>();
        private readonly List<(int index, float sqr)> _scratch = new List<(int, float)>(128);
        private readonly List<int> _pending = new List<int>(64);
        private readonly Plane[] _planes = new Plane[6];
        private readonly Matrix4x4[] _batch = new Matrix4x4[InstanceBatchSize];

        private byte[] _state;
        private bool[] _visible;
        private float[] _cullRadius;
        private BitArray _harvestedBits;
        private int _harvestedCount;
        private bool _initialized;
        private Vector2 _gridMin;
        private int _gridStride;
        private Transform _liveFolder;
        private Transform _poolFolder;
        private Camera _cachedCamera;
        private float _refreshTimer;
        private float _resolveTimer;
        private int _pendingCursor;
        private int _promotedThisFrame;
        private int _lastPromoteFrame = -1;

        public WorldNodeCatalog Catalog => catalog;
        public int TotalNodeCount => catalog != null ? catalog.Count : 0;
        public int HarvestedCount => _harvestedCount;
        public int LiveCount => _liveList.Count;
        public bool IsInitialized => _initialized;

        /// <summary>Raised when a node is permanently cleared: (world position, cleared-ground radius in metres, node index).</summary>
        public event Action<Vector3, float, int> OnNodeCleared;

        /// <summary>Static mirror of <see cref="OnNodeCleared"/> so TerrainWearSystem can subscribe without a scene reference.</summary>
        public static event Action<Vector3, float, int> AnyNodeCleared;

        public event Action<int, int> OnHarvestedCountChanged;

        public void SetCatalog(WorldNodeCatalog value)
        {
            catalog = value;
        }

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

            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null)
                {
                    Destroy(_ownedMaterials[i]);
                }
            }

            foreach (KeyValuePair<Material, Material> pair in _instancedMaterials)
            {
                if (pair.Value != null)
                {
                    Destroy(pair.Value);
                }
            }
        }

        private void Start()
        {
            EnsureInitialized();
            ResolveReferences(true);
        }

        private void Update()
        {
            if (!_initialized)
            {
                return;
            }

            _resolveTimer -= Time.unscaledDeltaTime;
            if (_resolveTimer <= 0f)
            {
                ResolveReferences(false);
                _resolveTimer = ResolveInterval;
            }

            if (player == null)
            {
                return;
            }

            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = RefreshInterval;
                RefreshStreaming(player.position);
            }

            PromotePending(player.position);
        }

        private void LateUpdate()
        {
            if (!_initialized || !drawDistant)
            {
                return;
            }

            DrawDistantNodes();
        }

        // ---- persistence (world_nodes_v1) ----

        public bool IsHarvested(int nodeIndex)
        {
            return _harvestedBits != null && nodeIndex >= 0 && nodeIndex < _harvestedBits.Length && _harvestedBits[nodeIndex];
        }

        /// <summary>Packed harvested bits, always <see cref="WorldNodeCatalog.MaxNodes"/> bits (512 bytes).</summary>
        public byte[] ExportBits()
        {
            EnsureInitialized();
            BitArray padded = new BitArray(WorldNodeCatalog.MaxNodes);
            if (_harvestedBits != null)
            {
                int n = Mathf.Min(_harvestedBits.Length, padded.Length);
                for (int i = 0; i < n; i++)
                {
                    padded[i] = _harvestedBits[i];
                }
            }

            return WorldNodeCatalog.BitsToBytes(padded);
        }

        public string ExportStateBase64()
        {
            return Convert.ToBase64String(ExportBits());
        }

        /// <summary>Replaces the harvested set with a loaded save. Pass null/empty for a fresh game.</summary>
        public void ApplyLoadedBits(byte[] bytes)
        {
            if (!EnsureInitialized())
            {
                return;
            }

            _harvestedBits = WorldNodeCatalog.BitsFromBytes(bytes, _state.Length);
            _harvestedCount = WorldNodeCatalog.CountSetBits(_harvestedBits);

            for (int i = _liveList.Count - 1; i >= 0; i--)
            {
                LiveEntry entry = _liveList[i];
                if (_harvestedBits[entry.Index])
                {
                    ReleaseLive(entry);
                }
            }

            for (int i = 0; i < _state.Length; i++)
            {
                if (_state[i] == StateInvalid)
                {
                    continue;
                }

                if (_harvestedBits[i])
                {
                    _state[i] = StateHarvested;
                }
                else if (_state[i] == StateHarvested)
                {
                    _state[i] = StateDistant;
                }
            }

            _pending.Clear();
            _pendingCursor = 0;
            OnHarvestedCountChanged?.Invoke(_harvestedCount, _state.Length);
        }

        public void ApplyStateBase64(string base64)
        {
            byte[] bytes = null;
            if (!string.IsNullOrEmpty(base64))
            {
                try
                {
                    bytes = Convert.FromBase64String(base64);
                }
                catch (FormatException)
                {
                    bytes = null;
                }
            }

            ApplyLoadedBits(bytes);
        }

        // ---- initialization ----

        private bool EnsureInitialized()
        {
            if (_initialized)
            {
                return true;
            }

            if (catalog == null || catalog.Count == 0)
            {
                return false;
            }

            int count = catalog.Count;
            _state = new byte[count];
            _visible = new bool[count];
            _cullRadius = new float[count];
            _harvestedBits = new BitArray(count);

            EnsureFolders();
            BuildVisualsAndGroups();
            BuildGrid();
            _initialized = true;
            return true;
        }

        private void EnsureFolders()
        {
            if (_liveFolder == null)
            {
                _liveFolder = new GameObject("NodesInReach").transform;
                _liveFolder.SetParent(transform, false);
            }

            if (_poolFolder == null)
            {
                _poolFolder = new GameObject("NodePool").transform;
                _poolFolder.SetParent(transform, false);
                _poolFolder.gameObject.SetActive(false);
            }
        }

        private void ResolveReferences(bool force)
        {
            if (player == null)
            {
                FirstPersonController fpc = FindFirstObjectByType<FirstPersonController>();
                if (fpc != null)
                {
                    player = fpc.transform;
                }
            }

            if (player != null)
            {
                HarvestableNode.PlayerTransform = player;
            }

            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
            }

            if (renderCamera != null)
            {
                _cachedCamera = renderCamera;
            }
            else if (force || _cachedCamera == null)
            {
                _cachedCamera = Camera.main;
            }
        }

        private static int VisualKey(int definitionIndex, int variantIndex)
        {
            return (definitionIndex << 8) | variantIndex;
        }

        private void BuildVisualsAndGroups()
        {
            NodeRecord[] nodes = catalog.Nodes;
            Dictionary<int, List<int>> nodesByKey = new Dictionary<int, List<int>>();

            for (int i = 0; i < nodes.Length; i++)
            {
                ResourceNodeDefinition def = catalog.GetDefinition(nodes[i].DefinitionIndex);
                if (def == null)
                {
                    _state[i] = StateInvalid;
                    continue;
                }

                int variantCount = Mathf.Max(1, def.VariantCount);
                int variant = Mathf.Min(nodes[i].VariantIndex, variantCount - 1);
                int key = VisualKey(nodes[i].DefinitionIndex, variant);
                if (!nodesByKey.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    nodesByKey[key] = list;
                }

                list.Add(i);
                _cullRadius[i] = Mathf.Max(0.5f, (def.VisualRadius + def.VisualHeight * 0.35f) * nodes[i].Scale * def.CullRadiusMultiplier);
            }

            foreach (KeyValuePair<int, List<int>> pair in nodesByKey)
            {
                int defIndex = pair.Key >> 8;
                int variantIndex = pair.Key & 0xFF;
                VisualSet set = BuildVisualSet(catalog.GetDefinition(defIndex), variantIndex);
                _visuals[pair.Key] = set;

                List<int> list = pair.Value;
                for (int p = 0; p < set.Parts.Count; p++)
                {
                    RenderPart part = set.Parts[p];
                    DrawGroup group = new DrawGroup
                    {
                        Part = part,
                        NodeIndices = list.ToArray(),
                        Matrices = new Matrix4x4[list.Count]
                    };

                    for (int k = 0; k < list.Count; k++)
                    {
                        NodeRecord r = nodes[list[k]];
                        Matrix4x4 world = Matrix4x4.TRS(r.Position, Quaternion.Euler(0f, r.Yaw, 0f), Vector3.one * r.Scale);
                        group.Matrices[k] = world * part.Local;
                    }

                    _groups.Add(group);
                }
            }
        }

        private VisualSet BuildVisualSet(ResourceNodeDefinition def, int variantIndex)
        {
            VisualSet set = new VisualSet { Definition = def, VariantIndex = variantIndex };
            NodeVisualVariant variant = default;
            bool hasVariant = def.Variants != null && variantIndex < def.Variants.Length;
            if (hasVariant)
            {
                variant = def.Variants[variantIndex];
            }

            if (hasVariant && variant.prefab != null)
            {
                set.Template = variant.prefab;
                set.TemplateIsPrefab = true;
                CollectPrefabParts(variant.prefab, set.Parts);
            }

            if (set.Parts.Count == 0)
            {
                set.TemplateIsPrefab = false;
                Color tint = hasVariant ? variant.fallbackColor : Color.clear;
                if (tint.a < 0.01f)
                {
                    tint = new Color(0.5f, 0.5f, 0.45f, 1f);
                }

                Material mat = HarvestableNode.CreateTintMaterial(tint, true);
                _ownedMaterials.Add(mat);
                Mesh mesh = GetPrimitiveMesh(def.FallbackShape);
                set.Parts.Add(new RenderPart
                {
                    Mesh = mesh,
                    Materials = new[] { mat },
                    Local = FallbackLocalMatrix(def)
                });

                set.Template = BuildFallbackTemplate(def, mesh, mat);
            }

            return set;
        }

        private void CollectPrefabParts(GameObject prefab, List<RenderPart> parts)
        {
            Transform root = prefab.transform;
            HashSet<Renderer> lod0 = null;
            LODGroup lodGroup = prefab.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods.Length > 0 && lods[0].renderers != null)
                {
                    lod0 = new HashSet<Renderer>(lods[0].renderers);
                }
            }

            MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer r = renderers[i];
                if (lod0 != null && !lod0.Contains(r))
                {
                    continue;
                }

                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                {
                    continue;
                }

                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0)
                {
                    continue;
                }

                Material[] mats = new Material[shared.Length];
                for (int m = 0; m < shared.Length; m++)
                {
                    mats[m] = GetInstancedMaterial(shared[m]);
                }

                parts.Add(new RenderPart
                {
                    Mesh = mf.sharedMesh,
                    Materials = mats,
                    Local = RelativeMatrix(r.transform, root)
                });
            }
        }

        private static Matrix4x4 RelativeMatrix(Transform t, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity;
            Transform c = t;
            while (c != null && c != root)
            {
                m = Matrix4x4.TRS(c.localPosition, c.localRotation, c.localScale) * m;
                c = c.parent;
            }

            return m;
        }

        private Material GetInstancedMaterial(Material source)
        {
            if (source == null)
            {
                source = HarvestableNode.CreateTintMaterial(Color.magenta, true);
                _ownedMaterials.Add(source);
                return source;
            }

            if (source.enableInstancing)
            {
                return source;
            }

            if (!_instancedMaterials.TryGetValue(source, out Material clone))
            {
                clone = new Material(source) { name = source.name + "_Instanced", enableInstancing = true };
                _instancedMaterials[source] = clone;
            }

            return clone;
        }

        private Mesh GetPrimitiveMesh(NodeFallbackShape shape)
        {
            if (_primitiveMeshes.TryGetValue(shape, out Mesh mesh) && mesh != null)
            {
                return mesh;
            }

            PrimitiveType type;
            switch (shape)
            {
                case NodeFallbackShape.Cube: type = PrimitiveType.Cube; break;
                case NodeFallbackShape.Capsule: type = PrimitiveType.Capsule; break;
                case NodeFallbackShape.Cylinder: type = PrimitiveType.Cylinder; break;
                default: type = PrimitiveType.Sphere; break;
            }

            GameObject temp = GameObject.CreatePrimitive(type);
            mesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            _primitiveMeshes[shape] = mesh;
            return mesh;
        }

        private static Vector3 FallbackScale(ResourceNodeDefinition def)
        {
            float d = def.VisualRadius * 2f;
            float h = def.VisualHeight;
            switch (def.FallbackShape)
            {
                case NodeFallbackShape.Capsule:
                case NodeFallbackShape.Cylinder:
                    return new Vector3(d, h * 0.5f, d);
                default:
                    return new Vector3(d, h, d);
            }
        }

        private static Matrix4x4 FallbackLocalMatrix(ResourceNodeDefinition def)
        {
            return Matrix4x4.TRS(new Vector3(0f, def.VisualHeight * 0.5f, 0f), Quaternion.identity, FallbackScale(def));
        }

        private GameObject BuildFallbackTemplate(ResourceNodeDefinition def, Mesh mesh, Material material)
        {
            GameObject root = new GameObject("Node_" + def.NodeId + "_Fallback");
            root.transform.SetParent(_poolFolder, false);

            GameObject visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, def.VisualHeight * 0.5f, 0f);
            visual.transform.localScale = FallbackScale(def);
            visual.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = visual.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            return root;
        }

        private void BuildGrid()
        {
            catalog.GetPlanarBounds(out Vector2 min, out Vector2 max);
            _gridMin = min;
            _gridStride = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / GridCellSize) + 2);
            NodeRecord[] nodes = catalog.Nodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (_state[i] == StateInvalid)
                {
                    continue;
                }

                int key = CellKey(nodes[i].Position.x, nodes[i].Position.z);
                if (!_grid.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>(8);
                    _grid[key] = list;
                }

                list.Add(i);
            }
        }

        private int CellX(float x)
        {
            return Mathf.FloorToInt((x - _gridMin.x) / GridCellSize) + 1;
        }

        private int CellZ(float z)
        {
            return Mathf.FloorToInt((z - _gridMin.y) / GridCellSize) + 1;
        }

        private int CellKey(float x, float z)
        {
            return CellX(x) + CellZ(z) * _gridStride;
        }

        // ---- distant instanced rendering ----

        private void DrawDistantNodes()
        {
            Camera cam = _cachedCamera != null ? _cachedCamera : Camera.main;
            if (cam == null)
            {
                return;
            }

            Vector3 camPos = cam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cam, _planes);
            NodeRecord[] nodes = catalog.Nodes;

            for (int i = 0; i < nodes.Length; i++)
            {
                if (_state[i] != StateDistant)
                {
                    _visible[i] = false;
                    continue;
                }

                Vector3 p = nodes[i].Position;
                float dx = p.x - camPos.x;
                float dz = p.z - camPos.z;
                float radius = _cullRadius[i];
                float limit = RenderDistance + radius;
                if (dx * dx + dz * dz > limit * limit)
                {
                    _visible[i] = false;
                    continue;
                }

                bool inside = true;
                for (int pl = 0; pl < 6; pl++)
                {
                    if (_planes[pl].GetDistanceToPoint(p) < -radius)
                    {
                        inside = false;
                        break;
                    }
                }

                _visible[i] = inside;
            }

            for (int g = 0; g < _groups.Count; g++)
            {
                DrawGroup group = _groups[g];
                int[] idx = group.NodeIndices;
                int count = 0;
                for (int k = 0; k < idx.Length; k++)
                {
                    if (!_visible[idx[k]])
                    {
                        continue;
                    }

                    _batch[count++] = group.Matrices[k];
                    if (count == InstanceBatchSize)
                    {
                        FlushBatch(group.Part, count);
                        count = 0;
                    }
                }

                if (count > 0)
                {
                    FlushBatch(group.Part, count);
                }
            }
        }

        private void FlushBatch(RenderPart part, int count)
        {
            int subMeshes = part.Mesh.subMeshCount;
            for (int s = 0; s < subMeshes; s++)
            {
                Material mat = part.Materials[Mathf.Min(s, part.Materials.Length - 1)];
                if (mat == null)
                {
                    continue;
                }

                Graphics.DrawMeshInstanced(part.Mesh, s, mat, _batch, count, null, ShadowCastingMode.On, true, 0);
            }
        }

        // ---- proximity promotion pool ----

        private void RefreshStreaming(Vector3 playerPos)
        {
            for (int i = _liveList.Count - 1; i >= 0; i--)
            {
                LiveEntry entry = _liveList[i];
                if (entry.Node == null)
                {
                    DropEntry(entry);
                    continue;
                }

                if (entry.Node.IsDepleted)
                {
                    continue;
                }

                float sqr = PlanarSqr(entry.Node.transform.position, playerPos);
                if (sqr > ReleaseRadius * ReleaseRadius)
                {
                    ReleaseLive(entry);
                    continue;
                }

                bool wantPhysics = entry.PhysicsOn
                    ? sqr <= ColliderDisableRadius * ColliderDisableRadius
                    : sqr <= ColliderEnableRadius * ColliderEnableRadius;
                if (wantPhysics != entry.PhysicsOn)
                {
                    entry.PhysicsOn = wantPhysics;
                    entry.Node.SetPhysicsEnabled(wantPhysics);
                }
            }

            _scratch.Clear();
            NodeRecord[] nodes = catalog.Nodes;
            int minX = CellX(playerPos.x - PromoteRadius);
            int maxX = CellX(playerPos.x + PromoteRadius);
            int minZ = CellZ(playerPos.z - PromoteRadius);
            int maxZ = CellZ(playerPos.z + PromoteRadius);
            float promoteSqr = PromoteRadius * PromoteRadius;
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    if (!_grid.TryGetValue(cx + cz * _gridStride, out List<int> cell))
                    {
                        continue;
                    }

                    for (int k = 0; k < cell.Count; k++)
                    {
                        int idx = cell[k];
                        if (_state[idx] != StateDistant)
                        {
                            continue;
                        }

                        float sqr = PlanarSqr(nodes[idx].Position, playerPos);
                        if (sqr <= promoteSqr)
                        {
                            _scratch.Add((idx, sqr));
                        }
                    }
                }
            }

            _scratch.Sort((a, b) => a.sqr.CompareTo(b.sqr));
            _pending.Clear();
            _pendingCursor = 0;
            for (int i = 0; i < _scratch.Count; i++)
            {
                _pending.Add(_scratch[i].index);
            }
        }

        private void PromotePending(Vector3 playerPos)
        {
            if (_pendingCursor >= _pending.Count)
            {
                return;
            }

            if (_lastPromoteFrame != Time.frameCount)
            {
                _lastPromoteFrame = Time.frameCount;
                _promotedThisFrame = 0;
            }

            NodeRecord[] nodes = catalog.Nodes;
            float promoteSqr = PromoteRadius * PromoteRadius * 1.21f;
            while (_pendingCursor < _pending.Count
                && _promotedThisFrame < PromoteBudgetPerFrame
                && _liveList.Count < MaxLive)
            {
                int idx = _pending[_pendingCursor++];
                if (_state[idx] != StateDistant)
                {
                    continue;
                }

                if (PlanarSqr(nodes[idx].Position, playerPos) > promoteSqr)
                {
                    continue;
                }

                if (Promote(idx, playerPos))
                {
                    _promotedThisFrame++;
                }
            }
        }

        private bool Promote(int index, Vector3 playerPos)
        {
            NodeRecord r = catalog.Nodes[index];
            ResourceNodeDefinition def = catalog.GetDefinition(r.DefinitionIndex);
            if (def == null)
            {
                return false;
            }

            int variantCount = Mathf.Max(1, def.VariantCount);
            int variant = Mathf.Min(r.VariantIndex, variantCount - 1);
            int key = VisualKey(r.DefinitionIndex, variant);
            if (!_visuals.TryGetValue(key, out VisualSet set))
            {
                return false;
            }

            HarvestableNode node = AcquireNode(key, set, def);
            if (node == null)
            {
                return false;
            }

            Transform t = node.transform;
            t.SetParent(_liveFolder, false);
            t.SetPositionAndRotation(r.Position, Quaternion.Euler(0f, r.Yaw, 0f));
            t.localScale = Vector3.one * r.Scale;
            node.gameObject.SetActive(true);
            node.Bind(def, index, variant, r.Scale, gameManager);
            node.OnDepleted += HandleNodeDepleted;
            node.OnReleaseReady += HandleNodeReleaseReady;

            bool physics = PlanarSqr(r.Position, playerPos) <= ColliderEnableRadius * ColliderEnableRadius;
            node.SetPhysicsEnabled(physics);

            LiveEntry entry = new LiveEntry { Index = index, Key = key, Node = node, PhysicsOn = physics };
            _liveByIndex[index] = entry;
            _liveList.Add(entry);
            _state[index] = StateLive;
            return true;
        }

        private HarvestableNode AcquireNode(int key, VisualSet set, ResourceNodeDefinition def)
        {
            if (_pools.TryGetValue(key, out Stack<HarvestableNode> pool))
            {
                while (pool.Count > 0)
                {
                    HarvestableNode pooled = pool.Pop();
                    if (pooled != null)
                    {
                        return pooled;
                    }
                }
            }

            if (set.Template == null)
            {
                return null;
            }

            GameObject go = Instantiate(set.Template, _poolFolder, false);
            go.name = "Node_" + def.NodeId + "_" + def.GetVariantKey(set.VariantIndex);
            if (go.GetComponentInChildren<Collider>(true) == null)
            {
                CapsuleCollider cc = go.AddComponent<CapsuleCollider>();
                float radius = Mathf.Max(0.2f, def.VisualRadius);
                cc.radius = radius;
                cc.height = Mathf.Max(def.VisualHeight, radius * 2f);
                cc.center = new Vector3(0f, cc.height * 0.5f, 0f);
            }

            HarvestableNode node = go.GetComponent<HarvestableNode>();
            if (node == null)
            {
                node = go.AddComponent<HarvestableNode>();
            }

            return node;
        }

        private void HandleNodeDepleted(HarvestableNode node)
        {
            int index = node.NodeIndex;
            if (index < 0 || index >= _state.Length)
            {
                return;
            }

            if (!_harvestedBits[index])
            {
                _harvestedBits[index] = true;
                _harvestedCount++;
            }

            _state[index] = StateHarvested;

            ResourceNodeDefinition def = node.Definition;
            float radius = def != null ? def.ClearedGroundRadius * Mathf.Clamp(node.NodeScale, 0.7f, 1.6f) : 2f;
            Vector3 pos = catalog.Nodes[index].Position;
            OnNodeCleared?.Invoke(pos, radius, index);
            AnyNodeCleared?.Invoke(pos, radius, index);
            OnHarvestedCountChanged?.Invoke(_harvestedCount, _state.Length);
        }

        public void SpawnRuntimeDebrisPiles(Vector3 center, int count)
        {
            if (count <= 0 || !_initialized)
            {
                return;
            }

            VisualSet debrisSet = null;
            foreach (VisualSet set in _visuals.Values)
            {
                if (set.Definition != null && set.Definition.NodeType == ResourceNodeType.DebrisBarkPile)
                {
                    debrisSet = set;
                    break;
                }
            }

            if (debrisSet == null)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.1f + (center.x + center.z) * 0.1f;
                float px = center.x + Mathf.Cos(angle) * 2.2f;
                float pz = center.z + Mathf.Sin(angle) * 2.2f;
                float py = WorldTerrainQuery.GetGroundHeight(px, pz);
                if (float.IsNaN(py))
                {
                    py = center.y;
                }

                HarvestableNode node = AcquireNode(VisualKey(0, debrisSet.VariantIndex), debrisSet, debrisSet.Definition);
                if (node == null)
                {
                    continue;
                }

                Transform t = node.transform;
                t.SetParent(_liveFolder, false);
                t.SetPositionAndRotation(new Vector3(px, py, pz), Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f));
                t.localScale = Vector3.one;
                node.gameObject.SetActive(true);
                node.Bind(debrisSet.Definition, -1, debrisSet.VariantIndex, 1f, gameManager);
                node.OnDepleted -= HandleNodeDepleted;
                node.OnReleaseReady -= HandleNodeReleaseReady;
                node.OnDepleted += HandleNodeDepleted;
                node.OnReleaseReady += HandleNodeReleaseReady;
                node.SetPhysicsEnabled(true);
            }
        }

        private void HandleNodeReleaseReady(HarvestableNode node)
        {
            if (node == null)
            {
                return;
            }

            if (node.NodeIndex < 0)
            {
                node.ResetForPool();
                Destroy(node.gameObject);
                return;
            }

            if (_liveByIndex.TryGetValue(node.NodeIndex, out LiveEntry entry) && entry.Node == node)
            {
                ReleaseLive(entry);
            }
        }

        private void ReleaseLive(LiveEntry entry)
        {
            HarvestableNode node = entry.Node;
            DropEntry(entry);
            if (entry.Index >= 0 && entry.Index < _state.Length && _state[entry.Index] == StateLive)
            {
                _state[entry.Index] = _harvestedBits[entry.Index] ? StateHarvested : StateDistant;
            }

            if (node == null)
            {
                return;
            }

            node.ResetForPool();
            node.gameObject.SetActive(false);
            node.transform.SetParent(_poolFolder, false);

            if (!_pools.TryGetValue(entry.Key, out Stack<HarvestableNode> pool))
            {
                pool = new Stack<HarvestableNode>();
                _pools[entry.Key] = pool;
            }

            if (pool.Count < MaxPoolPerKey)
            {
                pool.Push(node);
            }
            else
            {
                Destroy(node.gameObject);
            }
        }

        private void DropEntry(LiveEntry entry)
        {
            _liveByIndex.Remove(entry.Index);
            _liveList.Remove(entry);
        }

        private static float PlanarSqr(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
