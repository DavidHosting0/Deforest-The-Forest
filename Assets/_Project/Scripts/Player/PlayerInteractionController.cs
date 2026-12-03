using UnityEngine;
using DeforestTheForest.Core;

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

            Ray ray = new Ray(cameraTransform.position, cameraTransform.forward);
            if (!Physics.Raycast(ray, out RaycastHit hit, interactRange, interactionLayerMask, QueryTriggerInteraction.Ignore))
            {
                return;
            }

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
