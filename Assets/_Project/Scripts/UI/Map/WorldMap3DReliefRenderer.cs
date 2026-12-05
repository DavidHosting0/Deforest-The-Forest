using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.World;

namespace DeforestTheForest.UI.Map
{
    /// <summary>
    /// Renders a stylized 3D low-poly diorama relief of the active world map into a <see cref="RenderTexture"/>:
    ///   - 128x128 flat-shaded split-vertex heightfield (~3.2x vertical exaggeration)
    ///   - Biome / slope / altitude vertex colors (lime-olive sunlit grass, blue-grey rock, white snow caps)
    ///   - Solid diorama edge skirt over a dark slate-navy void
    ///   - Water plane with turquoise shallow shoreline rims + embedded inland rivers &amp; lakes
    ///   - Batched 2-tier low-poly tree cones from <see cref="MapForestTreeCatalog"/> (live-culled when felled)
    ///   - Isolated directional light casting soft shadows during synchronous <see cref="RenderNow"/>
    /// </summary>
    public sealed class WorldMap3DReliefRenderer : MonoBehaviour
    {
        private const int GridCells = 128;
        private const int GridVerts = GridCells + 1;
        private const float VerticalExaggeration = 3.2f;
        private const float DioramaSpanUnits = 100f;
        private const float DefaultTiltDeg = 54f;
        private const float TopDownTiltDeg = 89.2f;
        private const float DefaultYawDeg = -10f;
        private const float DefaultZoom = 1.4f;
        private const float MinZoom = 0.7f;
        private const float MaxZoom = 14f;
        private const float TreeVisualScale = 1.85f;

        private static readonly Vector3 DioramaOrigin = new Vector3(0f, -2500f, 0f);
        private static readonly Color VoidColor = new Color(0.050f, 0.082f, 0.114f, 1f);

        private IMapDataProvider _provider;
        private string _builtProviderId;
        private float _scaleXZ = 100f / 6144f;
        private float _scaleY = (100f / 6144f) * VerticalExaggeration;
        private float _centerWorldX;
        private float _centerWorldZ;

        // Camera orbit / pan / zoom state
        private bool _isTopDown;
        private float _tiltDeg = DefaultTiltDeg;
        private float _saved3DTiltDeg = DefaultTiltDeg;
        private float _yawDeg = DefaultYawDeg;
        private float _saved3DYawDeg = DefaultYawDeg;
        private float _zoom = DefaultZoom;
        private Vector2 _panWorldXZ;

        // Scene objects
        private GameObject _dioramaRoot;
        private Camera _reliefCamera;
        private Light _sunLight;
        private Material _vertexColorMat;
        private RenderTexture _renderTexture;
        private readonly List<Mesh> _ownedMeshes = new List<Mesh>(8);
        private readonly List<GameObject> _ownedObjects = new List<GameObject>(8);
        private GameObject _treeClustersGo;
        private Mesh _treeClustersMesh;
        private bool _showLandmarkMiniatures;
        private int _totalMeshVertices;
        private bool _subscribedForest;

        public RenderTexture TargetTexture => _renderTexture;
        public bool IsTopDown => _isTopDown;
        public float TiltDegrees => _tiltDeg;
        public float YawDegrees => _yawDeg;
        public float Zoom => _zoom;
        public Vector2 PanWorldXZ => _panWorldXZ;
        public int TotalMeshVertices => _totalMeshVertices;
        public bool IsBuilt => _dioramaRoot != null && _builtProviderId != null;

        private void OnDestroy()
        {
            UnsubscribeForest();
            ReleaseMeshes();
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
                _renderTexture = null;
            }

            if (_vertexColorMat != null)
            {
                Destroy(_vertexColorMat);
                _vertexColorMat = null;
            }

            if (_dioramaRoot != null)
            {
                Destroy(_dioramaRoot);
                _dioramaRoot = null;
            }
        }

        public void SetShowLandmarkMiniatures(bool show)
        {
            _showLandmarkMiniatures = show;
            if (!IsBuilt || _provider == null)
            {
                return;
            }

            // Landmark pyramids are optional clutter — rebuild geometry when toggled.
            RebuildDioramaGeometry();
            RenderNow();
        }

        public void EnsureBuilt(IMapDataProvider provider)
        {
            if (provider == null) return;
            EnsureRig();
            EnsureRenderTexture(1920, 1080);

            if (_builtProviderId == provider.ProviderId && _ownedMeshes.Count > 0)
            {
                _provider = provider;
                return;
            }

            _provider = provider;
            _builtProviderId = provider.ProviderId;
            RebuildDioramaGeometry();
            UpdateCameraTransform();
        }

        public void EnsureRenderTexture(int width, int height)
        {
            int w = Mathf.Clamp(width, 256, 2048);
            int h = Mathf.Clamp(height, 256, 2048);
            if (_renderTexture != null && _renderTexture.width == w && _renderTexture.height == h)
            {
                return;
            }

            if (_renderTexture != null)
            {
                if (_reliefCamera != null) _reliefCamera.targetTexture = null;
                _renderTexture.Release();
                Destroy(_renderTexture);
            }

            _renderTexture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)
            {
                name = "WorldMap3DReliefRT",
                antiAliasing = 1,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            _renderTexture.Create();
            if (_reliefCamera != null)
            {
                _reliefCamera.targetTexture = _renderTexture;
            }
        }

        public void SetTopDown(bool topDown)
        {
            if (_isTopDown == topDown) return;
            if (topDown)
            {
                _saved3DTiltDeg = _tiltDeg;
                _saved3DYawDeg = _yawDeg;
                _isTopDown = true;
                _tiltDeg = TopDownTiltDeg;
                _yawDeg = 0f;
            }
            else
            {
                _isTopDown = false;
                _tiltDeg = Mathf.Clamp(_saved3DTiltDeg, 28f, 75f);
                _yawDeg = _saved3DYawDeg;
            }

            UpdateCameraTransform();
        }

