using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Metadata baked onto every Tripo tree variant prefab (see TreeVariantBuilder).
    /// Prefabs are authored in real metres, so terrain instance scale is a plain 0.85..1.2 jitter multiplier.
    /// </summary>
    public class TreeVariantInfo : MonoBehaviour
    {
        [SerializeField] private string treeId;
        [SerializeField] private string palette;
        [Tooltip("Height of the prefab at scale 1 (metres).")]
        [SerializeField] private float heightMeters = 8f;
        [Tooltip("Representative trunk radius at scale 1 (metres), from the collider spec.")]
        [SerializeField] private float trunkRadiusMeters = 0.6f;
        [Tooltip("Height of the trunk below the canopy at scale 1 (metres).")]
        [SerializeField] private float trunkHeightMeters = 2.5f;

        public string TreeId => treeId;
        public string Palette => palette;
        public float HeightMeters => heightMeters;
        public float TrunkRadiusMeters => trunkRadiusMeters;
        public float TrunkHeightMeters => trunkHeightMeters;

        public void Configure(string id, string paletteName, float height, float trunkRadius, float trunkHeight)
        {
            treeId = id;
            palette = paletteName;
            heightMeters = height;
            trunkRadiusMeters = trunkRadius;
            trunkHeightMeters = trunkHeight;
        }
    }
}
