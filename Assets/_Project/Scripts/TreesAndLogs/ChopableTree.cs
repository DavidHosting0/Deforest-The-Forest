using System;
using System.Collections;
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
        [Tooltip("Rigidbody on the trunk. Starts kinematic and becomes dynamic when felled.")]
        [SerializeField] private Rigidbody trunkRigidbody;
        [Tooltip("Optional stump GameObject left behind after felling.")]
        [SerializeField] private GameObject stumpObject;
        [Tooltip("Optional explicit spawn transforms along the trunk for bucked LogPiece prefabs.")]
        [SerializeField] private Transform[] buckCutPoints;
        [Tooltip("Optional visual indicator enabled once the tree is fallen and ready to buck.")]
        [SerializeField] private GameObject buckReadyIndicator;

        [Header("Feedback")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private float hitSwayAngle = 4f;
        [SerializeField] private float hitSwayDuration = 0.22f;
        [SerializeField] private float settleVelocityThreshold = 0.25f;
        [SerializeField] private float minFallTimeBeforeBuck = 0.8f;
        [SerializeField] private float maxFallSettleTime = 3.5f;
        [SerializeField] private float vfxLifetime = 2.5f;

        [Header("Events")]
        [SerializeField] private UnityEvent<float> onHealthNormalizedChanged;
        [SerializeField] private UnityEvent onTreeFelled;
        [SerializeField] private UnityEvent onTreeBucked;

        private TreeState _state = TreeState.Standing;
        private float _currentHealth;
        private float _totalBuckHealth;
        private float _remainingBuckHealth;
        private Quaternion _initialTrunkLocalRotation;
        private Coroutine _swayCoroutine;

        public TreeDefinition Definition => treeDefinition;
        public TreeState CurrentState => _state;
        public float StandingHealthNormalized => treeDefinition != null && treeDefinition.MaxHealth > 0f
            ? Mathf.Clamp01(_currentHealth / treeDefinition.MaxHealth)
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

            if (treeDefinition != null)
            {
                _currentHealth = treeDefinition.MaxHealth;
                int cutCount = Mathf.Max(1, treeDefinition.LogSegmentCount - 1);
                _totalBuckHealth = treeDefinition.BuckingHealthPerCut * cutCount;
                _remainingBuckHealth = _totalBuckHealth;
            }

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

        public void Bind(ChopableTree template, Transform pivot, Rigidbody body, GameObject stump)
        {
            if (template != null)
            {
                treeDefinition = template.treeDefinition;
                audioChannel = template.audioChannel;
            }

            trunkPivot = pivot != null ? pivot : transform;
            trunkRigidbody = body;
            stumpObject = stump;
            _initialTrunkLocalRotation = trunkPivot.localRotation;

            if (treeDefinition != null)
            {
                _currentHealth = treeDefinition.MaxHealth;
                int cutCount = Mathf.Max(1, treeDefinition.LogSegmentCount - 1);
                _totalBuckHealth = treeDefinition.BuckingHealthPerCut * cutCount;
                _remainingBuckHealth = _totalBuckHealth;
            }

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = true;
            }

            if (stumpObject != null)
            {
                stumpObject.SetActive(false);
            }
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
                stumpObject.SetActive(true);
            }

            Vector3 fallDir = new Vector3(hitDirection.x, 0f, hitDirection.z);
            if (fallDir.sqrMagnitude < 0.01f)
            {
                fallDir = transform.forward;
            }
            fallDir = (fallDir.normalized + new Vector3(
                UnityEngine.Random.Range(-0.18f, 0.18f),
                0f,
                UnityEngine.Random.Range(-0.18f, 0.18f))).normalized;

            if (trunkRigidbody != null)
            {
                trunkRigidbody.isKinematic = false;
                trunkRigidbody.WakeUp();

                Vector3 torqueAxis = Vector3.Cross(Vector3.up, fallDir).normalized;
                trunkRigidbody.AddForce(fallDir * treeDefinition.ToppleForce, ForceMode.Impulse);
                trunkRigidbody.AddTorque(torqueAxis * treeDefinition.ToppleTorque, ForceMode.Impulse);
            }

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.TreeCreakCue, trunkPivot.position);
            }

            onTreeFelled?.Invoke();
            OnFelled?.Invoke(this);
            AnyTreeFelled?.Invoke(this);

            StartCoroutine(WaitForFallSettleRoutine());
        }

        private IEnumerator WaitForFallSettleRoutine()
        {
            float elapsed = 0f;
            float sqrThreshold = settleVelocityThreshold * settleVelocityThreshold;

            while (elapsed < maxFallSettleTime)
            {
                elapsed += Time.deltaTime;
                if (elapsed >= minFallTimeBeforeBuck && trunkRigidbody != null)
                {
#if UNITY_6000_0_OR_NEWER
                    float sqrSpeed = trunkRigidbody.linearVelocity.sqrMagnitude;
#else
                    float sqrSpeed = trunkRigidbody.velocity.sqrMagnitude;
#endif
                    if (sqrSpeed <= sqrThreshold && trunkRigidbody.angularVelocity.sqrMagnitude <= sqrThreshold)
                    {
                        break;
                    }
                }

                yield return null;
            }

            if (audioChannel != null)
            {
                audioChannel.RaisePlayAtPoint(treeDefinition.TreeFallCue, trunkPivot.position);
            }

            _state = TreeState.FallenForBucking;
            if (buckReadyIndicator != null)
            {
                buckReadyIndicator.SetActive(true);
            }
        }

        private void ApplyBuckingChop(ToolHitInfo hitInfo)
        {
            _remainingBuckHealth = Mathf.Max(0f, _remainingBuckHealth - hitInfo.Power);

            if (trunkRigidbody != null && !trunkRigidbody.isKinematic)
            {
                trunkRigidbody.AddForceAtPosition(hitInfo.HitDirection * 1.5f, hitInfo.HitPoint, ForceMode.Impulse);
            }

            if (_remainingBuckHealth > 0f)
            {
                return;
            }

            CompleteBucking();
        }

        private void CompleteBucking()
        {
            _state = TreeState.Bucked;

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

            bool hasExplicitCutPoints = buckCutPoints != null && buckCutPoints.Length > 0;
            int spawnCount = hasExplicitCutPoints ? buckCutPoints.Length : treeDefinition.LogSegmentCount;

            for (int i = 0; i < spawnCount; i++)
            {
                Vector3 spawnPos;
                Quaternion spawnRot;

                if (hasExplicitCutPoints && buckCutPoints[i] != null)
                {
                    spawnPos = buckCutPoints[i].position;
                    spawnRot = buckCutPoints[i].rotation;
                }
                else
                {
                    float offsetAlongTrunk = (i + 0.5f) * treeDefinition.LogLength;
                    spawnPos = trunkPivot.position + trunkPivot.up * offsetAlongTrunk + Vector3.up * 0.15f;
                    spawnRot = trunkPivot.rotation;
                }

                GameObject logObject = Instantiate(treeDefinition.LogPiecePrefab, spawnPos, spawnRot);
                LogPiece logPiece = logObject.GetComponent<LogPiece>();
                if (logPiece != null)
                {
                    logPiece.Initialize(treeDefinition);
                }

                Rigidbody rb = logObject.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    Vector3 popImpulse = Vector3.up * 1.2f + UnityEngine.Random.insideUnitSphere * 0.6f;
                    popImpulse.y = Mathf.Abs(popImpulse.y);
                    rb.AddForce(popImpulse, ForceMode.Impulse);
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
