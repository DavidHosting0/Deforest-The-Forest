using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI;

namespace DeForest.Factory
{
    /// <summary>
    /// Free placement mode for factory inventory items: ground raycast, yaw rotate, confirm click/E.
    /// Shows a Bauhammer viewmodel in-hand while placing.
    /// </summary>
    public class FactoryPlacementController : MonoBehaviour
    {
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private ToolController toolController;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private float maxPlaceDistance = 40f;
        [SerializeField] private float rotateStepDegrees = 15f;
        [SerializeField] private LayerMask groundMask = ~0;

        private bool _active;
        private bool _isMachine;
        private bool _buyOnPlace;
        private string _catalogId;
        private string _displayName;
        private GameObject _ghost;
        private float _yaw;
        private bool _hasValidHit;
        private Vector3 _hitPoint;
        private Vector3 _placePosition;
        private float _placeYaw;
        private bool _snapped;
        private bool _holdingBauhammer;
        private FactoryBuildCatalogSO _buildCatalog;

        /// <summary>True while any placement controller is aiming a ghost (blocks tool swing / E interact).</summary>
        private static bool _isPlacing;

        /// <summary>Set by other placement tools (placeable garage) so tools and interaction stay blocked while they place.</summary>
        public static bool ExternalPlacing { get; set; }

        public static bool IsAnyPlacing => _isPlacing || ExternalPlacing;

        public bool IsPlacing => _active;
        public string ActiveCatalogId => _catalogId;
        public bool ActiveIsMachine => _isMachine;

        public event System.Action OnPlacementEnded;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            if (factoryManager == null)
            {
                factoryManager = FindAnyObjectByType<FactoryManager>();
            }

            if (playerController == null)
            {
                playerController = FindAnyObjectByType<FirstPersonController>();
            }

            if (toolController == null)
            {
                toolController = FindAnyObjectByType<ToolController>();
            }

            if (rainforestIntro == null)
            {
                rainforestIntro = FindAnyObjectByType<RainforestIntro>();
            }

            if (viewCamera == null && playerController != null)
            {
                viewCamera = playerController.GetComponentInChildren<Camera>();
            }

            if (viewCamera == null)
            {
                viewCamera = Camera.main;
            }
        }

        private void OnDisable()
        {
            if (_active)
            {
                CancelPlacement();
            }
        }

        private void Update()
        {
            if (!_active)
            {
                return;
            }

            if (!GameplayLive)
            {
                CancelPlacement();
                return;
            }

            if (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetMouseButtonDown(1))
            {
                CancelPlacement();
                return;
            }

            float scroll = GameInput.ScrollAxis;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                _yaw += scroll > 0f ? rotateStepDegrees : -rotateStepDegrees;
            }

            if (GameInput.GetKeyDown(KeyCode.Q))
            {
                _yaw -= rotateStepDegrees;
            }

            if (GameInput.GetKeyDown(KeyCode.R))
            {
                _yaw += rotateStepDegrees;
            }

            UpdateGhostFromRay();

