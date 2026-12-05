using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI.Vehicle;

namespace DeforestTheForest.UI.Map
{
    /// <summary>
    /// Compact corner minimap hosted in the top-left HUD status cluster (above balance / LV / XP).
    /// North-Up / Heading-Up, wheel zoom, live forest-stand dots (felled trees culled), player arrow + FOV.
    /// </summary>
    public sealed class MinimapHudUI : MonoBehaviour
    {
        /// <summary>Outer TL cluster frame (minimap + status strip).</summary>
        public static readonly Vector2 ClusterAnchoredPosition = new Vector2(16f, -14f);
        public static readonly Vector2 ClusterFrameSize = new Vector2(260f, 356f);
        public static readonly float MapPaneHeight = 236f;
        public static readonly float StatusStripHeight = 100f;

        public static readonly Vector2 DefaultAnchoredPosition = new Vector2(16f, -14f);
        public static readonly Vector2 DefaultFrameSize = new Vector2(248f, MapPaneHeight);

        private const float MinZoom = 0.55f;
        private const float MaxZoom = 2.8f;
        private const float DefaultZoom = 1f;
        private const float BaseSpanMeters6144 = 1150f;
        private const float BaseSpanMeters1400 = 420f;
        private const int TreeOverlayRes = 768;

        [Header("Scene References (auto-resolved if null)")]
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("Baked 6144m World Map Assets (optional)")]
        [SerializeField] private TextAsset worldMapConfigJson;
        [SerializeField] private Texture2D bakedWorldMap4096;
        [SerializeField] private Texture2D bakedMinimap512;
        [SerializeField] private Texture2D bakedContours2048;

        public static MinimapHudUI Instance { get; private set; }

        private IMapDataProvider _provider;
        private bool _forceBaked6144;
        private bool _isHeadingUp;
        private bool _uiBuilt;
        private float _markerRefreshTimer;
        private float _zoom = DefaultZoom;
        private bool _treeOverlayDirty = true;

        private RectTransform _frameRect;
        private RectTransform _viewportRect;
        private RectTransform _mapContentRect;
        private RawImage _mapImage;
        private RawImage _contourImage;
        private RawImage _treeOverlayImage;
        private Texture2D _treeOverlayTex;
        private Color32[] _treePixels;
        private RectTransform _markerContainer;
        private RectTransform _playerViewCone;
        private RectTransform _playerArrow;
        private RectTransform _northBadgeArrow;
        private Button _modeButton;
        private TMP_Text _modeButtonText;
        private TMP_Text _zoomLabel;
        private TMP_Text _footerText;

        private readonly List<MapMarkerData> _dynamicMarkers = new List<MapMarkerData>(32);
        private readonly List<MapForestTreeCatalog.TreeStand> _visibleTrees = new List<MapForestTreeCatalog.TreeStand>(512);
        private readonly Dictionary<string, MarkerView> _markerViews = new Dictionary<string, MarkerView>(64);

        private sealed class MarkerView
        {
            public MapMarkerData Data;
            public GameObject Root;
            public RectTransform Rect;
            public Image Icon;
        }

