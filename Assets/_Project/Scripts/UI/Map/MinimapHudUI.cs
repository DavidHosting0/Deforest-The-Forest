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
    /// Compact corner minimap placed at Top-Left directly below <c>CashCard</c> (<c>24, -222</c>, <c>236x264</c>),
    /// avoiding all existing HUD cards. Supports toggling between North-Up (default) and Heading-Up rotation,
    /// player arrow + FOV view cone, nearby landmarks, fleet vehicles, garages, and placed garages.
    /// </summary>
    public sealed class MinimapHudUI : MonoBehaviour
    {
        public static readonly Vector2 DefaultAnchoredPosition = new Vector2(24f, -222f);
        public static readonly Vector2 DefaultFrameSize = new Vector2(236f, 264f);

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

        private RectTransform _frameRect;
        private RectTransform _viewportRect;
        private RectTransform _mapContentRect;
        private RawImage _mapImage;
        private RawImage _contourImage;
        private RectTransform _markerContainer;
        private RectTransform _playerViewCone;
        private RectTransform _playerArrow;
        private RectTransform _northBadgeArrow;
        private Button _modeButton;
        private TMP_Text _modeButtonText;
        private TMP_Text _footerText;

        private readonly List<MapMarkerData> _staticMarkers = new List<MapMarkerData>(32);
        private readonly List<MapMarkerData> _dynamicMarkers = new List<MapMarkerData>(32);
        private readonly Dictionary<string, MarkerView> _markerViews = new Dictionary<string, MarkerView>(64);

        private sealed class MarkerView
        {
            public MapMarkerData Data;
            public GameObject Root;
            public RectTransform Rect;
            public Image Icon;
        }

        public bool IsHeadingUp => _isHeadingUp;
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

        private void Start()
        {
            EnsureBuilt();
            RefreshMarkers();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            MapMarkerRegistry.OnMarkersChanged -= HandleRegistryChanged;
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

            if (!shouldShow) return;

            if (GameInput.GetKeyDown(KeyCode.N) && (playerController == null || !playerController.IsInputLocked))
            {
                ToggleRotationMode();
            }

            UpdateTransformAndPlayer();

            _markerRefreshTimer -= Time.unscaledDeltaTime;
            if (_markerRefreshTimer <= 0f)
            {
                _markerRefreshTimer = 0.35f;
                RefreshMarkers();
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
                UpdateTransformAndPlayer();
            }
        }

        public RectTransform GetFrameRect() => _frameRect;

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
            _frameRect.anchorMin = new Vector2(0f, 1f);
            _frameRect.anchorMax = new Vector2(0f, 1f);
            _frameRect.pivot = new Vector2(0f, 1f);
            _frameRect.anchoredPosition = DefaultAnchoredPosition;
            _frameRect.sizeDelta = DefaultFrameSize;

            // Top bar (30px): [N-UP / HDG] button + compass arrow + [M] button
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
            mbrt.sizeDelta = new Vector2(82f, 24f);
            mbrt.anchoredPosition = new Vector2(2f, 0f);

            GameObject nIcon = new GameObject("NorthIndicator", typeof(RectTransform), typeof(Image));
            nIcon.transform.SetParent(topBar.transform, false);
            _northBadgeArrow = nIcon.GetComponent<RectTransform>();
            _northBadgeArrow.anchorMin = new Vector2(0.5f, 0.5f);
            _northBadgeArrow.anchorMax = new Vector2(0.5f, 0.5f);
            _northBadgeArrow.sizeDelta = new Vector2(16f, 18f);
            _northBadgeArrow.anchoredPosition = new Vector2(6f, 0f);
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
            omrt.sizeDelta = new Vector2(78f, 24f);
            omrt.anchoredPosition = new Vector2(-2f, 0f);

            // Clipped map viewport (220 x 196)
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

            _footerText = GarageUiKit.NewText(_frameRect, "Footer", string.Empty, 11f, FontStyles.SemiBold, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
            RectTransform frt = _footerText.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(1f, 0f);
            frt.pivot = new Vector2(0.5f, 0f);
            frt.sizeDelta = new Vector2(-12f, 28f);
            frt.anchoredPosition = new Vector2(0f, 4f);

            ApplyProviderTextures();
            _frameRect.gameObject.SetActive(GameplayLive);
        }

        private Transform ResolveHudParent()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null) canvas = FindFirstObjectByType<Canvas>();
            if (canvas == null) return null;

            Transform gameplayRoot = canvas.transform.Find("GameplayRoot");
            return gameplayRoot != null ? gameplayRoot : canvas.transform;
        }

        private void ApplyProviderTextures()
        {
            if (_provider == null) return;
            if (_mapImage != null)
            {
                _mapImage.texture = _provider.MinimapTexture;
                _mapImage.color = _provider.MinimapTexture != null ? Color.white : new Color(0.10f, 0.16f, 0.12f, 1f);
            }

            if (_contourImage != null)
            {
                _contourImage.texture = _provider.ContourTexture;
                _contourImage.gameObject.SetActive(_provider.ContourTexture != null);
                _contourImage.color = new Color(1f, 1f, 1f, 0.65f);
            }

            float spanMeters = _provider.Transform.worldSize >= 4000f ? 1150f : 420f;
            float mapPx = (_provider.Transform.worldSize / spanMeters) * 220f;
            if (_mapContentRect != null)
            {
                _mapContentRect.sizeDelta = new Vector2(mapPx, mapPx);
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
                _footerText.text = $"{biome} · ({p.x:0}, {p.z:0})";
            }
        }

        private void RefreshMarkers()
        {
            if (_provider == null || _markerContainer == null) return;

            _staticMarkers.Clear();
            IReadOnlyList<MapMarkerData> statics = _provider.GetStaticLandmarks();
            for (int i = 0; i < statics.Count; i++) _staticMarkers.Add(statics[i]);
            MapMarkerRegistry.CollectDynamicMarkers(_dynamicMarkers, _provider);

            HashSet<string> activeIds = new HashSet<string>();
            AddOrUpdateRange(_staticMarkers, activeIds);
            AddOrUpdateRange(_dynamicMarkers, activeIds);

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

        private void AddOrUpdateRange(List<MapMarkerData> list, HashSet<string> activeIds)
        {
            for (int i = 0; i < list.Count; i++)
            {
                MapMarkerData m = list[i];
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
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
