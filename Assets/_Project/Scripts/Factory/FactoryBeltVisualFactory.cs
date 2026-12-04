using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeForest.Factory
{
    /// <summary>
    /// Builds modular conveyor silhouettes for purchased <see cref="ConveyorLine"/>s.
    /// Prefers Blender FBX under Art/FactoryMachines; falls back to chunky primitives.
    /// Shop entries stay on existing FactoryShopUI belt cards (IndustryCatalog).
    /// </summary>
    public static class FactoryBeltVisualFactory
    {
        public const string ArtFolder = FactoryMachineVisualFactory.ArtFolder;
        public const string VisualRootName = "FactoryBeltVisual";

        public static void BuildInto(GameObject root, string beltId, ConveyorBeltTier tier)
        {
            if (root == null)
            {
                return;
            }

            ClearBuiltVisuals(root.transform);

            string id = string.IsNullOrEmpty(beltId) ? "belt_standard" : beltId;
            bool fromFbx = TryBuildFromBlenderFbx(root.transform, id);
            if (!fromFbx)
            {
                if (id == "belt_curve_90" || tier == ConveyorBeltTier.Curve)
                {
                    BuildCurve90(root.transform);
                }
                else
                {
                    BuildStraight(root.transform, tier);
                }
            }

            EnsureWaypoints(root.transform, id, tier);
        }

        public static string FbxAssetNameFor(string beltId)
        {
            switch (beltId)
            {
                case "belt_standard":
                case "belt_high_speed":
                case "belt_overflow":
                    return "Conveyor_Straight_LowPoly";
                case "belt_curve_90":
                    return "Conveyor_Curve90_LowPoly";
                default:
                    return "Conveyor_Straight_LowPoly";
            }
        }

        private static bool TryBuildFromBlenderFbx(Transform root, string beltId)
        {
#if UNITY_EDITOR
            string assetName = FbxAssetNameFor(beltId);
            if (string.IsNullOrEmpty(assetName))
            {
                return false;
            }

            string path = ArtFolder + assetName + ".fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null)
            {
                return false;
            }

            GameObject visual = UnityEngine.Object.Instantiate(source, root);
            visual.name = VisualRootName;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;
            Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(cols[i]);
                else UnityEngine.Object.DestroyImmediate(cols[i]);
            }

            return true;
#else
            return false;
#endif
        }

        private static void ClearBuiltVisuals(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Transform child = root.GetChild(i);
                if (child == null) continue;
                if (child.name == VisualRootName
                    || child.name == "WaypointA"
                    || child.name == "WaypointB"
                    || child.name == "WaypointC"
                    || child.name.StartsWith("Conveyor_", StringComparison.Ordinal))
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(child.gameObject);
                    else UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }
        }

        private static void EnsureWaypoints(Transform root, string beltId, ConveyorBeltTier tier)
        {
            if (beltId == "belt_curve_90" || tier == ConveyorBeltTier.Curve)
            {
                Transform a = EnsureEmpty(root, "WaypointA", new Vector3(-1.2f, 0.42f, 0f));
                Transform b = EnsureEmpty(root, "WaypointB", new Vector3(0f, 0.42f, 0f));
                Transform c = EnsureEmpty(root, "WaypointC", new Vector3(0f, 0.42f, 1.2f));
                ConveyorLine line = root.GetComponent<ConveyorLine>();
                if (line != null)
                {
                    SerializedSetWaypoints(line, a, b, c);
                }
            }
            else
            {
                Transform a = EnsureEmpty(root, "WaypointA", new Vector3(0f, 0.42f, -1.4f));
                Transform b = EnsureEmpty(root, "WaypointB", new Vector3(0f, 0.42f, 1.4f));
                ConveyorLine line = root.GetComponent<ConveyorLine>();
                if (line != null)
                {
                    SerializedSetWaypoints(line, a, b);
                }
            }
        }

        private static void SerializedSetWaypoints(ConveyorLine line, params Transform[] points)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                SerializedObject so = new SerializedObject(line);
                SerializedProperty prop = so.FindProperty("waypoints");
                if (prop != null)
                {
                    prop.arraySize = points.Length;
                    for (int i = 0; i < points.Length; i++)
                    {
                        prop.GetArrayElementAtIndex(i).objectReferenceValue = points[i];
                    }

                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
#endif
            // Runtime: ConveyorLine falls back to transform.forward if waypoints empty;
            // set via reflection-free public Rebuild after assigning through a small helper.
            line.SetWaypointsRuntime(points);
        }

        private static Transform EnsureEmpty(Transform root, string name, Vector3 localPos)
        {
            Transform existing = root.Find(name);
            if (existing != null)
            {
                existing.localPosition = localPos;
                return existing;
            }

            GameObject go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        private static void BuildStraight(Transform root, ConveyorBeltTier tier)
        {
            Transform v = NewRoot(root);
            float length = tier == ConveyorBeltTier.HighSpeed ? 3.2f : 2.8f;
            Prim(PrimitiveType.Cube, "Frame", v, new Vector3(0f, 0.28f, 0f), new Vector3(0.95f, 0.28f, length), Metal());
            Prim(PrimitiveType.Cube, "BeltDeck", v, new Vector3(0f, 0.42f, 0f), new Vector3(0.7f, 0.06f, length - 0.15f), BeltDark());
            // Slats
            int slats = 7;
            float span = length - 0.4f;
            for (int i = 0; i < slats; i++)
            {
                float t = (i / (float)(slats - 1)) - 0.5f;
                Prim(PrimitiveType.Cube, "Slat" + i, v, new Vector3(0f, 0.46f, t * span), new Vector3(0.62f, 0.03f, 0.14f), BeltDark());
            }

            Prim(PrimitiveType.Cube, "RailL", v, new Vector3(-0.42f, 0.4f, 0f), new Vector3(0.08f, 0.16f, length), Metal());
            Prim(PrimitiveType.Cube, "RailR", v, new Vector3(0.42f, 0.4f, 0f), new Vector3(0.08f, 0.16f, length), Metal());
            Prim(PrimitiveType.Cube, "HazardL", v, new Vector3(-0.48f, 0.28f, 0f), new Vector3(0.05f, 0.18f, length - 0.2f), Hazard());
            Prim(PrimitiveType.Cube, "HazardR", v, new Vector3(0.48f, 0.28f, 0f), new Vector3(0.05f, 0.18f, length - 0.2f), Hazard());
            BuildLegs(v, length * 0.5f - 0.25f);
            BuildCornerBolts(v, length * 0.5f - 0.15f);
            BuildLamp(v, new Vector3(0.4f, 0.95f, length * 0.5f - 0.2f));
        }

        private static void BuildCurve90(Transform root)
        {
            Transform v = NewRoot(root);
            // L-shaped frame approximating a 90° turn.
            Prim(PrimitiveType.Cube, "ArmA", v, new Vector3(-0.55f, 0.28f, 0f), new Vector3(1.5f, 0.28f, 0.95f), Metal());
            Prim(PrimitiveType.Cube, "ArmB", v, new Vector3(0f, 0.28f, 0.55f), new Vector3(0.95f, 0.28f, 1.5f), Metal());
            Prim(PrimitiveType.Cube, "BeltA", v, new Vector3(-0.55f, 0.42f, 0f), new Vector3(1.3f, 0.06f, 0.7f), BeltDark());
            Prim(PrimitiveType.Cube, "BeltB", v, new Vector3(0f, 0.42f, 0.55f), new Vector3(0.7f, 0.06f, 1.3f), BeltDark());
            Prim(PrimitiveType.Cube, "HazardOuter", v, new Vector3(-0.55f, 0.28f, -0.48f), new Vector3(1.3f, 0.16f, 0.05f), Hazard());
            Prim(PrimitiveType.Cube, "HazardOuterB", v, new Vector3(0.48f, 0.28f, 0.55f), new Vector3(0.05f, 0.16f, 1.3f), Hazard());
            BuildLegs(v, 0.9f);
            BuildLamp(v, new Vector3(0.35f, 0.95f, 0.9f));
        }

        private static void BuildLegs(Transform parent, float halfLen)
        {
            Vector3[] feet =
            {
                new Vector3(-0.35f, 0.08f, -halfLen),
                new Vector3(0.35f, 0.08f, -halfLen),
                new Vector3(-0.35f, 0.08f, halfLen),
                new Vector3(0.35f, 0.08f, halfLen)
            };
            for (int i = 0; i < feet.Length; i++)
            {
                Prim(PrimitiveType.Cube, "Foot" + i, parent, feet[i], new Vector3(0.22f, 0.16f, 0.22f), MetalDark());
            }
        }

        private static void BuildCornerBolts(Transform parent, float halfLen)
        {
            Vector3[] bolts =
            {
                new Vector3(-0.42f, 0.52f, -halfLen),
                new Vector3(0.42f, 0.52f, -halfLen),
                new Vector3(-0.42f, 0.52f, halfLen),
                new Vector3(0.42f, 0.52f, halfLen)
            };
            for (int i = 0; i < bolts.Length; i++)
            {
                Prim(PrimitiveType.Cylinder, "Bolt" + i, parent, bolts[i], new Vector3(0.08f, 0.04f, 0.08f), MetalDark());
            }
        }

        private static void BuildLamp(Transform parent, Vector3 pos)
        {
            Prim(PrimitiveType.Cube, "LampPost", parent, pos + new Vector3(0f, -0.2f, 0f), new Vector3(0.06f, 0.45f, 0.06f), MetalDark());
            Prim(PrimitiveType.Cube, "LampArm", parent, pos + new Vector3(-0.12f, 0.05f, 0f), new Vector3(0.28f, 0.05f, 0.05f), MetalDark());
            Prim(PrimitiveType.Sphere, "Lamp", parent, pos + new Vector3(-0.22f, -0.02f, 0f), new Vector3(0.18f, 0.14f, 0.18f), Lamp());
        }

        private static Transform NewRoot(Transform root)
        {
            GameObject go = new GameObject(VisualRootName);
            go.transform.SetParent(root, false);
            return go.transform;
        }

        private static void Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = scale;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }

            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        private static Material Metal() => Flat("Mat_LP_FacMetal", new Color(0.55f, 0.57f, 0.60f));
        private static Material MetalDark() => Flat("Mat_LP_FacMetalDark", new Color(0.28f, 0.30f, 0.32f));
        private static Material Hazard() => Flat("Mat_LP_FacHazard", new Color(0.95f, 0.78f, 0.10f));
        private static Material BeltDark() => Flat("Mat_LP_FacBelt", new Color(0.12f, 0.12f, 0.13f));
        private static Material Lamp() => Flat("Mat_LP_FacLamp", new Color(1f, 0.90f, 0.35f));

        private static Material Flat(string name, Color color)
        {
#if UNITY_EDITOR
            string folder = "Assets/_Project/Materials";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets/_Project", "Materials");
            }

            string path = folder + "/" + name + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                            ?? Shader.Find("Standard");
            if (existing != null)
            {
                if (shader != null && existing.shader != shader) existing.shader = shader;
                if (existing.HasProperty("_BaseColor")) existing.SetColor("_BaseColor", color);
                if (existing.HasProperty("_Color")) existing.color = color;
                EditorUtility.SetDirty(existing);
                return existing;
            }

            Material mat = new Material(shader != null ? shader : Shader.Find("Standard"));
            mat.name = name;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.color = color;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
#else
            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                            ?? Shader.Find("Standard");
            Material mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            mat.name = name;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.color = color;
            return mat;
#endif
        }
    }
}
