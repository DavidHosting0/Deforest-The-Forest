using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Spatial-zone distance renderer for the 47k+ forest trees and undergrowth cells.
    /// Partitions TerrainData.treeInstances into zone cells, culls by planar (XZ) distance + camera frustum
    /// (altitude-stable for heli flight — never uses 3D camera distance for unload/LOD),
    /// renders surviving trees via GPU-instanced Graphics.RenderMeshInstanced across 4 aggressive LODs
    /// (with LOD3 simplified trunk + canopy blob far impostors and shadows only on near LOD0),
    /// and coordinates with ForestZoneStreamer without ever rebuilding TerrainData.treeInstances at runtime.
    /// </summary>
    [ExecuteAlways]
    public class ForestRenderOptimizer : MonoBehaviour
    {
        private const int MaxBatchSize = 1023;
        private const int MaxLods = 4;

        private struct TreeDrawItem
        {
            public Vector3 WorldPos;
            public float WorldHeight;
            public int PrototypeIndex;
            public int OriginalIndex;
            public Matrix4x4 RootMatrix;
            public Matrix4x4 Lod123Matrix;
        }

        private struct ZoneCell
        {
            public int Start;
            public int Count;
            public Bounds Bounds;
            public float MinX;
            public float MaxX;
            public float MinZ;
            public float MaxZ;
        }

        private sealed class PrototypeLodMesh
        {
            public Mesh Mesh;
            public Material Material;
            public Material[] Materials;
            public Matrix4x4 LocalMatrix;
            public ShadowCastingMode ShadowMode;
            public int Triangles;
            public bool Valid;
        }

        private sealed class PrototypeData
        {
            public readonly PrototypeLodMesh[] Lods = new PrototypeLodMesh[MaxLods];
            public float BaseHeightMeters = 9f;
            public bool SameLod123Local;
        }

        private struct UndergrowthCell
        {
            public GameObject Root;
            public Vector3 Center;
        }

        public static ForestRenderOptimizer Instance { get; private set; }

        [SerializeField] private ForestRenderSettings settings;
        [SerializeField] private Terrain terrain;
        [SerializeField] private Transform undergrowthRoot;
        [SerializeField] private Transform player;

        private ForestRenderSettings _fallbackSettings;
        private PrototypeData[] _prototypes;
        private TreeDrawItem[] _sortedItems;
        private ZoneCell[] _cells;
        private bool[] _hiddenInstances;
        private Matrix4x4[][] _batchBuffers;
        private int[] _batchCounts;
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly float[] _layerCulls = new float[32];

        private UndergrowthCell[] _undergrowthCells;
        private float _undergrowthTimer;

        private Vector3 _terrainOrigin;
        private Vector3 _terrainSize;
        private float _cellSize;
        private int _gridCols;
        private int _gridRows;
        private int _cachedTreeCount = -1;
        private int _cachedProtoCount = -1;
        private bool _gridReady;

        // Per-camera telemetry for perf reporting & verification.
        public int LastVisibleTrees { get; private set; }
        public int LastLod0Count { get; private set; }
        public int LastLod1Count { get; private set; }
        public int LastLod2Count { get; private set; }
        public int LastLod3Count { get; private set; }
        public int LastInstancedDrawCalls { get; private set; }
        public long LastSubmittedTriangles { get; private set; }
        public int TotalTreeCount => _cachedTreeCount > 0 ? _cachedTreeCount : 0;

        public ForestRenderSettings Settings
        {
            get
            {
                if (settings == null)
                {
                    if (_fallbackSettings == null)
                    {
                        _fallbackSettings = ForestRenderSettings.CreateRuntimeFallback();
                    }

                    return _fallbackSettings;
                }

                return settings;
            }
        }

        public void Configure(ForestRenderSettings renderSettings, Terrain targetTerrain, Transform undergrowth, Transform playerTransform)
        {
            settings = renderSettings;
            terrain = targetTerrain;
            undergrowthRoot = undergrowth;
            player = playerTransform;
            _gridReady = false;
            ApplyGlobalSettings();
        }

        private void OnEnable()
        {
            if (Instance == null || Instance == this)
            {
                Instance = this;
            }

            if (terrain == null)
            {
                terrain = FindAnyObjectByType<Terrain>();
            }

            if (undergrowthRoot == null)
            {
                GameObject ug = GameObject.Find("Undergrowth");
                if (ug != null)
                {
                    undergrowthRoot = ug.transform;
                }
            }

            ApplyGlobalSettings();
            if (Application.isPlaying)
            {
                CacheUndergrowthCells();
            }

            Camera.onPreCull -= HandleCameraPreCull;
            Camera.onPreCull += HandleCameraPreCull;
        }

        private void OnDisable()
        {
            Camera.onPreCull -= HandleCameraPreCull;
            if (Instance == this)
            {
                Instance = null;
            }

            if (terrain != null && !Application.isPlaying && Settings.useZoneInstancedTreeRenderer)
            {
                // Keep TerrainData intact; leaving treeDistance=0 in scene is fine when optimizer is active.
            }
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= HandleCameraPreCull;
            if (_fallbackSettings != null)
            {
                DestroyImmediate(_fallbackSettings);
                _fallbackSettings = null;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            _undergrowthTimer -= Time.deltaTime;
            if (_undergrowthTimer > 0f)
            {
                return;
            }

            _undergrowthTimer = 0.2f;
            UpdateUndergrowthCells();
        }

        public void ApplyGlobalSettings()
        {
            ForestRenderSettings s = Settings;
            QualitySettings.lodBias = s.lodBias;
            QualitySettings.shadowDistance = Mathf.Max(40f, s.shadowDistance);
            QualitySettings.shadowCascades = Mathf.Clamp(s.shadowCascades, 1, 4);
            QualitySettings.enableLODCrossFade = s.lodCrossFadeOnPrefabs;

            RenderSettings.fog = true;
            RenderSettings.fogMode = s.fogMode;
            RenderSettings.fogStartDistance = s.fogStartDistance;
            RenderSettings.fogEndDistance = s.fogEndDistance;
            RenderSettings.fogDensity = s.fogDensity;
            RenderSettings.fogColor = s.fogColor;

            if (terrain != null)
            {
                terrain.detailObjectDistance = s.terrainDetailDistance;
                terrain.detailObjectDensity = s.terrainDetailDensity;
                if (s.useZoneInstancedTreeRenderer)
                {
                    terrain.treeDistance = 0f;
                }
            }

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                ApplyCameraSettings(mainCam);
            }
        }

        public void ApplyCameraSettings(Camera cam)
        {
            if (cam == null || cam.orthographic || cam.farClipPlane < 200f)
            {
                return;
            }

            ForestRenderSettings s = Settings;
            cam.farClipPlane = s.cameraFarClipPlane;
            Array.Clear(_layerCulls, 0, _layerCulls.Length);
            _layerCulls[9] = s.treeLayerCullDistance;
            _layerCulls[10] = s.logLayerCullDistance;
            _layerCulls[11] = s.interactableLayerCullDistance;
            cam.layerCullDistances = _layerCulls;
            cam.layerCullSpherical = true;
        }

        public void SetTreeHidden(int originalIndex, bool hidden)
        {
            if (!_gridReady)
            {
                EnsureGrid();
            }

            if (_hiddenInstances != null && originalIndex >= 0 && originalIndex < _hiddenInstances.Length)
            {
                _hiddenInstances[originalIndex] = hidden;
            }
        }

        public void ResetAllHidden()
        {
            if (_hiddenInstances != null)
            {
                Array.Clear(_hiddenInstances, 0, _hiddenInstances.Length);
            }
        }

        public void MarkGridDirty()
        {
            _gridReady = false;
        }

        private void HandleCameraPreCull(Camera cam)
        {
            if (cam == null || !cam.enabled || cam.orthographic)
            {
                return;
            }

            if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection)
            {
                return;
            }

            if (cam.cullingMask == 0)
            {
                return;
            }

            ForestRenderSettings s = Settings;
            if (!s.useZoneInstancedTreeRenderer || terrain == null || terrain.terrainData == null)
            {
                return;
            }

            // Suppress Terrain's built-in O(47k) tree loop while leaving TerrainData.treeInstances intact.
            if (terrain.treeDistance > 0.001f)
            {
                terrain.treeDistance = 0f;
            }

            ApplyCameraSettings(cam);

            if (!terrain.drawTreesAndFoliage)
            {
                LastVisibleTrees = 0;
                LastLod0Count = 0;
                LastLod1Count = 0;
                LastLod2Count = 0;
                LastLod3Count = 0;
                LastInstancedDrawCalls = 0;
                LastSubmittedTriangles = 0;
                return;
            }

            EnsureGrid();
            if (!_gridReady || _cells == null || _prototypes == null || _prototypes.Length == 0)
            {
                return;
            }

            RenderVisibleZones(cam, s);
        }

        private void EnsureGrid()
        {
            if (terrain == null || terrain.terrainData == null)
            {
                return;
            }

            TerrainData data = terrain.terrainData;
            int count = data.treeInstanceCount;
            int protoCount = data.treePrototypes.Length;
            float desiredCellSize = Mathf.Max(16f, Settings.treeZoneCellSize);

            if (_gridReady && _cachedTreeCount == count && _cachedProtoCount == protoCount && Mathf.Approximately(_cellSize, desiredCellSize))
            {
                return;
            }

            RebuildGrid(data, desiredCellSize);
        }

        private void RebuildGrid(TerrainData data, float cellSize)
        {
            _cellSize = cellSize;
            _terrainOrigin = terrain.transform.position;
            _terrainSize = data.size;

            TreePrototype[] protos = data.treePrototypes;
            _cachedProtoCount = protos.Length;
            _prototypes = new PrototypeData[_cachedProtoCount];

            for (int p = 0; p < _cachedProtoCount; p++)
            {
                _prototypes[p] = BuildPrototypeData(protos[p].prefab);
            }

            int totalBuckets = _cachedProtoCount * MaxLods;
            if (_batchBuffers == null || _batchBuffers.Length != totalBuckets)
            {
                _batchBuffers = new Matrix4x4[totalBuckets][];
                _batchCounts = new int[totalBuckets];
                for (int b = 0; b < totalBuckets; b++)
                {
                    _batchBuffers[b] = new Matrix4x4[MaxBatchSize];
                }
            }

            TreeInstance[] instances = data.treeInstances;
            _cachedTreeCount = instances.Length;
            bool[] prevHidden = _hiddenInstances;
            _hiddenInstances = new bool[_cachedTreeCount];
            if (prevHidden != null && prevHidden.Length == _cachedTreeCount)
            {
                Array.Copy(prevHidden, _hiddenInstances, _cachedTreeCount);
            }

            _gridCols = Mathf.Max(1, Mathf.CeilToInt(_terrainSize.x / _cellSize));
            _gridRows = Mathf.Max(1, Mathf.CeilToInt(_terrainSize.z / _cellSize));
            int cellTotal = _gridCols * _gridRows;

            int[] cellCounts = new int[cellTotal];
            int[] itemCell = new int[_cachedTreeCount];
            for (int i = 0; i < _cachedTreeCount; i++)
            {
                int cx = Mathf.Clamp(Mathf.FloorToInt(instances[i].position.x * _terrainSize.x / _cellSize), 0, _gridCols - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt(instances[i].position.z * _terrainSize.z / _cellSize), 0, _gridRows - 1);
                int c = cz * _gridCols + cx;
                itemCell[i] = c;
                cellCounts[c]++;
            }

            _cells = new ZoneCell[cellTotal];
            int cursor = 0;
            for (int cz = 0; cz < _gridRows; cz++)
            {
                for (int cx = 0; cx < _gridCols; cx++)
                {
                    int c = cz * _gridCols + cx;
                    float minX = _terrainOrigin.x + cx * _cellSize;
                    float minZ = _terrainOrigin.z + cz * _cellSize;
                    _cells[c] = new ZoneCell
                    {
                        Start = cursor,
                        Count = cellCounts[c],
                        MinX = minX,
                        MaxX = minX + _cellSize,
                        MinZ = minZ,
                        MaxZ = minZ + _cellSize,
                        Bounds = new Bounds(new Vector3(minX + _cellSize * 0.5f, _terrainOrigin.y + _terrainSize.y * 0.5f, minZ + _cellSize * 0.5f),
                            new Vector3(_cellSize + 12f, _terrainSize.y + 40f, _cellSize + 12f))
                    };
                    cursor += cellCounts[c];
                }
            }

            int[] writeOffsets = new int[cellTotal];
            for (int c = 0; c < cellTotal; c++)
            {
                writeOffsets[c] = _cells[c].Start;
            }

            _sortedItems = new TreeDrawItem[_cachedTreeCount];
            float[] cellMinY = new float[cellTotal];
            float[] cellMaxY = new float[cellTotal];
            for (int c = 0; c < cellTotal; c++)
            {
                cellMinY[c] = float.MaxValue;
                cellMaxY[c] = float.MinValue;
            }

            for (int i = 0; i < _cachedTreeCount; i++)
            {
                TreeInstance inst = instances[i];
                int c = itemCell[i];
                int dst = writeOffsets[c]++;
                int protoIdx = Mathf.Clamp(inst.prototypeIndex, 0, Mathf.Max(0, _cachedProtoCount - 1));
                float baseH = _cachedProtoCount > 0 ? _prototypes[protoIdx].BaseHeightMeters : 9f;
                float worldH = baseH * Mathf.Max(0.1f, inst.heightScale);

                Vector3 worldPos = _terrainOrigin + new Vector3(
                    inst.position.x * _terrainSize.x,
                    inst.position.y * _terrainSize.y,
                    inst.position.z * _terrainSize.z);

                Quaternion rot = Quaternion.Euler(0f, inst.rotation * Mathf.Rad2Deg, 0f);
                Vector3 scale = new Vector3(inst.widthScale, inst.heightScale, inst.widthScale);
                Matrix4x4 rootMat = Matrix4x4.TRS(worldPos, rot, scale);
                Matrix4x4 lod123Mat = _cachedProtoCount > 0 && _prototypes[protoIdx].Lods[1].Valid
                    ? rootMat * _prototypes[protoIdx].Lods[1].LocalMatrix
                    : rootMat;

                _sortedItems[dst] = new TreeDrawItem
                {
                    WorldPos = worldPos,
                    WorldHeight = worldH,
                    PrototypeIndex = protoIdx,
                    OriginalIndex = i,
                    RootMatrix = rootMat,
                    Lod123Matrix = lod123Mat
                };

                if (worldPos.y < cellMinY[c]) cellMinY[c] = worldPos.y;
                if (worldPos.y + worldH > cellMaxY[c]) cellMaxY[c] = worldPos.y + worldH;
            }

            // Tighten vertical AABBs per cell so elevated overview frustum culling rejects off-screen hills accurately.
            for (int c = 0; c < cellTotal; c++)
            {
                if (_cells[c].Count == 0)
                {
                    continue;
                }

                float minY = cellMinY[c] - 1f;
                float maxY = cellMaxY[c] + 2f;
                Vector3 center = _cells[c].Bounds.center;
                center.y = (minY + maxY) * 0.5f;
                Vector3 size = new Vector3(_cellSize + 14f, Mathf.Max(4f, maxY - minY), _cellSize + 14f);
                _cells[c].Bounds = new Bounds(center, size);
            }

            _gridReady = true;
        }

        private PrototypeData BuildPrototypeData(GameObject prefab)
        {
            PrototypeData data = new PrototypeData();
            if (prefab == null)
            {
                return data;
            }

            TreeVariantInfo info = prefab.GetComponent<TreeVariantInfo>();
            if (info != null && info.HeightMeters > 0.1f)
            {
                data.BaseHeightMeters = info.HeightMeters;
            }

            LODGroup lg = prefab.GetComponent<LODGroup>();
            if (lg != null)
            {
                LOD[] lods = lg.GetLODs();
                for (int l = 0; l < MaxLods; l++)
                {
                    int srcIdx = Mathf.Min(l, lods.Length - 1);
                    if (srcIdx < 0 || lods[srcIdx].renderers == null || lods[srcIdx].renderers.Length == 0)
                    {
                        data.Lods[l] = new PrototypeLodMesh { Valid = false };
                        continue;
                    }

                    Renderer r = lods[srcIdx].renderers[0];
                    MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
                    Material[] mats = r != null ? r.sharedMaterials : null;
                    Mesh mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null || mats == null || mats.Length == 0 || mats[0] == null)
                    {
                        data.Lods[l] = new PrototypeLodMesh { Valid = false };
                        continue;
                    }

                    EnsureMaterialsGpuInstancing(mats);
                    data.Lods[l] = new PrototypeLodMesh
                    {
                        Mesh = mesh,
                        Material = mats[0],
                        Materials = mats,
                        LocalMatrix = prefab.transform.worldToLocalMatrix * r.transform.localToWorldMatrix,
                        ShadowMode = l == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off,
                        Triangles = mesh.triangles.Length / 3,
                        Valid = true
                    };
                }
            }
            else
            {
                MeshFilter mf = prefab.GetComponentInChildren<MeshFilter>();
                MeshRenderer mr = prefab.GetComponentInChildren<MeshRenderer>();
                if (mf != null && mf.sharedMesh != null && mr != null && mr.sharedMaterials != null && mr.sharedMaterials.Length > 0)
                {
                    Material[] mats = mr.sharedMaterials;
                    EnsureMaterialsGpuInstancing(mats);
                    PrototypeLodMesh entry = new PrototypeLodMesh
                    {
                        Mesh = mf.sharedMesh,
                        Material = mats[0],
                        Materials = mats,
                        LocalMatrix = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix,
                        ShadowMode = ShadowCastingMode.On,
                        Triangles = mf.sharedMesh.triangles.Length / 3,
                        Valid = true
                    };
                    for (int l = 0; l < MaxLods; l++)
                    {
                        data.Lods[l] = entry;
                    }
                }
            }

            data.SameLod123Local = data.Lods[1].Valid && data.Lods[2].Valid && data.Lods[3].Valid
                && data.Lods[1].LocalMatrix == data.Lods[2].LocalMatrix
                && data.Lods[1].LocalMatrix == data.Lods[3].LocalMatrix;
            return data;
        }

        private void RenderVisibleZones(Camera cam, ForestRenderSettings s)
        {
            Vector3 camPos = cam.transform.position;
            // Planar (XZ) radii stay stable while heli altitude / chase-cam pitch change.
            // 3D camera distance previously burned the draw budget as AGL rose, causing forest pop-out.
            float maxDist = Mathf.Max(40f, s.maxTreeDrawDistance);
            float maxDistSqr = maxDist * maxDist;

            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);

            int cx0 = Mathf.Clamp(Mathf.FloorToInt((camPos.x - maxDist - _terrainOrigin.x) / _cellSize), 0, _gridCols - 1);
            int cx1 = Mathf.Clamp(Mathf.FloorToInt((camPos.x + maxDist - _terrainOrigin.x) / _cellSize), 0, _gridCols - 1);
            int cz0 = Mathf.Clamp(Mathf.FloorToInt((camPos.z - maxDist - _terrainOrigin.z) / _cellSize), 0, _gridRows - 1);
            int cz1 = Mathf.Clamp(Mathf.FloorToInt((camPos.z + maxDist - _terrainOrigin.z) / _cellSize), 0, _gridRows - 1);

            float lodBias = Mathf.Max(0.25f, QualitySettings.lodBias);
            float invRefH = 1f / Mathf.Max(1f, s.referenceTreeHeight);
            float lod0Base = s.lod0MaxDistance;
            float lod1Base = s.lod1MaxDistance;
            float lod2Base = s.lod2MaxDistance;

            Array.Clear(_batchCounts, 0, _batchCounts.Length);

            int visible = 0;
            int lod0Count = 0;
            int lod1Count = 0;
            int lod2Count = 0;
            int lod3Count = 0;
            int drawCalls = 0;
            long totalTris = 0;

            for (int cz = cz0; cz <= cz1; cz++)
            {
                int rowOffset = cz * _gridCols;
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    ZoneCell cell = _cells[rowOffset + cx];
                    if (cell.Count == 0)
                    {
                        continue;
                    }

                    // Closest-point XZ distance to cell AABB rejects corner cells before frustum test.
                    float nearX = Mathf.Clamp(camPos.x, cell.MinX, cell.MaxX);
                    float nearZ = Mathf.Clamp(camPos.z, cell.MinZ, cell.MaxZ);
                    float dxCell = camPos.x - nearX;
                    float dzCell = camPos.z - nearZ;
                    if (dxCell * dxCell + dzCell * dzCell > maxDistSqr)
                    {
                        continue;
                    }

                    if (!GeometryUtility.TestPlanesAABB(_frustumPlanes, cell.Bounds))
                    {
                        continue;
                    }

                    int end = cell.Start + cell.Count;
                    for (int i = cell.Start; i < end; i++)
                    {
                        TreeDrawItem item = _sortedItems[i];
                        if (_hiddenInstances[item.OriginalIndex])
                        {
                            continue;
                        }

                        float dx = item.WorldPos.x - camPos.x;
                        float dz = item.WorldPos.z - camPos.z;
                        float planarSqr = dx * dx + dz * dz;
                        if (planarSqr > maxDistSqr)
                        {
                            continue;
                        }

                        float hScale = Mathf.Clamp(item.WorldHeight * invRefH, s.minHeightLodScale, s.maxHeightLodScale) * lodBias;
                        float d0 = lod0Base * hScale;
                        float d1 = lod1Base * hScale;
                        float d2 = lod2Base * hScale;

                        int lod;
                        if (planarSqr <= d0 * d0)
                        {
                            lod = 0;
                            lod0Count++;
                        }
                        else if (planarSqr <= d1 * d1)
                        {
                            lod = 1;
                            lod1Count++;
                        }
                        else if (planarSqr <= d2 * d2)
                        {
                            lod = 2;
                            lod2Count++;
                        }
                        else
                        {
                            lod = 3;
                            lod3Count++;
                        }

                        int protoIdx = item.PrototypeIndex;
                        PrototypeData proto = _prototypes[protoIdx];
                        PrototypeLodMesh lodData = proto.Lods[lod];
                        if (!lodData.Valid)
                        {
                            continue;
                        }

                        int bucket = protoIdx * MaxLods + lod;
                        int bCount = _batchCounts[bucket];
                        _batchBuffers[bucket][bCount] = (lod == 0 || !proto.SameLod123Local)
                            ? item.RootMatrix * lodData.LocalMatrix
                            : item.Lod123Matrix;
                        bCount++;
                        _batchCounts[bucket] = bCount;
                        visible++;
                        totalTris += lodData.Triangles;

                        if (bCount == MaxBatchSize)
                        {
                            FlushBucket(cam, s, protoIdx, lod, bucket, bCount);
                            drawCalls++;
                            _batchCounts[bucket] = 0;
                        }
                    }
                }
            }

            for (int bucket = 0; bucket < _batchCounts.Length; bucket++)
            {
                int count = _batchCounts[bucket];
                if (count <= 0)
                {
                    continue;
                }

                int protoIdx = bucket / MaxLods;
                int lod = bucket % MaxLods;
                FlushBucket(cam, s, protoIdx, lod, bucket, count);
                drawCalls++;
                _batchCounts[bucket] = 0;
            }

            LastVisibleTrees = visible;
            LastLod0Count = lod0Count;
            LastLod1Count = lod1Count;
            LastLod2Count = lod2Count;
            LastLod3Count = lod3Count;
            LastInstancedDrawCalls = drawCalls;
            LastSubmittedTriangles = totalTris;
        }

        private static void EnsureMaterialsGpuInstancing(Material[] mats)
        {
            if (mats == null)
            {
                return;
            }

            for (int i = 0; i < mats.Length; i++)
            {
                Material mat = mats[i];
                if (mat != null && !mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                }
            }
        }

        private void FlushBucket(Camera cam, ForestRenderSettings s, int protoIdx, int lod, int bucket, int count)
        {
            PrototypeLodMesh lodData = _prototypes[protoIdx].Lods[lod];
            if (lodData == null || !lodData.Valid || lodData.Mesh == null)
            {
                return;
            }

            bool castShadow = lod == 0 ? s.lod0CastShadows
                : lod == 1 ? s.lod1CastShadows
                : lod == 2 ? s.lod2CastShadows
                : s.lod3CastShadows;

            Material[] mats = lodData.Materials;
            if (mats == null || mats.Length == 0)
            {
                mats = lodData.Material != null ? new[] { lodData.Material } : null;
            }

            if (mats == null || mats.Length == 0)
            {
                return;
            }

            Bounds worldBounds = new Bounds(_terrainOrigin + _terrainSize * 0.5f, _terrainSize + Vector3.up * 200f);
            int submeshCount = Mathf.Min(mats.Length, lodData.Mesh.subMeshCount);
            for (int sm = 0; sm < submeshCount; sm++)
            {
                Material mat = mats[sm];
                if (mat == null)
                {
                    continue;
                }

                if (!mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                }

                RenderParams rp = new RenderParams(mat)
                {
                    camera = cam,
                    layer = 9,
                    shadowCastingMode = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off,
                    receiveShadows = true,
                    lightProbeUsage = LightProbeUsage.Off,
                    reflectionProbeUsage = ReflectionProbeUsage.Off,
                    motionVectorMode = MotionVectorGenerationMode.ForceNoMotion,
                    worldBounds = worldBounds
                };

                Graphics.RenderMeshInstanced(rp, lodData.Mesh, sm, _batchBuffers[bucket], count);
            }
        }

        public void SetUndergrowthRoot(Transform root)
        {
            undergrowthRoot = root;
        }

        /// <summary>Rebuilds distance-cull cell cache after runtime undergrowth spawners finish.</summary>
        public void RefreshUndergrowthCells()
        {
            if (undergrowthRoot == null)
            {
                GameObject ug = GameObject.Find("Undergrowth");
                if (ug != null)
                {
                    undergrowthRoot = ug.transform;
                }
            }

            CacheUndergrowthCells();
            if (Application.isPlaying)
            {
                UpdateUndergrowthCells();
            }
        }

        private void CacheUndergrowthCells()
        {
            if (undergrowthRoot == null)
            {
                _undergrowthCells = Array.Empty<UndergrowthCell>();
                return;
            }

            int childCount = undergrowthRoot.childCount;
            var list = new List<UndergrowthCell>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                Transform child = undergrowthRoot.GetChild(i);
                if (!child.name.StartsWith("UGCell_", StringComparison.Ordinal))
                {
                    continue;
                }

                // Compute cell center from first renderer/child position.
                Vector3 center = Vector3.zero;
                int grand = child.childCount;
                int samples = 0;
                for (int g = 0; g < grand; g++)
                {
                    Transform group = child.GetChild(g);
                    for (int k = 0; k < group.childCount; k++)
                    {
                        center += group.GetChild(k).position;
                        samples++;
                        if (samples >= 8) break;
                    }
                    if (samples >= 8) break;
                }

                if (samples > 0)
                {
                    center /= samples;
                }
                else
                {
                    center = child.position;
                }

                list.Add(new UndergrowthCell { Root = child.gameObject, Center = center });
            }

            _undergrowthCells = list.ToArray();
        }

        private void UpdateUndergrowthCells()
        {
            if (_undergrowthCells == null || _undergrowthCells.Length == 0)
            {
                return;
            }

            // Prefer the player/vehicle XZ (not chase-cam orbit) so undergrowth does not thrash with pitch/altitude.
            Vector3 anchor;
            if (player != null)
            {
                anchor = player.position;
            }
            else
            {
                Camera mainCam = Camera.main;
                if (mainCam == null)
                {
                    return;
                }

                anchor = mainCam.transform.position;
            }

            float radius = Settings.undergrowthActiveRadius;
            float radiusSqr = radius * radius;
            for (int i = 0; i < _undergrowthCells.Length; i++)
            {
                UndergrowthCell cell = _undergrowthCells[i];
                if (cell.Root == null)
                {
                    continue;
                }

                float dx = cell.Center.x - anchor.x;
                float dz = cell.Center.z - anchor.z;
                bool active = dx * dx + dz * dz <= radiusSqr;
                if (cell.Root.activeSelf != active)
                {
                    cell.Root.SetActive(active);
                }
            }
        }
    }
}
