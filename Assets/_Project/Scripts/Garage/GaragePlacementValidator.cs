using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.World;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Terrain alignment and collision rules for placing a garage. Samples a height grid over the footprint, rejects deep water,
    /// large height spans, blocking colliders (rocks, buildings, other garages) and overlapping garages.
    /// </summary>
    public static class GaragePlacementValidator
    {
        public const float MaxHeightSpan = 1.0f;
        public const float GarageMargin = 2f;
        private const int GridX = 9;
        private const int GridZ = 5;
        private const float ClearanceAboveGround = 0.7f;
        private const float ClearanceHeight = 10f;

        private static readonly Collider[] Buffer = new Collider[64];

        public struct Result
        {
            public bool Valid;
            public string Reason;
            public float GroundY;
            public float HeightSpan;
        }

        public static Result Evaluate(Vector3 hitPoint, float yawDegrees, Transform ignoreRoot = null)
        {
            Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            float minH = float.MaxValue;
            float maxH = float.MinValue;
            Vector3 size = GarageLayout.FootprintSize;
            Vector3 center = GarageLayout.FootprintCenter;
            bool water = false;

            for (int ix = 0; ix < GridX; ix++)
            {
                for (int iz = 0; iz < GridZ; iz++)
                {
                    Vector3 local = center + new Vector3(
                        (ix / (GridX - 1f) - 0.5f) * size.x,
                        0f,
                        (iz / (GridZ - 1f) - 0.5f) * size.z);
                    Vector3 world = hitPoint + rotation * local;
                    float h = WorldTerrainQuery.GetGroundHeight(world.x, world.z);
                    minH = Mathf.Min(minH, h);
                    maxH = Mathf.Max(maxH, h);
                    if (WorldTerrainQuery.IsDeepWaterBlocked(new Vector3(world.x, h, world.z)))
                    {
                        water = true;
                    }
                }
            }

            Result result = new Result { Valid = false, GroundY = maxH - 0.02f, HeightSpan = maxH - minH };
            if (water)
            {
                result.Reason = "Zu nah am Wasser.";
                return result;
            }

            if (result.HeightSpan > MaxHeightSpan)
            {
                result.Reason = $"Gelaende zu uneben ({result.HeightSpan:0.0} m Hoehenunterschied, max {MaxHeightSpan:0.0} m).";
                return result;
            }

            Vector3 pivot = new Vector3(hitPoint.x, result.GroundY, hitPoint.z);
            for (int i = 0; i < PlaceableGarage.All.Count; i++)
            {
                PlaceableGarage other = PlaceableGarage.All[i];
                if (other == null || (ignoreRoot != null && other.transform.IsChildOf(ignoreRoot)))
                {
                    continue;
                }

                if (FootprintsOverlap(pivot, yawDegrees, other.transform.position, other.transform.eulerAngles.y, GarageMargin))
                {
                    result.Reason = "Ueberschneidet eine andere Garage.";
                    return result;
                }
            }

            Vector3 boxCenter = pivot + rotation * center + Vector3.up * (ClearanceAboveGround + ClearanceHeight * 0.5f);
            Vector3 half = new Vector3(size.x * 0.5f - 1f, ClearanceHeight * 0.5f, size.z * 0.5f - 1f);
            int count = Physics.OverlapBoxNonAlloc(boxCenter, half, Buffer, rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider col = Buffer[i];
                if (col == null || IsIgnored(col, ignoreRoot))
                {
                    continue;
                }

                result.Reason = "Im Weg: " + col.name;
                return result;
            }

            result.Valid = true;
            result.Reason = string.Empty;
            return result;
        }

        private static bool IsIgnored(Collider col, Transform ignoreRoot)
        {
            if (col is TerrainCollider)
            {
                return true;
            }

            if (ignoreRoot != null && col.transform.IsChildOf(ignoreRoot))
            {
                return true;
            }

            return col.GetComponentInParent<FirstPersonController>() != null
                || col.GetComponentInParent<VehicleAgent>() != null
                || col.GetComponentInParent<CharacterController>() != null;
        }

        /// <summary>Separating-axis test of two garage footprints (oriented rectangles in XZ), grown by <paramref name="margin"/>.</summary>
        public static bool FootprintsOverlap(Vector3 originA, float yawA, Vector3 originB, float yawB, float margin)
        {
            Vector3 size = GarageLayout.FootprintSize;
            Vector2 halfA = new Vector2(size.x * 0.5f + margin, size.z * 0.5f + margin);
            Vector2 halfB = new Vector2(size.x * 0.5f, size.z * 0.5f);
            Quaternion rotA = Quaternion.Euler(0f, yawA, 0f);
            Quaternion rotB = Quaternion.Euler(0f, yawB, 0f);
            Vector3 centerA = originA + rotA * GarageLayout.FootprintCenter;
            Vector3 centerB = originB + rotB * GarageLayout.FootprintCenter;
            Vector3 delta = centerB - centerA;

            Vector3[] axes = { rotA * Vector3.right, rotA * Vector3.forward, rotB * Vector3.right, rotB * Vector3.forward };
            for (int i = 0; i < axes.Length; i++)
            {
                Vector3 axis = axes[i];
                float ra = halfA.x * Mathf.Abs(Vector3.Dot(axis, rotA * Vector3.right)) + halfA.y * Mathf.Abs(Vector3.Dot(axis, rotA * Vector3.forward));
                float rb = halfB.x * Mathf.Abs(Vector3.Dot(axis, rotB * Vector3.right)) + halfB.y * Mathf.Abs(Vector3.Dot(axis, rotB * Vector3.forward));
                if (Mathf.Abs(Vector3.Dot(delta, axis)) > ra + rb)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
