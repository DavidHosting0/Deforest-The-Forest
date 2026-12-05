using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Centralized rendering, LOD, shadow, fog, and distance-culling knobs for the jungle forest.
    /// Assigned to <see cref="ForestRenderOptimizer"/> in the VerticalSlice scene (saved at
    /// Assets/_Project/Data/Environment/ForestRenderSettings.asset). Safe defaults apply if unassigned.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest/Environment/Forest Render Settings", fileName = "ForestRenderSettings")]
    public class ForestRenderSettings : ScriptableObject
    {
        [Header("Tree Draw Distance & Zone Grid")]
        [Tooltip("Hard max planar (XZ) draw distance (metres) for terrain trees. Planar so heli altitude does not unload the canopy.")]
        [Min(80f)] public float maxTreeDrawDistance = 2200f;

        [Tooltip("Square zone cell size (metres) for spatial frustum + distance culling of forest trees.")]
        [Range(16f, 80f)] public float treeZoneCellSize = 48f;

        [Tooltip("Renders terrain trees through ForestRenderOptimizer's GPU-instanced zone grid and sets terrain.treeDistance=0 so Unity Terrain skips iterating 47k trees every frame.")]
        public bool useZoneInstancedTreeRenderer = true;

        [Header("Tree LOD Transitions (metres planar XZ, scaled gently for tall landmark sequoias)")]
        [Tooltip("Full-detail mesh (~6k tris) distance. Keep tight (~25-35m) so only immediate trees pay full detail.")]
        [Range(15f, 60f)] public float lod0MaxDistance = 30f;

        [Tooltip("Mid-detail decimated mesh (~1.1k tris) max distance.")]
        [Range(35f, 280f)] public float lod1MaxDistance = 140f;

        [Tooltip("Low-detail decimated mesh (~260 tris) max distance; beyond this trees switch to LOD3 far impostors.")]
        [Range(75f, 700f)] public float lod2MaxDistance = 420f;

        [Tooltip("Enable LOD crossfade dithering on tree prefabs / LODGroups.")]
        public bool lodCrossFadeOnPrefabs = true;

        [Tooltip("Reference height (metres) used to scale LOD distances mildly for giant landmark sequoias.")]
        public float referenceTreeHeight = 9f;

        [Tooltip("Minimum and maximum height multiplier applied to LOD thresholds (protects tall landmark silhouettes without keeping normal trees high-detail).")]
        public float minHeightLodScale = 0.85f;
        public float maxHeightLodScale = 1.75f;

        [Header("Shadows & Quality Tuning")]
        [Tooltip("Only near LOD0 trees cast real-time directional shadows.")]
        public bool lod0CastShadows = true;
        public bool lod1CastShadows = false;
        public bool lod2CastShadows = false;
        public bool lod3CastShadows = false;

        [Tooltip("Runtime QualitySettings.lodBias override (Ultra defaults to 2.0, which doubles LOD distances).")]
        [Range(0.5f, 2f)] public float lodBias = 1.0f;

        [Tooltip("Runtime directional shadow distance in metres (must stay >= 40m for PlayerAvatar).")]
        [Range(40f, 150f)] public float shadowDistance = 58f;

        [Tooltip("Runtime shadow cascades (2 cascades within 58m cuts shadow render passes in half vs 4).")]
        [Range(1, 4)] public int shadowCascades = 2;

        [Header("Undergrowth, Details & Per-Layer Culling")]
        [Tooltip("Max distance (metres) for small ground clutter (grass, ferns, mushrooms, flat plants).")]
        [Range(30f, 220f)] public float smallClutterMaxDistance = 140f;

        [Tooltip("Max distance (metres) for larger undergrowth props (bushes, rocks, stumps, fallen logs).")]
        [Range(60f, 420f)] public float propMaxDistance = 260f;

        [Tooltip("Planar XZ distance (metres) beyond which undergrowth zone cells are deactivated. Anchored to player/vehicle, not chase-cam orbit.")]
        [Range(80f, 600f)] public float undergrowthActiveRadius = 360f;

        [Tooltip("Terrain detail grass distance in metres.")]
        [Range(30f, 220f)] public float terrainDetailDistance = 160f;

        [Tooltip("Terrain detail grass density (0..1).")]
        [Range(0.1f, 1f)] public float terrainDetailDensity = 1f;

        [Tooltip("Main camera far clip plane (metres). Keeps distant hills visible through the rainforest mist.")]
        [Range(400f, 4000f)] public float cameraFarClipPlane = 3200f;

        [Tooltip("Camera per-layer spherical cull for Layer 9 (Tree). Keep >= maxTreeDrawDistance so heli AGL does not spherical-cull GameObject trees.")]
        public float treeLayerCullDistance = 2200f;
        [Tooltip("Layer 10 (Log): felled LogTrunk/LogPiece. Must track tree/heli draw distance — spherical cull at 220m hid trunks right after felling from chase/heli cams.")]
        public float logLayerCullDistance = 2200f;
        public float interactableLayerCullDistance = 280f;

        [Header("Atmosphere & Fog Coordination")]
        public FogMode fogMode = FogMode.Linear;
        public float fogStartDistance = 900f;
        public float fogEndDistance = 3100f;
        [Tooltip("Exp2 fog density (used when fogMode is Exponential/ExponentialSquared).")]
        [Range(0.001f, 0.03f)] public float fogDensity = 0.004f;
        public Color fogColor = new Color(0.68f, 0.81f, 0.90f);

        public static ForestRenderSettings CreateRuntimeFallback()
        {
            ForestRenderSettings fallback = CreateInstance<ForestRenderSettings>();
            fallback.hideFlags = HideFlags.HideAndDontSave;
            return fallback;
        }
    }
}
