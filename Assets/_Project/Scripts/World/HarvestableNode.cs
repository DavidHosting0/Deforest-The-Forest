using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.World
{
    /// <summary>
    /// Runtime stand-in for one finite world resource node (boulder, fallen log, bush, peat mound, mushrooms, debris).
    /// Pooled and driven by <see cref="ResourceNodeStreamer"/>. Strictly non-regrowing: once depleted the node is
    /// reported through <see cref="OnDepleted"/> / <see cref="AnyNodeHarvested"/> and never comes back.
    /// </summary>
    public class HarvestableNode : MonoBehaviour, IChoppable, IInteractable
    {
        private const int MaxPhysicalPieces = 6;
        private static readonly System.Random Rng = new System.Random();

        /// <summary>Raised for every node in the world the moment it is harvested.</summary>
        public static event Action<HarvestableNode> AnyNodeHarvested;

        /// <summary>Player transform shared with <see cref="ResourceDropPickup"/> magnets (set by the streamer).</summary>
        public static Transform PlayerTransform { get; set; }

        private ResourceNodeDefinition _definition;
        private GameManager _gameManager;
        private int _nodeIndex = -1;
        private int _variantIndex;
        private float _nodeScale = 1f;
        private float _health;
        private float _maxHealth;
        private bool _depleted;
        private Vector3 _baseLocalScale = Vector3.one;
        private Quaternion _baseWorldRotation = Quaternion.identity;
        private Collider[] _colliders = new Collider[0];
        private Coroutine _feedback;
        private bool _physicsEnabled = true;

        public ResourceNodeDefinition Definition => _definition;
        public int NodeIndex => _nodeIndex;
        public int VariantIndex => _variantIndex;
        public float NodeScale => _nodeScale;
        public bool IsDepleted => _depleted;
        public float HealthNormalized => _maxHealth > 0f ? Mathf.Clamp01(_health / _maxHealth) : 0f;

        /// <summary>Raised once when this node is harvested (before its depletion animation finishes).</summary>
        public event Action<HarvestableNode> OnDepleted;

        /// <summary>Raised after the depletion animation so a pool owner can recycle the GameObject.</summary>
        public event Action<HarvestableNode> OnReleaseReady;

        public bool CanBeChopped => !_depleted && _definition != null && _definition.AllowsChop;

        public string InteractionPrompt
        {
            get
            {
                if (_definition == null || _depleted)
                {
                    return string.Empty;
                }

                return _definition.AllowsChop
                    ? $"[E] Gather all  ·  {_definition.DisplayName}"
                    : $"[E] Gather  ·  {_definition.DisplayName}";
            }
        }

        /// <summary>
        /// Binds a (possibly pooled) instance to a catalog node. Set position, rotation and localScale before calling.
        /// </summary>
        public void Bind(ResourceNodeDefinition definition, int nodeIndex, int variantIndex, float nodeScale, GameManager gameManager)
        {
            StopFeedback();
            _definition = definition;
            _nodeIndex = nodeIndex;
            _variantIndex = variantIndex;
            _nodeScale = nodeScale;
            _gameManager = gameManager;
            _depleted = false;
            _maxHealth = definition != null ? definition.EvaluateHealth(nodeScale) : 1f;
            _health = _maxHealth;
            _baseLocalScale = transform.localScale;
            _baseWorldRotation = transform.rotation;
            _colliders = GetComponentsInChildren<Collider>(true);
            SetPhysicsEnabled(_physicsEnabled);
        }

        /// <summary>Clears per-node state before the instance goes back to the pool.</summary>
        public void ResetForPool()
        {
            StopFeedback();
            StopAllCoroutines();
            _definition = null;
            _nodeIndex = -1;
            _depleted = false;
            OnDepleted = null;
            OnReleaseReady = null;
            transform.localScale = _baseLocalScale;
            transform.rotation = _baseWorldRotation;
        }

        /// <summary>Colliders are only live while the player is close; keeps hundreds of idle nodes physics-free.</summary>
        public void SetPhysicsEnabled(bool enabled)
        {
            _physicsEnabled = enabled;
            bool on = enabled && !_depleted;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                {
                    _colliders[i].enabled = on;
                }
            }
        }

        public string GetChopPrompt(int toolTier)
        {
            if (_definition == null || _depleted || !_definition.AllowsChop)
            {
                return string.Empty;
            }

            if (toolTier < _definition.RequiredToolTier)
            {
                return $"{_definition.DisplayName} needs a stronger tool";
            }

            int pct = Mathf.CeilToInt(HealthNormalized * 100f);
            return $"Click to chop  ·  {_definition.DisplayName}  ·  {pct}%";
        }

        public void ApplyChopHit(ToolHitInfo hitInfo)
        {
            if (!CanBeChopped)
            {
                return;
            }

            bool categoryOk = hitInfo.Category == ToolCategory.Axe
                || hitInfo.Category == ToolCategory.Saw
                || (hitInfo.Category == ToolCategory.Hands && _definition.AllowHands);
            if (!categoryOk || hitInfo.ToolTier < _definition.RequiredToolTier || hitInfo.Power <= 0f)
            {
                return;
            }

            _health -= hitInfo.Power * _definition.EvaluateTierPower(hitInfo.ToolTier);
            if (_health > 0f)
            {
                StopFeedback();
                _feedback = StartCoroutine(HitFeedbackRoutine(hitInfo.HitDirection));
                return;
            }

            Deplete(hitInfo.Instigator);
        }

        public bool CanInteract(GameObject interactor)
        {
            return !_depleted && _definition != null && _definition.AllowsInteract;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            Deplete(interactor);
        }

        private void Deplete(GameObject instigator)
        {
            if (_depleted)
            {
                return;
            }

            _depleted = true;
            SetPhysicsEnabled(_physicsEnabled);
            StopFeedback();

            AwardYields();
            if (_gameManager != null && _definition.XpReward > 0d)
            {
                _gameManager.AddXp(_definition.XpReward);
            }

            OnDepleted?.Invoke(this);
            AnyNodeHarvested?.Invoke(this);

            if (isActiveAndEnabled)
            {
                _feedback = StartCoroutine(DepleteRoutine());
            }
            else
            {
                OnReleaseReady?.Invoke(this);
            }
        }

        private void AwardYields()
        {
            Vector3 origin = transform.position + Vector3.up * Mathf.Max(0.5f, _definition.VisualHeight * _nodeScale * 0.5f);
            AwardYieldList(_definition.Yields, origin);

            string variantKey = _definition.GetVariantKey(_variantIndex);
            VariantYieldBonus[] bonuses = _definition.VariantBonuses;
            if (bonuses == null || string.IsNullOrEmpty(variantKey))
            {
                return;
            }

            for (int i = 0; i < bonuses.Length; i++)
            {
                if (string.Equals(bonuses[i].variantKey, variantKey, StringComparison.Ordinal))
                {
                    AwardYieldList(bonuses[i].extraYields, origin);
                }
            }
        }

        private void AwardYieldList(ResourceYield[] list, Vector3 origin)
        {
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.Length; i++)
            {
                ResourceYield y = list[i];
                int amount = y.Roll(Rng);
                if (amount <= 0 || string.IsNullOrEmpty(y.itemId))
                {
                    continue;
                }

                if (y.dropMode == NodeDropMode.PhysicalDrop)
                {
                    SpawnPhysical(y.itemId, amount, origin);
                }
                else
                {
                    GrantDirect(y.itemId, amount);
                }
            }
        }

        private void GrantDirect(string itemId, int amount)
        {
            if (_gameManager != null)
            {
                _gameManager.AddResource(itemId, amount);
            }
        }

        private void SpawnPhysical(string itemId, int amount, Vector3 origin)
        {
            if (itemId == ResourceNodeItemIds.RawLog
                && _definition.LogPiecePrefab != null
                && _definition.LogTreeDefinition != null)
            {
                int logs = Mathf.Min(amount, MaxPhysicalPieces);
                for (int i = 0; i < logs; i++)
                {
                    SpawnLogPiece(origin, i);
                }

                if (amount > logs)
                {
                    GrantDirect(itemId, amount - logs);
                }

                return;
            }

            int pieces = Mathf.Clamp(amount, 1, MaxPhysicalPieces);
            int perPiece = amount / pieces;
            int remainder = amount - perPiece * pieces;
            for (int i = 0; i < pieces; i++)
            {
                int share = perPiece + (i == 0 ? remainder : 0);
                Vector3 jitter = new Vector3((float)(Rng.NextDouble() - 0.5) * 0.9f, 0f, (float)(Rng.NextDouble() - 0.5) * 0.9f);
                ResourceDropPickup.Spawn(itemId, share, origin + jitter, _gameManager);
            }
        }

        private void SpawnLogPiece(Vector3 origin, int index)
        {
            float angle = index * 137.5f * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (0.6f + 0.25f * index);
            Quaternion rot = Quaternion.Euler(
                (float)(Rng.NextDouble() * 10.0 - 5.0),
                (float)(Rng.NextDouble() * 360.0),
                (float)(Rng.NextDouble() * 10.0 - 5.0));
            GameObject go = Instantiate(_definition.LogPiecePrefab, origin + offset, rot);
            LogPiece piece = go.GetComponent<LogPiece>();
            if (piece != null)
            {
                piece.Initialize(_definition.LogTreeDefinition, _definition.LogPieceScale);
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb != null)
            {
                Vector3 vel = Vector3.up * 1.2f + offset.normalized * 0.7f;
#if UNITY_6000_0_OR_NEWER
                rb.linearVelocity = vel;
#else
                rb.velocity = vel;
#endif
            }
        }

        private void StopFeedback()
        {
            if (_feedback != null)
            {
                StopCoroutine(_feedback);
                _feedback = null;
            }

            if (!_depleted && _definition != null)
            {
                transform.localScale = _baseLocalScale;
                transform.rotation = _baseWorldRotation;
            }
        }

        private IEnumerator HitFeedbackRoutine(Vector3 hitDirection)
        {
            Vector3 flat = new Vector3(hitDirection.x, 0f, hitDirection.z);
            if (flat.sqrMagnitude < 0.001f)
            {
                flat = transform.forward;
            }

            Vector3 axis = Vector3.Cross(Vector3.up, flat.normalized);
            if (axis.sqrMagnitude < 0.001f)
            {
                axis = Vector3.right;
            }

            float duration = Mathf.Max(0.05f, _definition.ShakeDuration);
            float squash = _definition.HitSquash;
            float angleMax = _definition.ShakeAngle;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float k = Mathf.Clamp01(elapsed / duration);
                float angle = Mathf.Sin(k * Mathf.PI * 2f) * (1f - k) * angleMax;
                float sq = Mathf.Sin(k * Mathf.PI) * squash;
                transform.rotation = Quaternion.AngleAxis(angle, axis) * _baseWorldRotation;
                transform.localScale = new Vector3(
                    _baseLocalScale.x * (1f + sq * 0.5f),
                    _baseLocalScale.y * (1f - sq),
                    _baseLocalScale.z * (1f + sq * 0.5f));
                yield return null;
            }

            transform.rotation = _baseWorldRotation;
            transform.localScale = _baseLocalScale;
            _feedback = null;
        }

        private IEnumerator DepleteRoutine()
        {
            float duration = Mathf.Max(0.05f, _definition.DepleteDuration);
            Vector3 startPos = transform.position;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float k = Mathf.Clamp01(elapsed / duration);
                float shrink = 1f - k * k;
                transform.localScale = _baseLocalScale * Mathf.Max(0.001f, shrink);
                transform.position = startPos + Vector3.down * (0.35f * k);
                yield return null;
            }

            _feedback = null;
            OnReleaseReady?.Invoke(this);
        }

        public static Material CreateTintMaterial(Color color, bool enableInstancing)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            Material mat = new Material(shader);
            mat.color = color;
            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", 0.05f);
            }

            mat.enableInstancing = enableInstancing;
            return mat;
        }
    }

    /// <summary>
    /// Small physical drop for non-log resources. Magnets to the player when close and always auto-collects
    /// after a timeout, so a harvested node's yield is never lost.
    /// </summary>
    public class ResourceDropPickup : MonoBehaviour
    {
        private const float SettleSeconds = 0.45f;
        private const float MagnetRadius = 3.2f;
        private const float CollectRadius = 0.95f;
        private const float MagnetSpeed = 8f;
        private const float AutoCollectSeconds = 120f;

        private string _itemId;
        private int _amount;
        private GameManager _gameManager;
        private Rigidbody _body;
        private float _age;
        private bool _collected;

        public static ResourceDropPickup Spawn(string itemId, int amount, Vector3 position, GameManager gameManager)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Drop_" + itemId;
            go.transform.position = position;
            go.transform.rotation = UnityEngine.Random.rotation;
            go.transform.localScale = Vector3.one * Mathf.Lerp(0.22f, 0.34f, Mathf.Clamp01(amount / 6f));

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = HarvestableNode.CreateTintMaterial(ColorFor(itemId), false);
            }

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.4f;
            ResourceDropPickup pickup = go.AddComponent<ResourceDropPickup>();
            pickup._itemId = itemId;
            pickup._amount = amount;
            pickup._gameManager = gameManager;
            pickup._body = rb;
            Vector3 toss = new Vector3(UnityEngine.Random.Range(-0.6f, 0.6f), 1.6f, UnityEngine.Random.Range(-0.6f, 0.6f));
