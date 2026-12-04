using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Vehicles;
using DeforestTheForest.World;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeforestTheForest.UI.Map
{
    public enum MapMarkerKind
    {
        LookoutTower = 0,
        HunterCabin = 1,
        RuinedWatchtower = 2,
        CharcoalKiln = 3,
        StoneCairn = 4,
        Footbridge = 5,
        StoneBridge = 6,
        Waterfall = 7,
        Peak = 8,
        CampHub = 9,
        Garage = 10,
        PlacedGarage = 11,
        FuelStation = 12,
        SellZone = 13,
        WaterSpot = 14,
        Vehicle = 15,
        Custom = 16
    }

    public sealed class MapMarkerData
    {
        public string Id;
        public MapMarkerKind Kind;
        public string Label;
        public string Subtitle;
        public Vector3 WorldPosition;
        public float YawDeg;
        public bool IsActiveOrBuilt = true;
        public bool IsDynamic;
        public bool IsBoarded;
        public Color? CustomColor;
    }

    [Serializable]
    public sealed class MapTransformConfig
    {
        public float worldSize = 6144f;
        public float originX = -3072f;
        public float originZ = -3072f;
        public float waterY = -4.5f;
        public float minHeightM = -22f;
        public float maxHeightM = 222f;
        public float clearingCenterX = 3f;
        public float clearingCenterZ = -6f;
        public float starterHouseX = -6f;
        public float starterHouseZ = 4f;

        public Vector2 WorldToUv(float wx, float wz)
        {
            float size = Mathf.Max(1f, worldSize);
            return new Vector2((wx - originX) / size, (wz - originZ) / size);
        }

        public Vector2 UvToWorld(float u, float v)
        {
            float size = Mathf.Max(1f, worldSize);
            return new Vector2(originX + u * size, originZ + v * size);
        }
    }

    public interface IMapDataProvider
    {
        string ProviderId { get; }
        string DisplayTitle { get; }
        MapTransformConfig Transform { get; }
        Texture2D MainMapTexture { get; }
        Texture2D MinimapTexture { get; }
        Texture2D ContourTexture { get; }
        bool SupportsFogOfWar { get; }
        IReadOnlyList<MapMarkerData> GetStaticLandmarks();
        float SampleHeight(float wx, float wz);
        string SampleBiomeName(float wx, float wz);
    }

    /// <summary>
    /// Simple global marker registry so external systems (such as placeable garages on other branches)
    /// can register and unregister dynamic map markers without tight coupling.
    /// </summary>
    public static class MapMarkerRegistry
    {
        private static readonly List<MapMarkerData> Registered = new List<MapMarkerData>(16);

        public static event Action OnMarkersChanged;

        public static IReadOnlyList<MapMarkerData> RegisteredMarkers => Registered;

        public static void Register(string id, MapMarkerKind kind, string label, Vector3 worldPosition, float yawDeg = 0f, string subtitle = null, Color? customColor = null)
        {
            if (string.IsNullOrEmpty(id))
            {
                id = $"{kind}_{worldPosition.x:0}_{worldPosition.z:0}";
            }

            for (int i = 0; i < Registered.Count; i++)
            {
                if (Registered[i].Id == id)
                {
                    Registered[i].Kind = kind;
                    Registered[i].Label = label ?? id;
                    Registered[i].Subtitle = subtitle;
                    Registered[i].WorldPosition = worldPosition;
                    Registered[i].YawDeg = yawDeg;
                    Registered[i].CustomColor = customColor;
                    Registered[i].IsDynamic = true;
                    OnMarkersChanged?.Invoke();
                    return;
                }
            }

            Registered.Add(new MapMarkerData
            {
                Id = id,
                Kind = kind,
                Label = label ?? id,
                Subtitle = subtitle,
                WorldPosition = worldPosition,
                YawDeg = yawDeg,
                IsDynamic = true,
                IsActiveOrBuilt = true,
                CustomColor = customColor
            });
            OnMarkersChanged?.Invoke();
        }

        public static void RegisterPlacedGarage(string id, Vector3 worldPosition, string label = "Placed Garage")
        {
            Register(id, MapMarkerKind.PlacedGarage, label, worldPosition, 0f, "Field Garage");
        }

        public static void UpdatePosition(string id, Vector3 worldPosition, float yawDeg = 0f)
        {
            if (string.IsNullOrEmpty(id)) return;
            for (int i = 0; i < Registered.Count; i++)
            {
                if (Registered[i].Id == id)
                {
                    Registered[i].WorldPosition = worldPosition;
                    Registered[i].YawDeg = yawDeg;
                    OnMarkersChanged?.Invoke();
                    return;
                }
            }
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = Registered.Count - 1; i >= 0; i--)
            {
                if (Registered[i].Id == id)
                {
                    Registered.RemoveAt(i);
                    OnMarkersChanged?.Invoke();
                    return true;
                }
            }

            return false;
        }

        public static void Clear()
        {
            if (Registered.Count == 0) return;
            Registered.Clear();
            OnMarkersChanged?.Invoke();
        }

        public static void CollectDynamicMarkers(List<MapMarkerData> results, IMapDataProvider provider)
        {
            results.Clear();

            // 1. Explicitly registered markers (e.g., placed garages, custom POIs)
            for (int i = 0; i < Registered.Count; i++)
            {
                if (Registered[i] != null)
                {
                    results.Add(Registered[i]);
                }
            }

            // 2. Scene garages (base garage + any placed Garage instances)
            Garage[] garages = UnityEngine.Object.FindObjectsByType<Garage>(FindObjectsSortMode.None);
            for (int i = 0; i < garages.Length; i++)
            {
                Garage g = garages[i];
                if (g == null || !g.gameObject.activeInHierarchy) continue;
                Vector3 pos = g.transform.position;
                if (ContainsNear(results, pos, MapMarkerKind.Garage, 3f) || ContainsNear(results, pos, MapMarkerKind.PlacedGarage, 3f))
                {
                    continue;
                }

                bool isBase = new Vector2(pos.x - 22f, pos.z + 4f).sqrMagnitude < 45f * 45f
                              && !g.gameObject.name.Contains("Placed", StringComparison.OrdinalIgnoreCase);
                results.Add(new MapMarkerData
                {
                    Id = "scene_garage_" + g.GetInstanceID(),
                    Kind = isBase ? MapMarkerKind.Garage : MapMarkerKind.PlacedGarage,
                    Label = string.IsNullOrEmpty(g.ShopTitle) ? (isBase ? "Main Garage" : "Field Garage") : g.ShopTitle,
                    Subtitle = g.IsUnlocked ? "Unlocked" : $"Locked ({g.DepositedLogStems}/{g.UnlockLogStemThreshold})",
                    WorldPosition = pos,
                    YawDeg = g.transform.eulerAngles.y,
                    IsActiveOrBuilt = g.IsUnlocked,
                    IsDynamic = true
                });
            }

            // 3. Fuel station pads
            IReadOnlyList<FuelStationPad> pads = FuelStationPad.AllPads;
            for (int i = 0; i < pads.Count; i++)
            {
                FuelStationPad pad = pads[i];
                if (pad == null || !pad.gameObject.activeInHierarchy) continue;
                results.Add(new MapMarkerData
                {
                    Id = "fuel_" + pad.GetInstanceID(),
                    Kind = MapMarkerKind.FuelStation,
                    Label = "Fuel Station",
                    Subtitle = "Diesel & BioFuel",
                    WorldPosition = pad.transform.position,
                    IsDynamic = true
                });
            }

            // 4. Sell zones (Sawmill / Timber Depot)
            SellZone[] sellZones = UnityEngine.Object.FindObjectsByType<SellZone>(FindObjectsSortMode.None);
            for (int i = 0; i < sellZones.Length; i++)
            {
                SellZone sz = sellZones[i];
                if (sz == null || !sz.gameObject.activeInHierarchy) continue;
                results.Add(new MapMarkerData
                {
                    Id = "sell_" + sz.GetInstanceID(),
                    Kind = MapMarkerKind.SellZone,
                    Label = "Timber Depot",
                    Subtitle = $"Stems sold: {sz.LogStemsDeposited}",
                    WorldPosition = sz.transform.position,
                    IsDynamic = true
                });
            }

            // 5. Fleet vehicles + standalone scene vehicles (e.g. hand cart)
            VehicleFleetManager fleet = VehicleFleetManager.Instance;
            HashSet<GameObject> seenVehicles = new HashSet<GameObject>();
            if (fleet != null)
            {
                IReadOnlyList<FleetVehicle> vehicles = fleet.Vehicles;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    FleetVehicle fv = vehicles[i];
                    if (fv == null || !fv.IsAlive) continue;
                    seenVehicles.Add(fv.GameObject);
                    bool boarded = fv.Agent != null && fv.Agent.IsBoarded;
                    string fuelNote = fv.Fuel != null
                        ? $"{fv.Fuel.CurrentFuelLiters:0}/{fv.Fuel.MaxFuelLiters:0} L"
                        : "Ready";
                    results.Add(new MapMarkerData
                    {
                        Id = "fleet_" + fv.InstanceId,
                        Kind = MapMarkerKind.Vehicle,
                        Label = fv.Definition != null ? fv.Definition.GetDisplayName(german: false) : fv.GameObject.name,
                        Subtitle = boarded ? $"Driving · {fuelNote}" : fuelNote,
                        WorldPosition = fv.Position,
                        YawDeg = fv.GameObject.transform.eulerAngles.y,
                        IsDynamic = true,
                        IsBoarded = boarded
                    });
                }
            }

            VehicleAgent[] agents = UnityEngine.Object.FindObjectsByType<VehicleAgent>(FindObjectsSortMode.None);
            for (int i = 0; i < agents.Length; i++)
            {
                VehicleAgent agent = agents[i];
                if (agent == null || !agent.gameObject.activeInHierarchy || seenVehicles.Contains(agent.gameObject))
                {
                    continue;
                }

                string vName = agent.DefinitionSO != null
                    ? agent.DefinitionSO.GetDisplayName(german: false)
                    : (agent.Definition != null ? agent.Definition.DisplayName : agent.gameObject.name);
                results.Add(new MapMarkerData
                {
                    Id = "agent_" + agent.GetInstanceID(),
                    Kind = MapMarkerKind.Vehicle,
                    Label = vName,
                    Subtitle = agent.IsBoarded ? "Driving" : (agent.IsTowing ? "Towing" : "Parked"),
                    WorldPosition = agent.transform.position,
                    YawDeg = agent.transform.eulerAngles.y,
                    IsDynamic = true,
                    IsBoarded = agent.IsBoarded
                });
            }

            // 6. Live bridge status updates for 1400m WorldBiomeMap crossings
            if (provider is WorldBiomeMapDataProvider)
            {
                IReadOnlyList<CrossingInfo> crossings = WorldBiomeMap.Crossings;
                for (int i = 0; i < crossings.Count; i++)
                {
                    CrossingInfo c = crossings[i];
                    RiverBridgeSite site = RiverBridgeSite.Find(c.Id);
                    bool built = site != null && site.IsBuilt;
                    results.Add(new MapMarkerData
                    {
                        Id = "crossing_" + c.Id,
                        Kind = c.IsFord ? MapMarkerKind.Footbridge : MapMarkerKind.StoneBridge,
                        Label = c.Name + (built ? " (Bridge)" : " (Crossing)"),
                        Subtitle = built ? "Bridge Built" : "Needs Bridge",
                        WorldPosition = new Vector3(c.Position.x, c.DeckY, c.Position.y),
                        YawDeg = c.Yaw,
                        IsActiveOrBuilt = built,
                        IsDynamic = true
                    });
                }
            }
        }

        private static bool ContainsNear(List<MapMarkerData> list, Vector3 pos, MapMarkerKind kind, float radius)
        {
            float r2 = radius * radius;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Kind != kind) continue;
                Vector3 d = list[i].WorldPosition - pos;
                if (d.x * d.x + d.z * d.z <= r2) return true;
            }

            return false;
        }
    }

    // -----------------------------------------------------------------------
    // JSON config schemas matching Assets/_Project/Resources/Map/world_map_config.json
    // -----------------------------------------------------------------------

    [Serializable]
    internal sealed class WorldMapConfigRoot
    {
        public int version;
        public BakedMap6144Json bakedMap6144;
        public LegacyMap1400Json legacyMap1400;
    }

    [Serializable]
    internal sealed class BakedMap6144Json
    {
        public float worldSize = 6144f;
        public float originX = -3072f;
        public float originZ = -3072f;
        public float waterY = -4.5f;
        public float minHeightM = -22f;
        public float maxHeightM = 222f;
        public float clearingCenterX = 3f;
        public float clearingCenterZ = -6f;
        public float starterHouseX = -6f;
        public float starterHouseZ = 4f;
        public BakedLandmarkJson[] landmarks;
        public BakedWaterfallJson[] waterfalls;
        public BakedPeakJson[] peaks;
        public BakedLakeJson[] lakes;
        public BakedRiverJson[] rivers;
        public float[] forestRoadXZ;
    }

    [Serializable]
    internal sealed class BakedLakeJson
    {
        public string name;
        public float cx;
        public float cz;
        public float rx;
        public float rz;
        public float angleDeg;
        public float surfaceY;
    }

    [Serializable]
    internal sealed class BakedRiverJson
    {
        public string name;
        public string kind;
        public float w0;
        public float w1;
        public float[] ptsXZ;
    }

    [Serializable]
    internal sealed class BakedLandmarkJson
    {
        public string id;
        public string type;
        public string name;
        public string variant;
        public float x;
        public float z;
        public float groundY;
        public float yawDeg;
    }

    [Serializable]
    internal sealed class BakedWaterfallJson
    {
        public string id;
        public string name;
        public float x;
        public float z;
        public float poolX;
        public float poolZ;
        public float dropM;
    }

    [Serializable]
    internal sealed class BakedPeakJson
    {
        public string name;
        public float x;
        public float z;
        public float peakM;
    }

    [Serializable]
    internal sealed class LegacyMap1400Json
    {
        public float worldSize = 1400f;
        public float originX = -700f;
        public float originZ = -700f;
        public float waterY = -4.5f;
        public float clearingCenterX = 3f;
        public float clearingCenterZ = -6f;
        public float starterHouseX = -6f;
        public float starterHouseZ = 4f;
    }

    public static class WorldMapConfigLoader
    {
        public const string ResourcePath = "Map/world_map_config";
        public const string ReliefBytesResourcePath = "Map/world_relief_257";
        public const string TreeClustersResourcePath = "Map/world_tree_clusters";
        public const string Baked4096AssetPath = "Assets/_Project/Art/UI/Map/WorldMap_4096.png";
        public const string Baked2048AssetPath = "Assets/_Project/Art/UI/Map/WorldMap_2048.png";
        public const string BakedMinimapAssetPath = "Assets/_Project/Art/UI/Map/WorldMap_Minimap_512.png";
        public const string BakedContoursAssetPath = "Assets/_Project/Art/UI/Map/WorldMap_Contours_2048.png";

        internal static WorldMapConfigRoot Load(TextAsset overrideAsset = null)
        {
            TextAsset ta = overrideAsset != null ? overrideAsset : Resources.Load<TextAsset>(ResourcePath);
            if (ta != null && !string.IsNullOrEmpty(ta.text))
            {
                try
                {
                    WorldMapConfigRoot parsed = JsonUtility.FromJson<WorldMapConfigRoot>(ta.text);
                    if (parsed != null) return parsed;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[WorldMapConfigLoader] Failed to parse world_map_config.json: " + ex.Message);
                }
            }

            return new WorldMapConfigRoot
            {
                version = 1,
                bakedMap6144 = new BakedMap6144Json(),
                legacyMap1400 = new LegacyMap1400Json()
            };
        }
    }

    /// <summary>
    /// Map data provider for the 6144m baked world terrain (<c>WorldMap_4096.png</c> + <c>world_map_config.json</c>).
    /// </summary>
    public sealed class BakedJsonMapDataProvider : IMapDataProvider
    {
        private readonly MapTransformConfig _transform;
        private readonly Texture2D _mainTex;
        private readonly Texture2D _miniTex;
        private readonly Texture2D _contourTex;
        private readonly List<MapMarkerData> _landmarks = new List<MapMarkerData>(24);
        private readonly float _heightRangeM = 320f;
        private readonly float _baseOffsetM = 40f;
        private ushort[] _heightSamples;
        private int _heightRes;
        private bool _triedLoadHeight;

        public string ProviderId => "baked_6144";
        public string DisplayTitle => "6,144 m Open World";
        public MapTransformConfig Transform => _transform;
        public Texture2D MainMapTexture => _mainTex;
        public Texture2D MinimapTexture => _miniTex != null ? _miniTex : _mainTex;
        public Texture2D ContourTexture => _contourTex;
        public bool SupportsFogOfWar => WorldFogOfWarSystem.Instance != null;

        public BakedJsonMapDataProvider(
            TextAsset configOverride = null,
            Texture2D mainMapOverride = null,
            Texture2D minimapOverride = null,
            Texture2D contourOverride = null)
        {
            WorldMapConfigRoot root = WorldMapConfigLoader.Load(configOverride);
            BakedMap6144Json b = root.bakedMap6144 ?? new BakedMap6144Json();

            _transform = new MapTransformConfig
            {
                worldSize = b.worldSize,
                originX = b.originX,
                originZ = b.originZ,
                waterY = b.waterY,
                minHeightM = b.minHeightM,
                maxHeightM = b.maxHeightM,
                clearingCenterX = b.clearingCenterX,
                clearingCenterZ = b.clearingCenterZ,
                starterHouseX = b.starterHouseX,
                starterHouseZ = b.starterHouseZ
            };

            _mainTex = mainMapOverride != null ? mainMapOverride : LoadEditorOrNull(WorldMapConfigLoader.Baked4096AssetPath) ?? LoadEditorOrNull(WorldMapConfigLoader.Baked2048AssetPath);
            _miniTex = minimapOverride != null ? minimapOverride : LoadEditorOrNull(WorldMapConfigLoader.BakedMinimapAssetPath) ?? _mainTex;
            _contourTex = contourOverride != null ? contourOverride : LoadEditorOrNull(WorldMapConfigLoader.BakedContoursAssetPath);

            // Camp Hub
            _landmarks.Add(new MapMarkerData
            {
                Id = "camp_hub",
                Kind = MapMarkerKind.CampHub,
                Label = "Base Camp",
                Subtitle = "Starter Clearing",
                WorldPosition = new Vector3(b.starterHouseX, 0f, b.starterHouseZ),
                IsActiveOrBuilt = true
            });

            if (b.landmarks != null)
            {
                for (int i = 0; i < b.landmarks.Length; i++)
                {
                    BakedLandmarkJson lm = b.landmarks[i];
                    if (lm == null) continue;
                    _landmarks.Add(new MapMarkerData
                    {
                        Id = lm.id,
                        Kind = MapMarkerKindFromType(lm.type),
                        Label = lm.name,
                        Subtitle = $"{FormatLandmarkType(lm.type)} · {lm.groundY:+0;-0;0} m",
                        WorldPosition = new Vector3(lm.x, lm.groundY, lm.z),
                        YawDeg = lm.yawDeg,
                        IsActiveOrBuilt = true
                    });
                }
            }

            if (b.waterfalls != null)
            {
                for (int i = 0; i < b.waterfalls.Length; i++)
                {
                    BakedWaterfallJson wf = b.waterfalls[i];
                    if (wf == null) continue;
                    _landmarks.Add(new MapMarkerData
                    {
                        Id = wf.id,
                        Kind = MapMarkerKind.Waterfall,
                        Label = wf.name,
                        Subtitle = $"Waterfall · {wf.dropM:0} m drop",
                        WorldPosition = new Vector3(wf.x, 0f, wf.z),
                        IsActiveOrBuilt = true
                    });
                }
            }

            if (b.peaks != null)
            {
                for (int i = 0; i < b.peaks.Length; i++)
                {
                    BakedPeakJson pk = b.peaks[i];
                    if (pk == null) continue;
                    _landmarks.Add(new MapMarkerData
                    {
                        Id = "peak_" + i,
                        Kind = MapMarkerKind.Peak,
                        Label = pk.name,
                        Subtitle = $"Summit · +{pk.peakM:0} m",
                        WorldPosition = new Vector3(pk.x, pk.peakM, pk.z),
                        IsActiveOrBuilt = true
                    });
                }
            }
        }

        public IReadOnlyList<MapMarkerData> GetStaticLandmarks() => _landmarks;

        public float SampleHeight(float wx, float wz)
        {
            Terrain active = Terrain.activeTerrain;
            if (active != null && active.terrainData != null && active.terrainData.size.x >= 4000f)
            {
                return active.SampleHeight(new Vector3(wx, 0f, wz)) + active.transform.position.y;
            }

            EnsureHeightBytesLoaded();
            if (_heightSamples != null && _heightRes > 1)
            {
                Vector2 uv = _transform.WorldToUv(wx, wz);
                float fx = Mathf.Clamp01(uv.x) * (_heightRes - 1);
                float fz = Mathf.Clamp01(uv.y) * (_heightRes - 1);
                int x = Mathf.Clamp(Mathf.RoundToInt(fx), 0, _heightRes - 1);
                int z = Mathf.Clamp(Mathf.RoundToInt(fz), 0, _heightRes - 1);
                ushort raw = _heightSamples[z * _heightRes + x];
                return (raw / 65535f) * _heightRangeM - _baseOffsetM;
            }

            return 0f;
        }

        public string SampleBiomeName(float wx, float wz)
        {
            float h = SampleHeight(wx, wz);
            if (h <= _transform.waterY) return "Coastal Water";
            if (h >= 146f) return "Alpine Peaks";
            if (h >= 100f) return "Elevated Plateau";
            if (wx < -100f && wz < -300f) return "Ancient Old-Growth";
            if (wx < -200f && wz > 150f) return "Swamp / Moor";
            if (h >= 26f) return "Hilly Hardwood";
            return "Softwood Lowlands";
        }

        private void EnsureHeightBytesLoaded()
        {
            if (_triedLoadHeight) return;
            _triedLoadHeight = true;
            TextAsset bytesAsset = Resources.Load<TextAsset>("Terrain/WorldHeightmap16")
                                   ?? Resources.Load<TextAsset>(WorldMapConfigLoader.ReliefBytesResourcePath);
            if (bytesAsset == null || bytesAsset.bytes == null || bytesAsset.bytes.Length < 8) return;
            byte[] raw = bytesAsset.bytes;
            int count = raw.Length / 2;
            int res = Mathf.RoundToInt(Mathf.Sqrt(count));
            if (res * res != count) return;
            _heightRes = res;
            _heightSamples = new ushort[count];
            Buffer.BlockCopy(raw, 0, _heightSamples, 0, count * 2);
        }

        private static Texture2D LoadEditorOrNull(string assetPath)
        {
#if UNITY_EDITOR
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
#else
            return null;
#endif
        }

        private static MapMarkerKind MapMarkerKindFromType(string t)
        {
            switch (t)
            {
                case "lookout_tower": return MapMarkerKind.LookoutTower;
                case "hunter_cabin": return MapMarkerKind.HunterCabin;
                case "ruined_watchtower": return MapMarkerKind.RuinedWatchtower;
                case "charcoal_kiln_shed": return MapMarkerKind.CharcoalKiln;
                case "stone_cairn": return MapMarkerKind.StoneCairn;
                case "wooden_footbridge": return MapMarkerKind.Footbridge;
                case "stone_bridge": return MapMarkerKind.StoneBridge;
                default: return MapMarkerKind.Custom;
            }
        }

        private static string FormatLandmarkType(string t)
        {
            switch (t)
            {
                case "lookout_tower": return "Lookout Tower";
                case "hunter_cabin": return "Hunter Cabin";
                case "ruined_watchtower": return "Ruined Watchtower";
                case "charcoal_kiln_shed": return "Charcoal Kiln";
                case "stone_cairn": return "Stone Cairn";
                case "wooden_footbridge": return "Footbridge";
                case "stone_bridge": return "Stone Bridge";
                default: return "Landmark";
            }
        }
    }

    /// <summary>
    /// Map data provider for the current 1400m <see cref="WorldBiomeMap"/> valley scene.
    /// Renders a stylized hillshaded + snow + biome + waterway texture plus transparent contour overlay
    /// matching the visual look of the 6144m baked map.
    /// </summary>
    public sealed class WorldBiomeMapDataProvider : IMapDataProvider
    {
        private const int TexSize = 512;

        private static Texture2D _cachedTerrainTex;
        private static Texture2D _cachedContourTex;

        private readonly MapTransformConfig _transform;
        private readonly List<MapMarkerData> _staticLandmarks = new List<MapMarkerData>(16);

        public string ProviderId => "world_biome_1400";
        public string DisplayTitle => "1,400 m Timber Valley";
        public MapTransformConfig Transform => _transform;
        public Texture2D MainMapTexture => EnsureTerrainTexture();
        public Texture2D MinimapTexture => EnsureTerrainTexture();
        public Texture2D ContourTexture => EnsureContourTexture();
        public bool SupportsFogOfWar => WorldFogOfWarSystem.Instance != null;

        public WorldBiomeMapDataProvider(TextAsset configOverride = null)
        {
            WorldMapConfigRoot root = WorldMapConfigLoader.Load(configOverride);
            LegacyMap1400Json l = root.legacyMap1400 ?? new LegacyMap1400Json();
            _transform = new MapTransformConfig
            {
                worldSize = l.worldSize > 1f ? l.worldSize : WorldBiomeMap.TerrainSize,
                originX = l.worldSize > 1f ? l.originX : -WorldBiomeMap.HalfSize,
                originZ = l.worldSize > 1f ? l.originZ : -WorldBiomeMap.HalfSize,
                waterY = l.waterY,
                minHeightM = -10f,
                maxHeightM = 48f,
                clearingCenterX = l.clearingCenterX,
                clearingCenterZ = l.clearingCenterZ,
                starterHouseX = l.starterHouseX,
                starterHouseZ = l.starterHouseZ
            };

            _staticLandmarks.Add(new MapMarkerData
            {
                Id = "camp_hub",
                Kind = MapMarkerKind.CampHub,
                Label = "Base Camp",
                Subtitle = "Starter Clearing",
                WorldPosition = new Vector3(WorldBiomeMap.StarterHouseXz.x, 0f, WorldBiomeMap.StarterHouseXz.y),
                IsActiveOrBuilt = true
            });

            IReadOnlyList<WaterSpotInfo> spots = WorldBiomeMap.WaterSpots;
            for (int i = 0; i < spots.Count; i++)
            {
                WaterSpotInfo ws = spots[i];
                _staticLandmarks.Add(new MapMarkerData
                {
                    Id = "waterspot_" + ws.Id,
                    Kind = ws.HeadDrop > 1.5f ? MapMarkerKind.Waterfall : MapMarkerKind.WaterSpot,
                    Label = ws.Name,
                    Subtitle = ws.HeadDrop > 1.5f ? $"Cascade · {ws.HeadDrop:0.0} m drop" : "Water Spot",
                    WorldPosition = new Vector3(ws.Position.x, ws.SurfaceY, ws.Position.y),
                    IsActiveOrBuilt = true
                });
            }
        }

        public IReadOnlyList<MapMarkerData> GetStaticLandmarks() => _staticLandmarks;

        public float SampleHeight(float wx, float wz) => WorldBiomeMap.SampleHeightMeters(wx, wz);

        public string SampleBiomeName(float wx, float wz) => WorldBiomeMap.BiomeDisplayName(WorldBiomeMap.SamplePrimaryBiome(wx, wz));

        private Texture2D EnsureTerrainTexture()
        {
            if (_cachedTerrainTex != null) return _cachedTerrainTex;
            BuildTextures();
            return _cachedTerrainTex;
        }

        private Texture2D EnsureContourTexture()
        {
            if (_cachedContourTex != null) return _cachedContourTex;
            BuildTextures();
            return _cachedContourTex;
        }

        private void BuildTextures()
        {
            float[,] heights = new float[TexSize, TexSize];
            float size = _transform.worldSize;
            float ox = _transform.originX;
            float oz = _transform.originZ;
            float step = size / (TexSize - 1);

            for (int y = 0; y < TexSize; y++)
            {
                float wz = oz + ((y + 0.5f) / TexSize) * size;
                for (int x = 0; x < TexSize; x++)
                {
                    float wx = ox + ((x + 0.5f) / TexSize) * size;
                    heights[y, x] = WorldBiomeMap.SampleHeightMeters(wx, wz);
                }
            }

            Color32[] pixels = new Color32[TexSize * TexSize];
            Color32[] contourPixels = new Color32[TexSize * TexSize];
            Vector3 sunDir = new Vector3(-0.707f, 0.72f, 0.707f).normalized;

            for (int y = 0; y < TexSize; y++)
            {
                int ym = Mathf.Max(0, y - 1);
                int yp = Mathf.Min(TexSize - 1, y + 1);
                float wz = oz + ((y + 0.5f) / TexSize) * size;
                for (int x = 0; x < TexSize; x++)
                {
                    int xm = Mathf.Max(0, x - 1);
                    int xp = Mathf.Min(TexSize - 1, x + 1);
                    float wx = ox + ((x + 0.5f) / TexSize) * size;

                    float h = heights[y, x];
                    float dhdx = (heights[y, xp] - heights[y, xm]) / (2f * step);
                    float dhdz = (heights[yp, x] - heights[ym, x]) / (2f * step);
                    Vector3 normal = new Vector3(-dhdx, 1f, -dhdz).normalized;
                    float ndotl = Mathf.Clamp01(Vector3.Dot(normal, sunDir));
                    float shade = Mathf.Clamp(0.56f + 0.62f * ndotl, 0.42f, 1.18f);
                    float slopeDeg = Mathf.Acos(Mathf.Clamp(normal.y, -1f, 1f)) * Mathf.Rad2Deg;

                    Color c;
                    bool isWater = WorldBiomeMap.TrySampleWaterSurface(wx, wz, out float surfY);
                    if (isWater)
                    {
                        float depth = Mathf.Clamp01((surfY - h) / 4.5f);
                        c = Color.Lerp(new Color(0.32f, 0.72f, 0.82f, 1f), new Color(0.13f, 0.35f, 0.52f, 1f), depth);
                    }
                    else
                    {
                        BiomeType biome = WorldBiomeMap.SamplePrimaryBiome(wx, wz);
                        c = StylizedBiomeBaseColor(biome, h, slopeDeg);

                        // Subtle road ribbon
                        if (WorldBiomeMap.ForestRoadDistance(wx, wz) < 5.0f)
                        {
                            c = Color.Lerp(c, new Color(0.78f, 0.66f, 0.44f, 1f), 0.82f);
                        }

                        // Blue-grey slate rock cliff & high ridge snow tint
                        float rock = Mathf.Max(Mathf.Clamp01((slopeDeg - 19f) / 12f), Mathf.Clamp01((h - 22f) / 12f) * 0.78f);
                        c = Color.Lerp(c, new Color(0.38f, 0.46f, 0.54f, 1f), rock);

                        float snow = Mathf.Clamp01((h - 30f) / 9f) * (1f - Mathf.Clamp01((slopeDeg - 44f) / 12f));
                        c = Color.Lerp(c, new Color(0.92f, 0.96f, 0.99f, 1f), snow);

                        c *= shade;
                        c.a = 1f;
                    }

                    pixels[y * TexSize + x] = c;

                    // Contours every 5m minor, 20m major for the 1400m relief
                    if (!isWater && y > 0 && x > 0)
                    {
                        int m0 = Mathf.FloorToInt(h / 5f);
                        int mx = Mathf.FloorToInt(heights[y, xm] / 5f);
                        int my = Mathf.FloorToInt(heights[ym, x] / 5f);
                        int M0 = Mathf.FloorToInt(h / 20f);
                        int Mx = Mathf.FloorToInt(heights[y, xm] / 20f);
                        int My = Mathf.FloorToInt(heights[ym, x] / 20f);
                        if (M0 != Mx || M0 != My)
                        {
                            contourPixels[y * TexSize + x] = new Color32(228, 200, 124, 175);
                        }
                        else if (m0 != mx || m0 != my)
                        {
                            contourPixels[y * TexSize + x] = new Color32(14, 24, 18, 110);
                        }
                    }
                }
            }

            _cachedTerrainTex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, true)
            {
                name = "WorldBiome1400MapTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            _cachedTerrainTex.SetPixels32(pixels);
            _cachedTerrainTex.Apply(true, false);

            _cachedContourTex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false)
            {
                name = "WorldBiome1400ContourTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            _cachedContourTex.SetPixels32(contourPixels);
            _cachedContourTex.Apply(false, false);
        }

        private static Color StylizedBiomeBaseColor(BiomeType biome, float height, float slopeDeg)
        {
            switch (biome)
            {
                case BiomeType.StarterClearing: return new Color(0.74f, 0.64f, 0.44f, 1f);
                case BiomeType.SoftwoodLowlands: return new Color(0.45f, 0.65f, 0.28f, 1f);
                case BiomeType.HillyHardwood: return Color.Lerp(new Color(0.46f, 0.62f, 0.28f, 1f), new Color(0.56f, 0.56f, 0.32f, 1f), Mathf.Clamp01((height - 12f) / 16f));
                case BiomeType.SwampMoor: return new Color(0.32f, 0.48f, 0.30f, 1f);
                case BiomeType.StonyRocky: return new Color(0.39f, 0.47f, 0.55f, 1f);
                case BiomeType.AncientForest: return new Color(0.28f, 0.49f, 0.30f, 1f);
                case BiomeType.BurntForest: return new Color(0.25f, 0.23f, 0.22f, 1f);
                case BiomeType.ElevatedPlateau: return new Color(0.42f, 0.54f, 0.36f, 1f);
                default: return new Color(0.24f, 0.56f, 0.70f, 1f);
            }
        }
    }

    public static class MapDataProviderFactory
    {
        public static IMapDataProvider ResolveActiveProvider(
            bool forceBaked6144 = false,
            TextAsset configOverride = null,
            Texture2D bakedMainOverride = null,
            Texture2D bakedMinimapOverride = null,
            Texture2D bakedContourOverride = null)
        {
            Terrain active = Terrain.activeTerrain;
            bool sceneIs6144 = active != null && active.terrainData != null && active.terrainData.size.x >= 4000f;
            if (forceBaked6144 || sceneIs6144)
            {
                BakedJsonMapDataProvider baked = new BakedJsonMapDataProvider(configOverride, bakedMainOverride, bakedMinimapOverride, bakedContourOverride);
                if (baked.MainMapTexture != null)
                {
                    return baked;
                }
            }

            return new WorldBiomeMapDataProvider(configOverride);
        }
    }
}
