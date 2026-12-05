using System;
using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    [RequireComponent(typeof(Rigidbody))]
    public class BarkScrap : MonoBehaviour, IHoldable, ISellable
    {
        [SerializeField] private TreeDefinition treeDefinition;
        [SerializeField] private Rigidbody scrapRigidbody;
        [SerializeField] private Collider[] scrapColliders;
        [Min(0.1f)]
        [SerializeField] private float carryWeight = 0.25f;

        private bool _isHeld;
        private bool _isSold;

        public Transform HoldTransform => transform;
        public Rigidbody Body => scrapRigidbody;
        public float CarryWeight => carryWeight;
        public bool IsHeld => _isHeld;
        public bool CanBeSold => !_isSold;

        public string DisplayName => treeDefinition != null
            ? $"{treeDefinition.DisplayName} Bark"
            : "Bark Scrap";

        public string InteractionPrompt => $"[E] Pick up  ·  {DisplayName}";

        private void Awake()
        {
            if (scrapRigidbody == null)
            {
                scrapRigidbody = GetComponent<Rigidbody>();
            }

            if (scrapColliders == null || scrapColliders.Length == 0)
            {
                scrapColliders = GetComponentsInChildren<Collider>();
            }
        }

        public void Initialize(TreeDefinition definition)
        {
            treeDefinition = definition;
            _isSold = false;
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

            if (scrapRigidbody != null)
            {
                scrapRigidbody.isKinematic = true;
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

            if (scrapRigidbody != null)
            {
                scrapRigidbody.isKinematic = false;
#if UNITY_6000_0_OR_NEWER
                scrapRigidbody.linearVelocity = throwVelocity;
#else
                scrapRigidbody.velocity = throwVelocity;
#endif
            }
        }

        public double GetSaleValue(float valueMultiplier)
        {
            double baseValue = treeDefinition != null ? treeDefinition.BarkScrapValue : 2d;
            return Math.Ceiling(baseValue * Math.Max(0.01f, valueMultiplier));
        }

        public void OnSold()
        {
            if (_isSold)
            {
                return;
            }

            _isSold = true;
            Destroy(gameObject);
        }

        private void SetCollidersEnabled(bool enabledState)
        {
            if (scrapColliders == null)
            {
                return;
            }

            for (int i = 0; i < scrapColliders.Length; i++)
            {
                if (scrapColliders[i] != null)
                {
                    scrapColliders[i].enabled = enabledState;
                }
            }
        }
    }
}