        public bool IsHeadingUp => _isHeadingUp;
        public float Zoom => _zoom;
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
            MapForestTreeCatalog.OnChanged += HandleForestChanged;
        }

        private void Start()
        {
            EnsureBuilt();
            MapForestTreeCatalog.EnsureLoaded();
            MapForestTreeCatalog.EnsureListening();
            MapForestTreeCatalog.SyncFromForestStreamer();
            RefreshMarkers();
            RefreshTreeOverlay(force: true);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            MapMarkerRegistry.OnMarkersChanged -= HandleRegistryChanged;
            MapForestTreeCatalog.OnChanged -= HandleForestChanged;
            if (_treeOverlayTex != null)
            {
                Destroy(_treeOverlayTex);
                _treeOverlayTex = null;
            }
        }

        private void Update()
        {
            if (!_uiBuilt) EnsureBuilt();
            if (_frameRect == null) return;

            bool mapModalOpen = WorldMapScreenUI.Instance != null && WorldMapScreenUI.Instance.IsOpen;
            bool shouldShow = GameplayLive && !mapModalOpen;
            if (_frameRect.gameObject.activeSelf != shouldShow)
            {
                _frameRect.gameObject.SetActive(shouldShow);
            }

            // Keep the shared TL cluster chrome in sync (cash strip stays; map pane toggles with us).
            if (_frameRect.parent != null && _frameRect.parent.name == "HudStatusCluster")
            {
                // Cluster host stays visible so the status strip remains while the map modal is closed.
                bool clusterShow = GameplayLive;
                if (_frameRect.parent.gameObject.activeSelf != clusterShow)
                {
                    _frameRect.parent.gameObject.SetActive(clusterShow);
                }
            }

            if (!shouldShow) return;

            if (GameInput.GetKeyDown(KeyCode.N) && (playerController == null || !playerController.IsInputLocked))
            {
                ToggleRotationMode();
            }

            HandleZoomInput();
            UpdateTransformAndPlayer();

            _markerRefreshTimer -= Time.unscaledDeltaTime;
            if (_markerRefreshTimer <= 0f)
            {
                _markerRefreshTimer = 0.35f;
                RefreshMarkers();
                RefreshTreeOverlay(force: false);
            }
            else if (_treeOverlayDirty)
            {
                RefreshTreeOverlay(force: true);
            }
        }

        public void SetHeadingUp(bool headingUp)
        {
            _isHeadingUp = headingUp;
            if (_modeButtonText != null)
            {
                _modeButtonText.text = headingUp ? "HDG [N]" : "N-UP [N]";
            }

            UpdateTransformAndPlayer();
        }

        public void ToggleRotationMode() => SetHeadingUp(!_isHeadingUp);

        public void SetZoom(float zoom)
        {
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            ApplyMapSize();
            UpdateZoomLabel();
            _treeOverlayDirty = true;
            UpdateTransformAndPlayer();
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
                RefreshMarkers();
                _treeOverlayDirty = true;
                UpdateTransformAndPlayer();
            }
        }

        public RectTransform GetFrameRect() => _frameRect;

        private void HandleForestChanged()
        {
            _treeOverlayDirty = true;
        }

        private void ResolveDependencies()
        {
            if (playerController == null) playerController = FindFirstObjectByType<FirstPersonController>();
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

        private void HandleRegistryChanged()
        {
            if (_uiBuilt) RefreshMarkers();
        }

        private void HandleZoomInput()
        {
            if (_viewportRect == null) return;
            Canvas canvas = _frameRect != null ? _frameRect.GetComponentInParent<Canvas>() : null;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            bool over = RectTransformUtility.RectangleContainsScreenPoint(_viewportRect, GameInput.MousePosition, cam);
            if (!over) return;

            float scroll = GameInput.ScrollAxis;
            if (Mathf.Abs(scroll) > 0.001f)
            {
                float factor = scroll > 0f ? 1.2f : 1f / 1.2f;
                SetZoom(_zoom * factor);
            }
        }

        private void EnsureBuilt()
        {
            if (_uiBuilt) return;
            _uiBuilt = true;
            ResolveDependencies();
            EnsureProvider();

            Transform host = ResolveHudParent();
            if (host == null) return;

            Transform existing = host.Find("MinimapHud");
            if (existing != null) Destroy(existing.gameObject);

            _frameRect = GarageUiKit.Panel(host, "MinimapHud", GarageUiKit.PanelFill, 14f, false, false);
            if (host.name == "HudStatusCluster")
            {
                UiThemeApplier.PlaceMinimapInCluster(_frameRect);
            }
            else
            {
                _frameRect.anchorMin = new Vector2(0f, 1f);
                _frameRect.anchorMax = new Vector2(0f, 1f);
                _frameRect.pivot = new Vector2(0f, 1f);
                _frameRect.anchoredPosition = DefaultAnchoredPosition;
                _frameRect.sizeDelta = DefaultFrameSize;
            }

            GameObject topBar = new GameObject("TopBar", typeof(RectTransform));
            topBar.transform.SetParent(_frameRect, false);
            RectTransform tbrt = topBar.GetComponent<RectTransform>();
            tbrt.anchorMin = new Vector2(0f, 1f);
            tbrt.anchorMax = new Vector2(1f, 1f);
            tbrt.pivot = new Vector2(0.5f, 1f);
            tbrt.anchoredPosition = new Vector2(0f, -4f);
            tbrt.sizeDelta = new Vector2(-12f, 28f);

            Image modeBg = GarageUiKit.NewRounded("ModeToggle", topBar.transform, Color.white, 8f, true);
            _modeButton = GarageUiKit.NewButton(topBar.transform, "ModeToggle", modeBg);
            GarageUiKit.StyleButton(_modeButton, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            _modeButtonText = GarageUiKit.NewText(modeBg.transform, "Label", "N-UP [N]", 11f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(_modeButtonText.rectTransform, 4f, 4f, 1f, 1f);
            _modeButton.onClick.AddListener(ToggleRotationMode);
            RectTransform mbrt = _modeButton.GetComponent<RectTransform>();
            mbrt.anchorMin = new Vector2(0f, 0.5f);
            mbrt.anchorMax = new Vector2(0f, 0.5f);
            mbrt.pivot = new Vector2(0f, 0.5f);
            mbrt.sizeDelta = new Vector2(72f, 24f);
            mbrt.anchoredPosition = new Vector2(2f, 0f);

            // Zoom − / label / +
            Image zOutBg = GarageUiKit.NewRounded("ZoomOut", topBar.transform, Color.white, 8f, true);
            Button zOut = GarageUiKit.NewButton(topBar.transform, "ZoomOut", zOutBg);
            GarageUiKit.StyleButton(zOut, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            TMP_Text zOutLbl = GarageUiKit.NewText(zOutBg.transform, "Label", "−", 14f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(zOutLbl.rectTransform, 0f, 0f, 0f, 0f);
            zOut.onClick.AddListener(() => SetZoom(_zoom / 1.2f));
            RectTransform zoRt = zOut.GetComponent<RectTransform>();
            zoRt.anchorMin = new Vector2(0.5f, 0.5f);
            zoRt.anchorMax = new Vector2(0.5f, 0.5f);
            zoRt.pivot = new Vector2(0.5f, 0.5f);
            zoRt.sizeDelta = new Vector2(22f, 22f);
            zoRt.anchoredPosition = new Vector2(-28f, 0f);

            _zoomLabel = GarageUiKit.NewText(topBar.transform, "ZoomLabel", "1.0x", 10f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.Center);
            RectTransform zlRt = _zoomLabel.rectTransform;
            zlRt.anchorMin = new Vector2(0.5f, 0.5f);
            zlRt.anchorMax = new Vector2(0.5f, 0.5f);
            zlRt.pivot = new Vector2(0.5f, 0.5f);
            zlRt.sizeDelta = new Vector2(34f, 22f);
            zlRt.anchoredPosition = Vector2.zero;

            Image zInBg = GarageUiKit.NewRounded("ZoomIn", topBar.transform, Color.white, 8f, true);
            Button zIn = GarageUiKit.NewButton(topBar.transform, "ZoomIn", zInBg);
            GarageUiKit.StyleButton(zIn, GarageUiKit.RowFill, GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            TMP_Text zInLbl = GarageUiKit.NewText(zInBg.transform, "Label", "+", 14f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(zInLbl.rectTransform, 0f, 0f, 0f, 0f);
            zIn.onClick.AddListener(() => SetZoom(_zoom * 1.2f));
            RectTransform ziRt = zIn.GetComponent<RectTransform>();
            ziRt.anchorMin = new Vector2(0.5f, 0.5f);
            ziRt.anchorMax = new Vector2(0.5f, 0.5f);
            ziRt.pivot = new Vector2(0.5f, 0.5f);
            ziRt.sizeDelta = new Vector2(22f, 22f);
            ziRt.anchoredPosition = new Vector2(28f, 0f);

            GameObject nIcon = new GameObject("NorthIndicator", typeof(RectTransform), typeof(Image));
            nIcon.transform.SetParent(topBar.transform, false);
            _northBadgeArrow = nIcon.GetComponent<RectTransform>();
            _northBadgeArrow.anchorMin = new Vector2(0.72f, 0.5f);
            _northBadgeArrow.anchorMax = new Vector2(0.72f, 0.5f);
            _northBadgeArrow.sizeDelta = new Vector2(14f, 16f);
            _northBadgeArrow.anchoredPosition = Vector2.zero;
            Image nImg = nIcon.GetComponent<Image>();
            nImg.sprite = MapIconFactory.Get(MapIconShape.CompassArrow);
            nImg.color = GarageUiKit.Gold;
            nImg.raycastTarget = false;

            Image openBg = GarageUiKit.NewRounded("OpenMapBtn", topBar.transform, Color.white, 8f, true);
            Button openMapBtn = GarageUiKit.NewButton(topBar.transform, "OpenMapBtn", openBg);
            GarageUiKit.StyleButton(openMapBtn, GarageUiKit.WoodDark, GarageUiKit.Wood, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            TMP_Text openLbl = GarageUiKit.NewText(openBg.transform, "Label", "MAP [M]", 11f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(openLbl.rectTransform, 4f, 4f, 1f, 1f);
            openMapBtn.onClick.AddListener(() =>
            {
                if (WorldMapScreenUI.Instance != null) WorldMapScreenUI.Instance.Open();
            });
            RectTransform omrt = openMapBtn.GetComponent<RectTransform>();
            omrt.anchorMin = new Vector2(1f, 0.5f);
            omrt.anchorMax = new Vector2(1f, 0.5f);
            omrt.pivot = new Vector2(1f, 0.5f);
            omrt.sizeDelta = new Vector2(72f, 24f);
            omrt.anchoredPosition = new Vector2(-2f, 0f);

            Image vpImg = GarageUiKit.NewRounded("MinimapViewport", _frameRect, new Color(0.04f, 0.07f, 0.06f, 1f), 10f, false);
            _viewportRect = vpImg.rectTransform;
            _viewportRect.anchorMin = new Vector2(0f, 0f);
            _viewportRect.anchorMax = new Vector2(1f, 1f);
            _viewportRect.offsetMin = new Vector2(8f, 34f);
            _viewportRect.offsetMax = new Vector2(-8f, -34f);
            _viewportRect.gameObject.AddComponent<RectMask2D>();
            GarageUiKit.AddRim(_viewportRect, GarageUiKit.DividerGold, 10f);

            GameObject content = new GameObject("MapContent", typeof(RectTransform));
            content.transform.SetParent(_viewportRect, false);
            _mapContentRect = content.GetComponent<RectTransform>();
            _mapContentRect.anchorMin = new Vector2(0.5f, 0.5f);
            _mapContentRect.anchorMax = new Vector2(0.5f, 0.5f);
            _mapContentRect.pivot = new Vector2(0.5f, 0.5f);
            _mapContentRect.anchoredPosition = Vector2.zero;

            GameObject mapImgGo = new GameObject("Terrain", typeof(RectTransform), typeof(RawImage));
            mapImgGo.transform.SetParent(content.transform, false);
            GarageUiKit.Stretch(mapImgGo.GetComponent<RectTransform>());
            _mapImage = mapImgGo.GetComponent<RawImage>();
            _mapImage.raycastTarget = false;

            GameObject contourGo = new GameObject("Contours", typeof(RectTransform), typeof(RawImage));
            contourGo.transform.SetParent(content.transform, false);
            GarageUiKit.Stretch(contourGo.GetComponent<RectTransform>());
            _contourImage = contourGo.GetComponent<RawImage>();
            _contourImage.raycastTarget = false;

            GameObject treeGo = new GameObject("TreeOverlay", typeof(RectTransform), typeof(RawImage));
            treeGo.transform.SetParent(content.transform, false);
            GarageUiKit.Stretch(treeGo.GetComponent<RectTransform>());
            _treeOverlayImage = treeGo.GetComponent<RawImage>();
            _treeOverlayImage.raycastTarget = false;
            _treeOverlayImage.color = Color.white;
            EnsureTreeOverlayTexture();

            GameObject markersGo = new GameObject("Markers", typeof(RectTransform));
            markersGo.transform.SetParent(content.transform, false);
            _markerContainer = markersGo.GetComponent<RectTransform>();
            GarageUiKit.Stretch(_markerContainer);

            GameObject coneGo = new GameObject("PlayerViewCone", typeof(RectTransform), typeof(Image));
            coneGo.transform.SetParent(_viewportRect, false);
            _playerViewCone = coneGo.GetComponent<RectTransform>();
            _playerViewCone.anchorMin = new Vector2(0.5f, 0.5f);
            _playerViewCone.anchorMax = new Vector2(0.5f, 0.5f);
            _playerViewCone.pivot = new Vector2(0.5f, 0f);
            _playerViewCone.anchoredPosition = Vector2.zero;
            _playerViewCone.sizeDelta = new Vector2(68f, 82f);
            Image coneImg = coneGo.GetComponent<Image>();
            coneImg.sprite = MapIconFactory.Get(MapIconShape.ViewCone);
            coneImg.color = new Color(0.98f, 0.90f, 0.56f, 0.60f);
            coneImg.raycastTarget = false;

            GameObject arrowGo = new GameObject("PlayerArrow", typeof(RectTransform), typeof(Image));
            arrowGo.transform.SetParent(_viewportRect, false);
            _playerArrow = arrowGo.GetComponent<RectTransform>();
            _playerArrow.anchorMin = new Vector2(0.5f, 0.5f);
            _playerArrow.anchorMax = new Vector2(0.5f, 0.5f);
            _playerArrow.pivot = new Vector2(0.5f, 0.5f);
            _playerArrow.anchoredPosition = Vector2.zero;
            _playerArrow.sizeDelta = new Vector2(20f, 20f);
            Image arrowImg = arrowGo.GetComponent<Image>();
            arrowImg.sprite = MapIconFactory.Get(MapIconShape.PlayerArrow);
            arrowImg.color = Color.white;
            arrowImg.raycastTarget = false;

            _footerText = GarageUiKit.NewText(_frameRect, "Footer", string.Empty, 11f, FontStyles.Bold, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
            RectTransform frt = _footerText.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(1f, 0f);
            frt.pivot = new Vector2(0.5f, 0f);
            frt.sizeDelta = new Vector2(-12f, 28f);
            frt.anchoredPosition = new Vector2(0f, 4f);

            ApplyProviderTextures();
            UpdateZoomLabel();
            _frameRect.gameObject.SetActive(GameplayLive);
        }

        private void EnsureTreeOverlayTexture()
        {
            if (_treeOverlayTex != null) return;
            _treeOverlayTex = new Texture2D(TreeOverlayRes, TreeOverlayRes, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4,
                name = "MinimapTreeOverlay"
            };
            _treePixels = new Color32[TreeOverlayRes * TreeOverlayRes];
            if (_treeOverlayImage != null)
            {
                _treeOverlayImage.texture = _treeOverlayTex;
            }
        }

        private Transform ResolveHudParent()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null) canvas = FindFirstObjectByType<Canvas>();
            if (canvas == null) return null;

            Transform gameplayRoot = canvas.transform.Find("GameplayRoot");
            if (gameplayRoot != null)
            {
                Transform cluster = gameplayRoot.Find("HudStatusCluster");
                if (cluster != null) return cluster;
                return gameplayRoot;
            }

            return canvas.transform;
        }

        private void ApplyProviderTextures()
        {
            if (_provider == null) return;
            if (_mapImage != null)
            {
                // Prefer the high-res world map bake (2048/4096) over the 512 minimap atlas — sharp under HUD scale.
                Texture2D sharp = _provider.MainMapTexture != null ? _provider.MainMapTexture : _provider.MinimapTexture;
                if (sharp != null)
                {
                    sharp.filterMode = FilterMode.Bilinear;
                    sharp.anisoLevel = Mathf.Max(4, sharp.anisoLevel);
                }

                _mapImage.texture = sharp;
                _mapImage.color = sharp != null ? Color.white : new Color(0.10f, 0.16f, 0.12f, 1f);
            }

            if (_contourImage != null)
            {
                Texture2D contours = _provider.ContourTexture;
                if (contours != null)
                {
                    contours.filterMode = FilterMode.Bilinear;
                    contours.anisoLevel = Mathf.Max(4, contours.anisoLevel);
                }

                _contourImage.texture = contours;
                _contourImage.gameObject.SetActive(contours != null);
                _contourImage.color = new Color(1f, 1f, 1f, 0.45f);
            }

            ApplyMapSize();
        }

        private void ApplyMapSize()
        {
            if (_provider == null || _mapContentRect == null) return;
            float baseSpan = _provider.Transform.worldSize >= 4000f ? BaseSpanMeters6144 : BaseSpanMeters1400;
            float spanMeters = baseSpan / Mathf.Max(0.4f, _zoom);
            float mapPx = (_provider.Transform.worldSize / spanMeters) * 220f;
            _mapContentRect.sizeDelta = new Vector2(mapPx, mapPx);
        }

        private void UpdateZoomLabel()
        {
            if (_zoomLabel != null)
            {
                _zoomLabel.text = $"{_zoom:0.0}x";
            }
        }

        private void UpdateTransformAndPlayer()
        {
            if (_provider == null || _mapContentRect == null) return;
            Vector3 p = GetPlayerWorldPosition();
            float yaw = GetPlayerYawDegrees();
            Vector2 uv = _provider.Transform.WorldToUv(p.x, p.z);
            Vector2 clampedUv = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));

            _mapContentRect.pivot = clampedUv;
            _mapContentRect.anchoredPosition = Vector2.zero;

            if (_isHeadingUp)
            {
                _mapContentRect.localEulerAngles = new Vector3(0f, 0f, yaw);
                if (_playerArrow != null) _playerArrow.localEulerAngles = Vector3.zero;
                if (_playerViewCone != null) _playerViewCone.localEulerAngles = Vector3.zero;
                if (_northBadgeArrow != null) _northBadgeArrow.localEulerAngles = new Vector3(0f, 0f, yaw);
            }
            else
            {
                _mapContentRect.localEulerAngles = Vector3.zero;
                if (_playerArrow != null) _playerArrow.localEulerAngles = new Vector3(0f, 0f, -yaw);
                if (_playerViewCone != null) _playerViewCone.localEulerAngles = new Vector3(0f, 0f, -yaw);
                if (_northBadgeArrow != null) _northBadgeArrow.localEulerAngles = Vector3.zero;
            }

            float iconCounterRot = _isHeadingUp ? -yaw : 0f;
            foreach (KeyValuePair<string, MarkerView> kv in _markerViews)
            {
                if (kv.Value != null && kv.Value.Rect != null)
                {
                    kv.Value.Rect.localEulerAngles = new Vector3(0f, 0f, iconCounterRot);
                }
            }

            if (_footerText != null)
            {
                string biome = _provider.SampleBiomeName(p.x, p.z);
                int stands = MapForestTreeCatalog.VisibleCount;
                int culled = MapForestTreeCatalog.CulledCount;
                _footerText.text = $"{biome} · trees {stands:N0} (−{culled:N0}) · {_zoom:0.0}x";
            }
        }

        private void RefreshTreeOverlay(bool force)
        {
            if (_provider == null || _treeOverlayImage == null) return;
            if (!force && !_treeOverlayDirty) return;
            EnsureTreeOverlayTexture();
            MapForestTreeCatalog.EnsureLoaded();

            Vector3 p = GetPlayerWorldPosition();
            float baseSpan = _provider.Transform.worldSize >= 4000f ? BaseSpanMeters6144 : BaseSpanMeters1400;
            float span = baseSpan / Mathf.Max(0.4f, _zoom);
            float half = span * 0.55f;
            MapForestTreeCatalog.CollectVisibleInRadius(p.x, p.z, half, _visibleTrees, 900);

            Color32 clear = new Color32(0, 0, 0, 0);
            for (int i = 0; i < _treePixels.Length; i++)
            {
                _treePixels[i] = clear;
            }

            Color32 green = new Color32(36, 92, 42, 210);
            Color32 dark = new Color32(18, 56, 28, 230);
            float worldSize = Mathf.Max(1f, _provider.Transform.worldSize);
            float originX = _provider.Transform.originX;
            float originZ = _provider.Transform.originZ;

            for (int i = 0; i < _visibleTrees.Count; i++)
            {
                MapForestTreeCatalog.TreeStand s = _visibleTrees[i];
                float u = (s.Wx - originX) / worldSize;
                float v = (s.Wz - originZ) / worldSize;
                int x = Mathf.Clamp(Mathf.RoundToInt(u * (TreeOverlayRes - 1)), 0, TreeOverlayRes - 1);
                int y = Mathf.Clamp(Mathf.RoundToInt(v * (TreeOverlayRes - 1)), 0, TreeOverlayRes - 1);
                _treePixels[y * TreeOverlayRes + x] = (i & 1) == 0 ? green : dark;
                if (x + 1 < TreeOverlayRes) _treePixels[y * TreeOverlayRes + x + 1] = green;
                if (y + 1 < TreeOverlayRes) _treePixels[(y + 1) * TreeOverlayRes + x] = green;
            }

            _treeOverlayTex.SetPixels32(_treePixels);
            _treeOverlayTex.Apply(false, false);
            _treeOverlayDirty = false;
        }

        private void RefreshMarkers()
        {
            if (_provider == null || _markerContainer == null) return;

            // Trees are the main content via overlay — keep only gameplay markers (vehicles/garages/camp).
            MapMarkerRegistry.CollectDynamicMarkers(_dynamicMarkers, _provider);
            HashSet<string> activeIds = new HashSet<string>();
            for (int i = 0; i < _dynamicMarkers.Count; i++)
            {
                MapMarkerData m = _dynamicMarkers[i];
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                if (m.Kind != MapMarkerKind.Vehicle
                    && m.Kind != MapMarkerKind.Garage
                    && m.Kind != MapMarkerKind.PlacedGarage
                    && m.Kind != MapMarkerKind.CampHub
                    && m.Kind != MapMarkerKind.SellZone
                    && m.Kind != MapMarkerKind.FuelStation)
                {
                    continue;
                }

                activeIds.Add(m.Id);
                if (!_markerViews.TryGetValue(m.Id, out MarkerView view) || view == null || view.Root == null)
                {
                    GameObject go = new GameObject("MiniMarker_" + m.Id, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(_markerContainer, false);
                    RectTransform rt = go.GetComponent<RectTransform>();
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(16f, 16f);
                    Image img = go.GetComponent<Image>();
                    img.raycastTarget = false;
                    view = new MarkerView { Data = m, Root = go, Rect = rt, Icon = img };
                    _markerViews[m.Id] = view;
                }

                view.Data = m;
                Vector2 uv = _provider.Transform.WorldToUv(m.WorldPosition.x, m.WorldPosition.z);
                Vector2 clamped = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
                view.Rect.anchorMin = clamped;
                view.Rect.anchorMax = clamped;
                view.Rect.anchoredPosition = Vector2.zero;
                view.Icon.sprite = MapIconFactory.Get(MapIconFactory.ShapeFor(m.Kind));
                view.Icon.color = MapIconFactory.ColorFor(m);
                float sz = (m.Kind == MapMarkerKind.Garage || m.Kind == MapMarkerKind.PlacedGarage || m.Kind == MapMarkerKind.Vehicle || m.Kind == MapMarkerKind.CampHub) ? 17f : 14f;
                view.Rect.sizeDelta = new Vector2(sz, sz);
            }

            List<string> stale = null;
            foreach (KeyValuePair<string, MarkerView> kv in _markerViews)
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
                    if (_markerViews.TryGetValue(stale[i], out MarkerView mv) && mv.Root != null)
                    {
                        Destroy(mv.Root);
                    }

                    _markerViews.Remove(stale[i]);
                }
            }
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
    }
}
