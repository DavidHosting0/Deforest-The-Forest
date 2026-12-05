using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// A whole felled trunk lying in the world. Too heavy to carry: it has to be bucked into N <see cref="LogPiece"/>s
    /// (axe, chainsaw, harvester, trunk cutter) or hauled whole by long-log machines (<see cref="ITrunkHaulable"/>).
    /// The trunk axis is local +Z; the prefab pivot is the centre of the trunk.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class LogTrunk : MonoBehaviour, IChoppable, ISellable, ITrunkHaulable
    {
        private static readonly HashSet<LogTrunk> ActiveSet = new HashSet<LogTrunk>();
        private static Material _guideMaterial;

        [Header("Definition")]
        [SerializeField] private TreeDefinition definition;
        [Tooltip("Used when no TreeDefinition is assigned or its tree id is not a catalog species.")]
        [SerializeField] private WoodSpeciesId fallbackSpecies = WoodSpeciesId.Softwood;
        [Tooltip("LogPiece_<Species>.prefab spawned for every cut. Falls back to TreeDefinition.LogPiecePrefab.")]
        [SerializeField] private GameObject logPiecePrefab;

        [Header("Components")]
        [SerializeField] private Rigidbody trunkRigidbody;
        [Tooltip("Child holding the mesh. Its Z scale follows the remaining length, XY the radius scale.")]
        [SerializeField] private Transform visualRoot;
        [Tooltip("Trunk axis offset from the pivot in local space (from <AssetName>_collider.json).")]
        [SerializeField] private Vector3 axisLocalOffset = Vector3.zero;

        [Header("Feedback")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private float vfxLifetime = 2f;
        [SerializeField] private Color cutGuideColor = new Color(1f, 0.82f, 0.25f, 1f);
        [SerializeField] private float cutGuideSeconds = 3f;

        private WoodSpeciesSpec _spec;
        private bool _hasSpec;
        private int _totalPieces;
        private int _remainingPieces;
        private float _radiusScale = 1f;
        private float _cutWork;
        private int _cutsCompleted;
        private int _cutEnd = 1;
        private bool _initialized;
        private bool _isSold;
        private bool _finished;
        private Transform _anchor;
        private bool _kinematicDrag;
        private int _dragEnd = 1;
        private Transform _lod1Root;
        private Vector3 _visualBaseScale = Vector3.one;
        private Vector3 _lod1BaseScale = Vector3.one;
        private Coroutine _sleepMonitor;
        private Coroutine _guideRoutine;
        private readonly List<Transform> _guides = new List<Transform>();
        private Collider[] _colliders;
        /// <summary>0=X, 1=Y, 2=Z — mesh local long axis after optional align. Length scale applies on this axis.</summary>
        private int _meshLengthAxis = 2;
        private bool _visualPrepared;

        public static IReadOnlyCollection<LogTrunk> ActiveTrunks => ActiveSet;

        public static event Action<LogTrunk, LogPiece> AnyPieceCut;
        public static event Action<LogTrunk> AnyTrunkFullyBucked;
        /// <summary>Player-facing hint (HUD / floating text). Raised when a hit is rejected.</summary>
        public static event Action<LogTrunk, string> HintRaised;

        public event Action<LogTrunk, LogPiece> OnPieceCut;
        public event Action<LogTrunk> OnFullyBucked;
        public event Action<LogTrunk> OnTrunkSold;

        public TreeDefinition Definition => definition;
        public WoodSpeciesSpec Spec => _spec;
        public bool HasSpec => _hasSpec;
        public string SpeciesId => _hasSpec ? _spec.TreeId : string.Empty;
        public WoodSpeciesId Species => _spec.Id;
        public int TotalPieces => _totalPieces;
        public int RemainingPieces => _remainingPieces;
        public int CutsCompleted => _cutsCompleted;
        public int CutsRemaining => Mathf.Max(0, _remainingPieces - 1);
        public float RadiusScale => _radiusScale;
        public float CutProgress => CurrentCutWorkRequired > 0f ? Mathf.Clamp01(_cutWork / CurrentCutWorkRequired) : 0f;
        public float CurrentCutWorkRequired => _hasSpec ? _spec.CutSecondsPerCut * _radiusScale * _radiusScale : 1f;
        public float PieceWeightKg => _hasSpec ? _spec.ComputePieceWeightKg(_radiusScale) : 0f;
        public float CurrentWeightKg => PieceWeightKg * _remainingPieces;
        public float CurrentLengthMeters => _hasSpec ? _remainingPieces * _spec.PieceLengthMeters : 0f;
        public float DiameterMeters => _hasSpec ? _spec.TrunkDiameterMeters * _radiusScale : 0f;
        public Rigidbody Body => trunkRigidbody;
        public Transform HaulTransform => transform;
        public bool IsAttachedToVehicle => _anchor != null;
        public bool CanBeHauled => !_isSold && !_finished && _remainingPieces > 0;
        public bool CanBeChopped => _initialized && !_isSold && !_finished && _remainingPieces >= 2 && _anchor == null;
        public bool IsSold => _isSold;

        public string DisplayName => _hasSpec ? _spec.NameEn + " Trunk" : "Wood Trunk";
        public bool CanBeSold => !_isSold && !_finished && _remainingPieces > 0;

        private void Awake()
        {
            CacheComponents();
            if (!_initialized)
            {
                Initialize(definition, 0, 1f);
            }
        }

        private void OnEnable()
        {
            ActiveSet.Add(this);
            StartSleepMonitor();
        }

        private void OnDisable()
        {
            ActiveSet.Remove(this);
            _sleepMonitor = null;
        }

        private void OnCollisionEnter(Collision collision)
        {
            StartSleepMonitor();
        }

        private void CacheComponents()
        {
            if (trunkRigidbody == null)
            {
                trunkRigidbody = GetComponent<Rigidbody>();
            }

            if (visualRoot == null)
            {
                visualRoot = transform.Find("Mesh");
            }

            if (visualRoot != null)
            {
                _visualBaseScale = visualRoot.localScale;
            }

            _lod1Root = transform.Find("Mesh_LOD1");
            if (_lod1Root != null)
            {
                _lod1BaseScale = _lod1Root.localScale;
            }

            _colliders = GetComponentsInChildren<Collider>(true);
        }

        /// <summary>Creates the trunk state. <paramref name="pieceCount"/> &lt;= 0 uses the species default.</summary>
        public void Initialize(TreeDefinition treeDefinition, int pieceCount, float radiusScale)
        {
            if (trunkRigidbody == null)
            {
                CacheComponents();
            }

            definition = treeDefinition != null ? treeDefinition : definition;
            if (!WoodSpeciesCatalog.TryGet(definition, out _spec) && !WoodSpeciesCatalog.TryGet(fallbackSpecies, out _spec))
            {
                Debug.LogWarning("[LogTrunk] No wood species resolved for " + name, this);
                return;
            }

            _hasSpec = true;
            _radiusScale = Mathf.Clamp(radiusScale, 0.6f, 1.6f);
            int count = pieceCount > 0 ? pieceCount : _spec.PieceCount;
            _totalPieces = Mathf.Clamp(count, WoodEconomyConstants.MinLogSegments, WoodEconomyConstants.MaxLogSegments);
            _remainingPieces = _totalPieces;
            _cutWork = 0f;
            _cutsCompleted = 0;
            _isSold = false;
            _finished = false;
            _initialized = true;
            EnsureVisualReady();
            ApplyGeometry();
            ConfigureRigidbody();
        }

        /// <summary>Convenience for ChopableTree: piece count and girth follow the tree's size factor.</summary>
        public void InitializeFromTree(TreeDefinition treeDefinition, int scaledLogCount, float sizeFactor)
        {
            float radiusScale = Mathf.Sqrt(Mathf.Clamp(sizeFactor, 0.35f, 3f));
            Initialize(treeDefinition, scaledLogCount, radiusScale);
        }

        /// <summary>Restores a persisted trunk (WoodPersistenceManager).</summary>
        public void ApplyRestoredState(TreeDefinition treeDefinition, int totalPieces, int remainingPieces, float cutProgress01, float radiusScale)
        {
            Initialize(treeDefinition, totalPieces, radiusScale);
            if (!_hasSpec)
            {
                return;
            }

            _remainingPieces = Mathf.Clamp(remainingPieces, 1, _totalPieces);
            _cutsCompleted = _totalPieces - _remainingPieces;
            _cutWork = Mathf.Clamp01(cutProgress01) * CurrentCutWorkRequired;
            ApplyGeometry();
            ConfigureRigidbody();
        }

        public string GetChopPrompt(int toolTier)
        {
            if (!_hasSpec)
            {
                return string.Empty;
            }

            if (_spec.RequiresSawForTrunk && toolTier < _spec.RequiredToolTier)
            {
                return WoodEconomyConstants.MsgTrunkTooMassive;
            }

            string kg = Mathf.RoundToInt(CurrentWeightKg).ToString("N0", CultureInfo.InvariantCulture);
            string len = CurrentLengthMeters.ToString("0.0", CultureInfo.InvariantCulture);
            int pct = Mathf.FloorToInt(CutProgress * 100f);
            return "Click to buck  ·  " + _spec.NameEn + " (" + len + " m · " + kg + " kg · "
                   + _remainingPieces + " pieces)  ·  cut " + pct + "%";
        }

        public void ApplyChopHit(ToolHitInfo hitInfo)
        {
            if (!CanBeChopped)
            {
                return;
            }

            ToolCategory category = hitInfo.Category;
            if (category != ToolCategory.Axe && category != ToolCategory.Saw && category != ToolCategory.Hands)
            {
                return;
            }

            if (_spec.RequiresSawForTrunk)
            {
                if (category != ToolCategory.Saw)
                {
                    HintRaised?.Invoke(this, WoodEconomyConstants.MsgTrunkTooMassive);
                    return;
                }

                if (hitInfo.ToolTier < _spec.RequiredToolTier)
                {
                    HintRaised?.Invoke(this, WoodEconomyConstants.MsgNeedStrongerSaw);
                    return;
                }
            }

            Vector3 local = transform.InverseTransformPoint(hitInfo.HitPoint) - axisLocalOffset;
            _cutEnd = local.z >= 0f ? 1 : -1;

            float referencePower = WoodEconomyConstants.GetReferenceToolPower(category, hitInfo.ToolTier);
            float powerRatio = Mathf.Clamp(hitInfo.Power / Mathf.Max(0.01f, referencePower), 0.25f, 8f);
            float credit = WoodEconomyConstants.GetNominalSwingSeconds(category, hitInfo.ToolTier)
                           * WoodEconomyConstants.GetBuckMultiplier(category, hitInfo.ToolTier)
                           * powerRatio;

            SpawnHitFeedback(hitInfo.HitPoint, hitInfo.HitNormal);
            ShowCutGuides(cutGuideSeconds);

            _cutWork += credit;
            float required = CurrentCutWorkRequired;
            if (_cutWork >= required)
            {
                _cutWork = 0f;
                CompleteCut(hitInfo.HitPoint);
            }
        }

        private void CompleteCut(Vector3 effectPoint)
        {
            if (_remainingPieces <= 2)
            {
                BuckAllInstant(false);
                return;
            }

            float len = _spec.PieceLengthMeters;
            float remainingLength = CurrentLengthMeters;
            float z = _cutEnd * (remainingLength * 0.5f - len * 0.5f);
            LogPiece piece = SpawnPieceAt(z, false);

            _remainingPieces--;
            _cutsCompleted++;
            transform.position += transform.TransformDirection(Vector3.forward * (-_cutEnd * len * 0.5f));
            if (trunkRigidbody != null)
            {
                trunkRigidbody.position = transform.position;
                trunkRigidbody.WakeUp();
            }

            ApplyGeometry();
            ConfigureRigidbody();
            RefreshGuides();
            StartSleepMonitor();

            PlayBuckSplit(effectPoint);
            if (piece != null)
            {
                OnPieceCut?.Invoke(this, piece);
                AnyPieceCut?.Invoke(this, piece);
            }
        }

        /// <summary>
        /// Spawns every remaining piece in an orderly row along the trunk axis and removes the trunk
        /// (Harvester auto-bucking, TrunkCutterStation, final saw cut).
        /// </summary>
        public IReadOnlyList<LogPiece> BuckAllInstant(bool autoDebark)
        {
            List<LogPiece> pieces = new List<LogPiece>();
            if (!_hasSpec || _finished || _remainingPieces < 1)
            {
                return pieces;
            }

            float len = _spec.PieceLengthMeters;
            float start = -CurrentLengthMeters * 0.5f + len * 0.5f;
            int count = _remainingPieces;
            for (int i = 0; i < count; i++)
            {
                LogPiece piece = SpawnPieceAt(start + i * len, autoDebark);
                if (piece != null)
                {
                    pieces.Add(piece);
                    OnPieceCut?.Invoke(this, piece);
                    AnyPieceCut?.Invoke(this, piece);
                }
            }

            _cutsCompleted += Mathf.Max(0, count - 1);
            _remainingPieces = 0;
            _finished = true;
            PlayBuckSplit(transform.position);
            OnFullyBucked?.Invoke(this);
            AnyTrunkFullyBucked?.Invoke(this);
            DetachSilently();
            Destroy(gameObject);
            return pieces;
        }

        private LogPiece SpawnPieceAt(float localZ, bool debarked)
        {
            GameObject prefab = logPiecePrefab != null ? logPiecePrefab : (definition != null ? definition.LogPiecePrefab : null);
            if (prefab == null)
            {
                Debug.LogWarning("[LogTrunk] No LogPiece prefab for " + _spec.TreeId + " - assign LogTrunk.logPiecePrefab or TreeDefinition.LogPiecePrefab.", this);
                return null;
            }

            Vector3 position = transform.TransformPoint(axisLocalOffset + Vector3.forward * localZ);
            Quaternion axisFix = ResolvePieceAxisCorrection(prefab);
            Quaternion rotation = transform.rotation * axisFix;
            LogPiece piece = SpawnLogPiece(_spec, definition, prefab, position, rotation, _radiusScale, debarked);
            if (piece != null && piece.Body != null)
            {
                Vector3 outward = transform.TransformDirection(Vector3.forward * Mathf.Sign(localZ == 0f ? 1f : localZ)) * 0.6f;
                SetVelocity(piece.Body, outward + (trunkRigidbody != null ? GetVelocity(trunkRigidbody) : Vector3.zero));
            }

            return piece;
        }

        /// <summary>
        /// Creates a species-correct <see cref="LogPiece"/>: weight, mass, size and debarked state.
        /// Shared by trunks, the save system and Stream D machines.
        /// </summary>
        public static LogPiece SpawnLogPiece(
            in WoodSpeciesSpec spec,
            TreeDefinition definition,
            GameObject prefab,
            Vector3 position,
            Quaternion rotation,
            float radiusScale,
            bool debarked)
        {
            if (prefab == null)
            {
                return null;
            }

            GameObject go = Instantiate(prefab, position, rotation);
            LogPiece piece = go.GetComponent<LogPiece>();
            if (piece == null)
            {
                Destroy(go);
                return null;
            }

            if (definition != null)
            {
                piece.Initialize(definition);
            }

            WoodPieceData data = new WoodPieceData
            {
                Definition = definition,
                SpeciesId = spec.TreeId,
                RadiusScale = radiusScale,
                WeightKg = spec.ComputePieceWeightKg(radiusScale),
                LengthMeters = spec.PieceLengthMeters,
                DiameterMeters = spec.TrunkDiameterMeters * radiusScale,
                IsDebarked = debarked
            };

            Rigidbody body = piece.Body != null ? piece.Body : go.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.mass = Mathf.Clamp(data.WeightKg, WoodEconomyConstants.MinRigidbodyMassKg, WoodEconomyConstants.MaxRigidbodyMassKg);
            }

            ApplyPieceData(piece, data);
            return piece;
        }

        /// <summary>Hands species data to a piece: via <see cref="IWoodPieceInitializer"/> when implemented, otherwise a best-effort debarked fallback.</summary>
        public static void ApplyPieceData(LogPiece piece, in WoodPieceData data)
        {
            if (piece == null)
            {
                return;
            }

            IWoodPieceInitializer initializer = piece as IWoodPieceInitializer;
            if (initializer != null)
            {
                initializer.ApplyWoodPieceData(data);
                return;
            }

            if (data.IsDebarked && !piece.IsDebarked)
            {
                WoodPieceLegacyBridge.MarkDebarkedSilently(piece);
            }
        }

        /// <summary>Rotation that maps the piece prefab's own long axis (capsule direction) onto the trunk +Z axis.</summary>
        public static Quaternion ResolvePieceAxisCorrection(GameObject prefab)
        {
            if (prefab == null)
            {
                return Quaternion.identity;
            }

            CapsuleCollider capsule = prefab.GetComponentInChildren<CapsuleCollider>(true);
            if (capsule == null)
            {
                return Quaternion.identity;
            }

            switch (capsule.direction)
            {
                case 0: return Quaternion.FromToRotation(Vector3.right, Vector3.forward);
                case 1: return Quaternion.FromToRotation(Vector3.up, Vector3.forward);
                default: return Quaternion.identity;
            }
        }

        public double GetSaleValue(float valueMultiplier)
        {
            if (!_hasSpec || _remainingPieces <= 0)
            {
                return 0d;
            }

            double share = (double)_remainingPieces / Math.Max(1, _spec.PieceCount);
            return Math.Ceiling(_spec.WholeTrunkSaleValue * share * Math.Max(0.01f, valueMultiplier));
        }

        public void OnSold()
        {
            if (_isSold)
            {
                return;
            }

            _isSold = true;
            OnTrunkSold?.Invoke(this);
            DetachSilently();
            Destroy(gameObject);
        }

        public bool AttachToVehicle(Transform anchor, bool kinematicDrag)
        {
            if (anchor == null || !CanBeHauled || _anchor != null)
            {
                return false;
            }

            _anchor = anchor;
            _kinematicDrag = kinematicDrag;
            HideCutGuides();

            if (kinematicDrag)
            {
                trunkRigidbody.isKinematic = true;
                transform.SetParent(anchor, true);
            }
            else
            {
                trunkRigidbody.isKinematic = false;
                trunkRigidbody.WakeUp();
                Vector3 toAnchor = anchor.position - transform.position;
                _dragEnd = Vector3.Dot(transform.forward, toAnchor) >= 0f ? 1 : -1;
            }

            return true;
        }

        public void DetachFromVehicle(Vector3 velocity)
        {
            if (_anchor == null)
            {
                return;
            }

            DetachSilently();
            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = false;
                SetVelocity(trunkRigidbody, velocity);
                trunkRigidbody.WakeUp();
            }

            StartSleepMonitor();
        }

        private void DetachSilently()
        {
            if (_anchor != null && transform.parent == _anchor)
            {
                transform.SetParent(null, true);
            }

            _anchor = null;
            _kinematicDrag = false;
        }

        private void FixedUpdate()
        {
            if (_anchor == null || _kinematicDrag || trunkRigidbody == null)
            {
                return;
            }

            float halfLength = CurrentLengthMeters * 0.5f;
            Vector3 endPoint = transform.TransformPoint(axisLocalOffset + Vector3.forward * (_dragEnd * halfLength));
            Vector3 error = _anchor.position - endPoint;
            float mass = trunkRigidbody.mass;
            Vector3 pointVelocity = trunkRigidbody.GetPointVelocity(endPoint);
            Vector3 force = error * (mass * 6f) - pointVelocity * (mass * 2f);
            force = Vector3.ClampMagnitude(force, mass * 25f);
            trunkRigidbody.AddForceAtPosition(force, endPoint, ForceMode.Force);
        }

        private void ConfigureRigidbody()
        {
            if (trunkRigidbody == null || !_hasSpec)
            {
                return;
            }

            trunkRigidbody.mass = Mathf.Clamp(CurrentWeightKg, WoodEconomyConstants.MinRigidbodyMassKg, WoodEconomyConstants.MaxRigidbodyMassKg);
#if UNITY_6000_0_OR_NEWER
            trunkRigidbody.angularDamping = WoodEconomyConstants.TrunkAngularDamping;
            trunkRigidbody.linearDamping = WoodEconomyConstants.TrunkLinearDamping;
#else
            trunkRigidbody.angularDrag = WoodEconomyConstants.TrunkAngularDamping;
            trunkRigidbody.drag = WoodEconomyConstants.TrunkLinearDamping;
#endif
            trunkRigidbody.sleepThreshold = WoodEconomyConstants.TrunkSleepVelocityThreshold;
        }

        /// <summary>
        /// Guarantees the felled trunk can render: active hierarchy, non-zero scale, aligned long axis,
        /// repaired null materials (pink), and a procedural fallback mesh if the FBX mesh failed to bind.
        /// </summary>
        private void EnsureVisualReady()
        {
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            if (visualRoot == null)
            {
                visualRoot = transform.Find("Mesh");
            }

            if (_lod1Root == null)
            {
                _lod1Root = transform.Find("Mesh_LOD1");
            }

            EnsureMeshFiltersHaveMesh();
            AlignMeshLongAxisToZ();
            RepairRendererMaterials();

            LODGroup lod = GetComponent<LODGroup>();
            if (lod != null)
            {
                lod.enabled = true;
                lod.RecalculateBounds();
            }

            if (visualRoot != null)
            {
                Vector3 s = visualRoot.localScale;
                if (Mathf.Abs(s.x * s.y * s.z) < 1e-6f)
                {
                    visualRoot.localScale = Vector3.one;
                    _visualBaseScale = Vector3.one;
                }
            }

            _visualPrepared = true;
        }

        private void AlignMeshLongAxisToZ()
        {
            if (_visualPrepared || visualRoot == null)
            {
                return;
            }

            MeshFilter filter = visualRoot.GetComponentInChildren<MeshFilter>(true);
            if (filter == null || filter.sharedMesh == null)
            {
                _meshLengthAxis = 2;
                return;
            }

            Vector3 size = filter.sharedMesh.bounds.size;
            int longAxis = 0;
            if (size.y >= size.x && size.y >= size.z)
            {
                longAxis = 1;
            }
            else if (size.z >= size.x && size.z >= size.y)
            {
                longAxis = 2;
            }

            // Prefab contract is +Z long. Y-long Tripo/Blender meshes need a local Rx(90) so
            // LookRotation(fallDir) lays the trunk on the ground instead of standing it up.
            if (longAxis == 1)
            {
                visualRoot.localRotation = Quaternion.Euler(90f, 0f, 0f) * visualRoot.localRotation;
                if (_lod1Root != null)
                {
                    _lod1Root.localRotation = Quaternion.Euler(90f, 0f, 0f) * _lod1Root.localRotation;
                }

                // After Rx(90), mesh-local Y (length) is driven by parent localScale.y (Unity TRS = R*S).
                _meshLengthAxis = 1;
            }
            else
            {
                _meshLengthAxis = 2;
            }
        }

        private void EnsureMeshFiltersHaveMesh()
        {
            float length = _hasSpec ? Mathf.Max(_spec.PieceLengthMeters, _spec.PieceLengthMeters * _totalPieces) : 7.2f;
            float diameter = _hasSpec ? DiameterMeters : 0.4f;
            EnsureFilterMesh(visualRoot, length, diameter);
            EnsureFilterMesh(_lod1Root, length, diameter);
        }

        private static void EnsureFilterMesh(Transform root, float length, float diameter)
        {
            if (root == null)
            {
                return;
            }

            MeshFilter filter = root.GetComponent<MeshFilter>();
            if (filter == null)
            {
                filter = root.gameObject.AddComponent<MeshFilter>();
            }

            if (filter.sharedMesh != null)
            {
                return;
            }

            filter.sharedMesh = BuildFallbackCylinderMesh(Mathf.Max(0.5f, length), Mathf.Max(0.08f, diameter * 0.5f));
            if (root.GetComponent<MeshRenderer>() == null)
            {
                root.gameObject.AddComponent<MeshRenderer>();
            }
        }

        private static Mesh BuildFallbackCylinderMesh(float length, float radius)
        {
            GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Mesh source = temp.GetComponent<MeshFilter>().sharedMesh;
            Mesh mesh = UnityEngine.Object.Instantiate(source);
            mesh.name = "LogTrunk_FallbackCylinder";
            // Unity cylinder is Y-long height=2; scale vertices to Z-long length and radius.
            Vector3[] verts = mesh.vertices;
            float yScale = length * 0.5f;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                verts[i] = new Vector3(v.x * radius, v.z * radius, v.y * yScale);
            }

            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            UnityEngine.Object.Destroy(temp);
            return mesh;
        }

        private void RepairRendererMaterials()
        {
            Material bark = definition != null ? definition.BarkMaterial : null;
            Material cut = definition != null ? definition.CutEndsMaterial : null;
            if (bark == null)
            {
                bark = RuntimeBarkFallback();
            }

            if (cut == null)
            {
                cut = RuntimeCutFallback();
            }

            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                r.enabled = true;
                if (!r.gameObject.activeSelf)
                {
                    r.gameObject.SetActive(true);
                }

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0)
                {
                    r.sharedMaterials = new[] { bark, cut };
                    continue;
                }

                bool dirty = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null)
                    {
                        continue;
                    }

                    mats[m] = m == 1 ? cut : bark;
                    dirty = true;
                }

                if (dirty)
                {
                    r.sharedMaterials = mats;
                }
            }
        }

        private static Material _runtimeBark;
        private static Material _runtimeCut;

        private static Material RuntimeBarkFallback()
        {
            if (_runtimeBark != null)
            {
                return _runtimeBark;
            }

            _runtimeBark = CreateRuntimeLit("Mat_LogTrunkBark_Runtime", new Color(0.48f, 0.32f, 0.18f, 1f));
            return _runtimeBark;
        }

        private static Material RuntimeCutFallback()
        {
            if (_runtimeCut != null)
            {
                return _runtimeCut;
            }

            _runtimeCut = CreateRuntimeLit("Mat_LogTrunkCut_Runtime", new Color(0.85f, 0.72f, 0.5f, 1f));
            return _runtimeCut;
        }

        private static Material CreateRuntimeLit(string matName, Color color)
        {
            Shader shader = Shader.Find("Standard")
                            ?? Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Unlit/Color")
                            ?? Shader.Find("Sprites/Default");
            Material material = shader != null ? new Material(shader) : new Material(Shader.Find("Sprites/Default"));
            material.name = matName;
            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            material.color = color;
            return material;
        }

        private void ApplyGeometry()
        {
            if (!_hasSpec)
            {
                return;
            }

            float length = Mathf.Max(_spec.PieceLengthMeters, CurrentLengthMeters);
            float diameter = DiameterMeters;
            float nominalLength = _spec.PieceLengthMeters * _spec.PieceCount;
            float lengthScale = length / Mathf.Max(0.01f, nominalLength);

            // Length scale on the mesh long axis; radius on the other two (see AlignMeshLongAxisToZ).
            Vector3 scaleFactor = _meshLengthAxis == 1
                ? new Vector3(_radiusScale, lengthScale, _radiusScale)
                : new Vector3(_radiusScale, _radiusScale, lengthScale);

            if (visualRoot != null)
            {
                visualRoot.localScale = Vector3.Scale(_visualBaseScale, scaleFactor);
            }

            if (_lod1Root != null)
            {
                _lod1Root.localScale = Vector3.Scale(_lod1BaseScale, scaleFactor);
            }

            if (_colliders == null)
            {
                return;
            }

            for (int i = 0; i < _colliders.Length; i++)
            {
                Collider c = _colliders[i];
                CapsuleCollider capsule = c as CapsuleCollider;
                if (capsule != null && capsule.direction == 2)
                {
                    capsule.radius = diameter * 0.5f;
                    capsule.height = Mathf.Max(length, diameter);
                    capsule.center = axisLocalOffset;
                    continue;
                }

                BoxCollider box = c as BoxCollider;
                if (box != null)
                {
                    box.size = new Vector3(diameter, diameter, length);
                    box.center = axisLocalOffset;
                }
            }
        }

        private void SpawnHitFeedback(Vector3 point, Vector3 normal)
        {
            if (definition == null)
            {
                return;
            }

            if (definition.WoodChipVfxPrefab != null)
            {
                Quaternion rot = normal.sqrMagnitude > 0.001f ? Quaternion.LookRotation(normal) : Quaternion.identity;
                GameObject vfx = Instantiate(definition.WoodChipVfxPrefab, point, rot);
                Destroy(vfx, vfxLifetime);
            }

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(definition.ChopHitCue, point);
            }
        }

        private void PlayBuckSplit(Vector3 point)
        {
            if (audioChannel != null && definition != null)
            {
                audioChannel.RaisePlayAtPoint(definition.BuckSplitCue, point);
            }
        }

        public void ShowCutGuides(float seconds)
        {
            if (!_hasSpec || _remainingPieces < 2)
            {
                return;
            }

            RefreshGuides();
            if (_guideRoutine != null)
            {
                StopCoroutine(_guideRoutine);
            }

            if (isActiveAndEnabled || gameObject.activeInHierarchy)
            {
                _guideRoutine = StartCoroutine(HideGuidesAfter(seconds));
            }
        }

        public void HideCutGuides()
        {
            if (_guideRoutine != null)
            {
                StopCoroutine(_guideRoutine);
                _guideRoutine = null;
            }

            for (int i = 0; i < _guides.Count; i++)
            {
                if (_guides[i] != null)
                {
                    _guides[i].gameObject.SetActive(false);
                }
            }
        }

        private IEnumerator HideGuidesAfter(float seconds)
        {
            yield return new WaitForSeconds(Mathf.Max(0.1f, seconds));
            _guideRoutine = null;
            HideCutGuides();
        }

        private void RefreshGuides()
        {
            int needed = Mathf.Max(0, _remainingPieces - 1);
            float len = _spec.PieceLengthMeters;
            float start = -CurrentLengthMeters * 0.5f;
            float diameter = DiameterMeters * 1.06f;

            while (_guides.Count < needed)
            {
                _guides.Add(CreateGuide());
            }

            for (int i = 0; i < _guides.Count; i++)
            {
                Transform g = _guides[i];
                if (g == null)
                {
                    continue;
                }

                bool active = i < needed;
                g.gameObject.SetActive(active);
                if (!active)
                {
                    continue;
                }

                g.localPosition = axisLocalOffset + Vector3.forward * (start + (i + 1) * len);
                g.localRotation = Quaternion.Euler(90f, 0f, 0f);
                g.localScale = new Vector3(diameter, 0.012f, diameter);
            }
        }

        private Transform CreateGuide()
        {
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "CutGuide";
            ring.layer = 2;
            Collider c = ring.GetComponent<Collider>();
            if (c != null)
            {
                c.enabled = false;
                Destroy(c);
            }

            Renderer r = ring.GetComponent<Renderer>();
            if (r != null)
            {
                if (_guideMaterial == null)
                {
                    // Sprites/Default often draws black/unlit-wrong under Built-in+URP hybrid setups.
                    Shader shader = Shader.Find("Unlit/Color")
                                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                                    ?? Shader.Find("Sprites/Default")
                                    ?? Shader.Find("Standard");
                    if (shader != null)
                    {
                        _guideMaterial = new Material(shader) { name = "Mat_WoodCutGuide_Runtime", color = cutGuideColor };
                        if (_guideMaterial.HasProperty("_BaseColor"))
                        {
                            _guideMaterial.SetColor("_BaseColor", cutGuideColor);
                        }

                        if (_guideMaterial.HasProperty("_Color"))
                        {
                            _guideMaterial.SetColor("_Color", cutGuideColor);
                        }
                    }
                }

                if (_guideMaterial != null)
                {
                    r.sharedMaterial = _guideMaterial;
                }

                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            ring.transform.SetParent(transform, false);
            return ring.transform;
        }

        private void StartSleepMonitor()
        {
            if (_sleepMonitor != null || !isActiveAndEnabled && !gameObject.activeInHierarchy)
            {
                return;
            }

            _sleepMonitor = StartCoroutine(SleepMonitorRoutine());
        }

        private IEnumerator SleepMonitorRoutine()
        {
            const float interval = 0.5f;
            WaitForSeconds wait = new WaitForSeconds(interval);
            float idle = 0f;
            while (true)
            {
                yield return wait;
                if (trunkRigidbody == null)
                {
                    break;
                }

                if (_anchor != null || trunkRigidbody.isKinematic)
                {
                    idle = 0f;
                    continue;
                }

                if (trunkRigidbody.IsSleeping())
                {
                    break;
                }

                float threshold = WoodEconomyConstants.TrunkSleepVelocityThreshold;
                bool resting = GetVelocity(trunkRigidbody).magnitude < threshold
                               && trunkRigidbody.angularVelocity.magnitude < threshold * 2f;
                idle = resting ? idle + interval : 0f;
                if (idle >= WoodEconomyConstants.TrunkSleepDelaySeconds)
                {
                    trunkRigidbody.Sleep();
                    break;
                }
            }

            _sleepMonitor = null;
        }

        private static Vector3 GetVelocity(Rigidbody body)
        {
#if UNITY_6000_0_OR_NEWER
            return body.linearVelocity;
#else
            return body.velocity;
#endif
        }

        private static void SetVelocity(Rigidbody body, Vector3 velocity)
        {
#if UNITY_6000_0_OR_NEWER
            body.linearVelocity = velocity;
#else
            body.velocity = velocity;
#endif
        }
    }

    /// <summary>Reflection fallback until LogPiece implements <see cref="IWoodPieceInitializer"/>; keeps debarked state restorable without spawning bark scrap.</summary>
    internal static class WoodPieceLegacyBridge
    {
        private static readonly System.Reflection.FieldInfo DebarkedField =
            typeof(LogPiece).GetField("_isDebarked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private static readonly System.Reflection.MethodInfo ApplyMaterialMethod =
            typeof(LogPiece).GetMethod("ApplyCurrentMaterial", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public static void MarkDebarkedSilently(LogPiece piece)
        {
            if (piece == null || DebarkedField == null)
            {
                return;
            }

            DebarkedField.SetValue(piece, true);
            ApplyMaterialMethod?.Invoke(piece, null);
        }
    }
}