        public void ToggleTopDown() => SetTopDown(!_isTopDown);

        public void SetOrbit(float yawDeg, float tiltDeg)
        {
            _yawDeg = Mathf.Repeat(yawDeg + 180f, 360f) - 180f;
            _tiltDeg = Mathf.Clamp(tiltDeg, 26f, TopDownTiltDeg);
            _isTopDown = _tiltDeg >= 85f;
            if (!_isTopDown)
            {
                _saved3DYawDeg = _yawDeg;
                _saved3DTiltDeg = _tiltDeg;
            }

            UpdateCameraTransform();
        }

        public void OrbitByDelta(float deltaYawDeg, float deltaTiltDeg)
        {
            if (_isTopDown && Mathf.Abs(deltaTiltDeg) > 0.05f)
            {
                _isTopDown = false;
            }

            SetOrbit(_yawDeg + deltaYawDeg, _tiltDeg + deltaTiltDeg);
        }

        public void SetZoom(float zoom)
        {
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            UpdateCameraTransform();
        }

        public void CenterOnWorld(float wx, float wz, float? zoomOverride = null)
        {
            if (zoomOverride.HasValue)
            {
                _zoom = Mathf.Clamp(zoomOverride.Value, MinZoom, MaxZoom);
            }

            ClampPanWorld(ref wx, ref wz);
            _panWorldXZ = new Vector2(wx, wz);
            UpdateCameraTransform();
        }

        public void ResetFitView()
        {
            _zoom = 1f;
            _panWorldXZ = new Vector2(_centerWorldX, _centerWorldZ);
            if (_isTopDown)
            {
                _yawDeg = 0f;
                _tiltDeg = TopDownTiltDeg;
            }
            else
            {
                _yawDeg = DefaultYawDeg;
                _tiltDeg = DefaultTiltDeg;
            }

            UpdateCameraTransform();
        }

        public void PanByViewportDelta(Vector2 deltaViewportPx, Vector2 viewportSizePx)
        {
            if (_reliefCamera == null || _provider == null) return;
            float vpH = Mathf.Max(64f, viewportSizePx.y);
            float dist = GetCameraDistance();
            float visibleDioramaSpan = 2f * dist * Mathf.Tan(_reliefCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float metersPerPx = (visibleDioramaSpan / _scaleXZ) / vpH;

            Vector3 camRight = _reliefCamera.transform.right;
            Vector3 camFwd = _reliefCamera.transform.up;
            Vector2 rightXZ = new Vector2(camRight.x, camRight.z).normalized;
            Vector2 fwdXZ = new Vector2(camFwd.x, camFwd.z).normalized;
            if (fwdXZ.sqrMagnitude < 0.01f) fwdXZ = new Vector2(0f, 1f);

            // Dragging right moves map right -> camera target moves left
            Vector2 worldDelta = (-rightXZ * deltaViewportPx.x - fwdXZ * deltaViewportPx.y) * metersPerPx;
            float wx = _panWorldXZ.x + worldDelta.x;
            float wz = _panWorldXZ.y + worldDelta.y;
            ClampPanWorld(ref wx, ref wz);
            _panWorldXZ = new Vector2(wx, wz);
            UpdateCameraTransform();
        }

        public bool WorldToViewportNormalized(Vector3 worldPos, out Vector2 normUv, out bool inFront)
        {
            if (_reliefCamera == null)
            {
                normUv = new Vector2(0.5f, 0.5f);
                inFront = false;
                return false;
            }

            Vector3 dp = WorldToDiorama(worldPos.x, worldPos.y, worldPos.z);
            Vector3 vp = _reliefCamera.WorldToViewportPoint(dp);
            inFront = vp.z > 0.1f;
            normUv = new Vector2(vp.x, vp.y);
            return inFront;
        }

        public bool ViewportNormalizedToWorldXZ(Vector2 normUv, out Vector2 worldXZ)
        {
            worldXZ = Vector2.zero;
            if (_reliefCamera == null) return false;
            Ray ray = _reliefCamera.ViewportPointToRay(new Vector3(normUv.x, normUv.y, 0f));
            Plane ground = new Plane(Vector3.up, DioramaOrigin);
            if (!ground.Raycast(ray, out float enter) || enter <= 0f) return false;
            Vector3 hit = ray.GetPoint(enter) - DioramaOrigin;
            worldXZ = new Vector2(
                _centerWorldX + hit.x / _scaleXZ,
                _centerWorldZ + hit.z / _scaleXZ
            );
            return true;
        }

        public void RenderNow()
        {
            if (_reliefCamera == null || _renderTexture == null || _dioramaRoot == null) return;
            UpdateCameraTransform();

            bool prevFog = RenderSettings.fog;
            AmbientMode prevAmbMode = RenderSettings.ambientMode;
            Color prevAmbLight = RenderSettings.ambientLight;
            float prevShadowDist = QualitySettings.shadowDistance;

            Light[] allLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            bool[] prevLightStates = new bool[allLights.Length];
            for (int i = 0; i < allLights.Length; i++)
            {
                Light l = allLights[i];
                if (l == null) continue;
                prevLightStates[i] = l.enabled;
                if (l != _sunLight) l.enabled = false;
            }

            if (_sunLight != null) _sunLight.enabled = true;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.38f, 0.48f, 0.60f, 1f);
            QualitySettings.shadowDistance = 320f;

            _dioramaRoot.SetActive(true);
            _reliefCamera.Render();

            for (int i = 0; i < allLights.Length; i++)
            {
                if (allLights[i] != null) allLights[i].enabled = prevLightStates[i];
            }

            RenderSettings.fog = prevFog;
            RenderSettings.ambientMode = prevAmbMode;
            RenderSettings.ambientLight = prevAmbLight;
            QualitySettings.shadowDistance = prevShadowDist;
        }

        // ---------------------------------------------------------------- Setup & Rig

