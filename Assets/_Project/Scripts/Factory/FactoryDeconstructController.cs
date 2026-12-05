using TMPro;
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
        [SerializeField] private FactoryInventoryUI inventoryUi;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private float maxPickupDistance = 8f;
        [SerializeField] private LayerMask pickupMask = ~0;
        [SerializeField] private KeyCode primaryDeleteKey = KeyCode.Delete;
        [SerializeField] private KeyCode alternateDeleteKey = KeyCode.X;

        private TMP_Text _promptText;
        private ProcessingMachine _focusedMachine;
        private ConveyorLine _focusedBelt;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveRefs();
        }

        private void Update()
        {
            if (!GameplayLive ||
                (playerController != null && playerController.IsInputLocked) ||
                FactoryPlacementController.IsAnyPlacing ||
                (factoryShopUi != null && factoryShopUi.IsOpen) ||
                (inventoryUi != null && inventoryUi.IsOpen))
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
                TryPickupFocused();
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

        private void UpdatePrompt()
        {
            if (_focusedMachine != null)
            {
                string name = string.IsNullOrEmpty(_focusedMachine.DisplayName)
                    ? "machine"
                    : _focusedMachine.DisplayName;
                SetPrompt($"[Del/X] Pick up {name}");
                return;
            }

            if (_focusedBelt != null)
            {
                string name = string.IsNullOrEmpty(_focusedBelt.DisplayName)
                    ? "belt"
                    : _focusedBelt.DisplayName;
                SetPrompt($"[Del/X] Pick up {name}");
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
            EnsurePromptUi();
            if (_promptText == null)
            {
                return;
            }

            bool show = !string.IsNullOrEmpty(text);
            _promptText.gameObject.SetActive(show);
            if (show)
            {
                _promptText.text = text;
            }
        }

        private void EnsurePromptUi()
        {
            if (_promptText != null)
            {
                return;
            }

            Canvas canvas = FindAnyObjectByType<Canvas>();
            Transform parent = canvas != null ? canvas.transform : transform;
            Transform gameplay = parent.Find("GameplayGroup");
            if (gameplay != null)
            {
                parent = gameplay;
            }

            GameObject go = new GameObject("FactoryPickupPrompt", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, -132f);
            rt.sizeDelta = new Vector2(520f, 32f);

            TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 20f;
            label.fontStyle = FontStyles.Bold;
            label.color = new Color(0.98f, 0.79f, 0.32f, 1f);
            label.raycastTarget = false;
            _promptText = label;
            go.SetActive(false);
        }
    }
}
