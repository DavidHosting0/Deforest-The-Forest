using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// A standing tree's collider is only a thin trunk. This treats the whole crown and trunk as the target.
    /// </summary>
    public static class TreeSwingAim
    {
        public static bool TryFind(Ray ray, float range, out ChopableTree tree, out float distance)
        {
            tree = null;
            distance = range;
            ChopableTree[] trees = Object.FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
            bool found = false;
            for (int i = 0; i < trees.Length; i++)
            {
                ChopableTree candidate = trees[i];
                if (candidate == null || !candidate.CanBeChopped)
                {
                    continue;
                }

                if (!Intersects(ray, candidate, range, out float hitDistance))
                {
                    continue;
                }

                if (!found || hitDistance < distance)
                {
                    tree = candidate;
                    distance = hitDistance;
                    found = true;
                }
            }

            return found;
        }

        private static bool Intersects(Ray ray, ChopableTree tree, float range, out float distance)
        {
            Renderer[] renderers = tree.GetComponentsInChildren<Renderer>();
            bool hasBounds = false;
            Bounds bounds = new Bounds();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds)
            {
                distance = 0f;
                return false;
            }

            float reach = Mathf.Max(bounds.extents.x, bounds.extents.z);
            float trunkRadius = Mathf.Clamp(reach * 0.18f, 1.05f, 2f);
            Vector3 trunkBase = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            if (RayVerticalCylinder(ray, trunkBase, bounds.size.y * 0.72f, trunkRadius, range, out distance))
            {
                return true;
            }

            Vector3 crown = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.7f, bounds.center.z);
            float crownRadius = Mathf.Max(1.4f, reach);
            return RaySphere(ray, crown, crownRadius, range, out distance);
        }

        private static bool RaySphere(Ray ray, Vector3 center, float radius, float maxDistance, out float distance)
        {
            Vector3 offset = ray.origin - center;
            float along = Vector3.Dot(offset, ray.direction);
            float closest = offset.sqrMagnitude - radius * radius;
            float discriminant = along * along - closest;
            if (discriminant < 0f)
            {
                distance = 0f;
                return false;
            }

            if (closest <= 0f)
            {
                Vector3 toCenter = center - ray.origin;
                if (toCenter.sqrMagnitude > 0.0001f && Vector3.Dot(ray.direction, toCenter.normalized) < 0.25f)
                {
                    distance = 0f;
                    return false;
                }

                distance = 0.05f;
                return true;
            }

            distance = -along - Mathf.Sqrt(discriminant);
            return distance >= 0f && distance <= maxDistance;
        }

        private static bool RayVerticalCylinder(Ray ray, Vector3 bottom, float height, float radius, float maxDistance, out float distance)
        {
            Vector3 origin = ray.origin;
            Vector3 direction = ray.direction;
            float dx = origin.x - bottom.x;
            float dz = origin.z - bottom.z;
            float a = direction.x * direction.x + direction.z * direction.z;
            float b = 2f * (dx * direction.x + dz * direction.z);
            float c = dx * dx + dz * dz - radius * radius;
            float minY = bottom.y;
            float maxY = bottom.y + height;

            if (a < 0.0001f)
            {
                if (c > 0f)
                {
                    distance = 0f;
                    return false;
                }

                return RayHitsYSlab(origin.y, direction.y, minY, maxY, maxDistance, out distance);
            }

            float discriminant = b * b - 4f * a * c;
            if (discriminant < 0f)
            {
                distance = 0f;
                return false;
            }

            float root = Mathf.Sqrt(discriminant);
            float near = (-b - root) / (2f * a);
            float far = (-b + root) / (2f * a);
            if (c <= 0f)
            {
                Vector3 toAxis = new Vector3(bottom.x - origin.x, 0f, bottom.z - origin.z);
                Vector3 flatDir = new Vector3(direction.x, 0f, direction.z);
                bool lookingAtTrunk = toAxis.sqrMagnitude < 0.04f
                    || (flatDir.sqrMagnitude > 0.0001f && Vector3.Dot(flatDir.normalized, toAxis.normalized) >= 0.25f);
                near = lookingAtTrunk ? 0.05f : -1f;
            }

            if (Accept(origin, direction, near, minY, maxY, maxDistance, out distance))
            {
                return true;
            }

            if (Accept(origin, direction, far, minY, maxY, maxDistance, out distance))
            {
                return true;
            }

            if (RayHitsDisk(ray, new Vector3(bottom.x, minY, bottom.z), radius, maxDistance, out distance))
            {
                return true;
            }

            return RayHitsDisk(ray, new Vector3(bottom.x, maxY, bottom.z), radius, maxDistance, out distance);
        }

        private static bool Accept(Vector3 origin, Vector3 direction, float t, float minY, float maxY, float maxDistance, out float distance)
        {
            if (t < 0f || t > maxDistance)
            {
                distance = 0f;
                return false;
            }

            float y = origin.y + direction.y * t;
            if (y < minY || y > maxY)
            {
                distance = 0f;
                return false;
            }

            distance = Mathf.Max(0.05f, t);
            return true;
        }

        private static bool RayHitsDisk(Ray ray, Vector3 center, float radius, float maxDistance, out float distance)
        {
            if (Mathf.Abs(ray.direction.y) < 0.0001f)
            {
                distance = 0f;
                return false;
            }

            distance = (center.y - ray.origin.y) / ray.direction.y;
            if (distance < 0f || distance > maxDistance)
            {
                return false;
            }

            Vector3 point = ray.GetPoint(distance);
            float flat = (point.x - center.x) * (point.x - center.x) + (point.z - center.z) * (point.z - center.z);
            return flat <= radius * radius;
        }

        private static bool RayHitsYSlab(float originY, float directionY, float minY, float maxY, float maxDistance, out float distance)
        {
            if (originY >= minY && originY <= maxY)
            {
                distance = 0.05f;
                return true;
            }

            if (Mathf.Abs(directionY) < 0.0001f)
            {
                distance = 0f;
                return false;
            }

            float target = directionY > 0f ? minY : maxY;
            distance = (target - originY) / directionY;
            return distance >= 0f && distance <= maxDistance;
        }
    }
}
