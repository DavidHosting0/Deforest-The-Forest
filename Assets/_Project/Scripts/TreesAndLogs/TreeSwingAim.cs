using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Assists close-range axe aiming against both standing trunks and fallen logs ready for bucking.
    /// Respects exact tool reach measured to the trunk surface rather than the tree pivot.
    /// </summary>
    public static class TreeSwingAim
    {
        private static readonly System.Collections.Generic.List<ChopableTree.TrunkCapsule> CapsuleScratch = new System.Collections.Generic.List<ChopableTree.TrunkCapsule>(4);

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
            distance = 0f;
            Transform pivot = tree.TrunkPivot;

            // Tripo variants carry real trunk capsules: aim assist follows those, never the canopy bounds.
            if (tree.TrunkRadius > 0f && tree.GetTrunkCapsules(CapsuleScratch) > 0)
            {
                float best = float.MaxValue;
                for (int i = 0; i < CapsuleScratch.Count; i++)
                {
                    ChopableTree.TrunkCapsule c = CapsuleScratch[i];
                    if (RayCapsule(ray, c.A, c.B, c.Radius + 0.12f, range, out float d) && d < best)
                    {
                        best = d;
                    }
                }

                if (best < float.MaxValue)
                {
                    distance = best;
                    return true;
                }

                return false;
            }

            float height = Mathf.Max(3f, tree.WorldHeight);
            float trunkRadius = Mathf.Clamp(height * 0.055f, 0.38f, 1.05f);

            if (tree.CurrentState == ChopableTree.TreeState.FallenForBucking)
            {
                Vector3 a = pivot.position;
                Vector3 b = pivot.position + pivot.up * (height * 0.78f);
                return RayCapsule(ray, a, b, Mathf.Max(0.45f, trunkRadius * 1.15f), range, out distance);
            }

            Vector3 trunkBase = pivot.position;
            float flatDist = Vector2.Distance(new Vector2(ray.origin.x, ray.origin.z), new Vector2(trunkBase.x, trunkBase.z));
            if (flatDist > range + trunkRadius + 2.5f)
            {
                return false;
            }

            if (RayVerticalCylinder(ray, trunkBase, height * 0.78f, trunkRadius, range, out distance))
            {
                return true;
            }

            // Allow hitting low hanging crown/branches if within actual axe reach.
            Renderer[] renderers = pivot.GetComponentsInChildren<Renderer>();
            bool hasBounds = false;
            Bounds bounds = new Bounds();
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || !renderers[i].enabled) continue;
                if (!hasBounds)
                {
                    bounds = renderers[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            if (!hasBounds)
            {
                return false;
            }

            if (bounds.IntersectRay(ray, out float boxDist) && boxDist >= 0f && boxDist <= range)
            {
                distance = Mathf.Max(0.05f, boxDist);
                return true;
            }

            return false;
        }

        private static bool RayCapsule(Ray ray, Vector3 a, Vector3 b, float radius, float maxDistance, out float distance)
        {
            distance = 0f;
            Vector3 ab = b - a;
            float len = ab.magnitude;
            if (len < 0.01f)
            {
                return false;
            }

            // Sample along the ray analytically by finding closest points between ray and segment AB.
            Vector3 u = ray.direction;
            Vector3 v = ab / len;
            Vector3 w0 = ray.origin - a;
            float bDot = Vector3.Dot(u, v);
            float d = Vector3.Dot(u, w0);
            float e = Vector3.Dot(v, w0);
            float denom = 1f - bDot * bDot;

            float s;
            float t;
            if (denom < 0.0001f)
            {
                s = Mathf.Clamp(-d, 0f, maxDistance);
                t = Mathf.Clamp(e + bDot * s, 0f, len);
            }
            else
            {
                s = (bDot * e - d) / denom;
                t = (e - bDot * d) / denom;
                if (t < 0f)
                {
                    t = 0f;
                    s = -d;
                }
                else if (t > len)
                {
                    t = len;
                    s = Vector3.Dot(u, b - ray.origin);
                }

                s = Mathf.Clamp(s, 0f, maxDistance);
                t = Mathf.Clamp(Vector3.Dot(v, (ray.origin + u * s) - a), 0f, len);
            }

            Vector3 pRay = ray.origin + u * s;
            Vector3 pSeg = a + v * t;
            float distSq = (pRay - pSeg).sqrMagnitude;
            if (distSq > radius * radius)
            {
                return false;
            }

            // Surface distance is closer than axis point by the chord inside the cylinder.
            float surfaceOffset = Mathf.Sqrt(Mathf.Max(0f, radius * radius - distSq));
            float hitDist = Mathf.Max(0.05f, s - surfaceOffset);
            if (hitDist > maxDistance)
            {
                return false;
            }

            distance = hitDist;
            return true;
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
                    || (flatDir.sqrMagnitude > 0.0001f && Vector3.Dot(flatDir.normalized, toAxis.normalized) >= 0.2f);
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

            return false;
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
