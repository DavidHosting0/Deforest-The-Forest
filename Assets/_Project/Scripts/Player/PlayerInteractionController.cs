using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Tools;
using DeforestTheForest.Machines;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Player
{
    public class PlayerInteractionController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private PlayerCarryController carryController;
        [SerializeField] private ToolController toolController;

        [Header("Raycast Settings")]
        [Min(0.5f)]
        [SerializeField] private float interactRange = 3.2f;
        [SerializeField] private LayerMask interactionLayerMask = ~0;

        [Header("Input")]
        [SerializeField] private KeyCode interactKey = KeyCode.E;
        [SerializeField] private KeyCode secondaryInteractKey = KeyCode.F;
        [SerializeField] private int throwMouseButton = 1;

        public IInteractable CurrentInteractable { get; private set; }
        public IChoppable CurrentChoppable { get; private set; }
        public IDebarkable CurrentDebarkable { get; private set; }
        public VehicleAgent CurrentVehicle { get; private set; }
        public LogTrunk CurrentLogTrunk { get; private set; }
        public LogPiece CurrentLogPiece { get; private set; }
        public bool HasAnyTarget =>
            CurrentInteractable != null ||
            CurrentChoppable != null ||
            CurrentDebarkable != null ||
            CurrentLogTrunk != null ||
            CurrentLogPiece != null;

        private void Awake()
        {
            if (toolController == null)
            {
                toolController = GetComponent<ToolController>();
            }
        }

        private void Update()
        {
            if (playerController != null && playerController.IsInputLocked)
            {
                ClearTargets();
                return;
            }

            if (DeForest.Factory.FactoryPlacementController.IsAnyPlacing)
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

            // While boarded, keep the driven vehicle as the primary interactable (exit / cargo).
            VehicleAgent driver = VehicleAgent.ActiveDriver;
            if (driver != null && driver.IsBoarded)
            {
                CurrentVehicle = driver;
                CurrentInteractable = driver;
                return;
            }

            if (cameraTransform == null)
            {
                return;
            }

            Vector3 aim = cameraTransform.forward;
            Vector3 origin = cameraTransform.position;
            Ray ray = new Ray(origin, aim);

            float toolRange = toolController != null && toolController.ActiveTool != null
                ? Mathf.Max(0.5f, toolController.ActiveTool.HitRange)
                : 2.8f;
            float maxRayRange = Mathf.Max(interactRange, toolRange);

            if (ForestZoneStreamer.Instance != null)
            {
                ForestZoneStreamer.Instance.TryPromoteNearRay(ray, toolRange + 1.2f);
            }

            bool hitSomething = Physics.Raycast(ray, out RaycastHit hit, maxRayRange, interactionLayerMask, QueryTriggerInteraction.Collide);
            if (hitSomething)
            {
                if (hit.distance <= interactRange)
                {
                    CurrentLogTrunk = hit.collider.GetComponentInParent<LogTrunk>();
                    CurrentLogPiece = hit.collider.GetComponentInParent<LogPiece>();

                    IInteractable interactable = hit.collider.GetComponentInParent<IInteractable>();
                    if (interactable != null && interactable.CanInteract(gameObject))
                    {
                        CurrentInteractable = interactable;
                    }
                }

                CurrentVehicle = hit.collider.GetComponentInParent<VehicleAgent>();

                if (hit.distance <= toolRange)
                {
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
            }

            if (CurrentChoppable == null && TreeSwingAim.TryFind(ray, toolRange, out ChopableTree tree, out float treeDistance))
            {
                bool blocked = hitSomething && hit.distance + 0.15f < treeDistance;
                if (!blocked)
                {
                    CurrentChoppable = tree;
                }
            }

            // Carlo: keep F-actions on the towed cart without stealing [E] from shops / trees under the crosshair.
            if (CurrentVehicle == null)
            {
                TryResolveTowedVehicleFallback(claimInteractable: CurrentInteractable == null);
            }
        }

        private void TryResolveTowedVehicleFallback(bool claimInteractable)
        {
            VehicleAgent agent = VehicleAgent.ActiveTow;
            if (agent == null || !agent.IsTowing || !agent.IsPlayerDriven)
            {
                return;
            }

            CurrentVehicle = agent;
            if (claimInteractable && CurrentInteractable == null)
            {
                CurrentInteractable = agent;
            }
        }

        private void HandleInteractionInput()
        {
            bool isCarrying = carryController != null && carryController.IsCarrying;
            VehicleAgent vehicle = CurrentVehicle;

            if (GameInput.GetKeyDown(secondaryInteractKey))
            {
                if (vehicle != null && vehicle.IsBoarded && vehicle.HasFunctionModule)
                {
                    return;
                }

                if (vehicle != null && carryController != null)
                {
                    if (isCarrying && vehicle.CanAcceptLogFrom(carryController))
                    {
                        vehicle.TryLoadFromCarrier(carryController);
                        return;
                    }

                    if (!isCarrying && vehicle.HasCargo)
                    {
                        vehicle.TryUnloadToCarrier(carryController);
                        return;
                    }
                }

                if (CurrentInteractable is ISecondaryInteractable secondary && secondary.CanSecondaryInteract(gameObject))
                {
                    secondary.SecondaryInteract(gameObject);
                    return;
                }
            }

            if (isCarrying)
            {
                if (GameInput.GetKeyDown(interactKey))
                {
                    if (vehicle != null && vehicle.CanAcceptLogFrom(carryController))
                    {
                        vehicle.TryLoadFromCarrier(carryController);
                    }
                    else if (CurrentInteractable is VehicleAgent cart && cart.CanAcceptLogFrom(carryController))
                    {
                        cart.TryLoadFromCarrier(carryController);
                    }
                    else if (CurrentInteractable is ICarryReceiver receiver && receiver.CanAcceptCarried(carryController))
                    {
                        receiver.TryAcceptCarried(carryController);
                    }
                    else
                    {
                        carryController.DropHeldItem(false);
                    }
                }
                else if (GameInput.GetMouseButtonDown(throwMouseButton))
                {
                    carryController.DropHeldItem(true);
                }
                return;
            }

            if (GameInput.GetKeyDown(interactKey))
            {
                if (CurrentInteractable != null)
                {
                    CurrentInteractable.Interact(gameObject);
                }
                else if (CurrentLogPiece != null && !CurrentLogPiece.IsHandCarryable)
                {
                    CurrentLogPiece.NotifyTooHeavy();
                }
            }
        }

        private void ClearTargets()
        {
            CurrentInteractable = null;
            CurrentChoppable = null;
            CurrentDebarkable = null;
            CurrentVehicle = null;
            CurrentLogTrunk = null;
            CurrentLogPiece = null;
        }
    }
}
