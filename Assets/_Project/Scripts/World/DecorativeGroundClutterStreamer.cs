using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.TreesAndLogs;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeforestTheForest.World
{
    /// <summary>
    /// Runtime near-field forest-floor clutter (Kenney LP grass, plants, mushrooms, rocks, debris).
    /// Complements Terrain detail billboards and harvestable <see cref="ResourceNodeStreamer"/> nodes.
    /// Builds an <c>Undergrowth</c> hierarchy so <see cref="ForestRenderOptimizer"/> can distance-cull cells.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class DecorativeGroundClutterStreamer : MonoBehaviour
    {
        private const string PrefabFolder = "Assets/_Project/Prefabs/Environment/";
        private const string ResourcesFolder = "Environment/";
        private const string UndergrowthRootName = "Undergrowth";
        private const float CellSize = 14f;
        private const int HubSeed = 9041;

        [SerializeField] private Transform player;
        [SerializeField] private Terrain terrain;
        [SerializeField] private ForestRenderSettings settings;
        [SerializeField] private ForestRenderOptimizer renderOptimizer;

        [Header("Prefabs (optional — editor play resolves by path if empty/broken)")]
        [SerializeField] private GameObject grassLarge;
        [SerializeField] private GameObject grassLeafs;
        [SerializeField] private GameObject plantFlatShort;
        [SerializeField] private GameObject plantFlatTall;
        [SerializeField] private GameObject plantBush;
        [SerializeField] private GameObject plantBushDetailed;
        [SerializeField] private GameObject plantBushLarge;
        [SerializeField] private GameObject mushroomRed;
        [SerializeField] private GameObject mushroomTan;
        [SerializeField] private GameObject rockLargeA;
        [SerializeField] private GameObject rockLargeB;
        [SerializeField] private GameObject rockTallA;
        [SerializeField] private GameObject rockLowPoly;
        [SerializeField] private GameObject logLarge;
        [SerializeField] private GameObject stumpRound;
        [SerializeField] private GameObject stumpOldTall;

        [Header("Density")]
        [SerializeField] private int hubTargetCount = 7800;
        [SerializeField] private float hubRadius = 210f;
        // Keep pads around the house clean, but let blades start close to camp walk paths.
        [SerializeField] private float minClearingDistance = 4f;
        [SerializeField] private bool stampDirtAroundRocks = true;
        [SerializeField] private bool useLodGroups = false;

        private struct PropKind
        {
            public GameObject Prefab;
            public float MinHeight;
            public float MaxHeight;
            public float Weight;
            public bool Solid;
            public bool Upright;
            public bool DirtStamp;
        }

        private Transform _root;
        private readonly List<Vector3> _dirtStamps = new List<Vector3>(256);
        private bool _dirtApplied;
        private bool _built;

        public void SetPlayer(Transform value) => player = value;
        public void SetTerrain(Terrain value) => terrain = value;
        public void SetSettings(ForestRenderSettings value) => settings = value;
        public void SetRenderOptimizer(ForestRenderOptimizer value) => renderOptimizer = value;

        public void SetPrefabs(
            GameObject grassLargePrefab,
            GameObject grassLeafsPrefab,
            GameObject plantFlatShortPrefab,
            GameObject plantFlatTallPrefab,
            GameObject plantBushPrefab,
            GameObject plantBushDetailedPrefab,
            GameObject plantBushLargePrefab,
            GameObject mushroomRedPrefab,
            GameObject mushroomTanPrefab,
            GameObject rockLargeAPrefab,
            GameObject rockLargeBPrefab,
            GameObject rockTallAPrefab,
            GameObject rockLowPolyPrefab,
            GameObject logLargePrefab,
            GameObject stumpRoundPrefab,
            GameObject stumpOldTallPrefab)
        {
            grassLarge = grassLargePrefab;
            grassLeafs = grassLeafsPrefab;
            plantFlatShort = plantFlatShortPrefab;
            plantFlatTall = plantFlatTallPrefab;
            plantBush = plantBushPrefab;
            plantBushDetailed = plantBushDetailedPrefab;
            plantBushLarge = plantBushLargePrefab;
            mushroomRed = mushroomRedPrefab;
            mushroomTan = mushroomTanPrefab;
            rockLargeA = rockLargeAPrefab;
            rockLargeB = rockLargeBPrefab;
            rockTallA = rockTallAPrefab;
            rockLowPoly = rockLowPolyPrefab;
            logLarge = logLargePrefab;
            stumpRound = stumpRoundPrefab;
            stumpOldTall = stumpOldTallPrefab;
        }

        private void Awake()
        {
            ResolveReferences();
            BuildHubClutter();
        }

        private void Start()
        {
            // Retry once if Awake ran before Terrain/assets were ready, or prefab refs were broken.
            if (!_built)
            {
                ResolveReferences();
                BuildHubClutter();
            }

            if (renderOptimizer != null && _root != null)
            {
                renderOptimizer.SetUndergrowthRoot(_root);
                renderOptimizer.RefreshUndergrowthCells();
            }

            ApplyDirtStamps();
        }

        private void Update()
        {
            if (_dirtApplied || !stampDirtAroundRocks)
            {
                return;
            }

            ApplyDirtStamps();
        }

        private void ResolveReferences()
        {
            if (terrain == null)
            {
                terrain = Terrain.activeTerrain;
            }

            if (player == null)
            {
                GameObject tagged = GameObject.FindGameObjectWithTag("Player");
                if (tagged != null)
                {
                    player = tagged.transform;
                }
            }

            if (settings == null)
            {
                settings = Resources.Load<ForestRenderSettings>("Environment/ForestRenderSettings");
            }

            if (renderOptimizer == null)
            {
                renderOptimizer = FindFirstObjectByType<ForestRenderOptimizer>();
            }

            grassLarge = ResolvePrefab(grassLarge, "Prop_grass_large");
            grassLeafs = ResolvePrefab(grassLeafs, "Prop_grass_leafsLarge");
            plantFlatShort = ResolvePrefab(plantFlatShort, "Prop_plant_flatShort");
            plantFlatTall = ResolvePrefab(plantFlatTall, "Prop_plant_flatTall");
            plantBush = ResolvePrefab(plantBush, "Prop_plant_bush");
            plantBushDetailed = ResolvePrefab(plantBushDetailed, "Prop_plant_bushDetailed");
            plantBushLarge = ResolvePrefab(plantBushLarge, "Prop_plant_bushLarge");
            mushroomRed = ResolvePrefab(mushroomRed, "Prop_mushroom_redGroup");
            mushroomTan = ResolvePrefab(mushroomTan, "Prop_mushroom_tanGroup");
            rockLargeA = ResolvePrefab(rockLargeA, "Prop_rock_largeA");
            rockLargeB = ResolvePrefab(rockLargeB, "Prop_rock_largeB");
            rockTallA = ResolvePrefab(rockTallA, "Prop_rock_tallA");
            rockLowPoly = ResolvePrefab(rockLowPoly, "Prop_Rock_LowPoly");
            logLarge = ResolvePrefab(logLarge, "Prop_log_large");
            stumpRound = ResolvePrefab(stumpRound, "Prop_stump_round");
            stumpOldTall = ResolvePrefab(stumpOldTall, "Prop_stump_oldTall");
        }

        /// <summary>
        /// Scene YAML from PR #50 used legacy <c>fileID: 100100000</c> for GameObject prefab fields.
        /// Unity 6 does not bind that id to modern Prefab roots, so serialized refs arrive null/broken.
        /// Always prefer a fresh AssetDatabase/Resources load so Desktop Play still gets Kenney meshes.
        /// </summary>
        private static GameObject ResolvePrefab(GameObject existing, string prefabName)
        {
#if UNITY_EDITOR
            GameObject fromDisk = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + prefabName + ".prefab");
            if (fromDisk != null)
            {
                return fromDisk;
            }
#endif
            if (IsUsablePrefab(existing))
            {
                return existing;
            }

            GameObject fromResources = Resources.Load<GameObject>(ResourcesFolder + prefabName);
            if (fromResources != null)
            {
                return fromResources;
            }

            return null;
        }

        private static bool IsUsablePrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                return false;
            }

            // Reject empty wrapper shells that would Instantiate with zero renderers.
            return prefab.GetComponentsInChildren<Renderer>(true).Length > 0
                   || prefab.GetComponentsInChildren<MeshFilter>(true).Length > 0;
        }

        private PropKind[] BuildKinds()
        {
            // Weights lean hard into near-field blades / plants so the floor reads alive, with rocks/debris as structure.
            return new[]
            {
                new PropKind { Prefab = grassLarge, MinHeight = 0.45f, MaxHeight = 1.05f, Weight = 11f },
                new PropKind { Prefab = grassLeafs, MinHeight = 0.35f, MaxHeight = 0.9f, Weight = 10f },
                new PropKind { Prefab = plantFlatShort, MinHeight = 0.4f, MaxHeight = 0.95f, Weight = 7f },
                new PropKind { Prefab = plantFlatTall, MinHeight = 0.7f, MaxHeight = 1.45f, Weight = 6f },
                new PropKind { Prefab = plantBush, MinHeight = 0.65f, MaxHeight = 1.25f, Weight = 3.2f },
                new PropKind { Prefab = plantBushDetailed, MinHeight = 0.85f, MaxHeight = 1.6f, Weight = 3.5f },
                new PropKind { Prefab = plantBushLarge, MinHeight = 1.0f, MaxHeight = 1.9f, Weight = 2.4f },
                new PropKind { Prefab = mushroomRed, MinHeight = 0.18f, MaxHeight = 0.42f, Weight = 2.2f, Upright = true },
                new PropKind { Prefab = mushroomTan, MinHeight = 0.18f, MaxHeight = 0.42f, Weight = 2.2f, Upright = true },
                new PropKind { Prefab = rockLargeA, MinHeight = 0.4f, MaxHeight = 0.95f, Weight = 2.0f, Solid = true, Upright = true, DirtStamp = true },
                new PropKind { Prefab = rockLargeB, MinHeight = 0.4f, MaxHeight = 0.95f, Weight = 2.0f, Solid = true, Upright = true, DirtStamp = true },
                new PropKind { Prefab = rockTallA, MinHeight = 1.0f, MaxHeight = 2.0f, Weight = 0.7f, Solid = true, Upright = true, DirtStamp = true },
                new PropKind { Prefab = rockLowPoly, MinHeight = 0.35f, MaxHeight = 0.8f, Weight = 1.4f, Solid = true, Upright = true, DirtStamp = true },
                new PropKind { Prefab = logLarge, MinHeight = 0.35f, MaxHeight = 0.65f, Weight = 1.1f, Solid = true, Upright = true },
                new PropKind { Prefab = stumpRound, MinHeight = 0.35f, MaxHeight = 0.7f, Weight = 0.9f, Solid = true, Upright = true, DirtStamp = true },
                new PropKind { Prefab = stumpOldTall, MinHeight = 0.55f, MaxHeight = 1.05f, Weight = 0.7f, Solid = true, Upright = true, DirtStamp = true },
            };
        }

        private void BuildHubClutter()
        {
            if (_built)
            {
                return;
            }

            GameObject existing = GameObject.Find(UndergrowthRootName);
            if (existing != null)
            {
                Destroy(existing);
            }

            PropKind[] kinds = BuildKinds();
            float totalWeight = 0f;
            int usable = 0;
            for (int i = 0; i < kinds.Length; i++)
            {
                if (kinds[i].Prefab == null)
                {
                    continue;
                }

                totalWeight += kinds[i].Weight;
                usable++;
            }

            if (usable == 0 || totalWeight <= 0f)
            {
                Debug.LogWarning("[DecorativeGroundClutter] No Kenney prop prefabs resolved — floor clutter skipped.");
                return;
            }

            _root = new GameObject(UndergrowthRootName).transform;
            var cells = new Dictionary<long, (Transform cell, Transform clutter, Transform props)>();
            var random = new System.Random(HubSeed);
            Vector2 center = WorldBiomeMap.ClearingCenter;
            float clutterCull = settings != null ? settings.smallClutterMaxDistance : 90f;
            float propCull = settings != null ? settings.propMaxDistance : 140f;

            int placed = 0;
            int attempts = 0;
            int maxAttempts = hubTargetCount * 14;
            while (placed < hubTargetCount && attempts < maxAttempts)
            {
                attempts++;
                float x = Mathf.Lerp(-hubRadius, hubRadius, (float)random.NextDouble()) + center.x;
                float z = Mathf.Lerp(-hubRadius, hubRadius, (float)random.NextDouble()) + center.y;
                float distance = Vector2.Distance(new Vector2(x, z), center);
                if (distance > hubRadius || distance < minClearingDistance)
                {
                    continue;
                }

                if (WorldBiomeMap.InStarterHouseArea(x, z, 5f)
                    || WorldBiomeMap.ForestRoadDistance(x, z) < 3.2f
                    || WorldBiomeMap.TrySampleWaterSurface(x, z, out _)
                    || WorldBiomeMap.SampleRiverSignedDist(x, z) < 2.4f)
                {
                    continue;
                }

                BiomeType biome = WorldBiomeMap.SamplePrimaryBiome(x, z);
                if (biome == BiomeType.BurntForest
                    || biome == BiomeType.ElevatedPlateau
                    || biome == BiomeType.RiverChannel)
                {
                    continue;
                }

                // Dense blades start just outside the house pad, then ramp into the ring + softwood.
                float clearingFade = Mathf.InverseLerp(minClearingDistance, WorldBiomeMap.ClearingFlatRadius + 8f, distance);
                float density = Mathf.Lerp(0.7f, 1f, Noise01(x, z, 17f, 2.3f));
                if (biome == BiomeType.SoftwoodLowlands || biome == BiomeType.StarterClearing || biome == BiomeType.HillyHardwood)
                {
                    density *= 1.2f;
                }

                if ((float)random.NextDouble() > density * Mathf.Lerp(0.78f, 1f, clearingFade))
                {
                    continue;
                }

                int index = PickWeighted(kinds, totalWeight, (float)random.NextDouble());
                PropKind kind = kinds[index];
                if (kind.Prefab == null)
                {
                    continue;
                }

                if (kind.Solid && distance < WorldBiomeMap.ClearingFlatRadius * 0.72f)
                {
                    continue;
                }

                if (terrain != null && terrain.terrainData != null)
                {
                    float nx = (x + WorldBiomeMap.HalfSize) / WorldBiomeMap.TerrainSize;
                    float nz = (z + WorldBiomeMap.HalfSize) / WorldBiomeMap.TerrainSize;
                    nx = Mathf.Clamp01(nx);
                    nz = Mathf.Clamp01(nz);
                    float slope = terrain.terrainData.GetSteepness(nx, nz);
                    if (slope > 48f || (kind.Solid && slope > 32f))
                    {
                        continue;
                    }
                }

                float height = Mathf.Lerp(kind.MinHeight, kind.MaxHeight, (float)random.NextDouble());
                float wide = Mathf.Lerp(0.82f, 1.28f, (float)random.NextDouble());
                float yaw = (float)random.NextDouble() * 360f;
                float tilt = kind.Upright ? 0f : Mathf.Lerp(-7f, 7f, (float)random.NextDouble());

                int cx = Mathf.FloorToInt(x / CellSize);
                int cz = Mathf.FloorToInt(z / CellSize);
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!cells.TryGetValue(cellKey, out var bucket))
                {
                    Transform cellGo = new GameObject($"UGCell_{cx}_{cz}").transform;
                    cellGo.SetParent(_root, false);
                    // Anchor the cell at its world centre so distance cull + optional LOD use local bounds.
                    float cellWorldX = (cx + 0.5f) * CellSize;
                    float cellWorldZ = (cz + 0.5f) * CellSize;
                    cellGo.position = new Vector3(cellWorldX, SampleGroundY(cellWorldX, cellWorldZ), cellWorldZ);

                    Transform clutterGo = new GameObject("Clutter").transform;
                    clutterGo.SetParent(cellGo, false);
                    Transform propsGo = new GameObject("Props").transform;
                    propsGo.SetParent(cellGo, false);
                    bucket = (cellGo, clutterGo, propsGo);
                    cells[cellKey] = bucket;
                }

                bool isBushOrSolid = kind.Solid || (kind.Prefab.name.IndexOf("bush", System.StringComparison.OrdinalIgnoreCase) >= 0);
                Transform parent = isBushOrSolid ? bucket.props : bucket.clutter;
                GameObject instance = Instantiate(kind.Prefab, parent);
                instance.name = kind.Prefab.name;
                float y = SampleGroundY(x, z) - 0.03f;
                instance.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(tilt, yaw, tilt * 0.5f));
                instance.transform.localScale = new Vector3(height * wide, height, height * wide);

                if (!kind.Solid)
                {
                    Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        renderers[r].shadowCastingMode = ShadowCastingMode.Off;
                    }
                }

                if (kind.DirtStamp)
                {
                    _dirtStamps.Add(new Vector3(x, y, z));
                }

                placed++;
            }

            if (useLodGroups)
            {
                foreach (var bucket in cells.Values)
                {
                    ConfigureLodBucket(bucket.clutter.gameObject, clutterCull);
                    ConfigureLodBucket(bucket.props.gameObject, propCull);
                }
            }

            _built = placed > 0;
            Debug.Log($"[DecorativeGroundClutter] Placed {placed} props in {cells.Count} cells (attempts={attempts}, usablePrefabs={usable}).");
        }

        private void ApplyDirtStamps()
        {
            if (_dirtApplied || !stampDirtAroundRocks || _dirtStamps.Count == 0)
            {
                return;
            }

            TerrainWearSystem wear = TerrainWearSystem.Instance;
            if (wear == null)
            {
                return;
            }

            for (int i = 0; i < _dirtStamps.Count; i++)
            {
                Vector3 p = _dirtStamps[i];
                float radius = 1.35f + (Hash01(p.x, p.z) * 1.1f);
                wear.StampClearedGround(p, radius, 42f + Hash01(p.z, p.x) * 36f);
            }

            _dirtApplied = true;
        }

        private float SampleGroundY(float x, float z)
        {
            if (terrain != null)
            {
                return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            }

            return 0f;
        }

        private static int PickWeighted(PropKind[] kinds, float totalWeight, float roll)
        {
            float target = roll * totalWeight;
            float accumulated = 0f;
            int lastValid = 0;
            for (int i = 0; i < kinds.Length; i++)
            {
                if (kinds[i].Prefab == null)
                {
                    continue;
                }

                lastValid = i;
                accumulated += kinds[i].Weight;
                if (target <= accumulated)
                {
                    return i;
                }
            }

            return lastValid;
        }

        private static void ConfigureLodBucket(GameObject bucket, float cullDistanceMeters)
        {
            if (bucket == null || bucket.transform.childCount == 0)
            {
                return;
            }

            Renderer[] renderers = bucket.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            LODGroup group = bucket.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.None;
            group.SetLODs(new[] { new LOD(0.1f, renderers) });
            group.RecalculateBounds();
            float relative = Mathf.Clamp(group.size / (cullDistanceMeters * 1.1547f), 0.005f, 0.9f);
            group.SetLODs(new[] { new LOD(relative, renderers) });
        }

        private static float Noise01(float x, float z, float scale, float seed)
        {
            return Mathf.PerlinNoise((x + seed * 37.1f) / scale, (z - seed * 19.7f) / scale);
        }

        private static float Hash01(float x, float z)
        {
            float n = Mathf.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f;
            return n - Mathf.Floor(n);
        }
    }
}