        private void EnsureRig()
        {
            if (_dioramaRoot != null) return;

            _dioramaRoot = new GameObject("WorldMap3DReliefRig")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _dioramaRoot.transform.position = DioramaOrigin;

            GameObject camGo = new GameObject("ReliefCamera", typeof(Camera));
            camGo.transform.SetParent(_dioramaRoot.transform, false);
            _reliefCamera = camGo.GetComponent<Camera>();
            _reliefCamera.enabled = false;
            _reliefCamera.clearFlags = CameraClearFlags.SolidColor;
            _reliefCamera.backgroundColor = VoidColor;
            _reliefCamera.fieldOfView = 34f;
            _reliefCamera.nearClipPlane = 1.5f;
            _reliefCamera.farClipPlane = 600f;
            _reliefCamera.allowHDR = false;
            _reliefCamera.allowMSAA = false;

            GameObject lightGo = new GameObject("ReliefSunLight", typeof(Light));
            lightGo.transform.SetParent(_dioramaRoot.transform, false);
            _sunLight = lightGo.GetComponent<Light>();
            _sunLight.type = LightType.Directional;
            _sunLight.color = new Color(1.0f, 0.96f, 0.88f, 1f);
            _sunLight.intensity = 1.15f;
            _sunLight.shadows = LightShadows.Soft;
            _sunLight.shadowStrength = 0.72f;
            _sunLight.shadowBias = 0.08f;
            _sunLight.shadowNormalBias = 0.25f;
            _sunLight.enabled = false;
            // NW directional sunlight pointing SE & down
            lightGo.transform.rotation = Quaternion.LookRotation(new Vector3(0.58f, -0.66f, -0.48f).normalized, Vector3.up);

            Shader shader = Shader.Find("Deforest/MapReliefVertexColor")
                            ?? Shader.Find("Standard")
                            ?? Shader.Find("Sprites/Default");
            _vertexColorMat = new Material(shader)
            {
                name = "WorldMap3DReliefMat",
                color = Color.white,
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private float GetCameraDistance()
        {
            float baseDist = _isTopDown ? 265f : 158f;
            return baseDist / Mathf.Max(0.85f, _zoom);
        }

        private void UpdateCameraTransform()
        {
            if (_reliefCamera == null) return;
            float dist = GetCameraDistance();
            float tiltRad = _tiltDeg * Mathf.Deg2Rad;
            float yawRad = _yawDeg * Mathf.Deg2Rad;

            float panHeight = _provider != null ? _provider.SampleHeight(_panWorldXZ.x, _panWorldXZ.y) * _scaleY : 0f;
            Vector3 target = WorldToDiorama(_panWorldXZ.x, Mathf.Max(0f, panHeight * 0.25f), _panWorldXZ.y);
            float horiz = dist * Mathf.Cos(tiltRad);
            Vector3 offset = new Vector3(
                Mathf.Sin(yawRad) * horiz,
                dist * Mathf.Sin(tiltRad),
                -Mathf.Cos(yawRad) * horiz
            );

            _reliefCamera.transform.position = target + offset;
            Vector3 up = _tiltDeg >= 84f
                ? new Vector3(-Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad)).normalized
                : Vector3.up;
            _reliefCamera.transform.LookAt(target, up);
        }

        private Vector3 WorldToDiorama(float wx, float wy, float wz)
        {
            return DioramaOrigin + new Vector3(
                (wx - _centerWorldX) * _scaleXZ,
                wy * _scaleY,
                (wz - _centerWorldZ) * _scaleXZ
            );
        }

        private void ClampPanWorld(ref float wx, ref float wz)
        {
            if (_provider == null) return;
            MapTransformConfig t = _provider.Transform;
            float half = t.worldSize * 0.45f;
            wx = Mathf.Clamp(wx, _centerWorldX - half, _centerWorldX + half);
            wz = Mathf.Clamp(wz, _centerWorldZ - half, _centerWorldZ + half);
        }

        // ---------------------------------------------------------------- Geometry Builders

        private void ReleaseMeshes()
        {
            for (int i = 0; i < _ownedObjects.Count; i++)
            {
                if (_ownedObjects[i] != null) Destroy(_ownedObjects[i]);
            }

            _ownedObjects.Clear();
            _treeClustersGo = null;

            for (int i = 0; i < _ownedMeshes.Count; i++)
            {
                if (_ownedMeshes[i] != null) Destroy(_ownedMeshes[i]);
            }

            _ownedMeshes.Clear();
            _treeClustersMesh = null;
            _totalMeshVertices = 0;
        }

        private void RebuildDioramaGeometry()
        {
            ReleaseMeshes();
            MapTransformConfig tr = _provider.Transform;
            float worldSize = Mathf.Max(100f, tr.worldSize);
            _scaleXZ = DioramaSpanUnits / worldSize;
            _scaleY = _scaleXZ * VerticalExaggeration;
            _centerWorldX = tr.originX + worldSize * 0.5f;
            _centerWorldZ = tr.originZ + worldSize * 0.5f;
            _panWorldXZ = new Vector2(_centerWorldX, _centerWorldZ);

            bool is6144 = _provider is BakedJsonMapDataProvider;
            WorldMapConfigRoot cfgRoot = WorldMapConfigLoader.Load();
            BakedMap6144Json cfg6144 = cfgRoot.bakedMap6144;

            float[,] heights = SampleHeightGrid(tr, is6144);
            Color[,] colors = ComputeGridColors(tr, heights, is6144, cfg6144);

            BuildFlatShadedTerrainMesh(tr, heights, colors);
            BuildSkirtMesh(tr, heights);
            BuildWaterMesh(tr, heights);
            BuildTreeClusterMeshes(tr, is6144);
            if (_showLandmarkMiniatures)
            {
                BuildLandmarkMarkersMesh(tr);
            }

            SubscribeForest();
        }

        private void SubscribeForest()
        {
            if (_subscribedForest)
            {
                return;
            }

            _subscribedForest = true;
            MapForestTreeCatalog.EnsureLoaded();
            MapForestTreeCatalog.EnsureListening();
            MapForestTreeCatalog.OnChanged += HandleForestChanged;
            MapForestTreeCatalog.SyncFromForestStreamer();
        }

        private void UnsubscribeForest()
        {
            if (!_subscribedForest)
            {
                return;
            }

            _subscribedForest = false;
            MapForestTreeCatalog.OnChanged -= HandleForestChanged;
        }

        private void HandleForestChanged()
        {
            if (!IsBuilt || _provider == null)
            {
                return;
            }

            bool is6144 = _provider is BakedJsonMapDataProvider;
            RebuildTreeClustersOnly(is6144);
            RenderNow();
        }

        private void RebuildTreeClustersOnly(bool is6144)
        {
            if (_treeClustersGo != null)
            {
                _ownedObjects.Remove(_treeClustersGo);
                Destroy(_treeClustersGo);
                _treeClustersGo = null;
            }

            if (_treeClustersMesh != null)
            {
                _ownedMeshes.Remove(_treeClustersMesh);
                _totalMeshVertices -= _treeClustersMesh.vertexCount;
                Destroy(_treeClustersMesh);
                _treeClustersMesh = null;
            }

            BuildTreeClusterMeshes(_provider.Transform, is6144);
        }

        private float[,] SampleHeightGrid(MapTransformConfig tr, bool is6144)
        {
            float[,] grid = new float[GridVerts, GridVerts];
            ushort[] rawSamples = null;
            int rawRes = 0;

            if (is6144)
            {
                TextAsset ta = Resources.Load<TextAsset>("Terrain/WorldHeightmap16")
                               ?? Resources.Load<TextAsset>(WorldMapConfigLoader.ReliefBytesResourcePath);
                if (ta != null && ta.bytes != null && ta.bytes.Length >= 8)
                {
                    int cnt = ta.bytes.Length / 2;
                    int r = Mathf.RoundToInt(Mathf.Sqrt(cnt));
                    if (r * r == cnt)
                    {
                        rawRes = r;
                        rawSamples = new ushort[cnt];
                        Buffer.BlockCopy(ta.bytes, 0, rawSamples, 0, cnt * 2);
                    }
                }
            }

            for (int r = 0; r < GridVerts; r++)
            {
                float v = r / (float)GridCells;
                float wz = tr.originZ + v * tr.worldSize;
                for (int c = 0; c < GridVerts; c++)
                {
                    float u = c / (float)GridCells;
                    float wx = tr.originX + u * tr.worldSize;
                    if (rawSamples != null && rawRes > 1)
                    {
                        int rx = Mathf.Clamp(Mathf.RoundToInt(u * (rawRes - 1)), 0, rawRes - 1);
                        int rz = Mathf.Clamp(Mathf.RoundToInt(v * (rawRes - 1)), 0, rawRes - 1);
                        grid[r, c] = (rawSamples[rz * rawRes + rx] / 65535f) * 320f - 40f;
                    }
                    else
                    {
                        grid[r, c] = _provider.SampleHeight(wx, wz);
                    }
                }
            }

            return grid;
        }

        private Color[,] ComputeGridColors(MapTransformConfig tr, float[,] hGrid, bool is6144, BakedMap6144Json cfg)
        {
            Color[,] cols = new Color[GridVerts, GridVerts];
            float stepM = tr.worldSize / GridCells;
            float waterY = tr.waterY;

            for (int r = 0; r < GridVerts; r++)
            {
                int rm = Mathf.Max(0, r - 1);
                int rp = Mathf.Min(GridVerts - 1, r + 1);
                float wz = tr.originZ + (r / (float)GridCells) * tr.worldSize;

                for (int c = 0; c < GridVerts; c++)
                {
                    int cm = Mathf.Max(0, c - 1);
                    int cp = Mathf.Min(GridVerts - 1, c + 1);
                    float wx = tr.originX + (c / (float)GridCells) * tr.worldSize;
                    float h = hGrid[r, c];

                    if (h <= waterY + 0.35f)
                    {
                        cols[r, c] = new Color(0.20f, 0.45f, 0.56f, 1f);
                        continue;
                    }

                    float dhdx = (hGrid[r, cp] - hGrid[r, cm]) / (2f * stepM);
                    float dhdz = (hGrid[rp, c] - hGrid[rm, c]) / (2f * stepM);
                    float slopeDeg = Mathf.Atan(Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz)) * Mathf.Rad2Deg;

                    Color col;
                    if (is6144)
                    {
                        col = Evaluate6144GroundColor(wx, wz, h, slopeDeg, waterY, cfg);
                    }
                    else
                    {
                        col = Evaluate1400GroundColor(wx, wz, h, slopeDeg);
                    }

                    cols[r, c] = col;
                }
            }

            return cols;
        }

