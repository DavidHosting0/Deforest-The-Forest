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
    /// Bakes the placeable garage prefab from the final Tripo FBX parts in <see cref="GarageLayout.ModelFolder"/>
    /// (<c>&lt;Part&gt;/&lt;Part&gt;.fbx</c> for every <see cref="GarageLayout.PartKeys"/> entry). The parts are placed at the
    /// positions from GarageFootprint.json without any fitting or scaling; a part whose FBX is missing keeps the coloured
    /// primitive fallback. Collision comes from mesh colliders on the building (windows left out so the office laptop can be
    /// targeted), the canopy (only what is below the roof), the silo and the helipad deck. Also wires GarageManager and the
    /// placement controller into the open scene (idempotent).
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
            GarageLayout.Names.LaptopScreen, "OfficeLaptop", "CanopyLight"
        };

        // ------------------------------------------------------------------ menu / batch entry points

        [MenuItem("Tools/Deforest/Garage/Build Garage Prefab")]
        public static void BuildMenu()
        {
            BuildPrefab(out int parts);
            Debug.Log($"[GaragePrefabBuilder] Prefab saved to {PrefabPath} ({parts} FBX part instance(s) used, rest primitive fallback).");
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
            string path = GarageLayout.ModelFolder + "/" + key + "/" + key + ".fbx";
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                return null;
            }

            GameObject wrapper = new GameObject(key);
            GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (instance == null)
            {
                Object.DestroyImmediate(wrapper);
                return null;
            }

            instance.transform.SetParent(wrapper.transform, false);
            AddCollision(wrapper, key);
            return wrapper;
        }

        private static void AddCollision(GameObject wrapper, string key)
        {
            switch (key)
            {
                case GarageLayout.PartKeys.Building:
                    AddMeshColliders(wrapper, key, true, float.PositiveInfinity);
                    break;
                case GarageLayout.PartKeys.Canopy:
                    AddMeshColliders(wrapper, key, false, GarageLayout.CanopyHeight - 1.6f);
                    break;
                case GarageLayout.PartKeys.Silo:
                case GarageLayout.PartKeys.HeliPad:
                    AddMeshColliders(wrapper, key, false, float.PositiveInfinity);
                    break;
                case GarageLayout.PartKeys.Bollard:
                    AddBoundsCollider(wrapper);
                    break;
            }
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

        private static bool HasNonCollidingAncestor(Transform node, Transform stop)
        {
            for (Transform t = node; t != null && t != stop; t = t.parent)
            {
                if (IsNonColliding(t.name))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsGlassMaterial(Material material)
        {
            if (material == null)
            {
                return false;
            }

            string n = material.name;
            return n.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("window", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Adds mesh colliders for every mesh below <paramref name="wrapper"/>. Glass sub-meshes can be dropped and triangles
        /// that start above <paramref name="maxStartHeight"/> (measured in the part's floor-pivot space) are dropped, which keeps a
        /// canopy roof from catching vehicle ground rays.
        /// </summary>
        private static void AddMeshColliders(GameObject wrapper, string key, bool dropGlass, float maxStartHeight)
        {
            if (wrapper.GetComponentInChildren<Collider>(true) != null)
            {
                return;
            }

            EnsureFolder(PrefabRoot, "Collision");
            MeshFilter[] filters = wrapper.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter.sharedMesh == null || HasNonCollidingAncestor(filter.transform, wrapper.transform))
                {
                    continue;
                }

                Renderer renderer = filter.GetComponent<Renderer>();
                Mesh collisionMesh = BuildCollisionMesh(filter, renderer, wrapper.transform, key + "_" + i, dropGlass, maxStartHeight);
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = collisionMesh;
            }
        }

        private static Mesh BuildCollisionMesh(MeshFilter filter, Renderer renderer, Transform space, string assetName, bool dropGlass, float maxStartHeight)
        {
            Mesh source = filter.sharedMesh;
            Material[] materials = renderer != null ? renderer.sharedMaterials : Array.Empty<Material>();
            bool anyGlass = false;
            if (dropGlass)
            {
                for (int m = 0; m < materials.Length; m++)
                {
                    anyGlass |= IsGlassMaterial(materials[m]);
                }
            }

            bool cutHeight = !float.IsPositiveInfinity(maxStartHeight);
            if ((!anyGlass && !cutHeight) || !source.isReadable)
            {
                return source;
            }

            Vector3[] vertices = source.vertices;
            float[] worldY = new float[vertices.Length];
            for (int v = 0; v < vertices.Length; v++)
            {
                worldY[v] = space.InverseTransformPoint(filter.transform.TransformPoint(vertices[v])).y;
            }

            List<int> kept = new List<int>();
            int dropped = 0;
            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                if (dropGlass && sub < materials.Length && IsGlassMaterial(materials[sub]))
                {
                    dropped++;
                    continue;
                }

                int[] tris = source.GetTriangles(sub);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    if (cutHeight && Mathf.Min(worldY[tris[t]], worldY[tris[t + 1]], worldY[tris[t + 2]]) > maxStartHeight)
                    {
                        continue;
                    }

                    kept.Add(tris[t]);
                    kept.Add(tris[t + 1]);
                    kept.Add(tris[t + 2]);
                }
            }

            Mesh mesh = new Mesh { name = assetName + "_Collision" };
            if (vertices.Length > 65535)
            {
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            mesh.vertices = vertices;
            mesh.triangles = kept.ToArray();
            mesh.RecalculateBounds();

            string path = PrefabRoot + "/Collision/" + mesh.name + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            Debug.Log($"[GaragePrefabBuilder] Collision mesh {path}: {kept.Count / 3} of {source.triangles.Length / 3} triangles ({dropped} glass sub-mesh(es) dropped).");
            return mesh;
        }

        private static void AddBoundsCollider(GameObject wrapper)
        {
            Renderer[] renderers = wrapper.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            BoxCollider box = wrapper.AddComponent<BoxCollider>();
            box.center = wrapper.transform.InverseTransformPoint(bounds.center);
            box.size = bounds.size;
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
