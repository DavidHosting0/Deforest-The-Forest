using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Player
{
    public class PlayerInteractionController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private PlayerCarryController carryController;

        [Header("Raycast Settings")]
        [Min(0.5f)]
        [SerializeField] private float interactRange = 3.5f;
        [SerializeField] private LayerMask interactionLayerMask = ~0;

        [Header("Input")]
        [SerializeField] private KeyCode interactKey = KeyCode.E;
        [SerializeField] private int throwMouseButton = 1;

        public IInteractable CurrentInteractable { get; private set; }
        public IChoppable CurrentChoppable { get; private set; }
        public IDebarkable CurrentDebarkable { get; private set; }
        public bool HasAnyTarget => CurrentInteractable != null || CurrentChoppable != null || CurrentDebarkable != null;

        private void Awake()
        {
            if (interactRange < 16f)
            {
                interactRange = 16f;
            }
        }

        private void Update()
        {
            if (playerController != null && playerController.IsInputLocked)
            {
                ClearTargets();
                return;
            }

            UpdateFocusRaycast();
            HandleInteractionInput();
        }

        private void UpdateFocusRaycast()
        {
            ClearTargets();

            if (cameraTransform == null)
            {
                return;
            }

            Vector3 aim = cameraTransform.forward;
            Vector3 origin = cameraTransform.position;
            Ray ray = new Ray(origin, aim);
            float range = Mathf.Max(interactRange, 16f);
            bool hitSomething = Physics.Raycast(ray, out RaycastHit hit, range, interactionLayerMask, QueryTriggerInteraction.Collide);
            if (hitSomething)
            {
                IInteractable interactable = hit.collider.GetComponentInParent<IInteractable>();
                if (interactable != null && interactable.CanInteract(gameObject))
                {
                    CurrentInteractable = interactable;
                }

                IChoppable choppable = hit.collider.GetComponentInParent<IChoppable>();
                if (choppable != null && choppable.CanBeChopped)
                {
                    CurrentChoppable = choppable;
                }

                IDebarkable debarkable = hit.collider.GetComponentInParent<IDebarkable>();
                if (debarkable != null && debarkable.CanBeDebarked)
                {
                    CurrentDebarkable = debarkable;
                }
            }

            if (CurrentChoppable == null && TreeSwingAim.TryFind(ray, range, out ChopableTree tree, out float treeDistance))
            {
                bool blocked = hitSomething && hit.distance + 0.15f < treeDistance;
                if (!blocked)
                {
                    CurrentChoppable = tree;
                }
            }
        }

        private void HandleInteractionInput()
        {
            bool isCarrying = carryController != null && carryController.IsCarrying;

            if (isCarrying)
            {
                if (GameInput.GetKeyDown(interactKey))
                {
                    carryController.DropHeldItem(false);
                }
                else if (GameInput.GetMouseButtonDown(throwMouseButton))
                {
                    carryController.DropHeldItem(true);
                }
                return;
            }

            if (GameInput.GetKeyDown(interactKey) && CurrentInteractable != null)
            {
                CurrentInteractable.Interact(gameObject);
            }
        }

        private void ClearTargets()
        {
            CurrentInteractable = null;
            CurrentChoppable = null;
            CurrentDebarkable = null;
        }
    }
}
