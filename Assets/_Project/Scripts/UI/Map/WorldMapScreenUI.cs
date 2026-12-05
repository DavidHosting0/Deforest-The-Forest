using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.World;

namespace DeforestTheForest.UI.Map
{
    /// <summary>
    /// Full-screen modal world map styled with <see cref="GarageUiKit"/>.
    /// Supports mouse-drag panning, scroll-wheel zoom around the cursor, layer toggles,
    /// player arrow + FOV view cone, live fleet vehicles &amp; garages (including placeable garages),
    /// clickable POI list, cursor coordinate/biome readout, and live player money display.
    /// </summary>
    public sealed class WorldMapScreenUI : MonoBehaviour
    {
        private const float MinZoom = 0.7f;
        private const float MaxZoom = 14f;
        private const float DefaultZoom = 1.6f;

        [Header("Scene References (auto-resolved if null)")]
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Baked 6144m World Map Assets (optional)")]
        [SerializeField] private TextAsset worldMapConfigJson;
        [SerializeField] private Texture2D bakedWorldMap4096;
        [SerializeField] private Texture2D bakedMinimap512;
        [SerializeField] private Texture2D bakedContours2048;

        public static WorldMapScreenUI Instance { get; private set; }
        public static event Action<bool> OnOpenStateChanged;

        private IMapDataProvider _provider;
        private WorldMap3DReliefRenderer _reliefRenderer;
        private bool _forceBaked6144;
        private bool _uiBuilt;
        private bool _isOpen;
        private bool _lockedInputByThis;

        // Filter & view state
        private float _zoom = DefaultZoom;
        private bool _use3DRelief = true;
        private bool _showContours = true;
        private bool _showLandmarks; // trees are the main map content; landmarks optional
        private bool _showVehicles = true;
        private bool _showGarages = true;
        private bool _showFog;
        private bool _isDraggingPan;
        private bool _isDraggingOrbit;
        private bool _reliefDirty = true;
        private Vector2 _lastMouseScreenPos;
        private string _selectedMarkerId;
        private float _dynamicRefreshTimer;
        private float _fogRefreshTimer;

        // UI hierarchy
        private Canvas _parentCanvas;
        private GameObject _backdrop;
        private RectTransform _modalRect;
        private RectTransform _viewportRect;
        private RectTransform _mapLayerRect;
        private RawImage _mapImage;
        private RawImage _contourImage;
        private RawImage _fogImage;
        private Texture2D _fogRgbaTex;
        private Color32[] _fogRgbaPixels;
        private RectTransform _markerContainer;
        private RectTransform _playerViewCone;
        private RectTransform _playerArrow;
        private RectTransform _compassArrowRect;

        // Header & status text
        private TMP_Text _subtitleText;
        private TMP_Text _moneyText;
        private TMP_Text _zoomLabel;
        private TMP_Text _coordsReadout;
        private TMP_Text _selectedReadout;

        // Tooltip
        private GameObject _tooltipGo;
        private RectTransform _tooltipRect;
        private TMP_Text _tooltipTitle;
        private TMP_Text _tooltipSub;

        // Toggle buttons
        private Button _btnTopDown;
        private TMP_Text _btnTopDownText;
        private Button _btn3DRelief;
        private Button _btnContours;
        private Button _btnLandmarks;
        private Button _btnVehicles;
        private Button _btnGarages;
        private Button _btnFog;

        // Sidebar forest / POI list
        private TMP_Text _forestProgressText;
        private RectTransform _poiListContent;
        private readonly List<MapMarkerData> _staticMarkers = new List<MapMarkerData>(32);
        private readonly List<MapMarkerData> _dynamicMarkers = new List<MapMarkerData>(32);
        private readonly List<MapMarkerData> _allMarkers = new List<MapMarkerData>(64);
        private readonly Dictionary<string, MarkerEntry> _markerViews = new Dictionary<string, MarkerEntry>(64);
        private readonly List<PoiRow> _poiRows = new List<PoiRow>(48);
        private string _hoveredMarkerId;

        private sealed class MarkerEntry
        {
            public MapMarkerData Data;
            public GameObject Root;
            public RectTransform Rect;
            public Image Icon;
            public Image Ring;
            public TMP_Text Label;
        }

        private sealed class PoiRow
        {
            public GameObject Root;
            public Button Button;
            public Image Accent;
            public TMP_Text Title;
            public TMP_Text Sub;
            public string MarkerId;
        }

        public bool IsOpen => _isOpen;
        public float Zoom => _zoom;
        public bool ShowContours => _showContours;
        public bool Use3DRelief => _use3DRelief;
        public bool IsTopDown => _reliefRenderer != null && _reliefRenderer.IsTopDown;
        public WorldMap3DReliefRenderer ReliefRenderer => _reliefRenderer;
        public IMapDataProvider ActiveProvider => _provider;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            ResolveDependencies();
            MapMarkerRegistry.OnMarkersChanged += HandleRegistryChanged;
        }

        private void OnEnable()
        {
            ResolveDependencies();
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
                economyManager.OnMoneyChanged += HandleMoneyChanged;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
            }