            bool confirm =
                GameInput.GetKeyDown(KeyCode.E) ||
                GameInput.GetMouseButtonDown(0);
            if (confirm && _hasValidHit)
            {
                ConfirmPlacement();
            }
        }

        public void SetReferences(
            FactoryManager manager,
            FirstPersonController controller,
            Camera camera,
            RainforestIntro intro,
            ToolController tools = null)
        {
            factoryManager = manager;
            playerController = controller;
            viewCamera = camera;
            rainforestIntro = intro;
            if (tools != null)
            {
                toolController = tools;
            }
            else if (toolController == null)
            {
                toolController = FindAnyObjectByType<ToolController>();
            }
        }

        public bool BeginPlaceMachine(string machineId, string displayName = null)
        {
            if (factoryManager == null || string.IsNullOrEmpty(machineId))
            {
                return false;
            }

            if (factoryManager.GetInventoryMachineCount(machineId) <= 0)
            {
                return false;
            }

            return Begin(machineId, displayName, isMachine: true, buyOnPlace: false);
        }

        public bool BeginPlaceBelt(string beltId, string displayName = null)
        {
            if (factoryManager == null || string.IsNullOrEmpty(beltId))
            {
                return false;
            }

            if (factoryManager.GetInventoryBeltCount(beltId) <= 0)
            {
                return false;
            }

            return Begin(beltId, displayName, isMachine: false, buyOnPlace: false);
        }

        /// <summary>Baumodus (A20): ghost then spend+spawn on confirm.</summary>
        public bool BeginBuyAndPlaceMachine(string machineId, string displayName = null, FactoryBuildCatalogSO catalog = null)
        {
            if (factoryManager == null || string.IsNullOrEmpty(machineId) || !factoryManager.IsUnlocked)
            {
                return false;
            }

            _buildCatalog = catalog;
            return Begin(machineId, displayName, isMachine: true, buyOnPlace: true);
        }

        public bool BeginBuyAndPlaceBelt(string beltId, string displayName = null, FactoryBuildCatalogSO catalog = null)
        {
            if (factoryManager == null || string.IsNullOrEmpty(beltId) || !factoryManager.IsUnlocked)
            {
                return false;
            }

            _buildCatalog = catalog;
            return Begin(beltId, displayName, isMachine: false, buyOnPlace: true);
        }

        public void CancelPlacement()
        {
            if (!_active)
            {
                return;
            }

            EndPlacementSession();
        }

        private void EndPlacementSession()
        {
            DestroyGhost();
            ClearBauhammer();
            _active = false;
            _isPlacing = false;
            _buyOnPlace = false;
            _catalogId = null;
            _displayName = null;
            _hasValidHit = false;
            OnPlacementEnded?.Invoke();
        }

        private bool Begin(string catalogId, string displayName, bool isMachine, bool buyOnPlace)
        {
            CancelPlacement();
            _catalogId = catalogId;
            _displayName = string.IsNullOrEmpty(displayName) ? catalogId : displayName;
            _isMachine = isMachine;
            _buyOnPlace = buyOnPlace;
            _yaw = playerController != null ? playerController.transform.eulerAngles.y : 0f;
            _active = true;
            _isPlacing = true;
            ShowBauhammer();
            BuildGhost();
            return true;
        }

        private void ShowBauhammer()
        {
            if (toolController == null)
            {
                toolController = FindAnyObjectByType<ToolController>();
            }

            if (toolController == null)
            {
                return;
            }

            GameObject hammer = FactoryBauhammerVisual.Build();
            toolController.SetViewModelOverride(hammer);
            _holdingBauhammer = true;
        }

        private void ClearBauhammer()
        {
            if (!_holdingBauhammer)
            {
                return;
            }

            _holdingBauhammer = false;
            if (toolController != null)
            {
                toolController.ClearViewModelOverride();
            }
        }

        private void ConfirmPlacement()
        {
            if (factoryManager == null || string.IsNullOrEmpty(_catalogId) || !_hasValidHit)
            {
                return;
            }

            Quaternion rot = Quaternion.Euler(0f, _placeYaw, 0f);
            bool ok;
            if (_buyOnPlace)
            {
                ok = _isMachine
                    ? factoryManager.TryBuyAndPlaceMachine(_catalogId, _placePosition, rot)
                    : factoryManager.TryBuyAndPlaceBelt(_catalogId, _placePosition, rot);
            }
            else
            {
                ok = _isMachine
                    ? factoryManager.TryPlaceMachine(_catalogId, _placePosition, rot)
                    : factoryManager.TryPlaceBelt(_catalogId, _placePosition, rot);
            }

            if (!ok)
            {
                return;
            }

            EndPlacementSession();
        }

        private void UpdateGhostFromRay()
        {
            if (viewCamera == null)
            {
                viewCamera = Camera.main;
            }

            if (viewCamera == null)
            {
                _hasValidHit = false;
                SetGhostVisible(false);
                return;
            }

            Ray ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, maxPlaceDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                _hasValidHit = true;
                _hitPoint = hit.point;
                _placePosition = _hitPoint;
                _placeYaw = _yaw;
                _snapped = TrySnapToPorts();
                if (_ghost != null)
                {
                    _ghost.transform.SetPositionAndRotation(_placePosition, Quaternion.Euler(0f, _placeYaw, 0f));
                    SetGhostVisible(true);
                    SetGhostTint(true);
                }
            }
            else
            {
                _hasValidHit = false;
                SetGhostTint(false);
            }
        }

        /// <summary>Snaps the ghost onto nearby free machine ports / belt ends so belts line up exactly.</summary>
        private bool TrySnapToPorts()
        {
            if (factoryManager == null || string.IsNullOrEmpty(_catalogId))
            {
                return false;
            }

            if (_isMachine)
            {
                return FactoryPorts.TrySnapMachine(_catalogId, factoryManager.Belts, _hitPoint, ref _placePosition, ref _placeYaw);
            }

            return FactoryPorts.TrySnapBelt(
                _ghost != null ? _ghost.transform : null,
                factoryManager.Machines,
                factoryManager.Belts,
                _hitPoint,
                ref _placePosition,
                ref _placeYaw);
        }

        private void BuildGhost()
        {
            DestroyGhost();
            _ghost = new GameObject($"FactoryPlaceGhost_{_catalogId}");
            _ghost.transform.rotation = Quaternion.Euler(0f, _yaw, 0f);

            if (_isMachine)
            {
                FactoryMachineVisualFactory.BuildInto(_ghost, _catalogId);
                FactoryMachineMotion.ApplyForMachineId(_ghost, _catalogId, null, _buildCatalog, forcePreview: true);
            }
            else
            {
                ConveyorBeltTier tier = ConveyorBeltTier.Standard;
                if (factoryManager != null &&
                    factoryManager.Config != null &&
                    factoryManager.Config.TryGetBelt(_catalogId, out FactoryBeltCatalogEntry entry))
                {
                    tier = entry.tier;
                }

                FactoryBeltVisualFactory.BuildInto(_ghost, _catalogId, tier);
            }

            // Ghost must not block the ground raycast.
            Collider[] colliders = _ghost.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = false;
                }
            }

            SetGhostTint(false);
            SetGhostVisible(false);
        }

        private void DestroyGhost()
        {
            if (_ghost != null)
            {
                Destroy(_ghost);
                _ghost = null;
            }
        }

        private void SetGhostVisible(bool visible)
        {
            if (_ghost != null)
            {
                _ghost.SetActive(visible);
            }
        }

        private void SetGhostTint(bool valid)
        {
            if (_ghost == null)
            {
                return;
            }

            Color tint = valid
                ? new Color(0.35f, 0.95f, 0.55f, 0.55f)
                : new Color(0.95f, 0.35f, 0.3f, 0.45f);

            Renderer[] renderers = _ghost.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                Material[] mats = r.materials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null)
                    {
                        continue;
                    }

                    if (mats[m].HasProperty("_BaseColor"))
                    {
                        mats[m].SetColor("_BaseColor", tint);
                    }
                    else if (mats[m].HasProperty("_Color"))
                    {
                        mats[m].color = tint;
                    }
                }
            }
        }
    }
}