#if UNITY_6000_0_OR_NEWER
            rb.linearVelocity = toss;
#else
            rb.velocity = toss;
#endif
            return pickup;
        }

        private static Color ColorFor(string itemId)
        {
            switch (itemId)
            {
                case ResourceNodeItemIds.Stone: return new Color(0.58f, 0.58f, 0.6f);
                case ResourceNodeItemIds.ResinSap: return new Color(0.86f, 0.62f, 0.18f);
                case ResourceNodeItemIds.PeatBiomass: return new Color(0.23f, 0.2f, 0.12f);
                case ResourceNodeItemIds.BranchesBark: return new Color(0.42f, 0.28f, 0.16f);
                case ResourceNodeItemIds.CharcoalWood: return new Color(0.12f, 0.12f, 0.13f);
                case ResourceNodeItemIds.MushroomsMoss: return new Color(0.62f, 0.2f, 0.18f);
                case ResourceNodeItemIds.WoodChips: return new Color(0.78f, 0.64f, 0.4f);
                default: return new Color(0.7f, 0.55f, 0.35f);
            }
        }

        private void Update()
        {
            if (_collected)
            {
                return;
            }

            _age += Time.deltaTime;
            if (_age >= AutoCollectSeconds)
            {
                Collect();
                return;
            }

            if (_age < SettleSeconds)
            {
                return;
            }

            Transform player = HarvestableNode.PlayerTransform;
            if (player == null)
            {
                return;
            }

            Vector3 target = player.position + Vector3.up * 1.0f;
            Vector3 delta = target - transform.position;
            float dist = delta.magnitude;
            if (dist <= CollectRadius)
            {
                Collect();
                return;
            }

            if (dist <= MagnetRadius)
            {
                if (_body != null && !_body.isKinematic)
                {
                    _body.isKinematic = true;
                }

                transform.position = Vector3.MoveTowards(transform.position, target, MagnetSpeed * Time.deltaTime);
            }
        }

        private void Collect()
        {
            if (_collected)
            {
                return;
            }

            _collected = true;
            if (_gameManager != null)
            {
                _gameManager.AddResource(_itemId, _amount);
            }

            Destroy(gameObject);
        }
    }
}