        private static Color Evaluate6144GroundColor(float wx, float wz, float h, float slopeDeg, float waterY, BakedMap6144Json cfg)
        {
            Color grass;
            if (h < 28f)
            {
                float t = Mathf.Clamp01((h - waterY) / 32f);
                grass = Color.Lerp(new Color(0.62f, 0.64f, 0.38f), new Color(0.46f, 0.67f, 0.28f), t);
            }
            else if (h < 96f)
            {
                float t = Mathf.Clamp01((h - 28f) / 68f);
                grass = Color.Lerp(new Color(0.46f, 0.67f, 0.28f), new Color(0.43f, 0.59f, 0.29f), t);
            }
            else
            {
                float t = Mathf.Clamp01((h - 96f) / 35f);
                grass = Color.Lerp(new Color(0.43f, 0.59f, 0.29f), new Color(0.39f, 0.47f, 0.54f), t);
            }

            // Old growth & moor regional tints
            if (wx < -100f && wz < -300f)
            {
                grass = Color.Lerp(grass, new Color(0.29f, 0.50f, 0.29f), 0.36f);
            }
            else if (wx < -200f && wz > 150f)
            {
                grass = Color.Lerp(grass, new Color(0.32f, 0.49f, 0.30f), 0.40f);
            }

            if (cfg != null)
            {
                float cd = Mathf.Sqrt((wx - cfg.clearingCenterX) * (wx - cfg.clearingCenterX) + (wz - cfg.clearingCenterZ) * (wz - cfg.clearingCenterZ));
                if (cd < 75f)
                {
                    float cw = Mathf.Clamp01(1f - (cd - 32f) / 43f);
                    grass = Color.Lerp(grass, new Color(0.78f, 0.66f, 0.45f), cw * 0.68f);
                }

                if (cfg.forestRoadXZ != null && cfg.forestRoadXZ.Length >= 4)
                {
                    float rd = DistanceToPolyline(wx, wz, cfg.forestRoadXZ);
                    if (rd < 16f)
                    {
                        float rw = Mathf.Clamp01(1f - rd / 16f);
                        grass = Color.Lerp(grass, new Color(0.80f, 0.68f, 0.47f), rw * 0.78f);
                    }
                }
            }

            // Blue-grey rock on steep slopes & upper ridges
            float rock = Mathf.Max(Mathf.Clamp01((slopeDeg - 18.5f) / 11f), Mathf.Clamp01((h - 110f) / 22f) * 0.90f);
            float alt = Mathf.Clamp01((h - 110f) / 110f);
            Color rockCol = new Color(0.38f + alt * 0.12f, 0.47f + alt * 0.11f, 0.55f + alt * 0.11f);
            grass = Color.Lerp(grass, rockCol, rock);

            // Bright crisp snow caps
            float snow = Mathf.Clamp01((h - 138f) / 18f) * (1f - Mathf.Clamp01((slopeDeg - 44f) / 12f));
            grass = Color.Lerp(grass, new Color(0.95f, 0.97f, 0.99f), snow);

            // Inland lakes & rivers from world_map_config.json
            if (cfg != null)
            {
                float riverSd = DistanceToRiversAndLakes(wx, wz, cfg, out bool isUpper);
                if (riverSd < 10f)
                {
                    float wa = Mathf.Clamp01(1f - riverSd / 10f);
                    Color wCol = isUpper ? new Color(0.34f, 0.78f, 0.88f) : new Color(0.20f, 0.56f, 0.74f);
                    grass = Color.Lerp(grass, wCol, wa * 0.92f);
                }
            }

            grass.a = 1f;
            return grass;
        }

