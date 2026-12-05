using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI;

namespace DeForest.Factory
{
    /// <summary>
    /// Look at a placed factory machine/belt and press Del or X to pick it up back into Factory inventory stock.
    /// No separate delete mode — place from Tab inventory; Del/X picks up placed pieces.
    /// </summary>
    public class FactoryDeconstructController : MonoBehaviour
    {
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FactoryPlacementController placementController;
        [SerializeField] private FactoryShopUI factoryShopUi;
        [SerializeField] private FactoryBuildModeUI buildModeUi;
        [SerializeField] private FactoryInventoryUI inventoryUi;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private float maxPickupDistance = 8f;
        [SerializeField] private LayerMask pickupMask = ~0;
        [SerializeField] private KeyCode primaryDeleteKey = KeyCode.Delete;
        [SerializeField] private KeyCode alternateDeleteKey = KeyCode.X;

        private InteractionPromptUI _promptUi;
        private readonly InteractionPromptModel _supplement = new InteractionPromptModel();
        private ProcessingMachine _focusedMachine;
        private ConveyorLine _focusedBelt;
        private bool _demolishRefundMode;
        private bool _demolishArmedPrev;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveRefs();
        }

        private void Update()
        {
            if (buildModeUi == null)
            {
                buildModeUi = FindAnyObjectByType<FactoryBuildModeUI>();
            }

            bool buildOpen = buildModeUi != null && buildModeUi.IsOpen;
            bool demolishActive = _demolishRefundMode || (buildModeUi != null && buildModeUi.IsDemolishMode);

            if (!GameplayLive ||
                FactoryPlacementController.IsAnyPlacing ||
                (factoryShopUi != null && factoryShopUi.IsOpen) ||
                (inventoryUi != null && inventoryUi.IsOpen))
            {
                ClearFocus();
                SetPrompt(null);
                return;
            }

            // Baumodus: Del/X only while Abriss is armed. World: Del/X pickup when input free.
            if (buildOpen)
            {
                if (!demolishActive)
                {
                    ClearFocus();
                    SetPrompt(null);
                    return;
                }
            }
            else if (playerController != null && playerController.IsInputLocked)
            {
                ClearFocus();
                SetPrompt(null);
                return;
            }

            UpdateFocusRaycast();
            UpdatePrompt();

            if (_focusedMachine == null && _focusedBelt == null)
            {
                return;
            }

            if (GameInput.GetKeyDown(primaryDeleteKey) || GameInput.GetKeyDown(alternateDeleteKey))
            {
                if (demolishActive)
                {
                    // Skip the same frame Baumodus arms Abriss (X toggles mode in FactoryBuildModeUI).
                    if (!buildOpen || _demolishArmedPrev)
                    {
                        TryDemolishFocused();
                    }
                }
                else if (!buildOpen)
                {
                    TryPickupFocused();
                }
            }

            _demolishArmedPrev = demolishActive;
        }

        /// <summary>Baumodus Abriss: refund 75% instead of returning stock.</summary>
        public void SetDemolishRefundMode(bool enabled)
        {
            _demolishRefundMode = enabled;
            if (!enabled)
            {
                ClearFocus();
                SetPrompt(null);
            }
        }

        public void SetReferences(
            FactoryManager manager,
            FactoryPlacementController placement,
            FactoryShopUI shop,
            FactoryInventoryUI inventory,
            FirstPersonController controller,
            RainforestIntro intro,
            Camera camera)
        {
            factoryManager = manager;
            placementController = placement;
            factoryShopUi = shop;
            inventoryUi = inventory;
            playerController = controller;
            rainforestIntro = intro;
            viewCamera = camera;
        }

