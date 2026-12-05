using System;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Placement mode for bought garages: camera ray onto the terrain, terrain-aligned ghost with colour feedback,
    /// Q/R/scroll rotate, E or left click confirm, Esc or right click cancel (the garage stays in Tab inventory and can
    /// be placed again from there). Reuses the factory Bauhammer viewmodel and blocks tools/interaction through
    /// <see cref="FactoryPlacementController.ExternalPlacing"/>.
    /// </summary>
    public sealed class GaragePlacementController : MonoBehaviour
    {
        private const float ConfirmGraceSeconds = 0.35f;
        private static readonly Color ValidTint = new Color(0.2f, 0.9f, 0.4f, 0.32f);
        private static readonly Color InvalidTint = new Color(0.95f, 0.25f, 0.2f, 0.32f);

        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private ToolController toolController;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private RainforestIntro rainforestIntro;
        [SerializeField] private float maxPlaceDistance = 60f;
        [SerializeField] private float rotateStepDegrees = 15f;
        [SerializeField] private LayerMask groundMask = ~0;

        private static GaragePlacementController _instance;

        private bool _active;
        private float _yaw;
        private float _activeSince;
        private GameObject _ghost;
        private Renderer[] _ghostRenderers;
        private Material _ghostMaterial;
        private bool _holdingHammer;
        private bool _lastValid;
        private Vector3 _lastPosition;
        private GaragePlacementValidator.Result _lastResult;

        public static GaragePlacementController Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<GaragePlacementController>();
                }

                return _instance;
            }
        }

        public bool IsPlacing => _active;
        public bool LastPlacementValid => _lastValid;
        public string LastInvalidReason => _lastResult.Reason;
        public float CurrentYaw => _yaw;

        /// <summary>Raised on confirm with the validated position (terrain aligned) and rotation.</summary>
        public event Action<Vector3, Quaternion> Confirmed;
        public event Action Cancelled;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[GaragePlacementController] Duplicate instance on " + name, this);
            }
            else
            {
                _instance = this;
            }

            ResolveReferences();
        }

        private void OnDisable()
        {
            if (_active)
            {
                Cancel();
            }
        }

        public bool Begin()
        {
            if (_active)
            {
                return true;
            }

            ResolveReferences();
            _yaw = playerController != null ? playerController.transform.eulerAngles.y : 0f;
            _active = true;
            _activeSince = Time.unscaledTime;
            FactoryPlacementController.ExternalPlacing = true;
            ShowHammer();
            BuildGhost();
            return true;
        }

        public void Cancel()
        {
            if (!_active)
            {
                return;
            }

            EndSession();
            Cancelled?.Invoke();
        }

        private void Update()
        {
            if (!_active)
            {
                return;
            }

            if (!GameplayLive)
            {
                Cancel();
                return;
            }

            if (GameInput.GetKeyDown(KeyCode.Escape) || GameInput.GetMouseButtonDown(1))
            {
                Cancel();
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

            UpdateGhost();

            bool confirm = GameInput.GetKeyDown(KeyCode.E) || GameInput.GetMouseButtonDown(0);
            if (confirm && Time.unscaledTime - _activeSince > ConfirmGraceSeconds)
            {
                if (_lastValid)
                {
                    Vector3 position = _lastPosition;
                    Quaternion rotation = Quaternion.Euler(0f, _yaw, 0f);
                    EndSession();
                    Confirmed?.Invoke(position, rotation);
                }
                else
                {
                    GarageToast.Show(_lastResult.Reason, new Color(1f, 0.45f, 0.4f));
                }
            }
        }

        private void UpdateGhost()
        {
            if (viewCamera == null)
            {
                viewCamera = Camera.main;
            }

            if (viewCamera == null)
            {
                _lastValid = false;
                return;
            }

            Ray ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            if (!Physics.Raycast(ray, out RaycastHit hit, maxPlaceDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                _lastValid = false;
                _lastResult.Reason = "Kein Boden in Reichweite.";
                SetGhostVisible(false);
                GarageToast.SetHint(HintLine(_lastResult.Reason), InvalidTint.WithAlpha(1f));
                return;
            }

            _lastResult = GaragePlacementValidator.Evaluate(hit.point, _yaw, _ghost != null ? _ghost.transform : null);
            _lastValid = _lastResult.Valid;
            _lastPosition = new Vector3(hit.point.x, _lastResult.GroundY, hit.point.z);
            if (_ghost != null)
            {
                _ghost.transform.SetPositionAndRotation(_lastPosition, Quaternion.Euler(0f, _yaw, 0f));
                SetGhostVisible(true);
                SetGhostTint(_lastValid ? ValidTint : InvalidTint);
            }

            GarageToast.SetHint(HintLine(_lastValid ? string.Empty : _lastResult.Reason), (_lastValid ? ValidTint : InvalidTint).WithAlpha(1f));
        }

        private static string HintLine(string problem)
        {
            string controls = "[E / LMB] Platzieren   [Q / R / Mausrad] Drehen   [RMB / Esc] Abbrechen (Inventar/Tab)";
            return string.IsNullOrEmpty(problem) ? controls : problem + "\n" + controls;
        }

        private void EndSession()
        {
            _active = false;
            FactoryPlacementController.ExternalPlacing = false;
            ClearHammer();
            DestroyGhost();
            GarageToast.ClearHint();
        }

        private void ResolveReferences()
        {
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

        private void ShowHammer()
        {
            if (toolController == null)
            {
                return;
            }

            toolController.SetViewModelOverride(FactoryBauhammerVisual.Build());
            _holdingHammer = true;
        }

        private void ClearHammer()
        {
            if (!_holdingHammer)
            {
                return;
            }

            _holdingHammer = false;
            if (toolController != null)
            {
                toolController.ClearViewModelOverride();
            }
        }

        private void BuildGhost()
        {
            DestroyGhost();
            _ghost = new GameObject("GarageGhost");
            _ghostMaterial = GarageMaterials.CreateGhost(ValidTint);
            Transform root = _ghost.transform;

            AddGhostPart(root, PrimitiveType.Cube, new Vector3(GarageLayout.FootprintCenter.x, 0.05f, GarageLayout.FootprintCenter.z),
                new Vector3(GarageLayout.FootprintSize.x, 0.1f, GarageLayout.FootprintSize.z));
            AddGhostPart(root, PrimitiveType.Cube, new Vector3(0f, 3.45f, -7f), new Vector3(20.8f, 6.9f, 14.4f));
            AddGhostPart(root, PrimitiveType.Cube,
                new Vector3((GarageLayout.OfficeMinX + GarageLayout.OfficeMaxX) * 0.5f, GarageLayout.OfficeHeight * 0.5f, (GarageLayout.OfficeMinZ + GarageLayout.OfficeMaxZ) * 0.5f),
                new Vector3(GarageLayout.OfficeMaxX - GarageLayout.OfficeMinX, GarageLayout.OfficeHeight, GarageLayout.OfficeMaxZ - GarageLayout.OfficeMinZ));
            AddGhostPart(root, PrimitiveType.Cube,
                new Vector3(GarageLayout.CanopyCenter.x, GarageLayout.CanopyHeight + 0.15f, GarageLayout.CanopyCenter.z),
                new Vector3(GarageLayout.CanopyMaxX - GarageLayout.CanopyMinX + 1.4f, 0.3f, GarageLayout.CanopyMaxZ - GarageLayout.CanopyMinZ + 1.4f));
            AddGhostPart(root, PrimitiveType.Cylinder, GarageLayout.SiloCenter + new Vector3(0f, GarageLayout.SiloHeight * 0.5f, 0f),
                new Vector3(GarageLayout.SiloRadius * 2f, GarageLayout.SiloHeight * 0.5f, GarageLayout.SiloRadius * 2f));

            _ghostRenderers = _ghost.GetComponentsInChildren<Renderer>();
            SetGhostVisible(false);
        }

        private void AddGhostPart(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale)
        {
            GameObject go = new GameObject("GhostPart");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = GarageMaterials.GetMesh(type);
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _ghostMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private void DestroyGhost()
        {
            if (_ghost != null)
            {
                Destroy(_ghost);
            }

            if (_ghostMaterial != null)
            {
                Destroy(_ghostMaterial);
            }

            _ghost = null;
            _ghostMaterial = null;
            _ghostRenderers = null;
        }

        private void SetGhostVisible(bool visible)
        {
            if (_ghostRenderers == null)
            {
                return;
            }

            for (int i = 0; i < _ghostRenderers.Length; i++)
            {
                if (_ghostRenderers[i] != null)
                {
                    _ghostRenderers[i].enabled = visible;
                }
            }
        }

        private void SetGhostTint(Color tint)
        {
            if (_ghostMaterial != null)
            {
                GarageMaterials.SetColor(_ghostMaterial, tint);
            }
        }
    }

    internal static class GarageColorExtensions
    {
        public static Color WithAlpha(this Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
