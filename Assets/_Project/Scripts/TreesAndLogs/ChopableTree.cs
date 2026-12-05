using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    public class ChopableTree : MonoBehaviour, IChoppable
    {
        public enum TreeState
        {
            Standing = 0,
            Falling = 1,
            FallenForBucking = 2,
            Bucked = 3
        }

        [Header("Definition")]
        [SerializeField] private TreeDefinition treeDefinition;

        [Header("Scene References")]
        [Tooltip("Transform of the upper trunk mesh/collider that sways on hit and topples when felled.")]
        [SerializeField] private Transform trunkPivot;
        [Tooltip("Rigidbody on the trunk. Kept kinematic for deterministic scripted toppling.")]
        [SerializeField] private Rigidbody trunkRigidbody;
        [Tooltip("Optional stump GameObject left behind after felling.")]
        [SerializeField] private GameObject stumpObject;
        [Tooltip("Optional explicit spawn transforms along the trunk for bucked LogPiece prefabs.")]
        [SerializeField] private Transform[] buckCutPoints;
        [Tooltip("Optional visual indicator enabled once the tree is fallen and ready to buck.")]
        [SerializeField] private GameObject buckReadyIndicator;

        [Header("Feedback & Topple")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private float hitSwayAngle = 3.8f;
        [SerializeField] private float hitSwayDuration = 0.22f;
        [SerializeField] private float minFallDuration = 1.65f;
        [SerializeField] private float maxFallDuration = 2.35f;
        [SerializeField] private float settleBounceDuration = 0.28f;
        [SerializeField] private float settleBounceAngle = 3.0f;
        [SerializeField] private float vfxLifetime = 2.5f;

        [Header("Events")]
        [SerializeField] private UnityEvent<float> onHealthNormalizedChanged;
        [SerializeField] private UnityEvent onTreeFelled;
        [SerializeField] private UnityEvent onTreeBucked;

        private TreeState _state = TreeState.Standing;
        private float _worldHeight = 10f;
        private float _trunkRadius;
        private float _sizeFactor = 1f;
        private float _scaledMaxHealth = 60f;
        private int _scaledLogCount = 3;
        private float _xpMultiplier = 1f;
        private float _currentHealth;
        private float _totalBuckHealth;
        private float _remainingBuckHealth;
        private Quaternion _initialTrunkLocalRotation;
        private Quaternion _fallenTrunkWorldRotation;
        private Coroutine _swayCoroutine;

        public TreeDefinition Definition => treeDefinition;
        public TreeState CurrentState => _state;
        public Transform TrunkPivot => trunkPivot != null ? trunkPivot : transform;
        public float WorldHeight => _worldHeight;
        /// <summary>World-space trunk radius in metres (0 when the tree has no trunk data).</summary>
        public float TrunkRadius => _trunkRadius;
        public float SizeFactor => _sizeFactor;
        public float ScaledMaxHealth => _scaledMaxHealth;
        public int ScaledLogCount => _scaledLogCount;
        public float XpMultiplier => _xpMultiplier;

        public float StandingHealthNormalized => _scaledMaxHealth > 0f
            ? Mathf.Clamp01(_currentHealth / _scaledMaxHealth)
            : 0f;
        public float BuckProgressNormalized => _totalBuckHealth > 0f
            ? Mathf.Clamp01(1f - (_remainingBuckHealth / _totalBuckHealth))
            : 0f;

        public bool CanBeChopped => _state == TreeState.Standing || _state == TreeState.FallenForBucking;

        public event Action<ChopableTree> OnFelled;
        public static event Action<ChopableTree> AnyTreeFelled;
        public event Action<ChopableTree> OnBucked;
        public static event Action<ChopableTree> AnyTreeBucked;

        private void Awake()
        {
            if (trunkPivot == null)
            {
                trunkPivot = transform;
            }

            if (trunkRigidbody == null)
            {
                trunkRigidbody = trunkPivot.GetComponent<Rigidbody>();
            }

            _initialTrunkLocalRotation = trunkPivot.localRotation;
            ConfigureSizeAndStats(0f);

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = true;
            }

            if (buckReadyIndicator != null)
            {
                buckReadyIndicator.SetActive(false);
            }

            if (stumpObject != null)
            {
                stumpObject.SetActive(false);
            }
        }

        public void Bind(ChopableTree template, Transform pivot, Rigidbody body, GameObject stump, float worldHeightOverride = 0f, float trunkRadiusOverride = 0f, TreeDefinition definitionOverride = null)
        {
            if (template != null)
            {
                treeDefinition = definitionOverride != null ? definitionOverride : template.treeDefinition;
                audioChannel = template.audioChannel;
            }
            else if (definitionOverride != null)
            {
                treeDefinition = definitionOverride;
            }

            trunkPivot = pivot != null ? pivot : transform;
            trunkRigidbody = body;
            stumpObject = stump;
            _initialTrunkLocalRotation = trunkPivot.localRotation;
            _state = TreeState.Standing;

            ConfigureSizeAndStats(worldHeightOverride, trunkRadiusOverride);

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = true;
            }

            if (stumpObject != null)
            {
                stumpObject.SetActive(false);
            }
        }

        /// <summary>
        /// Resets a streamed tree so ForestZoneStreamer can return it to the standing pool.
        /// </summary>
        public void PrepareForReuse()
        {
            if (_swayCoroutine != null)
            {
                StopCoroutine(_swayCoroutine);
                _swayCoroutine = null;
            }

            StopAllCoroutines();
            _state = TreeState.Standing;

            if (trunkPivot != null)
            {
                trunkPivot.localRotation = _initialTrunkLocalRotation;
                if (!trunkPivot.gameObject.activeSelf)
                {
                    trunkPivot.gameObject.SetActive(true);
                }
            }

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = true;
#if UNITY_6000_0_OR_NEWER
                trunkRigidbody.linearVelocity = Vector3.zero;
                trunkRigidbody.angularVelocity = Vector3.zero;
#else
                trunkRigidbody.velocity = Vector3.zero;
                trunkRigidbody.angularVelocity = Vector3.zero;
#endif
            }

            if (stumpObject != null)
            {
                stumpObject.SetActive(false);
            }

            if (buckReadyIndicator != null)
            {
                buckReadyIndicator.SetActive(false);
            }

            ConfigureSizeAndStats(_worldHeight, _trunkRadius);
            SetPhysicsEnabled(true);
        }

        /// <summary>
        /// World-space trunk capsules (one per CapsuleCollider under the trunk pivot). Works while the
        /// colliders are disabled for distant streamed trees, so chop aim assist never depends on physics state.
        /// </summary>
        public int GetTrunkCapsules(List<TrunkCapsule> results)
        {
            results.Clear();
            Transform root = trunkPivot != null ? trunkPivot : transform;
            CapsuleCollider[] capsules = root.GetComponentsInChildren<CapsuleCollider>(true);
            for (int i = 0; i < capsules.Length; i++)
            {
                CapsuleCollider cc = capsules[i];
                if (cc == null || cc.isTrigger)
                {
                    continue;
                }

                Transform t = cc.transform;
                Vector3 s = t.lossyScale;
                Vector3 axisLocal;
                float radiusScale;
                float heightScale;
                switch (cc.direction)
                {
                    case 0:
                        axisLocal = Vector3.right;
                        radiusScale = Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z));
                        heightScale = Mathf.Abs(s.x);
                        break;
                    case 2:
                        axisLocal = Vector3.forward;
                        radiusScale = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y));
                        heightScale = Mathf.Abs(s.z);
                        break;
                    default:
                        axisLocal = Vector3.up;
                        radiusScale = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
                        heightScale = Mathf.Abs(s.y);
                        break;
                }

                float r = cc.radius * radiusScale;
                float h = Mathf.Max(cc.height * heightScale, r * 2f);
                float half = Mathf.Max(0f, h * 0.5f - r);
                Vector3 center = t.TransformPoint(cc.center);
                Vector3 dir = t.TransformDirection(axisLocal).normalized;
                results.Add(new TrunkCapsule { A = center - dir * half, B = center + dir * half, Radius = r });
            }

            return results.Count;
        }

        public struct TrunkCapsule
        {
            public Vector3 A;
            public Vector3 B;
            public float Radius;
        }

        private float MeasureTrunkRadius()
        {
            Transform root = trunkPivot != null ? trunkPivot : transform;
            TreeVariantInfo info = root.GetComponentInChildren<TreeVariantInfo>(true);
            return info != null ? info.TrunkRadiusMeters * Mathf.Abs(info.transform.lossyScale.x) : 0f;
        }

        /// <summary>
        /// Enables/disables trunk/stump colliders for distant streamed trees (keeps Madajo meshes).
        /// </summary>
        public void SetPhysicsEnabled(bool enabled)
        {
            Transform root = trunkPivot != null ? trunkPivot : transform;
            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = enabled;
                }
            }

            if (stumpObject != null)
            {
                Collider[] stumpColliders = stumpObject.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < stumpColliders.Length; i++)
                {
                    if (stumpColliders[i] != null)
                    {
                        stumpColliders[i].enabled = enabled;
                    }
                }
            }
        }

        private void ConfigureSizeAndStats(float worldHeightOverride, float trunkRadiusOverride = 0f)
        {
            _worldHeight = worldHeightOverride > 0.5f ? worldHeightOverride : MeasureWorldHeight();
            _trunkRadius = trunkRadiusOverride > 0.01f ? trunkRadiusOverride : MeasureTrunkRadius();
            if (treeDefinition == null)
            {
                _sizeFactor = 1f;
                _scaledMaxHealth = 60f;
                _scaledLogCount = 3;
                _xpMultiplier = 1f;
                _currentHealth = _scaledMaxHealth;
                _totalBuckHealth = 40f;
                _remainingBuckHealth = _totalBuckHealth;
                return;
            }

            _sizeFactor = treeDefinition.EvaluateSizeFactor(_worldHeight);
            _scaledMaxHealth = treeDefinition.EvaluateStandingHealth(_worldHeight, _trunkRadius);
            _scaledLogCount = treeDefinition.EvaluateLogCount(_worldHeight);
            _xpMultiplier = treeDefinition.EvaluateXpMultiplier(_worldHeight);

            _currentHealth = _scaledMaxHealth;
            _totalBuckHealth = treeDefinition.EvaluateBuckingHealth(_worldHeight);
            _remainingBuckHealth = _totalBuckHealth;
        }

        private float MeasureWorldHeight()
        {
            Renderer[] renderers = (trunkPivot != null ? trunkPivot : transform).GetComponentsInChildren<Renderer>();
            bool hasBounds = false;
            Bounds total = new Bounds();
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    total = renderers[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    total.Encapsulate(renderers[i].bounds);
                }
            }

            return hasBounds && total.size.y > 0.5f ? total.size.y : 10f;
        }

        public string GetChopPrompt(int toolTier)
        {
            if (treeDefinition == null)
            {
                return string.Empty;
            }

            if (toolTier < treeDefinition.RequiredToolTier)
            {
                return $"{treeDefinition.DisplayName} needs a stronger axe";
            }

            if (_state == TreeState.Standing)
            {
                int hpPct = Mathf.CeilToInt(StandingHealthNormalized * 100f);
                return $"Click to chop  ·  {treeDefinition.DisplayName}  ·  {hpPct}% left";
            }

            if (_state == TreeState.FallenForBucking)
            {
                int buckPct = Mathf.FloorToInt(BuckProgressNormalized * 100f);
                return $"Click to cut  ·  {treeDefinition.DisplayName}  ·  {buckPct}% through";
            }

            return string.Empty;
        }

        public void ApplyChopHit(ToolHitInfo hitInfo)
        {
            if (treeDefinition == null || !CanBeChopped)
            {
                return;
            }

            if (hitInfo.Category != ToolCategory.Axe &&
                hitInfo.Category != ToolCategory.Saw &&
                hitInfo.Category != ToolCategory.Hands)
            {
                return;
            }

            if (hitInfo.ToolTier < treeDefinition.RequiredToolTier)
            {
                return;
            }

            SpawnHitVfx(hitInfo.HitPoint, hitInfo.HitNormal);

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.ChopHitCue, hitInfo.HitPoint);
            }

            if (_state == TreeState.Standing)
            {
                ApplyStandingChop(hitInfo);
            }
            else if (_state == TreeState.FallenForBucking)
            {
                ApplyBuckingChop(hitInfo);
            }
        }

        private void ApplyStandingChop(ToolHitInfo hitInfo)
        {
            _currentHealth = Mathf.Max(0f, _currentHealth - hitInfo.Power);
            onHealthNormalizedChanged?.Invoke(StandingHealthNormalized);

            if (_currentHealth > 0f)
            {
                TriggerHitSway(hitInfo.HitDirection);
                return;
            }

            BeginTopple(hitInfo.HitDirection);
        }

        private void BeginTopple(Vector3 hitDirection)
        {
            _state = TreeState.Falling;

            if (_swayCoroutine != null)
            {
                StopCoroutine(_swayCoroutine);
                _swayCoroutine = null;
            }

            if (stumpObject != null)
            {
                // Strip any leftover Outline / placeholder shards and keep girth matched to the trunk.
                ForestZoneStreamer.SanitizeAndFitStump(stumpObject, _trunkRadius, stumpObject.transform.localScale.x);
                stumpObject.SetActive(true);
            }

            Vector3 fallDir = new Vector3(hitDirection.x, 0f, hitDirection.z);
            if (fallDir.sqrMagnitude < 0.01f)
            {
                fallDir = transform.forward;
            }

            float jitterDeg = UnityEngine.Random.Range(-8f, 8f);
            fallDir = (Quaternion.Euler(0f, jitterDeg, 0f) * fallDir.normalized).normalized;

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = true;
            }

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.TreeCreakCue, trunkPivot.position);
            }

            onTreeFelled?.Invoke();
            OnFelled?.Invoke(this);
            AnyTreeFelled?.Invoke(this);

            StartCoroutine(ControlledToppleRoutine(fallDir));
        }

        private IEnumerator ControlledToppleRoutine(Vector3 fallDir)
        {
            List<Collider> ignoredPairs = IgnoreFallCollisions();

            Quaternion startWorldRot = trunkPivot.rotation;
            Vector3 pivotWorldPos = trunkPivot.position;
            Vector3 fallAxis = Vector3.Cross(Vector3.up, fallDir).normalized;
            if (fallAxis.sqrMagnitude < 0.001f)
            {
                fallAxis = Vector3.right;
            }

            float targetAngle = ComputeTerrainSlopeFallAngle(pivotWorldPos, fallDir);
            float duration = Mathf.Lerp(minFallDuration, maxFallDuration, Mathf.InverseLerp(6f, 20f, _worldHeight));

            // Gravity-like acceleration: slow initial lean, accelerating into ground impact.
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = t * t * (0.28f + 0.72f * t);
                trunkPivot.rotation = Quaternion.AngleAxis(targetAngle * eased, fallAxis) * startWorldRot;
                yield return null;
            }

            trunkPivot.rotation = Quaternion.AngleAxis(targetAngle, fallAxis) * startWorldRot;

            if (audioChannel != null)
            {
                Vector3 impactPoint = pivotWorldPos + fallDir * Mathf.Clamp(_worldHeight * 0.45f, 2.5f, 8f);
                audioChannel.RaisePlayAtPoint(treeDefinition.TreeFallCue, impactPoint);
            }

            // Small damped thud bounce on impact.
            float bounceElapsed = 0f;
            while (bounceElapsed < settleBounceDuration)
            {
                bounceElapsed += Time.deltaTime;
                float bt = Mathf.Clamp01(bounceElapsed / settleBounceDuration);
                float rebound = Mathf.Sin(bt * Mathf.PI) * (1f - bt * 0.35f) * settleBounceAngle;
                trunkPivot.rotation = Quaternion.AngleAxis(targetAngle - rebound, fallAxis) * startWorldRot;
                yield return null;
            }

            _fallenTrunkWorldRotation = Quaternion.AngleAxis(targetAngle, fallAxis) * startWorldRot;
            trunkPivot.rotation = _fallenTrunkWorldRotation;

            // Keep trunk slightly lifted above ground contact if stump base is sunk.
            RestoreFallCollisions(ignoredPairs);

            if (treeDefinition != null && treeDefinition.WholeTrunkPrefab != null)
            {
                SpawnWholeLogTrunk(pivotWorldPos, fallDir);
                _state = TreeState.Bucked;
                if (buckReadyIndicator != null)
                {
                    buckReadyIndicator.SetActive(false);
                }

                if (trunkPivot != null && trunkPivot != transform)
                {
                    trunkPivot.gameObject.SetActive(false);
                }
                else
                {
                    gameObject.SetActive(false);
                }

                yield break;
            }

            _state = TreeState.FallenForBucking;
            if (buckReadyIndicator != null)
            {
                buckReadyIndicator.SetActive(true);
            }
        }

        private void SpawnWholeLogTrunk(Vector3 pivotWorldPos, Vector3 fallDir)
        {
            float pieceLength = treeDefinition.PieceLengthMeters > 0.1f
                ? treeDefinition.PieceLengthMeters
                : treeDefinition.LogLength;
            int pieceCount = Mathf.Max(WoodEconomyConstants.MinLogSegments, _scaledLogCount);
            float trunkLength = pieceCount * pieceLength;

            Vector3 flatFall = new Vector3(fallDir.x, 0f, fallDir.z);
            if (flatFall.sqrMagnitude < 0.0001f)
            {
                flatFall = transform.forward;
                flatFall.y = 0f;
                if (flatFall.sqrMagnitude < 0.0001f)
                {
                    flatFall = Vector3.forward;
                }
            }

            flatFall.Normalize();
            Vector3 buttPos = pivotWorldPos + flatFall * 0.4f;
            Vector3 tipPos = buttPos + flatFall * trunkLength;
            Vector3 centerPos = (buttPos + tipPos) * 0.5f;

            Terrain activeTerrain = Terrain.activeTerrain;
            if (activeTerrain != null)
            {
                float originY = activeTerrain.transform.position.y;
                float buttY = activeTerrain.SampleHeight(buttPos) + originY;
                float tipY = activeTerrain.SampleHeight(tipPos) + originY;
                float centerY = activeTerrain.SampleHeight(centerPos) + originY;
                buttPos.y = buttY + 0.04f;
                tipPos.y = tipY + 0.04f;
                centerPos.y = Mathf.Max(centerY, (buttY + tipY) * 0.5f) + 0.06f;
            }
            else
            {
                centerPos.y = pivotWorldPos.y + 0.06f;
            }

            Vector3 slopeForward = (tipPos - buttPos).sqrMagnitude > 0.01f
                ? (tipPos - buttPos).normalized
                : flatFall;
            Quaternion trunkRot = Quaternion.LookRotation(slopeForward, Vector3.up);

            GameObject trunkObj = Instantiate(treeDefinition.WholeTrunkPrefab, centerPos, trunkRot);
            if (!trunkObj.activeSelf)
            {
                trunkObj.SetActive(true);
            }

            // Felled trunks live on the Log layer — keep renderers/colliders on for immediate visibility.
            SetLayerRecursive(trunkObj, LayerMask.NameToLayer("Log"));

            LogTrunk trunk = trunkObj.GetComponent<LogTrunk>();
            if (trunk != null)
            {
                trunk.InitializeFromTree(treeDefinition, pieceCount, _sizeFactor);
            }
            else
            {
                Debug.LogWarning($"[ChopableTree] WholeTrunkPrefab '{treeDefinition.WholeTrunkPrefab.name}' has no LogTrunk component.", this);
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null || layer < 0)
            {
                return;
            }

            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }

        private float ComputeTerrainSlopeFallAngle(Vector3 pivotPos, Vector3 fallDir)
        {
            Terrain activeTerrain = Terrain.activeTerrain;
            if (activeTerrain == null)
            {
                return 88f;
            }

            float sampleDist = Mathf.Clamp(_worldHeight * 0.5f, 3f, 9f);
            float groundOrigin = activeTerrain.SampleHeight(pivotPos) + activeTerrain.transform.position.y;
            Vector3 probe = pivotPos + fallDir * sampleDist;
            float groundAhead = activeTerrain.SampleHeight(probe) + activeTerrain.transform.position.y;
            float slopeDeg = Mathf.Atan2(groundAhead - groundOrigin, sampleDist) * Mathf.Rad2Deg;

            // 88 degrees on flat ground leaves a tiny natural clearance for the trunk thickness.
            return Mathf.Clamp(88f - slopeDeg, 74f, 102f);
        }

        private List<Collider> IgnoreFallCollisions()
        {
            List<Collider> ignored = new List<Collider>();
            Collider[] trunkColliders = trunkPivot.GetComponentsInChildren<Collider>(true);
            CharacterController playerChar = FindFirstObjectByType<CharacterController>();
            Collider[] stumpColliders = stumpObject != null ? stumpObject.GetComponentsInChildren<Collider>(true) : null;

            for (int i = 0; i < trunkColliders.Length; i++)
            {
                Collider tc = trunkColliders[i];
                if (tc == null) continue;

                if (playerChar != null)
                {
                    Physics.IgnoreCollision(tc, playerChar, true);
                    ignored.Add(tc);
                }

                if (stumpColliders != null)
                {
                    for (int s = 0; s < stumpColliders.Length; s++)
                    {
                        if (stumpColliders[s] != null)
                        {
                            Physics.IgnoreCollision(tc, stumpColliders[s], true);
                        }
                    }
                }
            }

            return ignored;
        }

        private void RestoreFallCollisions(List<Collider> trunkColliders)
        {
            CharacterController playerChar = FindFirstObjectByType<CharacterController>();
            if (playerChar == null || trunkColliders == null)
            {
                return;
            }

            for (int i = 0; i < trunkColliders.Count; i++)
            {
                if (trunkColliders[i] != null)
                {
                    Physics.IgnoreCollision(trunkColliders[i], playerChar, false);
                }
            }
        }

        private void ApplyBuckingChop(ToolHitInfo hitInfo)
        {
            _remainingBuckHealth = Mathf.Max(0f, _remainingBuckHealth - hitInfo.Power);

            if (_remainingBuckHealth > 0f)
            {
                TriggerBuckShake();
                return;
            }

            CompleteBucking();
        }

        private void TriggerBuckShake()
        {
            if (_swayCoroutine != null)
            {
                StopCoroutine(_swayCoroutine);
            }

            _swayCoroutine = StartCoroutine(BuckShakeRoutine());
        }

        private IEnumerator BuckShakeRoutine()
        {
            Quaternion baseRot = _fallenTrunkWorldRotation;
            float elapsed = 0f;
            const float dur = 0.14f;
            while (elapsed < dur && _state == TreeState.FallenForBucking)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float angle = Mathf.Sin(t * Mathf.PI * 2f) * (1f - t) * 1.4f;
                trunkPivot.rotation = baseRot * Quaternion.Euler(angle, 0f, angle * 0.5f);
                yield return null;
            }

            if (_state == TreeState.FallenForBucking)
            {
                trunkPivot.rotation = baseRot;
            }

            _swayCoroutine = null;
        }

        private void CompleteBucking()
        {
            _state = TreeState.Bucked;

            if (_swayCoroutine != null)
            {
                StopCoroutine(_swayCoroutine);
                _swayCoroutine = null;
            }

            if (buckReadyIndicator != null)
            {
                buckReadyIndicator.SetActive(false);
            }

            SpawnLogPieces();

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.BuckSplitCue, trunkPivot.position);
            }

            onTreeBucked?.Invoke();
            OnBucked?.Invoke(this);
            AnyTreeBucked?.Invoke(this);

            if (trunkPivot != null && trunkPivot != transform)
            {
                trunkPivot.gameObject.SetActive(false);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private void SpawnLogPieces()
        {
            if (treeDefinition.LogPiecePrefab == null)
            {
                Debug.LogWarning($"[ChopableTree] '{name}' has no LogPiecePrefab assigned on TreeDefinition '{treeDefinition.name}'.", this);
                return;
            }

            int spawnCount = Mathf.Max(1, _scaledLogCount);
            float usableTrunkLength = Mathf.Clamp(_worldHeight * 0.65f, spawnCount * 1.55f, spawnCount * treeDefinition.LogLength + 1.2f);
            float spacing = Mathf.Clamp(usableTrunkLength / spawnCount, 1.55f, treeDefinition.LogLength);
            Terrain activeTerrain = Terrain.activeTerrain;

            for (int i = 0; i < spawnCount; i++)
            {
                float offsetAlongTrunk = 0.85f + (i + 0.5f) * spacing;
                Vector3 spawnPos = trunkPivot.position + trunkPivot.up * offsetAlongTrunk;
                if (activeTerrain != null)
                {
                    float groundY = activeTerrain.SampleHeight(spawnPos) + activeTerrain.transform.position.y;
                    spawnPos.y = Mathf.Max(spawnPos.y, groundY + 0.36f);
                }
                else
                {
                    spawnPos.y += 0.25f;
                }

                // Slight taper down the trunk: lower logs are slightly thicker than upper logs.
                float heightProgress = spawnCount > 1 ? i / (float)(spawnCount - 1) : 0.5f;
                float logScale = Mathf.Lerp(1.08f, 0.84f, heightProgress) * Mathf.Lerp(0.84f, 1.22f, Mathf.InverseLerp(0.45f, 2.2f, _sizeFactor));
                Quaternion jitterRot = Quaternion.Euler(
                    UnityEngine.Random.Range(-4f, 4f),
                    UnityEngine.Random.Range(-6f, 6f),
                    UnityEngine.Random.Range(-4f, 4f));
                Quaternion spawnRot = trunkPivot.rotation * jitterRot;

                GameObject logObject = Instantiate(treeDefinition.LogPiecePrefab, spawnPos, spawnRot);
                LogPiece logPiece = logObject.GetComponent<LogPiece>();
                if (logPiece != null)
                {
                    logPiece.Initialize(treeDefinition, logScale);
                }

                Rigidbody rb = logObject.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, trunkPivot.up);
                    if (side.sqrMagnitude < 0.01f) side = Vector3.right;
                    side.Normalize();
                    float sideSign = (i % 2 == 0) ? 1f : -1f;
                    Vector3 vel = Vector3.up * 1.15f + side * (sideSign * UnityEngine.Random.Range(0.25f, 0.65f));
                    vel = Vector3.ClampMagnitude(vel, 2.2f);
#if UNITY_6000_0_OR_NEWER
                    rb.linearVelocity = vel;
#else
                    rb.velocity = vel;
#endif
                    rb.angularVelocity = Vector3.ClampMagnitude(UnityEngine.Random.insideUnitSphere * 1.2f, 1.6f);
                }
            }
        }

        private void TriggerHitSway(Vector3 hitDirection)
        {
            if (_swayCoroutine != null)
            {
                StopCoroutine(_swayCoroutine);
            }

            _swayCoroutine = StartCoroutine(HitSwayRoutine(hitDirection));
        }

        private IEnumerator HitSwayRoutine(Vector3 hitDirection)
        {
            Vector3 flatDir = new Vector3(hitDirection.x, 0f, hitDirection.z);
            if (flatDir.sqrMagnitude < 0.001f)
            {
                flatDir = transform.forward;
            }

            Vector3 localAxis = trunkPivot.parent != null
                ? trunkPivot.parent.InverseTransformDirection(Vector3.Cross(Vector3.up, flatDir.normalized))
                : Vector3.Cross(Vector3.up, flatDir.normalized);

            float elapsed = 0f;
            while (elapsed < hitSwayDuration && _state == TreeState.Standing)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / hitSwayDuration);
                float angle = Mathf.Sin(t * Mathf.PI) * hitSwayAngle;
                trunkPivot.localRotation = _initialTrunkLocalRotation * Quaternion.AngleAxis(angle, localAxis);
                yield return null;
            }

            if (_state == TreeState.Standing)
            {
                trunkPivot.localRotation = _initialTrunkLocalRotation;
            }

            _swayCoroutine = null;
        }

        private void SpawnHitVfx(Vector3 point, Vector3 normal)
        {
            if (treeDefinition.WoodChipVfxPrefab == null)
            {
                return;
            }

            Quaternion rot = normal.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(normal)
                : Quaternion.identity;
            GameObject vfx = Instantiate(treeDefinition.WoodChipVfxPrefab, point, rot);
            Destroy(vfx, vfxLifetime);
        }
    }
}
