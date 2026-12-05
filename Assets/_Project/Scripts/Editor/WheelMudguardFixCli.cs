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
    /// Reparents named mudguards / Kotfänger / dirt shields off spinning wheel transforms onto
    /// chassis/pivot for every Vehicle_* prefab. Mesh-island peeling is disabled (it shredded
    /// Tripo Wheel_*_Geo tires). Also dumps live scene vehicles when present.
    /// Flag: %TEMP%\deforest-run-wheel-mudguard-fix.flag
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
                    int n = VehicleWheelMudguardDetacher.DetachAll(root.transform, moved);
                    DumpWheelHierarchy(root.transform, report, file);

                    if (n > 0 || moved.Count > 0)
                    {
                        vehiclesTouched++;
                        partsMoved += n;
                        report.AppendLine("--- " + file + " moved=" + n);
                        for (int i = 0; i < moved.Count; i++)
                        {
                            report.AppendLine("  " + moved[i]);
                        }

                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        report.AppendLine("saved=" + path);
                    }
                    else
                    {
                        report.AppendLine("--- " + file + " (no detachable islands / children)");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // Live scene instances (domain reload / play setup)
            VehicleAnimatorController[] live = Object.FindObjectsByType<VehicleAnimatorController>(FindObjectsSortMode.None);
            report.AppendLine("liveAnimators=" + live.Length);
            for (int i = 0; i < live.Length; i++)
            {
                List<string> moved = new List<string>();
                int n = VehicleWheelMudguardDetacher.DetachAll(live[i].transform, moved);
                partsMoved += n;
                if (n > 0)
                {
                    vehiclesTouched++;
                    report.AppendLine("--- LIVE " + live[i].name + " moved=" + n);
                    for (int m = 0; m < moved.Count; m++)
                    {
                        report.AppendLine("  " + moved[m]);
                    }

                    EditorUtility.SetDirty(live[i].gameObject);
                }
            }

            report.AppendLine("runtimeDetachOnCacheRig=true");
            report.AppendLine("meshIslandPeel=disabled");
            report.AppendLine($"vehiclesTouched={vehiclesTouched}");
            report.AppendLine($"partsMoved={partsMoved}");
            report.AppendLine("RESULT=" + (partsMoved > 0 ? "OK" : "OK_NAMED_ONLY_NO_MESH_ISLAND_PEEL"));

            string text = report.ToString();
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/wheel-mudguard-fix-report.txt", text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "deforest-wheel-mudguard-fix-report.txt"), text);
            AssetDatabase.SaveAssets();
            Debug.Log("[WheelMudguardFix]\n" + text);
        }

        private static void DumpWheelHierarchy(Transform root, StringBuilder report, string file)
        {
            report.AppendLine("  dump " + file);
            for (int w = 0; w < WheelNames.Length; w++)
            {
                Transform wheel = FindDeep(root, WheelNames[w]);
                if (wheel == null)
                {
                    continue;
                }

                MeshFilter mf = wheel.GetComponent<MeshFilter>();
                MeshFilter geoMf = null;
                Transform geo = wheel.Find(wheel.name + "_Geo");
                if (geo != null)
                {
                    geoMf = geo.GetComponent<MeshFilter>();
                }

                if (geoMf == null)
                {
                    geoMf = wheel.GetComponentInChildren<MeshFilter>(true);
                }

                string meshName = geoMf != null && geoMf.sharedMesh != null ? geoMf.sharedMesh.name : "none";
                int verts = geoMf != null && geoMf.sharedMesh != null ? geoMf.sharedMesh.vertexCount : 0;
                report.AppendLine($"    {wheel.name} parent={wheel.parent?.name} children={wheel.childCount} mesh={meshName} verts={verts} readable={(geoMf != null && geoMf.sharedMesh != null && geoMf.sharedMesh.isReadable)}");
                for (int c = 0; c < wheel.childCount; c++)
                {
                    Transform child = wheel.GetChild(c);
                    report.AppendLine($"      - {child.name} mf={(child.GetComponent<MeshFilter>() != null)}");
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
