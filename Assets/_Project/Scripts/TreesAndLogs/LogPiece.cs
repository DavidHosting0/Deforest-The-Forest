using System;
using UnityEngine;
using UnityEngine.Events;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    [RequireComponent(typeof(Rigidbody))]
    public class LogPiece : MonoBehaviour, IHoldable, IDebarkable, ISellable, IWoodPieceInitializer
    {
        [Header("Definition")]
        [SerializeField] private TreeDefinition treeDefinition;

        [Header("Components")]
        [SerializeField] private Rigidbody logRigidbody;
        [SerializeField] private Collider[] logColliders;
        [SerializeField] private Renderer logRenderer;
        [Tooltip("Material slot on logRenderer swapped from bark to debarked wood.")]
        [SerializeField] private int barkMaterialIndex = 0;

        [Header("Carry Settings")]
        [Min(0.1f)]
        [SerializeField] private float carryWeight = 1f;

        [Header("Feedback")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private float vfxLifetime = 2f;

        [Header("Events")]
        [SerializeField] private UnityEvent<float> onDebarkProgressChanged;
        [SerializeField] private UnityEvent onDebarkCompleted;
        [SerializeField] private UnityEvent onSold;

        private float _debarkWorkDone;
        private bool _isDebarked;
        private bool _isHeld;
        private bool _isSold;
        private float _weightKg;
        private float _lengthMeters;
        private float _diameterMeters;
        private float _radiusScale = 1f;
        private string _speciesId = string.Empty;
        private Vector3 _meshBaseScale = Vector3.one;
        private Vector3 _lod1BaseScale = Vector3.one;
        private bool _capturedBaseScales;

        public static event Action<LogPiece, string> TooHeavyHintRaised;

        public TreeDefinition Definition => treeDefinition;
        public bool IsDebarked => _isDebarked;
        public bool IsHeld => _isHeld;
        public bool IsSold => _isSold;
        public float WeightKg => _weightKg > 0f ? _weightKg : ResolveCatalogWeightKg();
        public float LengthMeters => _lengthMeters > 0f ? _lengthMeters : ResolveCatalogLengthMeters();
        public float DiameterMeters => _diameterMeters > 0f ? _diameterMeters : ResolveCatalogDiameterMeters();
        public float RadiusScale => _radiusScale > 0f ? _radiusScale : 1f;
        public string SpeciesId => !string.IsNullOrEmpty(_speciesId)
            ? _speciesId
            : (treeDefinition != null ? treeDefinition.TreeId : string.Empty);
        public bool IsHandCarryable => WoodEconomyConstants.IsHandCarryable(WeightKg);

        public Transform HoldTransform => transform;
        public Rigidbody Body => logRigidbody;
        public float CarryWeight => carryWeight;

        public string DisplayName
        {
            get
            {
                string woodName = treeDefinition != null ? treeDefinition.DisplayName : "Wood";
                return _isDebarked ? $"Debarked {woodName} Log" : $"Raw {woodName} Log";
            }
        }

        public string InteractionPrompt => IsHandCarryable
            ? $"[E] Pick up  ·  {DisplayName}"
            : $"{DisplayName} needs a vehicle  ·  {Mathf.RoundToInt(WeightKg)} kg";
        public bool CanBeDebarked => !_isDebarked && !_isHeld && !_isSold && treeDefinition != null;
        public float DebarkProgress => treeDefinition != null && treeDefinition.DebarkWorkRequired > 0f
            ? Mathf.Clamp01(_debarkWorkDone / treeDefinition.DebarkWorkRequired)
            : (_isDebarked ? 1f : 0f);
        public string DebarkPrompt => CanBeDebarked
            ? $"Click to strip bark  ·  Rinde  ·  {Mathf.FloorToInt(DebarkProgress * 100f)}%"
            : string.Empty;
        public bool CanBeSold => !_isSold;

        public event Action<LogPiece, float> OnDebarkProgressChanged;
        public event Action<LogPiece> OnDebarked;

        private void Awake()
        {
            if (logRigidbody == null)
            {
                logRigidbody = GetComponent<Rigidbody>();
            }

            if (logColliders == null || logColliders.Length == 0)
            {
                logColliders = GetComponentsInChildren<Collider>();
            }

            if (logRenderer == null)
            {
                logRenderer = GetComponentInChildren<Renderer>();
            }

            CaptureBaseScales();
            PopulateFallbackSpecsFromDefinition();
            ApplyCurrentMaterial();
        }

        public void Initialize(TreeDefinition definition)
        {
            Initialize(definition, 1f);
        }

        public void Initialize(TreeDefinition definition, float sizeScale)
        {
            treeDefinition = definition;
            _debarkWorkDone = 0f;
            _isDebarked = false;
            _isSold = false;
            _radiusScale = Mathf.Clamp(sizeScale, 0.6f, 1.6f);
            CaptureBaseScales();
            PopulateFallbackSpecsFromDefinition();
            ApplyVariation(sizeScale);
            ApplyCurrentMaterial();
        }

        public void ApplyWoodPieceData(in WoodPieceData data)
        {
            if (data.Definition != null)
            {
                treeDefinition = data.Definition;
            }

            _speciesId = data.SpeciesId ?? string.Empty;
            _radiusScale = data.RadiusScale > 0f ? Mathf.Clamp(data.RadiusScale, 0.6f, 1.6f) : 1f;
            _weightKg = data.WeightKg > 0f ? data.WeightKg : ResolveCatalogWeightKg();
            _lengthMeters = data.LengthMeters > 0f ? data.LengthMeters : ResolveCatalogLengthMeters();
            _diameterMeters = data.DiameterMeters > 0f ? data.DiameterMeters : ResolveCatalogDiameterMeters();
            _isDebarked = data.IsDebarked;
            _debarkWorkDone = _isDebarked && treeDefinition != null ? treeDefinition.DebarkWorkRequired : 0f;
            _isSold = false;

            carryWeight = Mathf.Clamp(_weightKg / 50f, 1f, 8f);
            if (logRigidbody != null)
            {
                logRigidbody.mass = Mathf.Clamp(_weightKg, WoodEconomyConstants.MinRigidbodyMassKg, WoodEconomyConstants.MaxRigidbodyMassKg);
            }

            CaptureBaseScales();
            ApplyWoodPieceGeometry();
            ApplyCurrentMaterial();
        }

        private void CaptureBaseScales()
        {
            if (_capturedBaseScales)
            {
                return;
            }

            _capturedBaseScales = true;
            Transform mesh = transform.Find("Mesh");
            if (mesh != null)
            {
                _meshBaseScale = mesh.localScale;
            }

            Transform lod1 = transform.Find("Mesh_LOD1");
            if (lod1 != null)
            {
                _lod1BaseScale = lod1.localScale;
            }
        }

        private void PopulateFallbackSpecsFromDefinition()
        {
            if (WoodSpeciesCatalog.TryGet(treeDefinition, out WoodSpeciesSpec spec))
            {
                if (string.IsNullOrEmpty(_speciesId)) _speciesId = spec.TreeId;
                if (_weightKg <= 0f) _weightKg = spec.ComputePieceWeightKg(_radiusScale);
                if (_lengthMeters <= 0f) _lengthMeters = spec.PieceLengthMeters;
                if (_diameterMeters <= 0f) _diameterMeters = spec.TrunkDiameterMeters * _radiusScale;
            }
            else if (treeDefinition != null)
            {
                if (string.IsNullOrEmpty(_speciesId)) _speciesId = treeDefinition.TreeId;
                if (_lengthMeters <= 0f) _lengthMeters = treeDefinition.PieceLengthMeters;
                if (_diameterMeters <= 0f) _diameterMeters = treeDefinition.TrunkDiameterMeters * _radiusScale;
                if (_weightKg <= 0f) _weightKg = ResolveCatalogWeightKg();
            }

            if (_weightKg > 0f)
            {
                carryWeight = Mathf.Clamp(_weightKg / 50f, 1f, 8f);
                if (logRigidbody != null)
                {
                    logRigidbody.mass = Mathf.Clamp(_weightKg, WoodEconomyConstants.MinRigidbodyMassKg, WoodEconomyConstants.MaxRigidbodyMassKg);
                }
            }
        }

        private float ResolveCatalogWeightKg()
        {
            if (WoodSpeciesCatalog.TryGet(treeDefinition, out WoodSpeciesSpec spec))
            {
                return spec.ComputePieceWeightKg(_radiusScale);
            }

            if (treeDefinition != null)
            {
                float vol = WoodEconomyConstants.CylinderVolumeM3(
                    treeDefinition.TrunkDiameterMeters * _radiusScale,
                    treeDefinition.PieceLengthMeters);
                return Mathf.Max(1f, Mathf.Round(vol * treeDefinition.WoodDensityKgPerM3));
            }

            return 50f;
        }

        private float ResolveCatalogLengthMeters()
        {
            if (WoodSpeciesCatalog.TryGet(treeDefinition, out WoodSpeciesSpec spec))
            {
                return spec.PieceLengthMeters;
            }

            return treeDefinition != null ? treeDefinition.PieceLengthMeters : 1.8f;
        }

        private float ResolveCatalogDiameterMeters()
        {
            if (WoodSpeciesCatalog.TryGet(treeDefinition, out WoodSpeciesSpec spec))
            {
                return spec.TrunkDiameterMeters * _radiusScale;
            }

            return treeDefinition != null ? treeDefinition.TrunkDiameterMeters * _radiusScale : 0.4f;
        }

        private void ApplyWoodPieceGeometry()
        {
            float nominalLength = ResolveCatalogLengthMeters();
            float lengthRatio = nominalLength > 0.05f ? LengthMeters / nominalLength : 1f;
            Vector3 scaleFactor = new Vector3(_radiusScale, _radiusScale, lengthRatio);

            Transform mesh = transform.Find("Mesh");
            if (mesh != null)
            {
                mesh.localScale = Vector3.Scale(_meshBaseScale, scaleFactor);
            }

            Transform lod1 = transform.Find("Mesh_LOD1");
            if (lod1 != null)
            {
                lod1.localScale = Vector3.Scale(_lod1BaseScale, scaleFactor);
            }

            if (logColliders == null || logColliders.Length == 0)
            {
                logColliders = GetComponentsInChildren<Collider>();
            }

            float diameter = DiameterMeters;
            float length = LengthMeters;
            for (int i = 0; i < logColliders.Length; i++)
            {
                if (logColliders[i] is CapsuleCollider capsule && capsule.direction == 2)
                {
                    capsule.radius = Mathf.Max(0.05f, diameter * 0.44f);
                    capsule.height = Mathf.Max(length, diameter);
                }
            }
        }

        private void ApplyVariation(float sizeScale)
        {
            Transform mesh = transform.Find("Mesh");
            if (mesh != null)
            {
                ApplyWoodPieceGeometry();
                return;
            }

            float clamped = Mathf.Clamp(sizeScale, 0.72f, 1.38f);
            float radiusVar = Mathf.Lerp(0.84f, 1.24f, Mathf.InverseLerp(0.72f, 1.38f, clamped))
                * UnityEngine.Random.Range(0.93f, 1.07f);
            float lengthVar = Mathf.Lerp(0.86f, 1.16f, Mathf.InverseLerp(0.72f, 1.38f, clamped))
                * UnityEngine.Random.Range(0.93f, 1.07f);

            Transform visual = transform.Find("Visual");
            if (visual != null)
            {
                visual.localScale = new Vector3(radiusVar, lengthVar, radiusVar);
            }

            CapsuleCollider capsule = GetComponent<CapsuleCollider>();
            if (capsule != null)
            {
                capsule.radius = 0.24f * radiusVar;
                capsule.height = 2.0f * lengthVar;
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            return !_isHeld && !_isSold && IsHandCarryable;
        }

        public void NotifyTooHeavy()
        {
            if (IsHandCarryable)
            {
                return;
            }

            string msg = WoodEconomyConstants.MsgPieceTooHeavy;
            if (WoodSpeciesCatalog.TryGet(treeDefinition, out WoodSpeciesSpec spec))
            {
                msg = $"{spec.NameEn} ({Mathf.RoundToInt(WeightKg)} kg) — use Forwarder, Truck or Skycrane!";
            }

            TooHeavyHintRaised?.Invoke(this, msg);
        }

        public void Interact(GameObject interactor)
        {
            if (_isHeld || _isSold || interactor == null)
            {
                return;
            }

            if (!IsHandCarryable)
            {
                NotifyTooHeavy();
                return;
            }

            ICarryHandler carryHandler = interactor.GetComponentInParent<ICarryHandler>();
            if (carryHandler != null)
            {
                carryHandler.TryPickUp(this);
            }
        }

        public void OnPickedUp(Transform holdAnchor)
        {
            _isHeld = true;

            if (logRigidbody != null)
            {
                logRigidbody.isKinematic = true;
            }

            SetCollidersEnabled(false);

            if (holdAnchor != null)
            {
                transform.SetParent(holdAnchor, false);
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
            }
        }

        public void OnDropped(Vector3 throwVelocity)
        {
            _isHeld = false;
            transform.SetParent(null, true);
            SetCollidersEnabled(true);

            if (logRigidbody != null)
            {
                logRigidbody.isKinematic = false;
#if UNITY_6000_0_OR_NEWER
                logRigidbody.linearVelocity = throwVelocity;
#else
                logRigidbody.velocity = throwVelocity;
#endif
            }
        }

        public void ApplyDebarkHit(ToolHitInfo hitInfo)
        {
            if (!CanBeDebarked || hitInfo.Category != ToolCategory.Debarker)
            {
                return;
            }

            AddDebarkWork(hitInfo.Power, hitInfo.HitPoint, hitInfo.HitNormal, true);
        }

        public void CompleteDebarkInstant()
        {
            if (!CanBeDebarked)
            {
                return;
            }

            AddDebarkWork(treeDefinition.DebarkWorkRequired, transform.position, Vector3.up, false);
        }

        private void AddDebarkWork(float amount, Vector3 effectPoint, Vector3 effectNormal, bool playScrapeAudio)
        {
            _debarkWorkDone = Mathf.Min(treeDefinition.DebarkWorkRequired, _debarkWorkDone + Mathf.Max(0f, amount));
            float progress = DebarkProgress;

            if (treeDefinition.BarkPeelVfxPrefab != null)
            {
                Quaternion rot = effectNormal.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(effectNormal)
                    : Quaternion.identity;
                GameObject vfx = Instantiate(treeDefinition.BarkPeelVfxPrefab, effectPoint, rot);
                Destroy(vfx, vfxLifetime);
            }

            if (playScrapeAudio && audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.DebarkScrapeCue, effectPoint);
            }

            onDebarkProgressChanged?.Invoke(progress);
            OnDebarkProgressChanged?.Invoke(this, progress);

            if (_debarkWorkDone >= treeDefinition.DebarkWorkRequired)
            {
                CompleteDebark();
            }
        }

        private void CompleteDebark()
        {
            _isDebarked = true;
            ApplyCurrentMaterial();

            if (treeDefinition.BarkScrapPrefab != null)
            {
                Vector3 spawnPos = transform.position + Vector3.up * 0.25f;
                GameObject scrapObj = Instantiate(treeDefinition.BarkScrapPrefab, spawnPos, UnityEngine.Random.rotation);
                BarkScrap scrap = scrapObj.GetComponent<BarkScrap>();
                if (scrap != null)
                {
                    scrap.Initialize(treeDefinition);
                }
            }

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.DebarkCompleteCue, transform.position);
            }

            onDebarkCompleted?.Invoke();
            OnDebarked?.Invoke(this);
        }

        public double GetSaleValue(float valueMultiplier)
        {
            if (treeDefinition == null)
            {
                return 0d;
            }

            double debarkMult = _isDebarked ? treeDefinition.DebarkedValueMultiplier : 1d;
            return Math.Ceiling(treeDefinition.BaseLogValue * debarkMult * Math.Max(0.01f, valueMultiplier));
        }

        public void OnSold()
        {
            if (_isSold)
            {
                return;
            }

            _isSold = true;
            onSold?.Invoke();
            Destroy(gameObject);
        }

        private void ApplyCurrentMaterial()
        {
            if (treeDefinition == null)
            {
                return;
            }

            Material targetMaterial = _isDebarked
                ? treeDefinition.DebarkedWoodMaterial
                : treeDefinition.BarkMaterial;

            if (targetMaterial == null)
            {
                return;
            }

            bool appliedAny = false;
            Transform mesh = transform.Find("Mesh");
            if (mesh != null)
            {
                appliedAny |= ApplyBarkMaterialRecursive(mesh, targetMaterial);
            }

            Transform lod1 = transform.Find("Mesh_LOD1");
            if (lod1 != null)
            {
                appliedAny |= ApplyBarkMaterialRecursive(lod1, targetMaterial);
            }

            if (!appliedAny && logRenderer != null)
            {
                ApplyBarkMaterialToRenderer(logRenderer, targetMaterial);
            }
        }

        private bool ApplyBarkMaterialRecursive(Transform root, Material targetMaterial)
        {
            bool applied = false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (ApplyBarkMaterialToRenderer(renderers[i], targetMaterial))
                {
                    applied = true;
                }
            }

            return applied;
        }

        private bool ApplyBarkMaterialToRenderer(Renderer renderer, Material targetMaterial)
        {
            if (renderer == null)
            {
                return false;
            }

            Material[] mats = renderer.sharedMaterials;
            if (barkMaterialIndex < 0 || barkMaterialIndex >= mats.Length)
            {
                return false;
            }

            mats[barkMaterialIndex] = targetMaterial;
            renderer.sharedMaterials = mats;
            return true;
        }

        private void SetCollidersEnabled(bool enabledState)
        {
            if (logColliders == null)
            {
                return;
            }

            for (int i = 0; i < logColliders.Length; i++)
            {
                if (logColliders[i] != null)
                {
                    logColliders[i].enabled = enabledState;
                }
            }
        }
    }
}
