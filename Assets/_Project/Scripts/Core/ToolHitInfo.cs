using UnityEngine;

namespace DeforestTheForest.Core
{
    public enum ToolCategory
    {
        Axe = 0,
        Debarker = 1,
        Saw = 2,
        /// <summary>Bare-hands punch chop. Weak early-game fallback before buying an axe.</summary>
        Hands = 3
    }

    public struct ToolHitInfo
    {
        public GameObject Instigator;
        public ToolCategory Category;
        public float Power;
        public bool IsCritical;
        public Vector3 HitPoint;
        public Vector3 HitNormal;
        public Vector3 HitDirection;
        public int ToolTier;
    }
}
