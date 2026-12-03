using System;
using UnityEngine;
using UnityEngine.Events;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    [RequireComponent(typeof(Rigidbody))]
    public class LogPiece : MonoBehaviour, IHoldable, IDebarkable, ISellable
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

        public TreeDefinition Definition => treeDefinition;
        public bool IsDebarked => _isDebarked;
        public bool IsHeld => _isHeld;
        public bool IsSold => _isSold;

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

        public string InteractionPrompt => $"Pick up  ·  {DisplayName}";
        public bool CanBeDebarked => !_isDebarked && !_isHeld && !_isSold && treeDefinition != null;
        public float DebarkProgress => treeDefinition != null && treeDefinition.DebarkWorkRequired > 0f
            ? Mathf.Clamp01(_debarkWorkDone / treeDefinition.DebarkWorkRequired)
            : (_isDebarked ? 1f : 0f);
        public string DebarkPrompt => CanBeDebarked
            ? $"Click to strip bark  ·  {Mathf.FloorToInt(DebarkProgress * 100f)}%"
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
            ApplyVariation(sizeScale);
            ApplyCurrentMaterial();
        }

        private void ApplyVariation(float sizeScale)
        {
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
            return !_isHeld && !_isSold;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor) || interactor == null)
            {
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
            if (logRenderer == null || treeDefinition == null)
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

            Material[] mats = logRenderer.sharedMaterials;
            if (barkMaterialIndex >= 0 && barkMaterialIndex < mats.Length)
            {
                mats[barkMaterialIndex] = targetMaterial;
                logRenderer.sharedMaterials = mats;
            }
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