        private static Color Evaluate1400GroundColor(float wx, float wz, float h, float slopeDeg)
        {
            if (WorldBiomeMap.TrySampleWaterSurface(wx, wz, out float surfY))
            {
                float depth = Mathf.Clamp01((surfY - h) / 4.5f);
                return Color.Lerp(new Color(0.32f, 0.72f, 0.82f), new Color(0.13f, 0.35f, 0.52f), depth);
            }

            BiomeType b = WorldBiomeMap.SamplePrimaryBiome(wx, wz);
            Color c;
            switch (b)
            {
                case BiomeType.StarterClearing: c = new Color(0.76f, 0.65f, 0.44f); break;
                case BiomeType.SoftwoodLowlands: c = new Color(0.46f, 0.67f, 0.28f); break;
                case BiomeType.HillyHardwood: c = Color.Lerp(new Color(0.47f, 0.64f, 0.28f), new Color(0.56f, 0.56f, 0.32f), Mathf.Clamp01((h - 12f) / 16f)); break;
                case BiomeType.SwampMoor: c = new Color(0.32f, 0.49f, 0.30f); break;
                case BiomeType.StonyRocky: c = new Color(0.39f, 0.47f, 0.55f); break;
                case BiomeType.AncientForest: c = new Color(0.28f, 0.50f, 0.30f); break;
                case BiomeType.BurntForest: c = new Color(0.25f, 0.23f, 0.22f); break;
                case BiomeType.ElevatedPlateau: c = new Color(0.42f, 0.55f, 0.36f); break;
                default: c = new Color(0.46f, 0.65f, 0.29f); break;
            }

            if (WorldBiomeMap.ForestRoadDistance(wx, wz) < 5.5f)
            {
                c = Color.Lerp(c, new Color(0.80f, 0.68f, 0.47f), 0.82f);
            }

            float rock = Mathf.Max(Mathf.Clamp01((slopeDeg - 19f) / 12f), Mathf.Clamp01((h - 22f) / 12f) * 0.80f);
            c = Color.Lerp(c, new Color(0.38f, 0.47f, 0.55f), rock);

            float snow = Mathf.Clamp01((h - 30f) / 9f) * (1f - Mathf.Clamp01((slopeDeg - 44f) / 12f));
            c = Color.Lerp(c, new Color(0.95f, 0.97f, 0.99f), snow);
            c.a = 1f;
            return c;
        }

