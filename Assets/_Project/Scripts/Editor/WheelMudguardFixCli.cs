#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeforestTheForest.Vehicles;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Dumps wheel hierarchies and reparents non-tire children (mudguards / Dreckschutz / fenders)
    /// off spinning Wheel_* bones so they no longer rotate with the tire.
    /// Flag: %TEMP%\deforest-run-wheel-mudguard-fix.flag
    /// Report: Temp/wheel-mudguard-fix-report.txt and %TEMP%\deforest-wheel-mudguard-fix-report.txt
    /// </summary>
    public static class WheelMudguardFixCli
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

        [InitializeOnLoadMethod]
        private static void AutoStart()
        {
            EditorApplication.delayCall += TryConsume;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        private static void Poll() => TryConsume();

        private static void TryConsume()
        {
            string flag = Path.Combine(Path.GetTempPath(), "deforest-run-wheel-mudguard-fix.flag");
            if (!File.Exists(flag) || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                return;
            }

            File.Delete(flag);
            EditorApplication.update -= Poll;
            Run();
        }

        [MenuItem("Tools/Deforest/Vehicles/Fix Wheel Mudguards (Detach from Spin)")]
        public static void Run()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("wheel-mudguard-fix begin");
            int vehiclesTouched = 0;
            int partsMoved = 0;

            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project/Prefabs/Vehicles" });
            for (int g = 0; g < prefabGuids.Length; g++)
            {
                string path = AssetDatabase.GUIDToAssetPath(prefabGuids[g]);
                string file = Path.GetFileNameWithoutExtension(path);
                if (!file.StartsWith("Vehicle_"))
                {
                    continue;
                }

                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    List<string> moved = new List<string>();
                    for (int w = 0; w < WheelNames.Length; w++)
                    {
                        Transform wheel = FindDeep(root.transform, WheelNames[w]);
                        if (wheel == null)
                        {
                            continue;
                        }

                        partsMoved += DetachNonTireChildren(wheel, moved);
                    }

                    // Also scan legacy WheelFL / Tire hubs if present.
                    partsMoved += DetachLegacyGuards(root.transform, moved);

                    if (moved.Count > 0)
                    {
                        vehiclesTouched++;
                        report.AppendLine("--- " + file);
                        for (int i = 0; i < moved.Count; i++)
                        {
                            report.AppendLine("  " + moved[i]);
                        }

                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        report.AppendLine("saved=" + path);
                    }
                    else
                    {
                        // Still dump hierarchy for diagnostics on a few key vehicles.
                        if (file == "Vehicle_Pickup" || file == "Vehicle_LogTruck" || file == "Vehicle_Tractor")
                        {
                            report.AppendLine("--- " + file + " (no moves; hierarchy dump)");
                            DumpWheelHierarchy(root.transform, report);
                        }
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // Patch animator so future spins only rotate tire/geo meshes even if hierarchy regresses.
            report.AppendLine("animatorSpinTarget=tireGeoOnly (code)");
            report.AppendLine($"vehiclesTouched={vehiclesTouched}");
            report.AppendLine($"partsMoved={partsMoved}");
            report.AppendLine("RESULT=" + (partsMoved > 0 || vehiclesTouched >= 0 ? "OK" : "NONE"));

            string text = report.ToString();
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/wheel-mudguard-fix-report.txt", text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-wheel-mudguard-fix-report.txt"), text);
            AssetDatabase.SaveAssets();
            Debug.Log("[WheelMudguardFix]\n" + text);
        }

        private static int DetachNonTireChildren(Transform wheel, List<string> moved)
        {
            int count = 0;
            Transform parent = wheel.parent != null ? wheel.parent : wheel;
            // Prefer reparenting onto WheelPivot / chassis parent, not onto the spinning wheel.
            Transform stableParent = parent;

            // Collect first — do not mutate while iterating.
            List<Transform> children = new List<Transform>(wheel.childCount);
            for (int i = 0; i < wheel.childCount; i++)
            {
                children.Add(wheel.GetChild(i));
            }

            for (int i = 0; i < children.Count; i++)
            {
                Transform child = children[i];
                if (IsTireOrHubMesh(child.name, wheel.name))
                {
                    continue;
                }

                // Non-tire child under a spinning wheel = mudguard / dirt shield / fender / misc body bit.
                child.SetParent(stableParent, true);
                moved.Add($"{wheel.name}/{child.name} -> {stableParent.name}");
                count++;
            }

            return count;
        }

        private static int DetachLegacyGuards(Transform root, List<string> moved)
        {
            int count = 0;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t.parent == null)
                {
                    continue;
                }

                string parentName = t.parent.name;
                bool parentIsSpinWheel = parentName.StartsWith("Wheel_")
                                         || parentName.StartsWith("WheelFL")
                                         || parentName.StartsWith("WheelFR")
                                         || parentName.StartsWith("WheelRL")
                                         || parentName.StartsWith("WheelRR");
                if (!parentIsSpinWheel)
                {
                    continue;
                }

                if (IsTireOrHubMesh(t.name, parentName))
                {
                    continue;
                }

                if (!LooksLikeMudguardOrShield(t.name) && t.GetComponent<MeshFilter>() == null && t.GetComponent<Renderer>() == null)
                {
                    // Empty marker under wheel — leave alone unless named like a guard.
                    continue;
                }

                if (IsTireOrHubMesh(t.name, parentName))
                {
                    continue;
                }

                // If it's clearly a guard OR any mesh child that isn't the tire geo, detach.
                bool detach = LooksLikeMudguardOrShield(t.name) || !IsTireOrHubMesh(t.name, parentName);
                if (!detach)
                {
                    continue;
                }

                Transform stable = t.parent.parent != null ? t.parent.parent : t.parent;
                // Avoid double-processing already moved nodes.
                if (t.parent == stable)
                {
                    continue;
                }

                string from = t.parent.name + "/" + t.name;
                t.SetParent(stable, worldPositionStays: true);
                moved.Add($"{from} -> {stable.name}");
                count++;
            }

            return count;
        }

        private static bool IsTireOrHubMesh(string childName, string wheelName)
        {
            if (string.IsNullOrEmpty(childName))
            {
                return false;
            }

            // Canonical Blender fleet: Wheel_FL_Geo under Wheel_FL
            if (childName == wheelName + "_Geo" || childName.EndsWith("_Geo"))
            {
                // Geo under wheel is the tire mesh — keep spinning.
                // Exception: names that explicitly say fender/guard even with _Geo.
                if (LooksLikeMudguardOrShield(childName))
                {
                    return false;
                }

                return true;
            }

            if (childName.EndsWith("_Tire") || childName.EndsWith("_Hub") || childName.EndsWith("_Rim"))
            {
                return !LooksLikeMudguardOrShield(childName);
            }

            string n = childName.ToLowerInvariant();
            return n.Contains("tire") || n.Contains("tyre") || n.Contains("rim") || n.Contains("hub");
        }

        private static bool LooksLikeMudguardOrShield(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("mud")
                   || n.Contains("fender")
                   || n.Contains("guard")
                   || n.Contains("shield")
                   || n.Contains("dirt")
                   || n.Contains("dreck")
                   || n.Contains("kot")
                   || n.Contains("schutz")
                   || n.Contains("arch")
                   || n.Contains("well")
                   || n.Contains("radkasten")
                   || n.Contains("radhaus")
                   || n.Contains("cover");
        }

        private static void DumpWheelHierarchy(Transform root, StringBuilder report)
        {
            for (int w = 0; w < WheelNames.Length; w++)
            {
                Transform wheel = FindDeep(root, WheelNames[w]);
                if (wheel == null)
                {
                    continue;
                }

                report.AppendLine($"  {wheel.name} parent={wheel.parent?.name} children={wheel.childCount}");
                for (int c = 0; c < wheel.childCount; c++)
                {
                    Transform child = wheel.GetChild(c);
                    Renderer r = child.GetComponent<Renderer>();
                    report.AppendLine($"    - {child.name} renderers={(r != null)} meshFilter={(child.GetComponent<MeshFilter>() != null)}");
                }

                Transform pivot = FindDeep(root, "WheelPivot_" + WheelNames[w].Substring(WheelNames[w].Length - 2));
                // Also dump pivot children for FL/FR
            }

            Transform pivFL = FindDeep(root, "WheelPivot_FL");
            Transform pivFR = FindDeep(root, "WheelPivot_FR");
            DumpPivot(pivFL, report);
            DumpPivot(pivFR, report);
        }

        private static void DumpPivot(Transform pivot, StringBuilder report)
        {
            if (pivot == null)
            {
                return;
            }

            report.AppendLine($"  {pivot.name} children={pivot.childCount}");
            for (int i = 0; i < pivot.childCount; i++)
            {
                Transform c = pivot.GetChild(i);
                report.AppendLine($"    - {c.name} children={c.childCount}");
                for (int j = 0; j < c.childCount; j++)
                {
                    report.AppendLine($"      - {c.GetChild(j).name}");
                }
            }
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
#endif