            ReleaseInputLock();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            MapMarkerRegistry.OnMarkersChanged -= HandleRegistryChanged;
            if (_fogRgbaTex != null)
            {
                Destroy(_fogRgbaTex);
                _fogRgbaTex = null;
            }
            if (_reliefRenderer != null)
            {
                Destroy(_reliefRenderer.gameObject);
                _reliefRenderer = null;
            }
        }

        private void Update()
        {
            if (!GameplayLive)
            {
                if (_isOpen) SetOpen(false);
                return;
            }

            if (GameInput.GetKeyDown(KeyCode.M))
            {
                // Avoid hijacking [M] if another modal (like Garage shop) has locked input while map is closed
                if (_isOpen || playerController == null || !playerController.IsInputLocked)
                {
                    Toggle();
                }
            }
            else if (_isOpen && GameInput.GetKeyDown(KeyCode.Escape))
            {
                SetOpen(false);
            }
            else if (_isOpen && GameInput.GetKeyDown(KeyCode.T))
            {
                ToggleTopDown();
            }

            if (!_isOpen || !_uiBuilt) return;

            HandlePanAndZoom();
            if (_use3DRelief && _reliefRenderer != null)
            {
                EnsureReliefRenderUpToDate();
                ProjectAll3DMarkers();
            }

            UpdatePlayerMarker();
            UpdateCompassRotation();
            UpdateCursorReadout();

            _dynamicRefreshTimer -= Time.unscaledDeltaTime;
            if (_dynamicRefreshTimer <= 0f)
            {
                _dynamicRefreshTimer = 0.25f;
                RefreshDynamicMarkers();
                RefreshForestProgressText();
            }

            if (_showFog)
            {
                _fogRefreshTimer -= Time.unscaledDeltaTime;
                if (_fogRefreshTimer <= 0f)
                {
                    _fogRefreshTimer = 0.25f;
                    RefreshFogOverlay();
                }
            }
        }

        public void Toggle() => SetOpen(!_isOpen);
        public void Open() => SetOpen(true);
        public void Close() => SetOpen(false);

        public void SetOpen(bool open)
        {
            if (open && !GameplayLive) return;

            if (open && !_uiBuilt)
            {
                EnsureBuilt();
            }

            if (_isOpen == open && _uiBuilt) return;
            _isOpen = open;
            _isDraggingPan = false;
            _isDraggingOrbit = false;

            if (_backdrop != null)
            {
                _backdrop.SetActive(open);
            }

            if (open)
            {
                ResolveDependencies();
                EnsureProvider();
                MapForestTreeCatalog.EnsureLoaded();
                MapForestTreeCatalog.EnsureListening();
                MapForestTreeCatalog.SyncFromForestStreamer();
                EnsureReliefRenderer();
                if (_reliefRenderer != null)
                {
                    _reliefRenderer.SetShowLandmarkMiniatures(_showLandmarks);
                }

                ApplyProviderTextures();
                RefreshAllMarkers();
                CenterOnPlayer(_zoom);
                RefreshMoneyText();
                RefreshForestProgressText();
                RefreshLayerButtons();
                RefreshFogOverlay();
                if (_use3DRelief && _reliefRenderer != null)
                {
                    _reliefDirty = true;
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }

                AcquireInputLock();
            }
            else
            {
                ReleaseInputLock();
                HideTooltip();
            }

            OnOpenStateChanged?.Invoke(open);
        }

        public void UseBaked6144Provider(bool forceBaked)
        {
            if (_forceBaked6144 == forceBaked && _provider != null) return;
            _forceBaked6144 = forceBaked;
            _provider = MapDataProviderFactory.ResolveActiveProvider(
                _forceBaked6144,
                worldMapConfigJson,
                bakedWorldMap4096,
                bakedMinimap512,
                bakedContours2048);

            if (_uiBuilt)
            {
                ApplyProviderTextures();
                RefreshAllMarkers();
                CenterOnPlayer(_zoom);
                if (_use3DRelief && _reliefRenderer != null)
                {
                    _reliefDirty = true;
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }
            }
        }

        public void SetUse3DRelief(bool use3d)
        {
            if (_use3DRelief == use3d) return;
            _use3DRelief = use3d;
            if (_uiBuilt)
            {
                ApplyProviderTextures();
                RefreshLayerButtons();
                if (_use3DRelief && _reliefRenderer != null)
                {
                    _reliefDirty = true;
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }
                else
                {
                    ResetMarkersTo2DUvs();
                    CenterOnPlayer(_zoom);
                }
            }
        }

        public void SetTopDown(bool topDown)
        {
            EnsureReliefRenderer();
            if (_reliefRenderer == null) return;
            if (!_use3DRelief)
            {
                _use3DRelief = true;
                ApplyProviderTextures();
            }

            _reliefRenderer.SetTopDown(topDown);
            _reliefDirty = true;
            if (_uiBuilt)
            {
                EnsureReliefRenderUpToDate();
                ProjectAll3DMarkers();
                UpdateTopDownButtonLabel();
                RefreshLayerButtons();
            }
        }

        public void ToggleTopDown() => SetTopDown(!IsTopDown);

        public void SetOrbit(float yawDeg, float tiltDeg)
        {
            EnsureReliefRenderer();
            if (_reliefRenderer == null) return;
            _reliefRenderer.SetOrbit(yawDeg, tiltDeg);
            _reliefDirty = true;
            if (_uiBuilt && _isOpen)
            {
                EnsureReliefRenderUpToDate();
                ProjectAll3DMarkers();
                UpdateTopDownButtonLabel();
            }
        }

        public void SetZoom(float targetZoom)
        {
            _zoom = Mathf.Clamp(targetZoom, MinZoom, MaxZoom);
            if (_use3DRelief && _reliefRenderer != null)
            {
                _reliefRenderer.SetZoom(_zoom);
                _reliefDirty = true;
                if (_uiBuilt && _isOpen)
                {
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }
            }
            else
            {
                ApplyMapSizeAndClamp();
            }

            UpdateZoomText();
        }

        public void PanByPixels(Vector2 delta)
        {
            if (_use3DRelief && _reliefRenderer != null && _viewportRect != null)
            {
                Vector2 vpSize = _viewportRect.rect.size;
                _reliefRenderer.PanByViewportDelta(delta, vpSize);
                _reliefDirty = true;
                if (_uiBuilt && _isOpen)
                {
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }

                return;
            }

            if (_mapLayerRect == null) return;
            _mapLayerRect.anchoredPosition += delta;
            ClampMapPosition();
        }

        public void CenterOnPlayer(float? targetZoom = null)
        {
            Vector3 p = GetPlayerWorldPosition();
            CenterOnWorld(p.x, p.z, targetZoom);
        }

        public void CenterOnWorld(float wx, float wz, float? targetZoom = null)
        {
            EnsureProvider();
            if (targetZoom.HasValue)
            {
                _zoom = Mathf.Clamp(targetZoom.Value, MinZoom, MaxZoom);
            }

            if (_use3DRelief && _reliefRenderer != null)
            {
                _reliefRenderer.CenterOnWorld(wx, wz, _zoom);
                _reliefDirty = true;
                if (_uiBuilt)
                {
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                }

                UpdateZoomText();
                return;
            }

            if (_mapLayerRect == null || _viewportRect == null) return;
            ApplyMapSizeOnly();

            Vector2 uv = _provider.Transform.WorldToUv(wx, wz);
            float size = _mapLayerRect.sizeDelta.x;
            _mapLayerRect.anchoredPosition = new Vector2(-(uv.x - 0.5f) * size, -(uv.y - 0.5f) * size);
            ClampMapPosition();
            UpdateZoomText();
        }

        public void SetShowContours(bool show)
        {
            _showContours = show;
            if (_contourImage != null)
            {
                _contourImage.gameObject.SetActive(!_use3DRelief && show && _contourImage.texture != null);
            }

            RefreshLayerButtons();
        }

        public void SetShowLandmarks(bool show)
        {
            _showLandmarks = show;
            ApplyMarkerVisibility();
            if (_reliefRenderer != null)
            {
                _reliefRenderer.SetShowLandmarkMiniatures(show);
            }

            RefreshLayerButtons();
        }

        public void SetShowVehicles(bool show)
        {
            _showVehicles = show;
            ApplyMarkerVisibility();
            RefreshLayerButtons();
        }

        public void SetShowGarages(bool show)
        {
            _showGarages = show;
            ApplyMarkerVisibility();
            RefreshLayerButtons();
        }

        public void SetShowFog(bool show)
        {
            // Fog-of-war veil is disabled for open-world play — keep map fully visible.
            _showFog = false;
            RefreshFogOverlay();
            RefreshLayerButtons();
        }

        public RectTransform GetModalRect() => _modalRect;
        public string GetMoneyBadgeText() => _moneyText != null ? _moneyText.text : string.Empty;

        private void ResolveDependencies()
        {
            if (playerController == null) playerController = FindFirstObjectByType<FirstPersonController>();
            if (economyManager == null) economyManager = FindFirstObjectByType<EconomyManager>();
            if (rainforestIntro == null) rainforestIntro = FindFirstObjectByType<RainforestIntro>();
        }

        private void EnsureProvider()
        {
            if (_provider == null)
            {
                _provider = MapDataProviderFactory.ResolveActiveProvider(
                    _forceBaked6144,
                    worldMapConfigJson,
                    bakedWorldMap4096,
                    bakedMinimap512,
                    bakedContours2048);
            }
        }

        private void EnsureReliefRenderer()
        {
            EnsureProvider();
            if (_reliefRenderer == null)
            {
                GameObject go = new GameObject("WorldMap3DReliefRenderer");
                go.transform.SetParent(transform, false);
                _reliefRenderer = go.AddComponent<WorldMap3DReliefRenderer>();
            }

            _reliefRenderer.EnsureBuilt(_provider);
        }

        private void AcquireInputLock()
        {
            if (playerController != null && !playerController.IsInputLocked)
            {
                playerController.SetInputLocked(true);
                _lockedInputByThis = true;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void ReleaseInputLock()
        {
            if (_lockedInputByThis && playerController != null)
            {
                playerController.SetInputLocked(!GameplayLive);
                _lockedInputByThis = false;
            }
        }

        private void HandleRegistryChanged()
        {
            if (_isOpen && _uiBuilt)
            {
                RefreshDynamicMarkers();
            }
        }

        private void HandleMoneyChanged(double _, double __) => RefreshMoneyText();

        private void RefreshMoneyText()
        {
            if (_moneyText == null) return;
            double cash = economyManager != null ? economyManager.CurrentMoney : 0d;
            _moneyText.text = NumberFormatter.FormatCurrency(cash);
        }

        private void RefreshForestProgressText()
        {
            if (_forestProgressText == null)
            {
                return;
            }

            MapForestTreeCatalog.EnsureLoaded();
            int visible = MapForestTreeCatalog.VisibleCount;
            int culled = MapForestTreeCatalog.CulledCount;
            int felled = ForestZoneStreamer.Instance != null ? ForestZoneStreamer.Instance.TreesFelled : culled;
            _forestProgressText.text = $"Stands {visible:N0} · cleared {culled:N0} · felled {felled:N0}\nWheel zoom · trees vanish when cut";
        }

        // ---------------------------------------------------------------- UI Construction

        private void EnsureBuilt()
        {
            if (_uiBuilt) return;
            _uiBuilt = true;
            EnsureProvider();

            _parentCanvas = GetComponentInParent<Canvas>();
            if (_parentCanvas == null) _parentCanvas = FindFirstObjectByType<Canvas>();
            if (_parentCanvas == null)
            {
                GameObject canvasGo = new GameObject("WorldMapCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                _parentCanvas = canvasGo.GetComponent<Canvas>();
                _parentCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _parentCanvas.sortingOrder = 60;
                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            _backdrop = new GameObject("WorldMapScreenBackdrop", typeof(RectTransform), typeof(Image));
            _backdrop.transform.SetParent(_parentCanvas.transform, false);
            _backdrop.transform.SetAsLastSibling();
            RectTransform backRt = _backdrop.GetComponent<RectTransform>();
            GarageUiKit.Stretch(backRt);
            Image backImg = _backdrop.GetComponent<Image>();
            backImg.color = GarageUiKit.Backdrop;
            backImg.raycastTarget = true;

            _modalRect = GarageUiKit.Panel(_backdrop.transform, "WorldMapModal", GarageUiKit.PanelFill, 20f, false, true);
            _modalRect.anchorMin = new Vector2(0.5f, 0.5f);
            _modalRect.anchorMax = new Vector2(0.5f, 0.5f);
            _modalRect.pivot = new Vector2(0.5f, 0.5f);
            _modalRect.sizeDelta = new Vector2(1740f, 980f);
            _modalRect.anchoredPosition = Vector2.zero;

            BuildHeader(_modalRect);
            BuildBody(_modalRect);
            BuildFooter(_modalRect);

            _backdrop.SetActive(false);
        }

        private void BuildHeader(Transform modal)
        {
            Image headerImg = GarageUiKit.NewRounded("Header", modal, GarageUiKit.WellFill, 14f, true);
            RectTransform hrt = headerImg.rectTransform;
            hrt.anchorMin = new Vector2(0f, 1f);
            hrt.anchorMax = new Vector2(1f, 1f);
            hrt.pivot = new Vector2(0.5f, 1f);
            hrt.anchoredPosition = new Vector2(0f, -12f);
            hrt.sizeDelta = new Vector2(-24f, 68f);
            GarageUiKit.AddRim(hrt, GarageUiKit.DividerGold, 14f);

            TMP_Text title = GarageUiKit.NewText(hrt, "Title", "WORLD MAP", 24f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineLeft);
            RectTransform trt = title.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.45f);
            trt.anchorMax = new Vector2(0.32f, 1f);
            trt.offsetMin = new Vector2(20f, 0f);
            trt.offsetMax = new Vector2(0f, -4f);

            _subtitleText = GarageUiKit.NewText(hrt, "Subtitle", _provider.DisplayTitle, 14f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform srt = _subtitleText.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(0.38f, 0.52f);
            srt.offsetMin = new Vector2(20f, 4f);
            srt.offsetMax = Vector2.zero;

            Image cashPill = GarageUiKit.NewRounded("MoneyBadge", hrt, GarageUiKit.RowFill, 12f, false);
            RectTransform cprt = cashPill.rectTransform;
            cprt.anchorMin = new Vector2(1f, 0.5f);
            cprt.anchorMax = new Vector2(1f, 0.5f);
            cprt.pivot = new Vector2(1f, 0.5f);
            cprt.sizeDelta = new Vector2(210f, 44f);
            cprt.anchoredPosition = new Vector2(-178f, 0f);
            GarageUiKit.AddRim(cprt, GarageUiKit.DividerGold, 12f);

            Image coin = GarageUiKit.NewCoin(cprt, 24f);
            RectTransform coinRt = coin.rectTransform;
            coinRt.anchorMin = new Vector2(0f, 0.5f);
            coinRt.anchorMax = new Vector2(0f, 0.5f);
            coinRt.pivot = new Vector2(0f, 0.5f);
            coinRt.sizeDelta = new Vector2(24f, 24f);
            coinRt.anchoredPosition = new Vector2(12f, 0f);

            _moneyText = GarageUiKit.NewText(cprt, "CashValue", "$0", 19f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
            RectTransform mrt = _moneyText.rectTransform;
            mrt.anchorMin = new Vector2(0f, 0f);
            mrt.anchorMax = new Vector2(1f, 1f);
            mrt.offsetMin = new Vector2(44f, 2f);
            mrt.offsetMax = new Vector2(-14f, -2f);

            Button closeBtn = CreateStyledButton(hrt, "CloseButton", "CLOSE  [M]", 44f, 15f, GarageUiKit.WoodDark, GarageUiKit.Wood, GarageUiKit.Gold, () => SetOpen(false));
            RectTransform brt = closeBtn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(1f, 0.5f);
            brt.anchorMax = new Vector2(1f, 0.5f);
            brt.pivot = new Vector2(1f, 0.5f);
            brt.sizeDelta = new Vector2(146f, 44f);
            brt.anchoredPosition = new Vector2(-16f, 0f);
        }

        private void BuildBody(Transform modal)
        {
            Image vpImg = GarageUiKit.NewRounded("MapViewport", modal, new Color(0.05f, 0.08f, 0.12f, 1f), 12f, true);
            _viewportRect = vpImg.rectTransform;
            _viewportRect.anchorMin = new Vector2(0f, 0f);
            _viewportRect.anchorMax = new Vector2(1f, 1f);
            _viewportRect.offsetMin = new Vector2(16f, 58f);
            _viewportRect.offsetMax = new Vector2(-340f, -88f);
            _viewportRect.gameObject.AddComponent<RectMask2D>();
            GarageUiKit.AddRim(_viewportRect, GarageUiKit.PanelRim, 12f);

            GameObject mapLayer = new GameObject("MapLayer", typeof(RectTransform));
            mapLayer.transform.SetParent(_viewportRect, false);
            _mapLayerRect = mapLayer.GetComponent<RectTransform>();
            _mapLayerRect.anchorMin = new Vector2(0.5f, 0.5f);
            _mapLayerRect.anchorMax = new Vector2(0.5f, 0.5f);
            _mapLayerRect.pivot = new Vector2(0.5f, 0.5f);
            _mapLayerRect.anchoredPosition = Vector2.zero;

            GameObject mapImgGo = new GameObject("BaseMap", typeof(RectTransform), typeof(RawImage));
            mapImgGo.transform.SetParent(mapLayer.transform, false);
            GarageUiKit.Stretch(mapImgGo.GetComponent<RectTransform>());
            _mapImage = mapImgGo.GetComponent<RawImage>();
            _mapImage.raycastTarget = false;

            GameObject contourGo = new GameObject("ContoursOverlay", typeof(RectTransform), typeof(RawImage));
            contourGo.transform.SetParent(mapLayer.transform, false);
            GarageUiKit.Stretch(contourGo.GetComponent<RectTransform>());
            _contourImage = contourGo.GetComponent<RawImage>();
            _contourImage.raycastTarget = false;

            GameObject fogGo = new GameObject("FogOverlay", typeof(RectTransform), typeof(RawImage));
            fogGo.transform.SetParent(mapLayer.transform, false);
            GarageUiKit.Stretch(fogGo.GetComponent<RectTransform>());
            _fogImage = fogGo.GetComponent<RawImage>();
            _fogImage.raycastTarget = false;
            fogGo.SetActive(false);

            GameObject markersGo = new GameObject("Markers", typeof(RectTransform));
            markersGo.transform.SetParent(mapLayer.transform, false);
            _markerContainer = markersGo.GetComponent<RectTransform>();
            GarageUiKit.Stretch(_markerContainer);

            GameObject coneGo = new GameObject("PlayerViewCone", typeof(RectTransform), typeof(Image));
            coneGo.transform.SetParent(mapLayer.transform, false);
            _playerViewCone = coneGo.GetComponent<RectTransform>();
            _playerViewCone.pivot = new Vector2(0.5f, 0f);
            _playerViewCone.sizeDelta = new Vector2(96f, 114f);
            Image coneImg = coneGo.GetComponent<Image>();
            coneImg.sprite = MapIconFactory.Get(MapIconShape.ViewCone);
            coneImg.color = new Color(0.98f, 0.90f, 0.56f, 0.65f);
            coneImg.raycastTarget = false;

            GameObject arrowGo = new GameObject("PlayerArrow", typeof(RectTransform), typeof(Image));
            arrowGo.transform.SetParent(mapLayer.transform, false);
            _playerArrow = arrowGo.GetComponent<RectTransform>();
            _playerArrow.pivot = new Vector2(0.5f, 0.5f);
            _playerArrow.sizeDelta = new Vector2(28f, 28f);
            Image arrowImg = arrowGo.GetComponent<Image>();
            arrowImg.sprite = MapIconFactory.Get(MapIconShape.PlayerArrow);
            arrowImg.color = Color.white;
            arrowImg.raycastTarget = false;

            BuildViewportCompass(_viewportRect);
            BuildZoomToolbar(_viewportRect);
            BuildTooltip(_viewportRect);
            BuildSidebar(modal);
        }

        private void BuildViewportCompass(Transform viewport)
        {
            Image badge = GarageUiKit.NewRounded("CompassBadge", viewport, new Color(0.05f, 0.08f, 0.06f, 0.88f), 10f, false);
            RectTransform rt = badge.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(54f, 64f);
            rt.anchoredPosition = new Vector2(-12f, -12f);
            GarageUiKit.AddRim(rt, GarageUiKit.DividerGold, 10f);

            TMP_Text nTxt = GarageUiKit.NewText(rt, "N", "N", 16f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.Center);
            RectTransform nrt = nTxt.rectTransform;
            nrt.anchorMin = new Vector2(0f, 0.52f);
            nrt.anchorMax = new Vector2(1f, 1f);
            nrt.offsetMin = Vector2.zero;
            nrt.offsetMax = Vector2.zero;

            GameObject arrowGo = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
            arrowGo.transform.SetParent(rt, false);
            _compassArrowRect = arrowGo.GetComponent<RectTransform>();
            _compassArrowRect.anchorMin = new Vector2(0.5f, 0.30f);
            _compassArrowRect.anchorMax = new Vector2(0.5f, 0.30f);
            _compassArrowRect.sizeDelta = new Vector2(20f, 22f);
            Image img = arrowGo.GetComponent<Image>();
            img.sprite = MapIconFactory.Get(MapIconShape.CompassArrow);
            img.color = GarageUiKit.Gold;
            img.raycastTarget = false;
        }

        private void BuildZoomToolbar(Transform viewport)
        {
            Image bar = GarageUiKit.NewRounded("ZoomControls", viewport, new Color(0.05f, 0.08f, 0.06f, 0.88f), 10f, true);
            RectTransform brt = bar.rectTransform;
            brt.anchorMin = new Vector2(0f, 1f);
            brt.anchorMax = new Vector2(0f, 1f);
            brt.pivot = new Vector2(0f, 1f);
            brt.sizeDelta = new Vector2(448f, 44f);
            brt.anchoredPosition = new Vector2(12f, -12f);
            GarageUiKit.AddRim(brt, GarageUiKit.DividerGold, 10f);

            Button zoomOut = CreateStyledButton(brt, "ZoomOut", "-", 32f, 18f, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.TextPrimary, () => SetZoom(_zoom / 1.35f));
            RectTransform zort = zoomOut.GetComponent<RectTransform>();
            zort.anchorMin = new Vector2(0f, 0.5f);
            zort.anchorMax = new Vector2(0f, 0.5f);
            zort.pivot = new Vector2(0f, 0.5f);
            zort.sizeDelta = new Vector2(38f, 32f);
            zort.anchoredPosition = new Vector2(8f, 0f);

            _zoomLabel = GarageUiKit.NewText(brt, "ZoomLabel", "1.4x", 14f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.Center);
            RectTransform zlrt = _zoomLabel.rectTransform;
            zlrt.anchorMin = new Vector2(0f, 0.5f);
            zlrt.anchorMax = new Vector2(0f, 0.5f);
            zlrt.pivot = new Vector2(0f, 0.5f);
            zlrt.sizeDelta = new Vector2(56f, 32f);
            zlrt.anchoredPosition = new Vector2(48f, 0f);

            Button zoomIn = CreateStyledButton(brt, "ZoomIn", "+", 32f, 18f, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.TextPrimary, () => SetZoom(_zoom * 1.35f));
            RectTransform zirt = zoomIn.GetComponent<RectTransform>();
            zirt.anchorMin = new Vector2(0f, 0.5f);
            zirt.anchorMax = new Vector2(0f, 0.5f);
            zirt.pivot = new Vector2(0f, 0.5f);
            zirt.sizeDelta = new Vector2(38f, 32f);
            zirt.anchoredPosition = new Vector2(106f, 0f);

            Button centerBtn = CreateStyledButton(brt, "CenterPlayer", "PLAYER", 32f, 13f, GarageUiKit.Gold, GarageUiKit.GoldHover, GarageUiKit.TextOnGold, () => CenterOnPlayer());
            RectTransform cbrt = centerBtn.GetComponent<RectTransform>();
            cbrt.anchorMin = new Vector2(0f, 0.5f);
            cbrt.anchorMax = new Vector2(0f, 0.5f);
            cbrt.pivot = new Vector2(0f, 0.5f);
            cbrt.sizeDelta = new Vector2(102f, 32f);
            cbrt.anchoredPosition = new Vector2(154f, 0f);

            Button resetBtn = CreateStyledButton(brt, "ResetView", "FIT", 32f, 13f, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.TextSecondary, () =>
            {
                _zoom = 1f;
                if (_use3DRelief && _reliefRenderer != null)
                {
                    _reliefRenderer.ResetFitView();
                    _reliefDirty = true;
                    EnsureReliefRenderUpToDate();
                    ProjectAll3DMarkers();
                    UpdateTopDownButtonLabel();
                }
                else
                {
                    ApplyMapSizeOnly();
                    _mapLayerRect.anchoredPosition = Vector2.zero;
                }

                UpdateZoomText();
            });
            RectTransform rbrt = resetBtn.GetComponent<RectTransform>();
            rbrt.anchorMin = new Vector2(0f, 0.5f);
            rbrt.anchorMax = new Vector2(0f, 0.5f);
            rbrt.pivot = new Vector2(0f, 0.5f);
            rbrt.sizeDelta = new Vector2(82f, 32f);
            rbrt.anchoredPosition = new Vector2(264f, 0f);

            _btnTopDown = CreateStyledButton(brt, "ToggleTopDown", "3D [T]", 32f, 13f, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.Gold, ToggleTopDown);
            RectTransform tdrt = _btnTopDown.GetComponent<RectTransform>();
            tdrt.anchorMin = new Vector2(0f, 0.5f);
            tdrt.anchorMax = new Vector2(0f, 0.5f);
            tdrt.pivot = new Vector2(0f, 0.5f);
            tdrt.sizeDelta = new Vector2(86f, 32f);
            tdrt.anchoredPosition = new Vector2(354f, 0f);
            _btnTopDownText = _btnTopDown.GetComponentInChildren<TMP_Text>();
        }

        private void BuildTooltip(Transform viewport)
        {
            Image tt = GarageUiKit.NewRounded("Tooltip", viewport, new Color(0.05f, 0.09f, 0.07f, 0.96f), 10f, false);
            _tooltipGo = tt.gameObject;
            _tooltipRect = tt.rectTransform;
            _tooltipRect.anchorMin = new Vector2(0.5f, 0.5f);
            _tooltipRect.anchorMax = new Vector2(0.5f, 0.5f);
            _tooltipRect.pivot = new Vector2(0.5f, 0f);
            _tooltipRect.sizeDelta = new Vector2(236f, 54f);
            GarageUiKit.AddRim(_tooltipRect, GarageUiKit.Gold, 10f);

            _tooltipTitle = GarageUiKit.NewText(_tooltipRect, "Title", string.Empty, 14f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineLeft);
            RectTransform trt = _tooltipTitle.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.48f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(10f, 0f);
            trt.offsetMax = new Vector2(-10f, -4f);

            _tooltipSub = GarageUiKit.NewText(_tooltipRect, "Sub", string.Empty, 12f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform srt = _tooltipSub.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 0.52f);
            srt.offsetMin = new Vector2(10f, 4f);
            srt.offsetMax = new Vector2(-10f, 0f);

            _tooltipGo.SetActive(false);
        }

        private void BuildSidebar(Transform modal)
        {
            Image sideImg = GarageUiKit.NewRounded("Sidebar", modal, GarageUiKit.WellFill, 14f, true);
            RectTransform srt = sideImg.rectTransform;
            srt.anchorMin = new Vector2(1f, 0f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.pivot = new Vector2(1f, 0.5f);
            srt.offsetMin = new Vector2(-330f, 58f);
            srt.offsetMax = new Vector2(-14f, -88f);
            GarageUiKit.AddRim(srt, GarageUiKit.PanelRim, 14f);

            TMP_Text layerHead = GarageUiKit.NewText(srt, "LayerHead", "MAP LAYERS", 14f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineLeft);
            RectTransform lhrt = layerHead.rectTransform;
            lhrt.anchorMin = new Vector2(0f, 1f);
            lhrt.anchorMax = new Vector2(1f, 1f);
            lhrt.pivot = new Vector2(0.5f, 1f);
            lhrt.sizeDelta = new Vector2(-24f, 26f);
            lhrt.anchoredPosition = new Vector2(0f, -10f);

            _btn3DRelief = MakeLayerToggle(srt, "3D RELIEF", new Vector2(12f, -40f), 140f, () => SetUse3DRelief(!_use3DRelief));
            _btnContours = MakeLayerToggle(srt, "CONTOURS", new Vector2(164f, -40f), 140f, () => SetShowContours(!_showContours));
            _btnLandmarks = MakeLayerToggle(srt, "LANDMARKS", new Vector2(12f, -80f), 140f, () => SetShowLandmarks(!_showLandmarks));
            _btnVehicles = MakeLayerToggle(srt, "VEHICLES", new Vector2(164f, -80f), 140f, () => SetShowVehicles(!_showVehicles));
            _btnGarages = MakeLayerToggle(srt, "GARAGES", new Vector2(12f, -120f), 140f, () => SetShowGarages(!_showGarages));
            _btnFog = MakeLayerToggle(srt, "FOG OF WAR", new Vector2(164f, -120f), 140f, () => SetShowFog(!_showFog));

            TMP_Text poiHead = GarageUiKit.NewText(srt, "PoiHead", "FOREST STANDS", 14f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineLeft);
            RectTransform phrt = poiHead.rectTransform;
            phrt.anchorMin = new Vector2(0f, 1f);
            phrt.anchorMax = new Vector2(1f, 1f);
            phrt.pivot = new Vector2(0.5f, 1f);
            phrt.sizeDelta = new Vector2(-24f, 26f);
            phrt.anchoredPosition = new Vector2(0f, -162f);

            _forestProgressText = GarageUiKit.NewText(srt, "ForestProgress", "Trees on map · live fell progress", 12f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform fprt = _forestProgressText.rectTransform;
            fprt.anchorMin = new Vector2(0f, 1f);
            fprt.anchorMax = new Vector2(1f, 1f);
            fprt.pivot = new Vector2(0.5f, 1f);
            fprt.sizeDelta = new Vector2(-24f, 36f);
            fprt.anchoredPosition = new Vector2(0f, -188f);

            GameObject scrollGo = new GameObject("PoiScroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(srt, false);
            RectTransform scrt = scrollGo.GetComponent<RectTransform>();
            scrt.anchorMin = new Vector2(0f, 0f);
            scrt.anchorMax = new Vector2(1f, 1f);
            scrt.offsetMin = new Vector2(10f, 10f);
            scrt.offsetMax = new Vector2(-10f, -230f);
            Image scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = new Color(0.04f, 0.06f, 0.05f, 0.65f);
            scrollGo.AddComponent<RectMask2D>();

            GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(scrollGo.transform, false);
            _poiListContent = contentGo.GetComponent<RectTransform>();
            _poiListContent.anchorMin = new Vector2(0f, 1f);
            _poiListContent.anchorMax = new Vector2(1f, 1f);
            _poiListContent.pivot = new Vector2(0.5f, 1f);
            _poiListContent.sizeDelta = new Vector2(0f, 0f);
            VerticalLayoutGroup vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            ContentSizeFitter csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.viewport = scrt;
            sr.content = _poiListContent;
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 28f;
        }

        private static Button MakeLayerToggle(Transform parent, string label, Vector2 anchoredTopLeft, float width, Action onClick)
        {
            Button btn = CreateStyledButton(parent, "Toggle_" + label, label, 32f, 12f, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.TextSecondary, onClick);
            RectTransform rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, 32f);
            rt.anchoredPosition = anchoredTopLeft;
            return btn;
        }

        private void BuildFooter(Transform modal)
        {
            Image footerImg = GarageUiKit.NewRounded("Footer", modal, GarageUiKit.WellFill, 10f, false);
            RectTransform frt = footerImg.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(1f, 0f);
            frt.pivot = new Vector2(0.5f, 0f);
            frt.anchoredPosition = new Vector2(0f, 12f);
            frt.sizeDelta = new Vector2(-24f, 40f);

            _coordsReadout = GarageUiKit.NewText(frt, "CoordsReadout", string.Empty, 14f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform crt = _coordsReadout.rectTransform;
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(0.62f, 1f);
            crt.offsetMin = new Vector2(14f, 2f);
            crt.offsetMax = Vector2.zero;

            _selectedReadout = GarageUiKit.NewText(frt, "SelectedReadout", "Left-drag: Pan · Right-drag: Orbit · Wheel: Zoom · [T] Top-Down", 13f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
            RectTransform srt = _selectedReadout.rectTransform;
            srt.anchorMin = new Vector2(0.55f, 0f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.offsetMin = Vector2.zero;
            srt.offsetMax = new Vector2(-14f, -2f);
        }

        private static Button CreateStyledButton(
            Transform parent,
            string name,
            string label,
            float height,
            float fontSize,
            Color normalBg,
            Color hoverBg,
            Color textColor,
            Action onClick)
        {
            Image bg = GarageUiKit.NewRounded(name, parent, Color.white, 10f, true);
            Button btn = GarageUiKit.NewButton(parent, name, bg);
            GarageUiKit.AddRim(bg.transform, new Color(1f, 0.94f, 0.72f, 0.25f), 10f);
            GarageUiKit.StyleButton(btn, normalBg, hoverBg, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            TMP_Text txt = GarageUiKit.NewText(bg.transform, "Label", label, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(txt.rectTransform, 6f, 6f, 2f, 2f);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        // ---------------------------------------------------------------- Rendering & Interaction

        private void ApplyProviderTextures()
        {
            if (_provider == null) return;
            if (_subtitleText != null)
            {
                _subtitleText.text = _use3DRelief
                    ? $"{_provider.DisplayTitle} · 3D Relief"
                    : _provider.DisplayTitle;
            }

            if (_use3DRelief && _reliefRenderer != null)
            {
                EnsureReliefRenderUpToDate();
                if (_mapLayerRect != null)
                {
                    _mapLayerRect.anchorMin = Vector2.zero;
                    _mapLayerRect.anchorMax = Vector2.one;
                    _mapLayerRect.offsetMin = Vector2.zero;
                    _mapLayerRect.offsetMax = Vector2.zero;
                    _mapLayerRect.anchoredPosition = Vector2.zero;
                }

                if (_mapImage != null)
                {
                    _mapImage.texture = _reliefRenderer.TargetTexture != null
                        ? (Texture)_reliefRenderer.TargetTexture
                        : _provider.MainMapTexture;
                    _mapImage.color = Color.white;
                }

                if (_contourImage != null) _contourImage.gameObject.SetActive(false);
                if (_fogImage != null) _fogImage.gameObject.SetActive(false);
                UpdateTopDownButtonLabel();
                return;
            }

            if (_mapLayerRect != null)
            {
                _mapLayerRect.anchorMin = new Vector2(0.5f, 0.5f);
                _mapLayerRect.anchorMax = new Vector2(0.5f, 0.5f);
                _mapLayerRect.pivot = new Vector2(0.5f, 0.5f);
            }

            if (_mapImage != null)
            {
                _mapImage.texture = _provider.MainMapTexture;
                _mapImage.color = _provider.MainMapTexture != null ? Color.white : new Color(0.10f, 0.16f, 0.12f, 1f);
            }

            if (_contourImage != null)
            {
                _contourImage.texture = _provider.ContourTexture;
                _contourImage.gameObject.SetActive(_showContours && _provider.ContourTexture != null);
            }

            ApplyMapSizeOnly();
            RefreshFogOverlay();
            UpdateTopDownButtonLabel();
        }

        private void EnsureReliefRenderUpToDate()
        {
            if (!_use3DRelief || _reliefRenderer == null) return;
            Vector2 vpSize = _viewportRect != null ? _viewportRect.rect.size : new Vector2(1360f, 820f);
            int rtW = Mathf.Clamp(Mathf.RoundToInt(vpSize.x), 640, 1920);
            int rtH = Mathf.Clamp(Mathf.RoundToInt(vpSize.y), 400, 1200);
            bool resized = _reliefRenderer.TargetTexture == null
                || _reliefRenderer.TargetTexture.width != rtW
                || _reliefRenderer.TargetTexture.height != rtH;
            _reliefRenderer.EnsureRenderTexture(rtW, rtH);
            if (_reliefDirty || resized)
            {
                _reliefRenderer.RenderNow();
                _reliefDirty = false;
                if (_mapImage != null && _reliefRenderer.TargetTexture != null)
                {
                    _mapImage.texture = _reliefRenderer.TargetTexture;
                }
            }
        }

        private void ApplyMapSizeOnly()
        {
            if (_use3DRelief) return;
            if (_mapLayerRect == null || _viewportRect == null) return;
            Rect vr = _viewportRect.rect;
            float baseDim = Mathf.Max(400f, Mathf.Min(vr.width, vr.height) - 14f);
            float sz = baseDim * _zoom;
            _mapLayerRect.sizeDelta = new Vector2(sz, sz);
        }

        private void ApplyMapSizeAndClamp()
        {
            ApplyMapSizeOnly();
            ClampMapPosition();
        }

        private void ClampMapPosition()
        {
            if (_use3DRelief) return;
            if (_mapLayerRect == null || _viewportRect == null) return;
            Rect vr = _viewportRect.rect;
            float mapSize = _mapLayerRect.sizeDelta.x;
            float maxX = Mathf.Max(0f, (mapSize - vr.width) * 0.5f) + 64f;
            float maxY = Mathf.Max(0f, (mapSize - vr.height) * 0.5f) + 64f;
            Vector2 p = _mapLayerRect.anchoredPosition;
            p.x = Mathf.Clamp(p.x, -maxX, maxX);
            p.y = Mathf.Clamp(p.y, -maxY, maxY);
            _mapLayerRect.anchoredPosition = p;
        }

        private void HandlePanAndZoom()
        {
            if (_viewportRect == null || _mapLayerRect == null) return;
            Camera cam = _parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _parentCanvas.worldCamera
                : null;
            Vector2 mouseScreen = GameInput.MousePosition;
            bool insideViewport = RectTransformUtility.RectangleContainsScreenPoint(_viewportRect, mouseScreen, cam);
            // While the world map modal is open, accept wheel zoom over the whole modal (not only the viewport hole).
            bool scrollTarget = insideViewport
                || (_modalRect != null && RectTransformUtility.RectangleContainsScreenPoint(_modalRect, mouseScreen, cam));

            float scroll = GameInput.ScrollAxis;
            if (scrollTarget && Mathf.Abs(scroll) > 0.0001f)
            {
                float factor = scroll > 0f ? 1.22f : 1f / 1.22f;
                if (_use3DRelief && _reliefRenderer != null)
                {
                    SetZoom(_zoom * factor);
                }
                else
                {
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, mouseScreen, cam, out Vector2 localInVp);
                    float oldSize = Mathf.Max(1f, _mapLayerRect.sizeDelta.x);
                    Vector2 posBefore = _mapLayerRect.anchoredPosition;
                    Vector2 rel = (localInVp - posBefore) / oldSize;

                    _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
                    ApplyMapSizeOnly();

                    float newSize = _mapLayerRect.sizeDelta.x;
                    _mapLayerRect.anchoredPosition = localInVp - rel * newSize;
                    ClampMapPosition();
                    UpdateZoomText();
                }
            }

            if (_use3DRelief && _reliefRenderer != null)
            {
                if (insideViewport && GameInput.GetMouseButtonDown(0))
                {
                    _isDraggingPan = true;
                    _lastMouseScreenPos = mouseScreen;
                }
                else if (insideViewport && (GameInput.GetMouseButtonDown(1) || GameInput.GetMouseButtonDown(2)))
                {
                    _isDraggingOrbit = true;
                    _lastMouseScreenPos = mouseScreen;
                }

                float scale = _parentCanvas != null && _parentCanvas.scaleFactor > 0.01f ? _parentCanvas.scaleFactor : 1f;
                Vector2 delta = (mouseScreen - _lastMouseScreenPos) / scale;
                if ((_isDraggingPan || _isDraggingOrbit) && delta.sqrMagnitude > 0.01f)
                {
                    _lastMouseScreenPos = mouseScreen;
                    if (_isDraggingOrbit)
                    {
                        _reliefRenderer.OrbitByDelta(delta.x * 0.35f, -delta.y * 0.28f);
                        UpdateTopDownButtonLabel();
                    }
                    else
                    {
                        _reliefRenderer.PanByViewportDelta(delta, _viewportRect.rect.size);
                    }

                    _reliefDirty = true;
                }

                if (!GameInput.GetMouseButton(0)) _isDraggingPan = false;
                if (!GameInput.GetMouseButton(1) && !GameInput.GetMouseButton(2)) _isDraggingOrbit = false;
                return;
            }

            if (insideViewport && GameInput.GetMouseButtonDown(0))
            {
                _isDraggingPan = true;
                _lastMouseScreenPos = mouseScreen;
            }
            else if (_isDraggingPan && GameInput.GetMouseButton(0))
            {
                float scale = _parentCanvas != null && _parentCanvas.scaleFactor > 0.01f ? _parentCanvas.scaleFactor : 1f;
                Vector2 delta = (mouseScreen - _lastMouseScreenPos) / scale;
                _lastMouseScreenPos = mouseScreen;
                if (delta.sqrMagnitude > 0.01f)
                {
                    _mapLayerRect.anchoredPosition += delta;
                    ClampMapPosition();
                }
            }
            else if (!GameInput.GetMouseButton(0))
            {
                _isDraggingPan = false;
            }
        }

        private void UpdatePlayerMarker()
        {
            if (_provider == null || _playerArrow == null || _playerViewCone == null) return;
            Vector3 pos = GetPlayerWorldPosition();
            float yawDeg = GetPlayerYawDegrees();
            Vector2 uv;
            float displayYaw;
            if (_use3DRelief && _reliefRenderer != null)
            {
                if (!_reliefRenderer.WorldToViewportNormalized(pos, out uv, out bool inFront) || !inFront)
                {
                    _playerArrow.gameObject.SetActive(false);
                    _playerViewCone.gameObject.SetActive(false);
                    return;
                }

                _playerArrow.gameObject.SetActive(true);
                _playerViewCone.gameObject.SetActive(true);
                displayYaw = yawDeg - _reliefRenderer.YawDegrees;
            }
            else
            {
                _playerArrow.gameObject.SetActive(true);
                _playerViewCone.gameObject.SetActive(true);
                uv = _provider.Transform.WorldToUv(pos.x, pos.z);
                displayYaw = yawDeg;
            }

            Vector2 clamped = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
            _playerArrow.anchorMin = clamped;
            _playerArrow.anchorMax = clamped;
            _playerArrow.anchoredPosition = Vector2.zero;
            _playerArrow.localEulerAngles = new Vector3(0f, 0f, -displayYaw);

            _playerViewCone.anchorMin = clamped;
            _playerViewCone.anchorMax = clamped;
            _playerViewCone.anchoredPosition = Vector2.zero;
            _playerViewCone.localEulerAngles = new Vector3(0f, 0f, -displayYaw);
        }

        private void UpdateCompassRotation()
        {
            if (_compassArrowRect == null) return;
            float angle = _use3DRelief && _reliefRenderer != null ? _reliefRenderer.YawDegrees : 0f;
            _compassArrowRect.localEulerAngles = new Vector3(0f, 0f, angle);
        }

        private void UpdateTopDownButtonLabel()
        {
            if (_btnTopDownText != null)
            {
                _btnTopDownText.text = IsTopDown ? "TOP [T]" : "3D [T]";
            }
        }

        private void UpdateCursorReadout()
        {
            if (_coordsReadout == null || _provider == null || _mapLayerRect == null) return;
            Vector3 p = GetPlayerWorldPosition();
            float yaw = GetPlayerYawDegrees();
            string pBiome = _provider.SampleBiomeName(p.x, p.z);

            Camera cam = _parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _parentCanvas.worldCamera
                : null;
            Vector2 mouseScreen = GameInput.MousePosition;
            string cursorTxt = string.Empty;
            if (_use3DRelief && _reliefRenderer != null && _viewportRect != null)
            {
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, mouseScreen, cam, out Vector2 localInVp))
                {
                    Vector2 vpSize = _viewportRect.rect.size;
                    if (vpSize.x > 1f && vpSize.y > 1f)
                    {
                        float u = localInVp.x / vpSize.x + 0.5f;
                        float v = localInVp.y / vpSize.y + 0.5f;
                        if (u >= 0f && u <= 1f && v >= 0f && v <= 1f
                            && _reliefRenderer.ViewportNormalizedToWorldXZ(new Vector2(u, v), out Vector2 worldXZ))
                        {
                            float wx = worldXZ.x;
                            float wz = worldXZ.y;
                            float h = _provider.SampleHeight(wx, wz);
                            string b = _provider.SampleBiomeName(wx, wz);
                            cursorTxt = $"   |   Cursor: ({wx:0}, {wz:0}) · {h:+0;-0;0}m · {b}";
                            UpdateHoveredMarker3D(new Vector2(u * vpSize.x, v * vpSize.y), vpSize, cam, mouseScreen);
                        }
                        else
                        {
                            HideTooltip();
                        }
                    }
                }
            }
            else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_mapLayerRect, mouseScreen, cam, out Vector2 localOnMap))
            {
                float sz = Mathf.Max(1f, _mapLayerRect.sizeDelta.x);
                float u = localOnMap.x / sz + 0.5f;
                float v = localOnMap.y / sz + 0.5f;
                if (u >= 0f && u <= 1f && v >= 0f && v <= 1f)
                {
                    Vector2 w = _provider.Transform.UvToWorld(u, v);
                    float h = _provider.SampleHeight(w.x, w.y);
                    string b = _provider.SampleBiomeName(w.x, w.y);
                    cursorTxt = $"   |   Cursor: ({w.x:0}, {w.y:0}) · {h:+0;-0;0}m · {b}";
                    UpdateHoveredMarker(localOnMap, sz, cam, mouseScreen);
                }
                else
                {
                    HideTooltip();
                }
            }

            _coordsReadout.text = $"Player: ({p.x:0}, {p.z:0}) {CardinalDirection(yaw)} · {pBiome}{cursorTxt}";
        }

        private void UpdateHoveredMarker3D(Vector2 cursorVpPx, Vector2 vpSize, Camera cam, Vector2 mouseScreen)
        {
            string bestId = null;
            float bestDist2 = 24f * 24f;

            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                MarkerEntry entry = kv.Value;
                if (entry == null || entry.Root == null || !entry.Root.activeSelf) continue;
                Vector2 uv = entry.Rect.anchorMin;
                Vector2 markerPos = new Vector2(uv.x * vpSize.x, uv.y * vpSize.y);
                float d2 = (markerPos - cursorVpPx).sqrMagnitude;
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    bestId = kv.Key;
                }
            }

            if (bestId != null && _markerViews.TryGetValue(bestId, out MarkerEntry hit))
            {
                _hoveredMarkerId = bestId;
                ShowTooltip(hit.Data, mouseScreen, cam);
            }
            else if (_hoveredMarkerId != null)
            {
                _hoveredMarkerId = null;
                HideTooltip();
            }
        }

        private void UpdateHoveredMarker(Vector2 localOnMap, float mapSizePx, Camera cam, Vector2 mouseScreen)
        {
            string bestId = null;
            float bestDist2 = 22f * 22f;

            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                MarkerEntry entry = kv.Value;
                if (entry == null || entry.Root == null || !entry.Root.activeSelf) continue;
                Vector2 uv = entry.Rect.anchorMin;
                Vector2 markerPos = new Vector2((uv.x - 0.5f) * mapSizePx, (uv.y - 0.5f) * mapSizePx);
                float d2 = (markerPos - localOnMap).sqrMagnitude;
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    bestId = kv.Key;
                }
            }

            if (bestId != null && _markerViews.TryGetValue(bestId, out MarkerEntry hit))
            {
                _hoveredMarkerId = bestId;
                ShowTooltip(hit.Data, mouseScreen, cam);
            }
            else if (_hoveredMarkerId != null)
            {
                _hoveredMarkerId = null;
                HideTooltip();
            }
        }

        private void ShowTooltip(MapMarkerData data, Vector2 screenPos, Camera cam)
        {
            if (_tooltipGo == null || _viewportRect == null || data == null) return;
            _tooltipGo.SetActive(true);
            _tooltipTitle.text = data.Label;
            _tooltipSub.text = string.IsNullOrEmpty(data.Subtitle)
                ? $"({data.WorldPosition.x:0}, {data.WorldPosition.z:0})"
                : data.Subtitle;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, screenPos, cam, out Vector2 local))
            {
                _tooltipRect.anchoredPosition = local + new Vector2(0f, 18f);
            }
        }

        private void HideTooltip()
        {
            if (_tooltipGo != null && _tooltipGo.activeSelf)
            {
                _tooltipGo.SetActive(false);
            }
        }

        private void RefreshAllMarkers()
        {
            EnsureProvider();
            _staticMarkers.Clear();
            IReadOnlyList<MapMarkerData> src = _provider.GetStaticLandmarks();
            for (int i = 0; i < src.Count; i++) _staticMarkers.Add(src[i]);
            RefreshDynamicMarkers();
        }

        private void RefreshDynamicMarkers()
        {
            if (_provider == null || _markerContainer == null) return;
            MapMarkerRegistry.CollectDynamicMarkers(_dynamicMarkers, _provider);

            _allMarkers.Clear();
            for (int i = 0; i < _staticMarkers.Count; i++) _allMarkers.Add(_staticMarkers[i]);
            for (int i = 0; i < _dynamicMarkers.Count; i++) _allMarkers.Add(_dynamicMarkers[i]);

            HashSet<string> activeIds = new HashSet<string>();
            for (int i = 0; i < _allMarkers.Count; i++)
            {
                MapMarkerData m = _allMarkers[i];
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                activeIds.Add(m.Id);

                if (!_markerViews.TryGetValue(m.Id, out MarkerEntry view) || view == null || view.Root == null)
                {
                    view = CreateMarkerView(m);
                    _markerViews[m.Id] = view;
                }

                UpdateMarkerView(view, m);
            }

            List<string> stale = null;
            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                if (!activeIds.Contains(kv.Key))
                {
                    stale ??= new List<string>();
                    stale.Add(kv.Key);
                }
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_markerViews.TryGetValue(stale[i], out MarkerEntry entry) && entry.Root != null)
                    {
                        Destroy(entry.Root);
                    }

                    _markerViews.Remove(stale[i]);
                }
            }

            ApplyMarkerVisibility();
            RebuildPoiList();
        }

        private MarkerEntry CreateMarkerView(MapMarkerData data)
        {
            GameObject go = new GameObject("Marker_" + data.Id, typeof(RectTransform), typeof(Button));
            go.transform.SetParent(_markerContainer, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(26f, 26f);

            GameObject ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(go.transform, false);
            RectTransform ringRt = ringGo.GetComponent<RectTransform>();
            GarageUiKit.Stretch(ringRt, -4f, -4f, -4f, -4f);
            Image ringImg = ringGo.GetComponent<Image>();
            ringImg.sprite = GarageUiKit.RingSprite;
            ringImg.color = GarageUiKit.Gold;
            ringImg.raycastTarget = false;
            ringGo.SetActive(false);

            GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(go.transform, false);
            GarageUiKit.Stretch(iconGo.GetComponent<RectTransform>());
            Image iconImg = iconGo.GetComponent<Image>();
            iconImg.raycastTarget = true;

            TMP_Text lbl = GarageUiKit.NewText(go.transform, "Caption", data.Label, 11f, FontStyles.Bold, new Color(0.95f, 0.94f, 0.88f, 0.95f), TextAlignmentOptions.Top);
            RectTransform lrt = lbl.rectTransform;
            lrt.anchorMin = new Vector2(0.5f, 0f);
            lrt.anchorMax = new Vector2(0.5f, 0f);
            lrt.pivot = new Vector2(0.5f, 1f);
            lrt.sizeDelta = new Vector2(150f, 18f);
            lrt.anchoredPosition = new Vector2(0f, -2f);
            lbl.raycastTarget = false;

            string id = data.Id;
            Button btn = go.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => SelectAndFocusMarker(id));

            return new MarkerEntry
            {
                Data = data,
                Root = go,
                Rect = rt,
                Icon = iconImg,
                Ring = ringImg,
                Label = lbl
            };
        }

        private void UpdateMarkerView(MarkerEntry entry, MapMarkerData data)
        {
            entry.Data = data;
            Vector2 uv = _provider.Transform.WorldToUv(data.WorldPosition.x, data.WorldPosition.z);
            Vector2 clamped = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
            entry.Rect.anchorMin = clamped;
            entry.Rect.anchorMax = clamped;
            entry.Rect.anchoredPosition = Vector2.zero;

            bool isMajor = data.Kind == MapMarkerKind.CampHub || data.Kind == MapMarkerKind.Garage || data.Kind == MapMarkerKind.PlacedGarage || data.Kind == MapMarkerKind.Vehicle;
            float sz = isMajor ? 28f : 23f;
            entry.Rect.sizeDelta = new Vector2(sz, sz);

            entry.Icon.sprite = MapIconFactory.Get(MapIconFactory.ShapeFor(data.Kind));
            entry.Icon.color = MapIconFactory.ColorFor(data);
            entry.Label.text = data.Label;
            entry.Ring.gameObject.SetActive(data.Id == _selectedMarkerId);
        }

        private void ApplyMarkerVisibility()
        {
            if (_use3DRelief && _reliefRenderer != null)
            {
                ProjectAll3DMarkers();
                return;
            }

            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                MarkerEntry entry = kv.Value;
                if (entry == null || entry.Root == null || entry.Data == null) continue;
                bool visible = IsMarkerCategoryVisible(entry.Data.Kind);
                entry.Root.SetActive(visible);
                if (entry.Label != null)
                {
                    entry.Label.gameObject.SetActive(_zoom >= 1.35f || entry.Data.Kind == MapMarkerKind.CampHub || entry.Data.Kind == MapMarkerKind.Vehicle || entry.Data.Kind == MapMarkerKind.Garage || entry.Data.Kind == MapMarkerKind.PlacedGarage);
                }
            }
        }

        private void ResetMarkersTo2DUvs()
        {
            if (_provider == null) return;
            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                MarkerEntry entry = kv.Value;
                if (entry == null || entry.Data == null || entry.Rect == null) continue;
                Vector2 uv = _provider.Transform.WorldToUv(entry.Data.WorldPosition.x, entry.Data.WorldPosition.z);
                Vector2 clamped = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
                entry.Rect.anchorMin = clamped;
                entry.Rect.anchorMax = clamped;
                entry.Rect.anchoredPosition = Vector2.zero;
            }

            ApplyMarkerVisibility();
        }

        private readonly List<Vector2> _placedCaptionPos = new List<Vector2>();

        private void ProjectAll3DMarkers()
        {
            if (_reliefRenderer == null) return;
            Vector2 vpSize = _viewportRect != null ? _viewportRect.rect.size : new Vector2(1360f, 820f);
            _placedCaptionPos.Clear();

            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                MarkerEntry entry = kv.Value;
                if (entry == null || entry.Root == null || entry.Data == null) continue;
                if (!IsMarkerCategoryVisible(entry.Data.Kind))
                {
                    entry.Root.SetActive(false);
                    continue;
                }

                bool ok = _reliefRenderer.WorldToViewportNormalized(entry.Data.WorldPosition, out Vector2 uv, out bool inFront);
                if (!ok || !inFront || uv.x < -0.05f || uv.x > 1.05f || uv.y < -0.05f || uv.y > 1.05f)
                {
                    entry.Root.SetActive(false);
                    continue;
                }

                entry.Root.SetActive(true);
                entry.Rect.anchorMin = uv;
                entry.Rect.anchorMax = uv;
                entry.Rect.anchoredPosition = Vector2.zero;

                if (entry.Label != null)
                {
                    bool wantsLabel = _zoom >= 1.25f
                        || entry.Data.Kind == MapMarkerKind.CampHub
                        || entry.Data.Kind == MapMarkerKind.Garage
                        || entry.Data.Kind == MapMarkerKind.PlacedGarage
                        || entry.Data.Kind == MapMarkerKind.Vehicle
                        || entry.Data.Id == _selectedMarkerId;

                    if (wantsLabel)
                    {
                        Vector2 px = new Vector2(uv.x * vpSize.x, uv.y * vpSize.y);
                        bool overlaps = false;
                        for (int i = 0; i < _placedCaptionPos.Count; i++)
                        {
                            Vector2 other = _placedCaptionPos[i];
                            if (Mathf.Abs(px.x - other.x) < 105f && Mathf.Abs(px.y - other.y) < 22f)
                            {
                                overlaps = true;
                                break;
                            }
                        }

                        if (!overlaps || entry.Data.Id == _selectedMarkerId)
                        {
                            _placedCaptionPos.Add(px);
                            entry.Label.gameObject.SetActive(true);
                        }
                        else
                        {
                            entry.Label.gameObject.SetActive(false);
                        }
                    }
                    else
                    {
                        entry.Label.gameObject.SetActive(false);
                    }
                }
            }
        }

        private bool IsMarkerCategoryVisible(MapMarkerKind kind)
        {
            switch (kind)
            {
                case MapMarkerKind.Vehicle:
                    return _showVehicles;
                case MapMarkerKind.Garage:
                case MapMarkerKind.PlacedGarage:
                case MapMarkerKind.FuelStation:
                case MapMarkerKind.SellZone:
                    return _showGarages;
                default:
                    return _showLandmarks;
            }
        }

        private void SelectAndFocusMarker(string markerId)
        {
            _selectedMarkerId = markerId;
            if (_markerViews.TryGetValue(markerId, out MarkerEntry entry) && entry.Data != null)
            {
                CenterOnWorld(entry.Data.WorldPosition.x, entry.Data.WorldPosition.z, Mathf.Max(_zoom, 2.4f));
                if (_selectedReadout != null)
                {
                    string sub = string.IsNullOrEmpty(entry.Data.Subtitle) ? string.Empty : $" — {entry.Data.Subtitle}";
                    _selectedReadout.text = $"{entry.Data.Label}{sub}  ({entry.Data.WorldPosition.x:0}, {entry.Data.WorldPosition.z:0})";
                }
            }

            foreach (KeyValuePair<string, MarkerEntry> kv in _markerViews)
            {
                if (kv.Value != null && kv.Value.Ring != null)
                {
                    kv.Value.Ring.gameObject.SetActive(kv.Key == _selectedMarkerId);
                }
            }

            for (int i = 0; i < _poiRows.Count; i++)
            {
                PoiRow row = _poiRows[i];
                if (row?.Button != null)
                {
                    GarageUiKit.SetRowSelected(row.Button, row.MarkerId == _selectedMarkerId);
                }
            }
        }

        private void RebuildPoiList()
        {
            if (_poiListContent == null) return;
            for (int i = 0; i < _allMarkers.Count; i++)
            {
                MapMarkerData m = _allMarkers[i];
                if (i >= _poiRows.Count)
                {
                    _poiRows.Add(CreatePoiRow());
                }

                PoiRow row = _poiRows[i];
                row.Root.SetActive(true);
                row.MarkerId = m.Id;
                row.Accent.color = MapIconFactory.ColorFor(m);
                row.Title.text = m.Label;
                row.Sub.text = string.IsNullOrEmpty(m.Subtitle)
                    ? $"({m.WorldPosition.x:0}, {m.WorldPosition.z:0})"
                    : m.Subtitle;

                string capturedId = m.Id;
                row.Button.onClick.RemoveAllListeners();
                row.Button.onClick.AddListener(() => SelectAndFocusMarker(capturedId));
                GarageUiKit.SetRowSelected(row.Button, capturedId == _selectedMarkerId);
            }

            for (int i = _allMarkers.Count; i < _poiRows.Count; i++)
            {
                _poiRows[i].Root.SetActive(false);
            }
        }

        private PoiRow CreatePoiRow()
        {
            Image bg = GarageUiKit.NewRounded("PoiRow", _poiListContent, Color.white, 10f, true);
            RectTransform rt = bg.rectTransform;
            rt.sizeDelta = new Vector2(0f, 44f);
            Button btn = GarageUiKit.NewButton(_poiListContent, "PoiRow", bg);
            GarageUiKit.SetRowSelected(btn, false);

            GameObject bar = new GameObject("Accent", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(bg.transform, false);
            RectTransform brt = bar.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 0.15f);
            brt.anchorMax = new Vector2(0f, 0.85f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.sizeDelta = new Vector2(4f, 0f);
            brt.anchoredPosition = new Vector2(6f, 0f);
            Image accent = bar.GetComponent<Image>();
            accent.raycastTarget = false;

            TMP_Text title = GarageUiKit.NewText(bg.transform, "Title", string.Empty, 13f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineLeft);
            RectTransform trt = title.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.46f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(16f, 0f);
            trt.offsetMax = new Vector2(-8f, -2f);

            TMP_Text sub = GarageUiKit.NewText(bg.transform, "Sub", string.Empty, 11f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            RectTransform srt = sub.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 0.50f);
            srt.offsetMin = new Vector2(16f, 2f);
            srt.offsetMax = new Vector2(-8f, 0f);

            return new PoiRow
            {
                Root = bg.gameObject,
                Button = btn,
                Accent = accent,
                Title = title,
                Sub = sub
            };
        }

        private void RefreshLayerButtons()
        {
            GarageUiKit.StyleTab(_btn3DRelief, _use3DRelief);
            GarageUiKit.StyleTab(_btnContours, _showContours);
            GarageUiKit.StyleTab(_btnLandmarks, _showLandmarks);
            GarageUiKit.StyleTab(_btnVehicles, _showVehicles);
            GarageUiKit.StyleTab(_btnGarages, _showGarages);

            bool hasFog = WorldFogOfWarSystem.Instance != null;
            if (_btnFog != null)
            {
                _btnFog.gameObject.SetActive(hasFog);
                if (hasFog) GarageUiKit.StyleTab(_btnFog, _showFog);
            }
        }

        private void UpdateZoomText()
        {
            if (_zoomLabel != null)
            {
                _zoomLabel.text = $"{_zoom:0.0}x";
            }

            ApplyMarkerVisibility();
        }

        private void RefreshFogOverlay()
        {
            if (_fogImage == null) return;
            WorldFogOfWarSystem fog = WorldFogOfWarSystem.Instance;
            bool active = !_use3DRelief && _showFog && fog != null && fog.FogTexture != null;
            _fogImage.gameObject.SetActive(active);
            if (!active) return;

            Texture2D src = fog.FogTexture;
            int w = src.width;
            int h = src.height;
            if (_fogRgbaTex == null || _fogRgbaTex.width != w || _fogRgbaTex.height != h)
            {
                if (_fogRgbaTex != null) Destroy(_fogRgbaTex);
                _fogRgbaTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    name = "MapFogVeilRGBA",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _fogRgbaPixels = new Color32[w * h];
            }

            var raw = src.GetRawTextureData<byte>();
            for (int i = 0; i < raw.Length && i < _fogRgbaPixels.Length; i++)
            {
                byte v = raw[i];
                byte alpha = v >= 200 ? (byte)0 : (v >= 64 ? (byte)64 : (byte)205);
                _fogRgbaPixels[i] = new Color32(10, 16, 13, alpha);
            }

            _fogRgbaTex.SetPixels32(_fogRgbaPixels);
            _fogRgbaTex.Apply(false, false);
            _fogImage.texture = _fogRgbaTex;
        }

        private Vector3 GetPlayerWorldPosition()
        {
            if (playerController != null) return playerController.transform.position;
            Camera cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        private float GetPlayerYawDegrees()
        {
            Camera cam = Camera.main;
            if (cam != null) return cam.transform.eulerAngles.y;
            if (playerController != null) return playerController.transform.eulerAngles.y;
            return 0f;
        }

        private static string CardinalDirection(float yawDeg)
        {
            float a = Mathf.Repeat(yawDeg, 360f);
            if (a < 22.5f || a >= 337.5f) return "N";
            if (a < 67.5f) return "NE";
            if (a < 112.5f) return "E";
            if (a < 157.5f) return "SE";
            if (a < 202.5f) return "S";
            if (a < 247.5f) return "SW";
            if (a < 292.5f) return "W";
            return "NW";
        }
    }
}
