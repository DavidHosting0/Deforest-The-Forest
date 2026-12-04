using System;
using UnityEngine;

namespace DeforestTheForest.World
{
    [Serializable]
    public class WorldTrailParams
    {
        [Header("Foot traffic")]
        public float footWearPerSecond = 3.2f;
        public float footStampRadius = 1.6f;

        [Header("Vehicle traffic")]
        public float vehicleWearPerSecondEmpty = 18f;
        public float vehicleWearPerSecondLoaded = 30f;
        public float vehicleStampRadius = 2.8f;
        public float vehicleMinSpeed = 0.8f;

        [Header("Cleared ground (permanent exposure)")]
        public float clearedExposureStrength = 170f;
        public float clearedStampRadius = 5.5f;

        [Header("Painting")]
        [Range(0f, 1f)] public float maxPackedTrailFromWear = 0.92f;
        [Range(0f, 1f)] public float maxBareEarthFromExposure = 0.85f;
        [Range(0f, 1f)] public float bareEarthWearBlend = 0.35f;
        public int maxChunksPerFrame = 2;

        [Header("Gameplay thresholds")]
        [Range(0, 255)] public int wornTrailThreshold = 140;
        public float roadCountsAsTrailRadius = 2.4f;

        [Header("Runtime terrain clone")]
        public float cloneGraceSeconds = 2f;
    }

    [Serializable]
    public class WorldSpeedParams
    {
        [Header("Bridges")]
        public float bridgeFoot = 1.25f;
        public float bridgeVehicle = 1.30f;

        [Header("Worn trails and roads")]
        public float wornTrailFoot = 1.20f;
        public float wornTrailVehicle = 1.25f;

        [Header("Water")]
        public float shallowWaterMinDepth = 0.12f;
        public float fordMaxDepth = 0.65f;
        public float fordFoot = 0.70f;
        public float fordVehicle = 0.55f;
        public float deepWaterDepth = 0.95f;
        public float deepWaterFoot = 0.45f;
        public float deepWaterVehicle = 0.20f;

        [Header("Swamp and moor")]
        public float swampFoot = 0.55f;
        public float swampVehicle = 0.42f;
        public float swampWornTrailMax = 0.95f;

        [Header("Hills and rock")]
        public float steepHillSlopeDegrees = 14f;
        public float steepHillFoot = 0.94f;
        public float steepHillVehicle = 0.85f;
        public float stonyFoot = 0.95f;
        public float stonyVehicle = 0.90f;
    }

    [Serializable]
    public class WorldFogParams
    {
        [Header("Reveal radii (meters)")]
        public float startingRevealRadius = 75f;
        public float playerRadius = 48f;
        public float plateauHeightBonus = 22f;
        public float vehicleRadius = 36f;
        public float machineRadius = 30f;

        [Header("Update")]
        public float updateHz = 4f;

        [Header("Veil")]
        public bool buildVeilMesh = true;
        public float veilHeightAboveTerrain = 10f;
        [Range(16, 128)] public int veilGridCells = 64;
        public Color veilColor = new Color(0.14f, 0.19f, 0.23f, 1f);
        [Range(0f, 1f)] public float veilMaxAlpha = 0.45f;

        [Header("Exploration rewards (XP)")]
        public int xpLowlands = 40;
        public int xpHilly = 90;
        public int xpSwamp = 140;
        public int xpStony = 140;
        public int xpAncient = 220;
        public int xpBurnt = 110;
        public int xpPlateau = 80;
        public int xpRiver = 40;
    }

    [Serializable]
    public class WorldBridgeParams
    {
        public string woodResourceId = "planks";
        public string stoneResourceId = "stone";
        public int woodCost = 12;
        public int stoneCost = 8;
    }

    /// <summary>
    /// Tunable parameters for the world-map overhaul (biomes, rivers, plateaus, trails, fog, bridges).
    /// Defaults match <c>world-map-design.md</c>; the asset is optional and runtime code falls back to defaults.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest/World/Biome Config", fileName = "WorldBiomeConfig")]
    public sealed class WorldBiomeConfigSO : ScriptableObject
    {
        public WorldBiomeParams map = new WorldBiomeParams();
        public WorldTrailParams trail = new WorldTrailParams();
        public WorldSpeedParams speed = new WorldSpeedParams();
        public WorldFogParams fog = new WorldFogParams();
        public WorldBridgeParams bridge = new WorldBridgeParams();

        private static WorldBiomeConfigSO _active;
        private static WorldBiomeConfigSO _fallback;

        /// <summary>Config used by runtime systems. Falls back to an in-memory default instance.</summary>
        public static WorldBiomeConfigSO Active
        {
            get
            {
                if (_active != null)
                {
                    return _active;
                }

                if (_fallback == null)
                {
                    _fallback = CreateInstance<WorldBiomeConfigSO>();
                    _fallback.hideFlags = HideFlags.HideAndDontSave;
                    _fallback.name = "WorldBiomeConfig (defaults)";
                }

                return _fallback;
            }
        }

        public static void SetActive(WorldBiomeConfigSO config)
        {
            _active = config;
            if (config != null)
            {
                config.ApplyToMap();
            }
        }

        /// <summary>Pushes the map parameters into the deterministic <see cref="WorldBiomeMap"/>.</summary>
        public void ApplyToMap()
        {
            WorldBiomeMap.Configure(map);
        }

        private void OnValidate()
        {
            map.riverSubdivisions = Mathf.Clamp(map.riverSubdivisions, 4, 32);
            map.swampPoolCount = Mathf.Clamp(map.swampPoolCount, 0, 48);
            trail.maxChunksPerFrame = Mathf.Clamp(trail.maxChunksPerFrame, 1, 16);
            fog.updateHz = Mathf.Clamp(fog.updateHz, 1f, 15f);
            bridge.woodCost = Mathf.Max(0, bridge.woodCost);
            bridge.stoneCost = Mathf.Max(0, bridge.stoneCost);
        }
    }
}