        private void BuildFlatShadedTerrainMesh(MapTransformConfig tr, float[,] heights, Color[,] colors)
        {
            int triCount = GridCells * GridCells * 2;
            int vertCount = triCount * 3;
            Vector3[] verts = new Vector3[vertCount];
            Color[] vCols = new Color[vertCount];
            int[] tris = new int[vertCount];

            int vp = 0;
            for (int r = 0; r < GridCells; r++)
            {
                float wz0 = tr.originZ + (r / (float)GridCells) * tr.worldSize;
                float wz1 = tr.originZ + ((r + 1) / (float)GridCells) * tr.worldSize;
                for (int c = 0; c < GridCells; c++)
                {
                    float wx0 = tr.originX + (c / (float)GridCells) * tr.worldSize;
                    float wx1 = tr.originX + ((c + 1) / (float)GridCells) * tr.worldSize;

                    Vector3 p00 = new Vector3((wx0 - _centerWorldX) * _scaleXZ, heights[r, c] * _scaleY, (wz0 - _centerWorldZ) * _scaleXZ);
                    Vector3 p10 = new Vector3((wx1 - _centerWorldX) * _scaleXZ, heights[r, c + 1] * _scaleY, (wz0 - _centerWorldZ) * _scaleXZ);
                    Vector3 p01 = new Vector3((wx0 - _centerWorldX) * _scaleXZ, heights[r + 1, c] * _scaleY, (wz1 - _centerWorldZ) * _scaleXZ);
                    Vector3 p11 = new Vector3((wx1 - _centerWorldX) * _scaleXZ, heights[r + 1, c + 1] * _scaleY, (wz1 - _centerWorldZ) * _scaleXZ);

                    Color c00 = colors[r, c];
                    Color c10 = colors[r, c + 1];
                    Color c01 = colors[r + 1, c];
                    Color c11 = colors[r + 1, c + 1];

                    if (((r + c) & 1) == 0)
                    {
                        EmitTri(verts, vCols, tris, ref vp, p00, p01, p11, c00, c01, c11);
                        EmitTri(verts, vCols, tris, ref vp, p00, p11, p10, c00, c11, c10);
                    }
                    else
                    {
                        EmitTri(verts, vCols, tris, ref vp, p00, p01, p10, c00, c01, c10);
                        EmitTri(verts, vCols, tris, ref vp, p10, p01, p11, c10, c01, c11);
                    }
                }
            }

            Mesh mesh = new Mesh
            {
                name = "DioramaTerrainMesh",
                indexFormat = IndexFormat.UInt32
            };
            mesh.vertices = verts;
            mesh.colors = vCols;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AttachMesh("Terrain", mesh, ShadowCastingMode.On, true);
        }

        private void BuildSkirtMesh(MapTransformConfig tr, float[,] heights)
        {
            float baseY = -125f * _scaleY;
            float waterY = tr.waterY * _scaleY;
            int quadCount = GridCells * 4;
            Vector3[] verts = new Vector3[quadCount * 6];
            Color[] cols = new Color[quadCount * 6];
            int[] tris = new int[quadCount * 6];

            Color topCol = new Color(0.14f, 0.19f, 0.24f, 1f);
            Color botCol = new Color(0.06f, 0.09f, 0.13f, 1f);
            int vp = 0;

            void AddWall(Vector3 a, Vector3 b)
            {
                float ya = Mathf.Max(a.y, waterY);
                float yb = Mathf.Max(b.y, waterY);
                Vector3 ta = new Vector3(a.x, ya, a.z);
                Vector3 tb = new Vector3(b.x, yb, b.z);
                Vector3 ba = new Vector3(a.x, baseY, a.z);
                Vector3 bb = new Vector3(b.x, baseY, b.z);
                EmitTri(verts, cols, tris, ref vp, ta, tb, bb, topCol, topCol, botCol);
                EmitTri(verts, cols, tris, ref vp, ta, bb, ba, topCol, botCol, botCol);
            }

            for (int c = 0; c < GridCells; c++)
            {
                float wx0 = (tr.originX + (c / (float)GridCells) * tr.worldSize - _centerWorldX) * _scaleXZ;
                float wx1 = (tr.originX + ((c + 1) / (float)GridCells) * tr.worldSize - _centerWorldX) * _scaleXZ;
                float wzS = (tr.originZ - _centerWorldZ) * _scaleXZ;
                float wzN = (tr.originZ + tr.worldSize - _centerWorldZ) * _scaleXZ;

                AddWall(new Vector3(wx0, heights[0, c] * _scaleY, wzS), new Vector3(wx1, heights[0, c + 1] * _scaleY, wzS));
                AddWall(new Vector3(wx1, heights[GridCells, c + 1] * _scaleY, wzN), new Vector3(wx0, heights[GridCells, c] * _scaleY, wzN));
            }

            for (int r = 0; r < GridCells; r++)
            {
                float wz0 = (tr.originZ + (r / (float)GridCells) * tr.worldSize - _centerWorldZ) * _scaleXZ;
                float wz1 = (tr.originZ + ((r + 1) / (float)GridCells) * tr.worldSize - _centerWorldZ) * _scaleXZ;
                float wxW = (tr.originX - _centerWorldX) * _scaleXZ;
                float wxE = (tr.originX + tr.worldSize - _centerWorldX) * _scaleXZ;

                AddWall(new Vector3(wxW, heights[r + 1, 0] * _scaleY, wz1), new Vector3(wxW, heights[r, 0] * _scaleY, wz0));
                AddWall(new Vector3(wxE, heights[r, GridCells] * _scaleY, wz0), new Vector3(wxE, heights[r + 1, GridCells] * _scaleY, wz1));
            }

            Mesh mesh = new Mesh { name = "DioramaSkirtMesh" };
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AttachMesh("Skirt", mesh, ShadowCastingMode.Off, false);
        }

        private void BuildWaterMesh(MapTransformConfig tr, float[,] heights)
        {
            float waterY = tr.waterY;
            float wy3d = waterY * _scaleY;
            Vector3[] verts = new Vector3[GridVerts * GridVerts];
            Color[] cols = new Color[GridVerts * GridVerts];
            Color shallow = new Color(0.36f, 0.74f, 0.84f, 1f);
            Color deep = new Color(0.14f, 0.36f, 0.54f, 1f);

            for (int r = 0; r < GridVerts; r++)
            {
                float wz = (tr.originZ + (r / (float)GridCells) * tr.worldSize - _centerWorldZ) * _scaleXZ;
                for (int c = 0; c < GridVerts; c++)
                {
                    float wx = (tr.originX + (c / (float)GridCells) * tr.worldSize - _centerWorldX) * _scaleXZ;
                    float h = heights[r, c];
                    float depth = Mathf.Clamp01((waterY - h) / 10f);
                    float y = h > waterY + 0.15f ? wy3d - 0.18f : wy3d;
                    int idx = r * GridVerts + c;
                    verts[idx] = new Vector3(wx, y, wz);
                    cols[idx] = Color.Lerp(shallow, deep, depth);
                }
            }

            int[] tris = new int[GridCells * GridCells * 6];
            int tp = 0;
            for (int r = 0; r < GridCells; r++)
            {
                for (int c = 0; c < GridCells; c++)
                {
                    int i00 = r * GridVerts + c;
                    int i10 = i00 + 1;
                    int i01 = (r + 1) * GridVerts + c;
                    int i11 = i01 + 1;
                    tris[tp++] = i00; tris[tp++] = i01; tris[tp++] = i11;
                    tris[tp++] = i00; tris[tp++] = i11; tris[tp++] = i10;
                }
            }

            Mesh mesh = new Mesh { name = "DioramaWaterMesh" };
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AttachMesh("Water", mesh, ShadowCastingMode.Off, true);
        }

