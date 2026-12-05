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
        [Tooltip("Hard max draw distance (metres) for terrain trees. Open-world Softwood Lowlands needs far ahead visibility to avoid pop-in.")]
        [Min(80f)] public float maxTreeDrawDistance = 900f;

        [Tooltip("Square zone cell size (metres) for spatial frustum + distance culling of forest trees.")]
        [Range(16f, 80f)] public float treeZoneCellSize = 48f;

        [Tooltip("Renders terrain trees through ForestRenderOptimizer's GPU-instanced zone grid and sets terrain.treeDistance=0 so Unity Terrain skips iterating 47k trees every frame.")]
        public bool useZoneInstancedTreeRenderer = true;

        [Header("Tree LOD Transitions (metres, scaled gently for tall landmark sequoias)")]
        [Tooltip("Full-detail mesh (~6k tris) distance. Keep tight (~25-35m) so only immediate trees pay full detail.")]
        [Range(15f, 60f)] public float lod0MaxDistance = 30f;

        [Tooltip("Mid-detail decimated mesh (~1.1k tris) max distance.")]
        [Range(35f, 220f)] public float lod1MaxDistance = 110f;

        [Tooltip("Low-detail decimated mesh (~260 tris) max distance; beyond this trees switch to LOD3 far impostors.")]
        [Range(75f, 450f)] public float lod2MaxDistance = 280f;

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
        [Range(30f, 160f)] public float smallClutterMaxDistance = 75f;

        [Tooltip("Max distance (metres) for larger undergrowth props (bushes, rocks, stumps, fallen logs).")]
        [Range(60f, 220f)] public float propMaxDistance = 125f;

        [Tooltip("Distance (metres) beyond which undergrowth zone cells are deactivated in Play Mode.")]
        [Range(80f, 240f)] public float undergrowthActiveRadius = 140f;

        [Tooltip("Terrain detail grass distance in metres.")]
        [Range(30f, 150f)] public float terrainDetailDistance = 100f;

        [Tooltip("Terrain detail grass density (0..1).")]
        [Range(0.1f, 1f)] public float terrainDetailDensity = 0.9f;

        [Tooltip("Main camera far clip plane (metres). Keeps distant hills visible through the rainforest mist.")]
        [Range(400f, 3000f)] public float cameraFarClipPlane = 2350f;

        [Tooltip("Camera per-layer spherical cull distance for Layer 9 (Tree), Layer 10 (Log), Layer 11 (Interactable).")]
        public float treeLayerCullDistance = 900f;
        public float logLayerCullDistance = 130f;
        public float interactableLayerCullDistance = 160f;

        [Header("Atmosphere & Fog Coordination")]
        public FogMode fogMode = FogMode.Linear;
        public float fogStartDistance = 240f;
        public float fogEndDistance = 1450f;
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