        private void ResolveRefs()
        {
            if (factoryManager == null) factoryManager = FindAnyObjectByType<FactoryManager>();
            if (placementController == null) placementController = FindAnyObjectByType<FactoryPlacementController>();
            if (factoryShopUi == null) factoryShopUi = FindAnyObjectByType<FactoryShopUI>();
            if (inventoryUi == null) inventoryUi = FindAnyObjectByType<FactoryInventoryUI>();
            if (playerController == null) playerController = FindAnyObjectByType<FirstPersonController>();
            if (rainforestIntro == null) rainforestIntro = FindAnyObjectByType<RainforestIntro>();
            if (viewCamera == null && playerController != null)
            {
                viewCamera = playerController.GetComponentInChildren<Camera>();
            }

            if (viewCamera == null) viewCamera = Camera.main;
        }

        private void UpdateFocusRaycast()
        {
            ClearFocus();
            if (viewCamera == null)
            {
                viewCamera = Camera.main;
            }

            if (viewCamera == null)
            {
                return;
            }

            Ray ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            if (!Physics.Raycast(ray, out RaycastHit hit, maxPickupDistance, pickupMask, QueryTriggerInteraction.Ignore))
            {
                return;
            }

            ProcessingMachine machine = hit.collider.GetComponentInParent<ProcessingMachine>();
            if (machine != null)
            {
                _focusedMachine = machine;
                return;
            }

            ConveyorLine belt = hit.collider.GetComponentInParent<ConveyorLine>();
            if (belt != null)
            {
                _focusedBelt = belt;
            }
        }

        private void TryPickupFocused()
        {
            if (factoryManager == null)
            {
                ResolveRefs();
            }

            if (factoryManager == null)
            {
                return;
            }

            bool ok = false;
            if (_focusedMachine != null)
            {
                ok = factoryManager.TryPickupMachine(_focusedMachine);
            }
            else if (_focusedBelt != null)
            {
                ok = factoryManager.TryPickupBelt(_focusedBelt);
            }

            if (ok)
            {
                ClearFocus();
                SetPrompt(null);
            }
        }

        private void TryDemolishFocused()
        {
            if (factoryManager == null)
            {
                ResolveRefs();
            }

            if (factoryManager == null)
            {
                return;
            }

            bool ok = false;
            if (_focusedMachine != null)
            {
                ok = factoryManager.TryDemolishMachine(_focusedMachine);
            }
            else if (_focusedBelt != null)
            {
                ok = factoryManager.TryDemolishBelt(_focusedBelt);
            }

            if (ok)
            {
                ClearFocus();
                SetPrompt(null);
            }
        }

        private void UpdatePrompt()
        {
            bool demolish = _demolishRefundMode || (buildModeUi != null && buildModeUi.IsDemolishMode);
            if (_focusedMachine != null)
            {
                string name = string.IsNullOrEmpty(_focusedMachine.DisplayName)
                    ? "Maschine"
                    : _focusedMachine.DisplayName;
                SetPrompt(demolish
                    ? $"[Del/X] Abriss 75%  ·  {name}"
                    : $"[Del/X] Aufnehmen  ·  {name}");
                return;
            }

            if (_focusedBelt != null)
            {
                string name = string.IsNullOrEmpty(_focusedBelt.DisplayName)
                    ? "Band"
                    : _focusedBelt.DisplayName;
                SetPrompt(demolish
                    ? $"[Del/X] Abriss 75%  ·  {name}"
                    : $"[Del/X] Aufnehmen  ·  {name}");
                return;
            }

            SetPrompt(null);
        }

        private void ClearFocus()
        {
            _focusedMachine = null;
            _focusedBelt = null;
        }

        private void SetPrompt(string text)
        {
            if (_promptUi == null && string.IsNullOrEmpty(text))
            {
                return;
            }

            if (_promptUi == null)
            {
                _promptUi = FindAnyObjectByType<InteractionPromptUI>();
                if (_promptUi == null)
                {
                    return;
                }
            }

            _supplement.Clear();
            if (!string.IsNullOrEmpty(text))
            {
                InteractionPromptParser.Parse(text, null, _supplement);
            }

            _promptUi.SetSupplement(_supplement);
        }
    }
}