        private void BuildTreeClusterMeshes(MapTransformConfig tr, bool is6144)
        {
            MapForestTreeCatalog.EnsureLoaded();
            IReadOnlyList<MapForestTreeCatalog.TreeStand> stands = MapForestTreeCatalog.StandsReadonly;

            List<Vector4> treePosScale = new List<Vector4>(stands.Count);
            List<Color> treeColors = new List<Color>(stands.Count);

            Color[] speciesCols =
            {
                new Color(0.10f, 0.28f, 0.14f),
                new Color(0.18f, 0.17f, 0.18f),
                new Color(0.09f, 0.27f, 0.13f),
                new Color(0.13f, 0.33f, 0.14f),
                new Color(0.15f, 0.35f, 0.16f),
                new Color(0.12f, 0.29f, 0.18f),
                new Color(0.54f, 0.44f, 0.15f),
                new Color(0.07f, 0.23f, 0.17f),
                new Color(0.09f, 0.27f, 0.19f)
            };

            float waterCut = tr.waterY + (is6144 ? 0.6f : 0.8f);
            float highCut = is6144 ? 138f : 29f;
            for (int i = 0; i < stands.Count; i++)
            {
                MapForestTreeCatalog.TreeStand s = stands[i];
                if (s.Culled)
                {
                    continue;
                }

                if (s.Wy <= waterCut || s.Wy >= highCut)
                {
                    continue;
                }

                float sc = s.Scale * _scaleXZ * TreeVisualScale;
                float jit = 0.90f + ((i * 73) % 19) / 19f * 0.22f;
                Color c = speciesCols[Mathf.Min(8, s.Species)] * jit;
                c.a = 1f;
                treePosScale.Add(new Vector4(
                    (s.Wx - _centerWorldX) * _scaleXZ,
                    (s.Wy - 0.6f) * _scaleY,
                    (s.Wz - _centerWorldZ) * _scaleXZ,
                    sc
                ));
                treeColors.Add(c);
            }

            if (treePosScale.Count == 0) return;

            // Build 2-tier 5-sided low-poly pine cone per cluster -> 30 verts per tree
            const int sides = 5;
            const int vertsPerTree = sides * 2 * 3;
            int totalVerts = treePosScale.Count * vertsPerTree;
            Vector3[] verts = new Vector3[totalVerts];
            Color[] cols = new Color[totalVerts];
            int[] tris = new int[totalVerts];

            float[] cosT = new float[sides + 1];
            float[] sinT = new float[sides + 1];
            for (int s = 0; s <= sides; s++)
            {
                float a = (s / (float)sides) * Mathf.PI * 2f;
                cosT[s] = Mathf.Cos(a);
                sinT[s] = Mathf.Sin(a);
            }

            int vp = 0;
            for (int i = 0; i < treePosScale.Count; i++)
            {
                Vector4 ps = treePosScale[i];
                Vector3 center = new Vector3(ps.x, ps.y, ps.z);
                float r = ps.w;
                float h = ps.w * 1.45f;
                Color baseC = treeColors[i];
                Color tipC = baseC * 1.12f;
                tipC.a = 1f;

                // Lower cone
                for (int s = 0; s < sides; s++)
                {
                    Vector3 apex = center + new Vector3(0f, h * 0.85f, 0f);
                    Vector3 v0 = center + new Vector3(cosT[s] * r * 0.88f, 0f, sinT[s] * r * 0.88f);
                    Vector3 v1 = center + new Vector3(cosT[s + 1] * r * 0.88f, 0f, sinT[s + 1] * r * 0.88f);
                    EmitTri(verts, cols, tris, ref vp, apex, v1, v0, tipC, baseC, baseC);
                }

                // Upper cone
                for (int s = 0; s < sides; s++)
                {
                    Vector3 apex = center + new Vector3(0f, h * 1.42f, 0f);
                    Vector3 v0 = center + new Vector3(cosT[s] * r * 0.64f, h * 0.45f, sinT[s] * r * 0.64f);
                    Vector3 v1 = center + new Vector3(cosT[s + 1] * r * 0.64f, h * 0.45f, sinT[s + 1] * r * 0.64f);
                    EmitTri(verts, cols, tris, ref vp, apex, v1, v0, tipC, baseC, baseC);
                }
            }

            Mesh mesh = new Mesh
            {
                name = "DioramaTreeClustersMesh",
                indexFormat = IndexFormat.UInt32
            };
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _treeClustersMesh = mesh;
            _treeClustersGo = AttachMesh("TreeClusters", mesh, ShadowCastingMode.On, true);
        }

