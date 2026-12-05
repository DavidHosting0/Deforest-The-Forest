using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch: Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod DeforestTheForest.EditorTools.FactoryBuildModeVerifyCli.RunBatch -logFile Logs/factory-build-mode-verify.log
    /// </summary>
    public static class FactoryBuildModeVerifyCli
    {
        public static void RunBatch()
        {
            int errors = 0;
            try
            {
                if (EditorApplication.isPlaying)
                {
                    EditorApplication.isPlaying = false;
                }

                FactoryBuildCatalogBuilder.Build();
                FactoryBuildCatalogSO catalog = AssetDatabase.LoadAssetAtPath<FactoryBuildCatalogSO>(
                    "Assets/_Project/Data/Factory/FactoryBuildCatalog.asset");
                if (catalog == null || catalog.Entries == null || catalog.Entries.Count == 0)
                {
                    Debug.LogError("[FactoryBuildModeVerify] Catalog asset missing or empty.");
                    errors++;
                }
                else
                {
                    errors += CheckEntry(catalog, "entrinder", expectParts: true);
                    errors += CheckEntry(catalog, "stammzerteiler", expectParts: true);
                }

                errors += SmokeVisual("entrinder", "DebarkRing", "Roller_0", catalog);
                errors += SmokeVisual("stammzerteiler", "SawBlade", "Roller_0", catalog);
                errors += AssertNoDemoLogs("entrinder", new[] { "InLogBark", "OutLogClean", "BarkPile" });
                errors += AssertNoDemoLogs("stammzerteiler", new[] { "InTrunk", "OutPiece0", "OutPiece1" });

                if (Type.GetType("DeForest.Factory.FactoryBuildModeUI") == null)
                {
                    Debug.LogError("[FactoryBuildModeVerify] FactoryBuildModeUI type missing.");
                    errors++;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[FactoryBuildModeVerify] Exception: " + ex);
                errors++;
            }

            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }

        private static int CheckEntry(FactoryBuildCatalogSO catalog, string id, bool expectParts)
        {
            FactoryBuildCatalogEntrySO entry = catalog.Find(id);
            if (entry == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Entry missing: " + id);
                return 1;
            }

            if (expectParts && !entry.motion.HasParts)
            {
                Debug.LogError("[FactoryBuildModeVerify] motion.rotatingParts empty: " + id);
                return 1;
            }

            Debug.Log(
                "[FactoryBuildModeVerify] " + id + " ok cost=" + entry.basePurchaseCost +
                " kW=" + entry.powerKw +
                " parts=" + (entry.motion.rotatingParts != null ? entry.motion.rotatingParts.Length : 0) +
                " preview=" + (entry.previewSprite != null));
            return 0;
        }

        private static int SmokeVisual(string machineId, string nodeA, string nodeB, FactoryBuildCatalogSO catalog)
        {
            GameObject go = new GameObject(machineId + "_MotionSmoke");
            try
            {
                FactoryMachineVisualFactory.BuildInto(go, machineId);
                FactoryMachineRotatingParts motion =
                    FactoryMachineMotion.ApplyForMachineId(go, machineId, null, catalog, true);
                if (motion == null)
                {
                    Debug.LogError("[FactoryBuildModeVerify] Motion apply null: " + machineId);
                    return 1;
                }

                if (FindDeep(go.transform, nodeA) == null || FindDeep(go.transform, nodeB) == null)
                {
                    Debug.LogError("[FactoryBuildModeVerify] Missing nodes " + nodeA + "/" + nodeB + " on " + machineId);
                    return 1;
                }

                Debug.Log("[FactoryBuildModeVerify] Visual+motion OK: " + machineId);
                return 0;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static int AssertNoDemoLogs(string machineId, string[] forbiddenNames)
        {
            GameObject go = new GameObject(machineId + "_NoLogs");
            try
            {
                FactoryMachineVisualFactory.BuildInto(go, machineId);
                for (int i = 0; i < forbiddenNames.Length; i++)
                {
                    if (FindDeep(go.transform, forbiddenNames[i]) != null)
                    {
                        Debug.LogError(
                            "[FactoryBuildModeVerify] Demo log/prop still on machine: " +
                            machineId + "/" + forbiddenNames[i]);
                        return 1;
                    }
                }

                Debug.Log("[FactoryBuildModeVerify] No demo logs on " + machineId);
                return 0;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindDeep(root.GetChild(i), name);
                if (hit != null) return hit;
            }

            return null;
        }
    }
}
