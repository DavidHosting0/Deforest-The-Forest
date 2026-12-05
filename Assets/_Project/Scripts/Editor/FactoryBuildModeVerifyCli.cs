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

                errors += SmokeVisual("entrinder", "Roller_01", "Roller_04", catalog);
                errors += SmokeVisual("stammzerteiler", "SawBlade", "Rollers", catalog);
                errors += AssertNoDemoLogs("entrinder", new[] { "InLogBark", "OutLogClean", "BarkPile" });
                errors += AssertNoDemoLogs("stammzerteiler", new[] { "InTrunk", "OutPiece0", "OutPiece1" });
                errors += AssertEntrinderTripoPrefab();
                errors += AssertStammzerteilerTripoPrefab();

                // Touch the Bau-UI type so deleting it fails this editor assembly at compile time.
                _ = typeof(FactoryBuildModeUI).FullName;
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

        private static int AssertEntrinderTripoPrefab()
        {
            GameObject prefab = Resources.Load<GameObject>("Machines/Machine_Entrinder");
            if (prefab == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Resources/Machines/Machine_Entrinder missing.");
                return 1;
            }

            BoxCollider box = prefab.GetComponent<BoxCollider>();
            if (box == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Entrinder prefab has no BoxCollider.");
                return 1;
            }

            int rollers = 0;
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Roller_0", StringComparison.Ordinal))
                {
                    rollers++;
                }
            }

            if (rollers < 4)
            {
                Debug.LogError("[FactoryBuildModeVerify] Entrinder Tripo rollers expected >=4, got " + rollers);
                return 1;
            }

            // Prefer visual size (~6×2.28×2.69); allow small import drift.
            Vector3 size = box.size;
            if (size.x < 5.5f || size.x > 6.5f || size.y < 2.0f || size.y > 2.6f || size.z < 2.4f || size.z > 3.0f)
            {
                Debug.LogError("[FactoryBuildModeVerify] Entrinder collider size off: " + size);
                return 1;
            }

            Sprite preview = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_Project/Art/Models/Machines/Entrinder/Entrinder_preview.png");
            if (preview == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Entrinder_preview.png sprite missing.");
                return 1;
            }

            Debug.Log(
                "[FactoryBuildModeVerify] Entrinder Tripo prefab OK size=" + size +
                " rollers=" + rollers + " preview=" + preview.name);
            return 0;
        }

        private static int AssertStammzerteilerTripoPrefab()
        {
            GameObject prefab = Resources.Load<GameObject>("Machines/Machine_Stammzerteiler");
            if (prefab == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Resources/Machines/Machine_Stammzerteiler missing.");
                return 1;
            }

            BoxCollider box = prefab.GetComponent<BoxCollider>();
            if (box == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Stammzerteiler prefab has no BoxCollider.");
                return 1;
            }

            if (FindDeep(prefab.transform, "SawBlade") == null || FindDeep(prefab.transform, "Rollers") == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] Stammzerteiler missing SawBlade/Rollers nodes.");
                return 1;
            }

            // Belt-aligned visual ~6×3×3; allow small import drift.
            Vector3 size = box.size;
            if (size.x < 5.5f || size.x > 6.5f || size.y < 2.5f || size.y > 3.5f || size.z < 2.5f || size.z > 3.5f)
            {
                Debug.LogError("[FactoryBuildModeVerify] Stammzerteiler collider size off: " + size);
                return 1;
            }

            Sprite preview = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/_Project/Art/Models/Machines/LogSplitter/LogSplitter_thumbnail.png");
            if (preview == null)
            {
                Debug.LogError("[FactoryBuildModeVerify] LogSplitter_thumbnail.png sprite missing.");
                return 1;
            }

            Debug.Log(
                "[FactoryBuildModeVerify] Stammzerteiler Tripo prefab OK size=" + size +
                " preview=" + preview.name);
            return 0;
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