        private void BuildLandmarkMarkersMesh(MapTransformConfig tr)
        {
            IReadOnlyList<MapMarkerData> lms = _provider.GetStaticLandmarks();
            if (lms == null || lms.Count == 0) return;

            List<Vector3> verts = new List<Vector3>(lms.Count * 12);
            List<Color> cols = new List<Color>(lms.Count * 12);
            List<int> tris = new List<int>(lms.Count * 12);

            for (int i = 0; i < lms.Count; i++)
            {
                MapMarkerData m = lms[i];
                if (m == null || m.Kind == MapMarkerKind.Peak) continue;

                float wy = m.WorldPosition.y > 0.1f ? m.WorldPosition.y : _provider.SampleHeight(m.WorldPosition.x, m.WorldPosition.z);
                Vector3 basePos = new Vector3(
                    (m.WorldPosition.x - _centerWorldX) * _scaleXZ,
                    wy * _scaleY,
                    (m.WorldPosition.z - _centerWorldZ) * _scaleXZ
                );
                float r = 0.55f;
                float h = 1.65f;
                Color c = MapIconFactory.ColorFor(m);
                Vector3 apex = basePos + new Vector3(0f, h, 0f);
                Vector3 p0 = basePos + new Vector3(-r, 0f, -r);
                Vector3 p1 = basePos + new Vector3(r, 0f, -r);
                Vector3 p2 = basePos + new Vector3(r, 0f, r);
                Vector3 p3 = basePos + new Vector3(-r, 0f, r);

                AddTriList(verts, cols, tris, apex, p1, p0, c);
                AddTriList(verts, cols, tris, apex, p2, p1, c);
                AddTriList(verts, cols, tris, apex, p3, p2, c);
                AddTriList(verts, cols, tris, apex, p0, p3, c);
            }

            if (verts.Count == 0) return;
            Mesh mesh = new Mesh { name = "DioramaLandmarkMiniaturesMesh" };
            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AttachMesh("LandmarkMiniatures", mesh, ShadowCastingMode.On, true);
        }

        private GameObject AttachMesh(string childName, Mesh mesh, ShadowCastingMode castShadows, bool receiveShadows)
        {
            GameObject go = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_dioramaRoot.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _vertexColorMat;
            mr.shadowCastingMode = castShadows;
            mr.receiveShadows = receiveShadows;
            _ownedMeshes.Add(mesh);
            _ownedObjects.Add(go);
            _totalMeshVertices += mesh.vertexCount;
            return go;
        }

        private static void EmitTri(
            Vector3[] verts, Color[] cols, int[] tris, ref int vp,
            Vector3 a, Vector3 b, Vector3 c,
            Color ca, Color cb, Color cc)
        {
            verts[vp] = a; cols[vp] = ca; tris[vp] = vp; vp++;
            verts[vp] = b; cols[vp] = cb; tris[vp] = vp; vp++;
            verts[vp] = c; cols[vp] = cc; tris[vp] = vp; vp++;
        }

        private static void AddTriList(
            List<Vector3> verts, List<Color> cols, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            cols.Add(col); cols.Add(col); cols.Add(col);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static float DistanceToPolyline(float wx, float wz, float[] flatXZ)
        {
            float best2 = float.MaxValue;
            int n = flatXZ.Length / 2;
            for (int i = 0; i < n - 1; i++)
            {
                float d2 = DistSegSq(wx, wz, flatXZ[i * 2], flatXZ[i * 2 + 1], flatXZ[(i + 1) * 2], flatXZ[(i + 1) * 2 + 1]);
                if (d2 < best2) best2 = d2;
            }

            return Mathf.Sqrt(best2);
        }

        private static float DistanceToRiversAndLakes(float wx, float wz, BakedMap6144Json cfg, out bool isUpper)
        {
            float best = float.MaxValue;
            isUpper = false;
            if (cfg.rivers != null)
            {
                for (int ri = 0; ri < cfg.rivers.Length; ri++)
                {
                    BakedRiverJson rv = cfg.rivers[ri];
                    if (rv == null || rv.ptsXZ == null || rv.ptsXZ.Length < 4) continue;
                    int n = rv.ptsXZ.Length / 2;
                    for (int i = 0; i < n - 1; i++)
                    {
                        float t = i / (float)Mathf.Max(1, n - 2);
                        float w = Mathf.Lerp(rv.w0, rv.w1, t) * 1.15f;
                        float d = Mathf.Sqrt(DistSegSq(wx, wz, rv.ptsXZ[i * 2], rv.ptsXZ[i * 2 + 1], rv.ptsXZ[(i + 1) * 2], rv.ptsXZ[(i + 1) * 2 + 1])) - w * 0.5f;
                        if (d < best)
                        {
                            best = d;
                            isUpper = rv.kind == "upper";
                        }
                    }
                }
            }

            if (cfg.lakes != null)
            {
                for (int li = 0; li < cfg.lakes.Length; li++)
                {
                    BakedLakeJson lk = cfg.lakes[li];
                    if (lk == null) continue;
                    float dx = wx - lk.cx;
                    float dz = wz - lk.cz;
                    float a = lk.angleDeg * Mathf.Deg2Rad;
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    float lx = dx * ca - dz * sa;
                    float lz = dx * sa + dz * ca;
                    float rn = Mathf.Sqrt((lx / Mathf.Max(1f, lk.rx)) * (lx / Mathf.Max(1f, lk.rx)) + (lz / Mathf.Max(1f, lk.rz)) * (lz / Mathf.Max(1f, lk.rz)));
                    float d = (rn - 1f) * Mathf.Sqrt(Mathf.Max(1f, lk.rx * lk.rz));
                    if (d < best) best = d;
                }
            }

            return best;
        }

        private static float DistSegSq(float px, float pz, float ax, float az, float bx, float bz)
        {
            float vx = bx - ax;
            float vz = bz - az;
            float len2 = vx * vx + vz * vz;
            if (len2 < 1e-6f) return (px - ax) * (px - ax) + (pz - az) * (pz - az);
            float t = Mathf.Clamp01(((px - ax) * vx + (pz - az) * vz) / len2);
            float dx = px - (ax + t * vx);
            float dz = pz - (az + t * vz);
            return dx * dx + dz * dz;
        }
    }
}
