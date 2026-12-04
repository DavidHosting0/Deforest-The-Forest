using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch entry points for the Tripo tree variants.
    /// -executeMethod DeforestTheForest.EditorTools.TreeVariantCli.BuildTreeVariants | VerifyTreeVariants
    /// </summary>
    public static class TreeVariantCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";

        public static void BuildTreeVariants()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                TreeVariantBuilder.EnsureAll(true);
                report.Append(TreeVariantBuilder.LastReport);
                bool ok = TreeVariantBuilder.Verify(report);
                Finish("tree-variants-build.txt", report, ok ? 0 : 6);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish("tree-variants-build.txt", report, 1);
            }
        }

        public static void VerifyTreeVariants()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                bool ok = TreeVariantBuilder.Verify(report);
                ok &= VerifyChopTemplates(report);
                ok &= VerifyScene(report);
                report.AppendLine(ok ? "PASS: tree variants verified" : "FAIL: tree variant verification");
                Finish("tree-variants-verify.txt", report, ok ? 0 : 6);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish("tree-variants-verify.txt", report, 1);
            }
        }

        private static bool VerifyChopTemplates(StringBuilder report)
        {
            bool ok = true;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
            {
                string id = TreeVariantCatalog.TreeIds[t];
                string path = $"{TreeVariantCatalog.PrefabRoot}/{id}/ChopTree_{id}.prefab";
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    report.AppendLine($"FAIL {id}: chop template missing");
                    ok = false;
                    continue;
                }

                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                try
                {
                    Physics.SyncTransforms();
                    ChopableTree tree = instance.GetComponent<ChopableTree>();
                    TreeVariantInfo info = instance.GetComponentInChildren<TreeVariantInfo>(true);
                    List<ChopableTree.TrunkCapsule> capsules = new List<ChopableTree.TrunkCapsule>();
                    if (tree == null || info == null || tree.GetTrunkCapsules(capsules) == 0)
                    {
                        report.AppendLine($"FAIL {id}: template lacks ChopableTree/TreeVariantInfo/trunk capsules");
                        ok = false;
                        continue;
                    }

                    tree.Bind(tree, tree.TrunkPivot, tree.TrunkPivot.GetComponent<Rigidbody>(), instance.transform.Find("Stump")?.gameObject);
                    ChopableTree.TrunkCapsule mid = capsules[Mathf.Min(1, capsules.Count - 1)];
                    Vector3 aim = (mid.A + mid.B) * 0.5f;
                    Ray trunkRay = new Ray(aim + new Vector3(0f, 0f, -4f), Vector3.forward);
                    bool physicsHit = Physics.Raycast(trunkRay, out RaycastHit hit, 12f) && hit.collider.GetComponentInParent<IChoppable>() != null;
                    bool aimHit = TreeSwingAim.TryFind(trunkRay, 6f, out ChopableTree aimTree, out _) && aimTree == tree;

                    float canopyY = Mathf.Max(info.TrunkHeightMeters + info.TrunkRadiusMeters, info.HeightMeters * 0.7f);
                    Ray canopyRay = new Ray(new Vector3(0f, canopyY, -3f), Vector3.forward);
                    bool canopyAim = TreeSwingAim.TryFind(canopyRay, 6f, out _, out _);
                    bool canopyPhysics = Physics.Raycast(canopyRay, 12f);

                    bool pass = physicsHit && aimHit && !canopyAim && !canopyPhysics;
                    ok &= pass;
                    report.AppendLine(
                        $"{(pass ? "ok  " : "FAIL")} {id} template: height={tree.WorldHeight:0.0}m radius={tree.TrunkRadius:0.00}m hp={tree.ScaledMaxHealth:0} logs={tree.ScaledLogCount} " +
                        $"trunkRayPhysics={physicsHit} trunkRayAim={aimHit} canopyAim={canopyAim} canopyPhysics={canopyPhysics}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }

            return ok;
        }

        private static bool VerifyScene(StringBuilder report)
        {
            if (!File.Exists(ScenePath))
            {
                report.AppendLine("FAIL: VerticalSlice scene missing");
                return false;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            bool ok = true;
            Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
            ForestZoneStreamer forest = UnityEngine.Object.FindFirstObjectByType<ForestZoneStreamer>();
            if (terrain == null || forest == null)
            {
                report.AppendLine("FAIL: terrain or ForestZoneStreamer missing");
                return false;
            }

            TerrainData data = terrain.terrainData;
            TreePrototype[] prototypes = data.treePrototypes;
            int expected = TreeVariantCatalog.TotalPrototypeCount;
            report.AppendLine($"terrain prototypes={prototypes.Length} (expect {expected}) trees={data.treeInstanceCount}");
            if (prototypes.Length != expected)
            {
                ok = false;
            }

            for (int i = 0; i < prototypes.Length; i++)
            {
                if (prototypes[i].prefab == null || prototypes[i].prefab.GetComponent<TreeVariantInfo>() == null)
                {
                    report.AppendLine($"FAIL: prototype {i} missing prefab or TreeVariantInfo");
                    ok = false;
                }
            }

            TerrainCollider terrainCollider = terrain.GetComponent<TerrainCollider>();
            bool treeCollidersOn = JungleEnvironmentBuilder.TerrainTreeCollidersEnabled(terrainCollider);
            report.AppendLine($"terrain tree colliders enabled={treeCollidersOn} (expect False)");
            if (treeCollidersOn)
            {
                ok = false;
            }

            SerializedObject so = new SerializedObject(forest);
            SerializedProperty chop = so.FindProperty("chopTreePrefabs");
            report.AppendLine($"chopTreePrefabs={chop.arraySize} (expect {expected})");
            if (chop.arraySize != expected)
            {
                ok = false;
            }

            for (int i = 0; i < chop.arraySize; i++)
            {
                GameObject template = chop.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                string wantId = TreeVariantCatalog.TreeIds[TreeVariantCatalog.TreeIndexFromPrototype(i)];
                if (template == null || template.name != "ChopTree_" + wantId)
                {
                    report.AppendLine($"FAIL: chopTreePrefabs[{i}] expected ChopTree_{wantId} got {(template != null ? template.name : "null")}");
                    ok = false;
                }
            }

            int missing = 0;
            foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            }

            report.AppendLine($"missing scripts in scene={missing}");
            if (missing > 0)
            {
                ok = false;
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { TreeVariantCatalog.PrefabRoot }))
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (Transform child in prefab.GetComponentsInChildren<Transform>(true))
                {
                    if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) > 0)
                    {
                        report.AppendLine($"FAIL: missing script in {prefab.name}/{child.name}");
                        ok = false;
                    }

                    foreach (Renderer r in child.GetComponents<Renderer>())
                    {
                        foreach (Material m in r.sharedMaterials)
                        {
                            bool stumpMesh = prefab.name.StartsWith("ChopTree_", StringComparison.Ordinal) && child.name.StartsWith("Stump", StringComparison.Ordinal);
                            if (m == null || (m.mainTexture == null && !stumpMesh))
                            {
                                report.AppendLine($"FAIL: {prefab.name}/{child.name} has a null material or texture");
                                ok = false;
                            }
                        }
                    }
                }
            }

            TreeInstance[] instances = data.treeInstances;
            int[] perType = new int[TreeVariantCatalog.TreeIds.Length];
            int[] perPalette = new int[TreeVariantCatalog.Palettes.Length + 1];
            for (int i = 0; i < instances.Length; i++)
            {
                int proto = instances[i].prototypeIndex;
                perType[TreeVariantCatalog.TreeIndexFromPrototype(proto)]++;
                if (TreeVariantCatalog.IsCharredPrototype(proto))
                {
                    perPalette[TreeVariantCatalog.Palettes.Length]++;
                }
                else if (proto >= 0 && proto < TreeVariantCatalog.RegularPrototypeCount)
                {
                    perPalette[proto % TreeVariantCatalog.Palettes.Length]++;
                }
            }

            for (int t = 0; t < perType.Length; t++)
            {
                report.AppendLine($"  {TreeVariantCatalog.TreeIds[t]}: {perType[t]}");
            }

            for (int p = 0; p < TreeVariantCatalog.Palettes.Length; p++)
            {
                report.AppendLine($"  palette {TreeVariantCatalog.Palettes[p]}: {perPalette[p]}");
            }

            report.AppendLine($"  palette {TreeVariantCatalog.CharredPalette}: {perPalette[TreeVariantCatalog.Palettes.Length]}");

            return ok;
        }

        private static void Finish(string fileName, StringBuilder report, int code)
        {
            Directory.CreateDirectory("Logs");
            File.WriteAllText(Path.Combine("Logs", fileName), report.ToString());
            Debug.Log("[Deforest] " + report);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }
    }
}
