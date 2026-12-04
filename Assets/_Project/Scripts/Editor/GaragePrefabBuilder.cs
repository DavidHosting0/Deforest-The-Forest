#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Bakes the placeable garage prefab. Real FBX parts from <see cref="GarageLayout.ModelFolder"/> (Garage.fbx or
    /// Garage_Workshop / _Office / _Canopy / _Silo / _Pump / _HeliPad / _Laptop / _Windsock .fbx) replace the matching
    /// primitive blocks; everything that has no FBX keeps the coloured-primitive fallback, so the garage works before the
    /// models land. Also wires GarageManager and the placement controller into the open scene (idempotent).
    ///
    /// Batch: -executeMethod DeforestTheForest.EditorTools.GaragePrefabBuilder.BuildBatch
    /// </summary>
    public static class GaragePrefabBuilder
    {
        public const string PrefabRoot = "Assets/_Project/Prefabs/Garage";
        public const string PrefabPath = PrefabRoot + "/PlaceableGarage.prefab";
        public const string MaterialRoot = "Assets/_Project/Materials/Garage";

        private static readonly string[] NonCollidingPrefixes =
        {
            GarageLayout.Names.DoorPanel, GarageLayout.Names.Lamp, GarageLayout.Names.Sock, GarageLayout.Names.SiloGauge,
            GarageLayout.Names.HoseReel, GarageLayout.Names.HoseNozzle, GarageLayout.Names.Nozzle, GarageLayout.Names.Display,
            GarageLayout.Names.LaptopScreen
        };

        private readonly struct PartExpectation
        {
            public readonly Vector3 Attach;
            public readonly Vector2 CenterXZ;
            public readonly Vector2 SizeXZ;
            public readonly float BaseY;

            public PartExpectation(Vector3 attach, Vector2 centerXZ, Vector2 sizeXZ, float baseY)
            {
                Attach = attach;
                CenterXZ = centerXZ;
                SizeXZ = sizeXZ;
                BaseY = baseY;
            }
        }

        // ------------------------------------------------------------------ menu / batch entry points

        [MenuItem("Tools/Deforest/Garage/Build Garage Prefab")]
        public static void BuildMenu()
        {
            BuildPrefab(out int parts);
            Debug.Log($"[GaragePrefabBuilder] Prefab saved to {PrefabPath} ({parts} FBX part(s) used, rest primitive fallback).");
        }

        [MenuItem("Tools/Deforest/Garage/Wire Garage Into Open Scene")]
        public static void WireMenu()
        {
            EnsureSceneWiring();
            EditorSceneManager.SaveOpenScenes();
        }

        public static void BuildBatch()
        {
            bool ok = false;
            try
            {
                BuildPrefab(out int parts);
                Debug.Log($"[GaragePrefabBuilder] Prefab saved to {PrefabPath} ({parts} FBX part(s) used).");
                ok = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
            }
            catch (Exception ex)
            {
                Debug.LogError("[GaragePrefabBuilder] Build failed: " + ex);
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        public static GameObject LoadPrefab()
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        }

        // ------------------------------------------------------------------ prefab baking

        public static GameObject BuildPrefab(out int fbxPartsUsed)
        {
            EnsureFolder("Assets/_Project/Prefabs", "Garage");
            EnsureFolder("Assets/_Project/Materials", "Garage");

            int used = 0;
            GarageVisualFactory.PartProvider provider = key =>
            {
                GameObject part = LoadPart(key);
                if (part != null)
                {
                    used++;
                }

                return part;
            };

            GameObject root = GarageVisualFactory.CreateGarage("PlaceableGarage", provider);
            try
            {
                SaveRuntimeMaterials(root);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                fbxPartsUsed = used;
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject LoadPart(string key)
        {
            string file = string.IsNullOrEmpty(key) ? "Garage.fbx" : "Garage_" + key + ".fbx";
            string path = GarageLayout.ModelFolder + "/" + file;
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                return null;
            }

            GameObject wrapper = new GameObject(string.IsNullOrEmpty(key) ? "Model" : key);
            GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (instance == null)
            {
                Object.DestroyImmediate(wrapper);
                return null;
            }

            instance.transform.SetParent(wrapper.transform, false);
            if (TryGetExpectation(key, out PartExpectation expectation))
            {
                FitToLayout(wrapper.transform, instance.transform, expectation, key);
            }

            if (NeedsColliders(key))
            {
                AddMeshColliders(wrapper);
            }

            return wrapper;
        }

        private static bool TryGetExpectation(string key, out PartExpectation expectation)
        {
            switch (key)
            {
                case GarageLayout.PartKeys.Combined:
                    expectation = new PartExpectation(Vector3.zero, new Vector2(6.6f, -0.25f), new Vector2(47.6f, 31.5f), 0f);
                    return true;
                case GarageLayout.PartKeys.Workshop:
                    expectation = new PartExpectation(Vector3.zero, new Vector2(0f, -7f), new Vector2(20f, 14f), 0f);
                    return true;
                case GarageLayout.PartKeys.Office:
                    expectation = new PartExpectation(Vector3.zero, new Vector2(-13.5f, -7f), new Vector2(7f, 10f), 0f);
                    return true;
                case GarageLayout.PartKeys.Canopy:
                    expectation = new PartExpectation(Vector3.zero, new Vector2(17.5f, 7f), new Vector2(10f, 16f), 0f);
                    return true;
                case GarageLayout.PartKeys.Silo:
                    expectation = new PartExpectation(GarageLayout.SiloCenter, new Vector2(GarageLayout.SiloCenter.x, GarageLayout.SiloCenter.z), new Vector2(5.4f, 5.4f), 0f);
                    return true;
                default:
                    expectation = default;
                    return false;
            }
        }

        /// <summary>
        /// Positions (and, when the footprint is clearly off, uniformly scales) an FBX part so its bounds sit where the
        /// garage layout expects them. Makes the builder tolerant to arbitrary FBX pivots and Tripo export scale.
        /// </summary>
        private static void FitToLayout(Transform wrapper, Transform model, PartExpectation exp, string key)
        {
            wrapper.position = Vector3.zero;
            wrapper.rotation = Quaternion.identity;
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one;

            if (!TryGetBounds(model, out Bounds bounds) || bounds.size.x < 0.01f || bounds.size.z < 0.01f)
            {
                return;
            }

            float scale = Mathf.Min(exp.SizeXZ.x / bounds.size.x, exp.SizeXZ.y / bounds.size.z);
            scale = Mathf.Clamp(scale, 0.05f, 20f);
            if (Mathf.Abs(scale - 1f) < 0.04f)
            {
                scale = 1f;
            }

            model.localScale = Vector3.one * scale;
            TryGetBounds(model, out bounds);
            Vector3 offset = new Vector3(
                exp.CenterXZ.x - exp.Attach.x - bounds.center.x,
                exp.BaseY - exp.Attach.y - bounds.min.y,
                exp.CenterXZ.y - exp.Attach.z - bounds.center.z);
            model.localPosition = offset;
            Debug.Log($"[GaragePrefabBuilder] Part '{(string.IsNullOrEmpty(key) ? "Combined" : key)}': size {bounds.size.x:0.0} x {bounds.size.y:0.0} x {bounds.size.z:0.0} m after scale {scale:0.###}, offset {offset}.");
        }

        private static bool TryGetBounds(Transform root, out Bounds bounds)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bounds = default;
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (IsNonColliding(renderers[i].name))
                {
                    continue;
                }

                if (!any)
                {
                    bounds = renderers[i].bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            return any;
        }

        private static bool NeedsColliders(string key)
        {
            return key == GarageLayout.PartKeys.Combined
                   || key == GarageLayout.PartKeys.Workshop
                   || key == GarageLayout.PartKeys.Office
                   || key == GarageLayout.PartKeys.Canopy
                   || key == GarageLayout.PartKeys.Silo
                   || key == GarageLayout.PartKeys.HeliPad;
        }

        private static bool IsNonColliding(string nodeName)
        {
            for (int i = 0; i < NonCollidingPrefixes.Length; i++)
            {
                if (nodeName.StartsWith(NonCollidingPrefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddMeshColliders(GameObject root)
        {
            if (root.GetComponentInChildren<Collider>(true) != null)
            {
                return;
            }

            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter.sharedMesh == null || IsNonColliding(filter.name) || HasNonCollidingAncestor(filter.transform, root.transform))
                {
                    continue;
                }

                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            }
        }

        private static bool HasNonCollidingAncestor(Transform node, Transform stop)
        {
            for (Transform t = node.parent; t != null && t != stop; t = t.parent)
            {
                if (IsNonColliding(t.name))
                {
                    return true;
                }
            }

            return false;
        }

        private static void SaveRuntimeMaterials(GameObject root)
        {
            Dictionary<Material, Material> saved = new Dictionary<Material, Material>();
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] mats = renderers[r].sharedMaterials;
                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || EditorUtility.IsPersistent(mat))
                    {
                        continue;
                    }

                    if (!saved.TryGetValue(mat, out Material asset))
                    {
                        string name = string.IsNullOrEmpty(mat.name) ? "Mat_Garage_Unnamed" : mat.name;
                        string path = AssetDatabase.GenerateUniqueAssetPath(MaterialRoot + "/" + name + ".mat");
                        AssetDatabase.CreateAsset(mat, path);
                        asset = mat;
                        saved[mat] = asset;
                    }

                    mats[m] = asset;
                    changed = true;
                }

                if (changed)
                {
                    renderers[r].sharedMaterials = mats;
                }
            }
        }

        private static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(parent, child);
            }
        }

        // ------------------------------------------------------------------ scene wiring

        /// <summary>Adds GarageManager + GaragePlacementController to the open scene when missing and refreshes their references.</summary>
        public static void EnsureSceneWiring()
        {
            VehicleFleetManager fleet = Object.FindFirstObjectByType<VehicleFleetManager>();
            GarageManager manager = Object.FindFirstObjectByType<GarageManager>();
            GameObject host;
            if (manager != null)
            {
                host = manager.gameObject;
            }
            else if (fleet != null)
            {
                host = fleet.gameObject;
                manager = host.AddComponent<GarageManager>();
            }
            else
            {
                host = new GameObject("GarageSystem");
                manager = host.AddComponent<GarageManager>();
            }

            GaragePlacementController placement = Object.FindFirstObjectByType<GaragePlacementController>();
            if (placement == null)
            {
                placement = host.AddComponent<GaragePlacementController>();
            }

            SetReference(manager, "saveSystem", Object.FindFirstObjectByType<SaveSystem>());
            SetReference(manager, "economy", Object.FindFirstObjectByType<EconomyManager>());
            GameObject prefab = LoadPrefab();
            if (prefab != null)
            {
                SetReference(manager, "garagePrefab", prefab);
            }

            SetReference(placement, "playerController", Object.FindFirstObjectByType<FirstPersonController>());
            SetReference(placement, "toolController", Object.FindFirstObjectByType<ToolController>());
            SetReference(placement, "viewCamera", Camera.main);
            SetReference(placement, "rainforestIntro", Object.FindFirstObjectByType<RainforestIntro>());

            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(placement);
            if (manager.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
            }
        }

        private static void SetReference(Object target, string field, Object value)
        {
            if (target == null || value == null)
            {
                return;
            }

            SerializedObject so = new SerializedObject(target);
            SerializedProperty property = so.FindProperty(field);
            if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
            {
                return;
            }

            if (property.objectReferenceValue != value)
            {
                property.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
#endif
