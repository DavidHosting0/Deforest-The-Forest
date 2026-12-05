using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Detaches mudguard / fender / dirt-shield geometry from spinning wheel transforms.
    /// Only reparents <b>named</b> child transforms (Mudguard / Fender / Dreckschutz / …).
    /// Mesh-island splitting is intentionally disabled: Tripo Wheel_*_Geo tires are hard-edged
    /// with hundreds of disconnected islands (tread/sidewall/hub fragments). Treating those as
    /// mudflaps left only a partial tread ring spinning and floating “transparent” tire pieces.
    /// </summary>
    public static class VehicleWheelMudguardDetacher
    {
        private static readonly string[] WheelNames =
        {
            "Wheel_FL", "Wheel_FR",
            "Wheel_RL", "Wheel_RR",
            "Wheel_RL2", "Wheel_RR2",
            "Wheel_RL3", "Wheel_RR3",
            "Wheel_RL4", "Wheel_RR4",
            "Wheel_RL5", "Wheel_RR5"
        };

        private static readonly string[] StableParentNames =
        {
            "Chassis", "Body", "Cab", "VisualRoot", "Model"
        };

        public static int DetachAll(Transform vehicleRoot, List<string> report = null)
        {
            if (vehicleRoot == null)
            {
                return 0;
            }

            Transform stableRoot = FindStableParent(vehicleRoot);
            int moved = 0;

            // Pass 1: named mudguard / shield transforms anywhere under a wheel or its Geo.
            Transform[] all = vehicleRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t.parent == null)
                {
                    continue;
                }

                if (!IsUnderWheelSpinHierarchy(t, out Transform wheelBone))
                {
                    continue;
                }

                // Named guards only — never move anonymous mesh children (tire/hub fragments).
                if (!LooksLikeMudguardOrShield(t.name))
                {
                    continue;
                }

                if (IsTireOrHubName(t.name, wheelBone != null ? wheelBone.name : t.parent.name))
                {
                    continue;
                }

                if (IsPrimaryWheelGeo(t, wheelBone))
                {
                    continue;
                }

                Transform dest = ResolveStableForWheel(wheelBone, stableRoot);
                if (t.parent == dest)
                {
                    continue;
                }

                string from = t.parent.name + "/" + t.name;
                t.SetParent(dest, true);
                moved++;
                report?.Add($"reparent {from} -> {dest.name}");
            }

            // Pass 2 (mesh-island peel) removed — see class summary. Named children only.
            return moved;
        }

        private static bool IsUnderWheelSpinHierarchy(Transform t, out Transform wheelBone)
        {
            wheelBone = null;
            Transform p = t;
            while (p != null)
            {
                for (int i = 0; i < WheelNames.Length; i++)
                {
                    if (p.name == WheelNames[i])
                    {
                        wheelBone = p;
                        return t != p; // only descendants, not the bone itself
                    }
                }

                if (p.name.EndsWith("_Geo", System.StringComparison.Ordinal)
                    && p.name.StartsWith("Wheel_", System.StringComparison.Ordinal))
                {
                    // Descendant of a Geo under a wheel — keep walking for bone name.
                }

                p = p.parent;
            }

            return false;
        }

        private static bool IsPrimaryWheelGeo(Transform t, Transform wheelBone)
        {
            if (wheelBone == null)
            {
                return false;
            }

            return t.name == wheelBone.name + "_Geo" || t.name == "Wheel_Geo";
        }

        private static Transform ResolveStableForWheel(Transform wheelBone, Transform fallback)
        {
            if (wheelBone != null)
            {
                // Prefer WheelPivot parent so front mudguards still steer with the knuckle,
                // but never parent onto the spinning Wheel_* bone itself.
                Transform pivot = wheelBone.parent;
                if (pivot != null && pivot.name.StartsWith("WheelPivot_", System.StringComparison.Ordinal))
                {
                    return pivot;
                }

                if (pivot != null && pivot != wheelBone)
                {
                    return pivot;
                }
            }

            return fallback;
        }

        private static Transform FindStableParent(Transform root)
        {
            for (int i = 0; i < StableParentNames.Length; i++)
            {
                Transform t = FindDeep(root, StableParentNames[i]);
                if (t != null)
                {
                    return t;
                }
            }

            return root;
        }

        private static bool IsTireOrHubName(string childName, string wheelName)
        {
            if (string.IsNullOrEmpty(childName))
            {
                return false;
            }

            if (childName == wheelName + "_Geo" || childName == "Wheel_Geo" || childName.EndsWith("_Geo"))
            {
                return !LooksLikeMudguardOrShield(childName);
            }

            if (childName.EndsWith("_Tire") || childName.EndsWith("_Hub") || childName.EndsWith("_Rim")
                || childName.EndsWith("_Tire_Mesh") || childName.EndsWith("_Hub_Mesh"))
            {
                return !LooksLikeMudguardOrShield(childName);
            }

            string n = childName.ToLowerInvariant();
            return n.Contains("tire") || n.Contains("tyre") || n.Contains("rim") || n.Contains("hub");
        }

        public static bool LooksLikeMudguardOrShield(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            string n = name.ToLowerInvariant();
            return n.Contains("mud")
                   || n.Contains("fender")
                   || n.Contains("guard")
                   || n.Contains("shield")
                   || n.Contains("dirt")
                   || n.Contains("dreck")
                   || n.Contains("kot")
                   || n.Contains("schutz")
                   || n.Contains("flap")
                   || n.Contains("radkasten")
                   || n.Contains("radhaus")
                   || n.Contains("wheelarch")
                   || n.Contains("wheel_arch")
                   || (n.Contains("arch") && (n.Contains("wheel") || n.Contains("tire")))
                   || n.Contains("cover");
        }

        private static Transform FindDeep(Transform root, string exactName)
        {
            if (root.name == exactName)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), exactName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
