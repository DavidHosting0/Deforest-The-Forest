using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeForest.Factory
{
    /// <summary>
    /// Builds factory machine silhouettes for purchased <see cref="ProcessingMachine"/>s.
    /// Prefers Blender low-poly FBX under Art/FactoryMachines; falls back to chunky primitives.
    /// Add a new machine: (1) IndustryCatalog entry, (2) FbxAssetNameFor + Build* here,
    /// (3) Art/Blender/build_factory_machines.py export. Shop cards come from IndustryCatalog only.
    /// </summary>
    public static class FactoryMachineVisualFactory
    {
        public const string ArtFolder = "Assets/_Project/Art/FactoryMachines/";
        public const string VisualRootName = "FactoryMachineVisual";
        public const string InputPortName = "InputPort";
        public const string OutputPortName = "OutputPort";

        private static Material _metal;
        private static Material _metalDark;
        private static Material _hazard;
        private static Material _accent;
        private static Material _blade;
        private static Material _wood;
        private static Material _woodLight;
        private static Material _lamp;
        private static Material _buttonRed;
        private static Material _buttonGreen;
        private static Material _buttonBlue;
        private static Material _hose;
        private static Material _olive;
        private static Material _safetyOrange;

        public static void BuildInto(GameObject root, string machineId)
        {
            if (root == null)
            {
                return;
            }

            ClearBuiltVisuals(root.transform);

            string id = string.IsNullOrEmpty(machineId) ? "kreissaege_station" : machineId;
            bool fromFbx = TryBuildFromPrefab(root.transform, id) || TryBuildFromBlenderFbx(root.transform, id);
            if (!fromFbx)
            {
                switch (id)
                {
                    case "holzspalter":
                        BuildHolzspalter(root.transform);
                        break;
                    case "haecksler":
                        BuildHaecksler(root.transform);
                        break;
                    case "entrinder":
                        BuildEntrinder(root.transform);
                        break;
                    case "stammzerteiler":
                        BuildStammzerteiler(root.transform);
                        break;
                    case "auto_seller":
                        BuildAutoSeller(root.transform);
                        break;
                    default:
                        BuildGenericBay(root.transform, id);
                        break;
                }
            }

            MachineFootprint footprint = FootprintFor(id);
            Transform inPort = EnsurePort(root.transform, InputPortName, new Vector3(-footprint.portHalfSpan, footprint.portHeight, 0f));
            Transform outPort = EnsurePort(root.transform, OutputPortName, new Vector3(footprint.portHalfSpan, footprint.portHeight, 0f));
            BuildPortMarker(inPort, input: true);
            BuildPortMarker(outPort, input: false);
        }

        public struct MachineFootprint
        {
            public Vector3 size;
            public Vector3 center;
            public float portHalfSpan;
            public float portHeight;
        }

        /// <summary>Solid footprint (root space) and belt-port offsets for a machine; prefab visuals define their own collider.</summary>
        public static MachineFootprint FootprintFor(string machineId)
        {
            MachineFootprint fp = new MachineFootprint
            {
                size = new Vector3(2.4f, 1.8f, 1.6f),
                center = new Vector3(0f, 0.9f, 0f),
                portHalfSpan = 1.35f,
                portHeight = 0.55f
            };

            if (string.Equals(machineId, "stammzerteiler", StringComparison.OrdinalIgnoreCase))
            {
                // Tripo prefab aligned to belt: ~6×3×3 m (X length × Y height × Z width).
                fp.size = new Vector3(6f, 3f, 3f);
                fp.center = new Vector3(0f, 1.5f, 0f);
                fp.portHalfSpan = 3.2f;
                fp.portHeight = 0.55f;
            }
            else if (string.Equals(machineId, "entrinder", StringComparison.OrdinalIgnoreCase))
            {
                // Tripo visual ~6.0×2.28×2.69 m (datasheet 4×2×3 is logical footprint; mesh includes walkway).
                fp.size = new Vector3(6.0f, 2.28f, 2.69f);
                fp.center = new Vector3(0f, 1.14f, 0f);
                fp.portHalfSpan = 3.2f;
                fp.portHeight = 0.55f;
            }

            string resource = PrefabResourceFor(machineId);
            if (!string.IsNullOrEmpty(resource))
            {
                GameObject prefab = Resources.Load<GameObject>(resource);
                BoxCollider box = prefab != null ? prefab.GetComponent<BoxCollider>() : null;
                if (box != null)
                {
                    fp.size = box.size;
                    fp.center = box.center;
                    fp.portHalfSpan = box.size.x * 0.5f + PrefabPortMargin;
                }
            }

            return fp;
        }

        private const float PrefabPortMargin = 0.2f;
        private static readonly Color InputMarkerColor = new Color(0.20f, 0.85f, 0.42f);
        private static readonly Color OutputMarkerColor = new Color(1.00f, 0.58f, 0.12f);
        private static Material _inputMarkerMat;
        private static Material _outputMarkerMat;

        /// <summary>Ground arrow (flow direction +X) and a small gate frame so the belt side of a port is obvious.</summary>
        private static void BuildPortMarker(Transform port, bool input)
        {
            if (port == null)
            {
                return;
            }

            Material mat = MarkerMaterial(input);
            GameObject holder = new GameObject(input ? "InputMarker" : "OutputMarker");
            holder.transform.SetParent(port, false);
            float side = input ? -1f : 1f;
            float groundY = -port.localPosition.y + 0.05f;
            Transform h = holder.transform;

            Prim(PrimitiveType.Cube, "ArrowShaft", h, new Vector3(side * 0.75f, groundY, 0f), new Vector3(0.8f, 0.04f, 0.22f), mat);
            Prim(PrimitiveType.Cube, "ArrowHead", h, new Vector3(side * 0.75f + 0.5f, groundY, 0f), new Vector3(0.36f, 0.04f, 0.36f), mat,
                Quaternion.Euler(0f, 45f, 0f));
            Prim(PrimitiveType.Cube, "GatePostA", h, new Vector3(0f, groundY + 0.55f, 0.78f), new Vector3(0.1f, 1.1f, 0.1f), mat);
            Prim(PrimitiveType.Cube, "GatePostB", h, new Vector3(0f, groundY + 0.55f, -0.78f), new Vector3(0.1f, 1.1f, 0.1f), mat);
            Prim(PrimitiveType.Cube, "GateBar", h, new Vector3(0f, groundY + 1.1f, 0f), new Vector3(0.1f, 0.1f, 1.66f), mat);
        }

        private static Material MarkerMaterial(bool input)
        {
            ref Material cached = ref (input ? ref _inputMarkerMat : ref _outputMarkerMat);
            if (cached != null)
            {
                return cached;
            }

            Color color = input ? InputMarkerColor : OutputMarkerColor;
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            cached = new Material(shader) { name = input ? "FactoryPortInput" : "FactoryPortOutput" };
            cached.color = color;
            if (cached.HasProperty("_Glossiness"))
            {
                cached.SetFloat("_Glossiness", 0.2f);
            }

            if (cached.HasProperty("_EmissionColor"))
            {
                cached.EnableKeyword("_EMISSION");
                cached.SetColor("_EmissionColor", color * 0.7f);
            }

            return cached;
        }

        public static string FbxAssetNameFor(string machineId)
        {
            switch (machineId)
            {
                case "kreissaege_station": return "Machine_Kreissaege_Station_LowPoly";
                case "holzspalter": return "Machine_Holzspalter_LowPoly";
                case "haecksler": return "Machine_Haecksler_LowPoly";
                case "entrinder": return "Machine_Entrinder_LowPoly";
                case "stammzerteiler": return "Machine_Stammzerteiler_LowPoly";
                default: return null;
            }
        }

        /// <summary>Resources path of a hand-authored / generated visual prefab, or null when the machine has none.</summary>
        public static string PrefabResourceFor(string machineId)
        {
            switch (machineId)
            {
                case "kreissaege_station": return "Machines/Machine_Kreissaege_Station";
                case "entrinder": return "Machines/Machine_Entrinder";
                case "stammzerteiler": return "Machines/Machine_Stammzerteiler";
                default: return null;
            }
        }

        private static bool TryBuildFromPrefab(Transform root, string machineId)
        {
            string resource = PrefabResourceFor(machineId);
            if (string.IsNullOrEmpty(resource))
            {
                return false;
            }

            GameObject source = Resources.Load<GameObject>(resource);
            if (source == null)
            {
                return false;
            }

            GameObject visual = UnityEngine.Object.Instantiate(source, root);
            visual.name = VisualRootName;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;
            return true;
        }

        private static bool TryBuildFromBlenderFbx(Transform root, string machineId)
        {
#if UNITY_EDITOR
            string assetName = FbxAssetNameFor(machineId);
            if (string.IsNullOrEmpty(assetName))
            {
                return false;
            }

            string path = ArtFolder + assetName + ".fbx";
            EnsureModelReadable(path);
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
            StripImportColliders(visual);
            ApplyFactoryMaterials(visual);
            return true;
#else
            return false;
#endif
        }

#if UNITY_EDITOR
        private static void EnsureModelReadable(string modelPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
            if (importer == null)
            {
                return;
            }

            bool dirty = false;
            if (!importer.isReadable)
            {
                importer.isReadable = true;
                dirty = true;
            }

            if (importer.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }
#endif

        private static void ClearBuiltVisuals(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Transform child = root.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                if (child.name == VisualRootName
                    || child.name == InputPortName
                    || child.name == OutputPortName
                    || child.name.StartsWith("Machine_", StringComparison.Ordinal))
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(child.gameObject);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
                    }
                }
            }
        }

        private static void StripImportColliders(GameObject visual)
        {
            Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(cols[i]);
                else UnityEngine.Object.DestroyImmediate(cols[i]);
            }
        }

        private static Transform EnsurePort(Transform root, string name, Vector3 localPos)
        {
            Transform existing = root.Find(name);
            if (existing != null)
            {
                return existing;
            }

            GameObject port = new GameObject(name);
            port.transform.SetParent(root, false);
            port.transform.localPosition = localPos;
            port.transform.localRotation = Quaternion.identity;
            return port.transform;
        }

        // --- Primitive silhouettes (cute industrial, gray + hazard yellow) ---

        private static void BuildHolzspalter(Transform root)
        {
            Transform v = NewVisualRoot(root);
            Prim(PrimitiveType.Cube, "BaseBeam", v, new Vector3(0f, 0.12f, 0f), new Vector3(2.6f, 0.24f, 0.85f), MetalDark());
            Prim(PrimitiveType.Cube, "HazardBase", v, new Vector3(0f, 0.12f, 0.42f), new Vector3(2.4f, 0.18f, 0.08f), Hazard());
            Prim(PrimitiveType.Cube, "LeftPillar", v, new Vector3(-1.05f, 0.7f, 0f), new Vector3(0.22f, 1.15f, 0.22f), Metal());
            Prim(PrimitiveType.Cube, "RightPillar", v, new Vector3(1.05f, 0.7f, 0f), new Vector3(0.22f, 1.15f, 0.22f), Metal());
            Prim(PrimitiveType.Cube, "TopBeam", v, new Vector3(0f, 1.28f, 0f), new Vector3(2.3f, 0.16f, 0.2f), Metal());
            Prim(PrimitiveType.Cube, "HazardTop", v, new Vector3(0f, 1.28f, 0.12f), new Vector3(2.1f, 0.12f, 0.05f), Hazard());
            Prim(PrimitiveType.Cylinder, "HydCylinder", v, new Vector3(-0.55f, 0.7f, 0f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark(),
                Quaternion.Euler(0f, 0f, 90f));
            Prim(PrimitiveType.Cube, "RamHead", v, new Vector3(-0.05f, 0.7f, 0f), new Vector3(0.18f, 0.35f, 0.35f), Metal());
            Prim(PrimitiveType.Cube, "Wedge", v, new Vector3(0.75f, 0.7f, 0f), new Vector3(0.18f, 0.7f, 0.45f), Blade());
            // No demo log / firewood pile — machine silhouette only.
            Prim(PrimitiveType.Cube, "HoseA", v, new Vector3(-0.7f, 1.05f, 0.15f), new Vector3(0.08f, 0.35f, 0.08f), Hose());
            Prim(PrimitiveType.Cube, "HoseB", v, new Vector3(-0.55f, 1.1f, 0.2f), new Vector3(0.08f, 0.3f, 0.08f), Hose());
            BuildLamp(v, new Vector3(-1.05f, 1.55f, 0.25f));
            BuildControlPanel(v, new Vector3(-1.2f, 0.85f, 0.25f));
        }

        private static void BuildHaecksler(Transform root)
        {
            Transform v = NewVisualRoot(root);
            Prim(PrimitiveType.Cube, "Base", v, new Vector3(0f, 0.16f, 0f), new Vector3(2.0f, 0.32f, 1.15f), MetalDark());
            Prim(PrimitiveType.Cube, "HazardRail", v, new Vector3(0f, 0.28f, 0.55f), new Vector3(1.8f, 0.1f, 0.06f), Hazard());
            Prim(PrimitiveType.Cube, "Hopper", v, new Vector3(-0.55f, 0.95f, 0f), new Vector3(0.85f, 0.7f, 0.7f), Metal());
            Prim(PrimitiveType.Cube, "HopperMouth", v, new Vector3(-0.55f, 1.25f, 0.35f), new Vector3(0.7f, 0.2f, 0.35f), MetalDark());
            Prim(PrimitiveType.Cube, "Body", v, new Vector3(0.25f, 0.75f, 0f), new Vector3(0.95f, 0.75f, 0.85f), Metal());
            Prim(PrimitiveType.Cylinder, "ChipDrum", v, new Vector3(0.15f, 0.75f, 0f), new Vector3(0.55f, 0.35f, 0.55f), Blade(),
                Quaternion.Euler(0f, 0f, 90f));
            Prim(PrimitiveType.Cube, "OutChute", v, new Vector3(0.95f, 0.85f, 0f), new Vector3(0.55f, 0.2f, 0.35f), Accent());
            Prim(PrimitiveType.Cube, "ChipBin", v, new Vector3(1.15f, 0.35f, 0f), new Vector3(0.5f, 0.4f, 0.55f), MetalDark());
            // No demo scrap/chips — machine silhouette only.
            Prim(PrimitiveType.Cube, "SidePipe", v, new Vector3(0.25f, 0.45f, -0.5f), new Vector3(0.7f, 0.12f, 0.12f), MetalDark());
            BuildLamp(v, new Vector3(0.35f, 1.45f, 0.45f));
            BuildControlPanel(v, new Vector3(0.55f, 0.85f, 0.5f));
        }

        private static void BuildEntrinder(Transform root)
        {
            Transform v = NewVisualRoot(root);
            // In / out conveyor stubs (match modular belt height ~0.42).
            Prim(PrimitiveType.Cube, "InBeltFrame", v, new Vector3(-1.15f, 0.28f, 0f), new Vector3(0.85f, 0.28f, 0.85f), Metal());
            Prim(PrimitiveType.Cube, "InBeltDeck", v, new Vector3(-1.15f, 0.42f, 0f), new Vector3(0.65f, 0.06f, 0.65f), MetalDark());
            Prim(PrimitiveType.Cube, "InHazard", v, new Vector3(-1.15f, 0.28f, 0.42f), new Vector3(0.7f, 0.12f, 0.05f), Hazard());
            Prim(PrimitiveType.Cube, "OutBeltFrame", v, new Vector3(1.15f, 0.28f, 0f), new Vector3(0.85f, 0.28f, 0.85f), Metal());
            Prim(PrimitiveType.Cube, "OutBeltDeck", v, new Vector3(1.15f, 0.42f, 0f), new Vector3(0.65f, 0.06f, 0.65f), MetalDark());
            // Arch housing + yellow claw ring + feed rollers (named for FactoryMachineRotatingParts / Tripo).
            Prim(PrimitiveType.Cube, "ArchBody", v, new Vector3(0f, 0.85f, 0f), new Vector3(1.1f, 1.1f, 1.0f), Metal());
            Prim(PrimitiveType.Cylinder, "DebarkRing", v, new Vector3(0f, 0.75f, 0f), new Vector3(0.85f, 0.35f, 0.85f), Blade(),
                Quaternion.Euler(0f, 0f, 90f));
            // Three feed rollers around the ring — Tripo models should keep these node names.
            Prim(PrimitiveType.Cylinder, "Roller_0", v, new Vector3(0f, 1.12f, 0.28f), new Vector3(0.22f, 0.28f, 0.22f), MetalDark(),
                Quaternion.Euler(0f, 0f, 90f));
            Prim(PrimitiveType.Cylinder, "Roller_1", v, new Vector3(0.28f, 0.55f, 0.28f), new Vector3(0.22f, 0.28f, 0.22f), MetalDark(),
                Quaternion.Euler(0f, 0f, 90f));
            Prim(PrimitiveType.Cylinder, "Roller_2", v, new Vector3(-0.28f, 0.55f, 0.28f), new Vector3(0.22f, 0.28f, 0.22f), MetalDark(),
                Quaternion.Euler(0f, 0f, 90f));
            Prim(PrimitiveType.Cube, "ClawA", v, new Vector3(0f, 1.05f, 0.15f), new Vector3(0.12f, 0.22f, 0.08f), Accent());
            Prim(PrimitiveType.Cube, "ClawB", v, new Vector3(0f, 0.45f, 0.15f), new Vector3(0.12f, 0.22f, 0.08f), Accent());
            Prim(PrimitiveType.Cube, "ClawC", v, new Vector3(0.25f, 0.75f, 0.15f), new Vector3(0.22f, 0.12f, 0.08f), Accent());
            Prim(PrimitiveType.Cube, "ClawD", v, new Vector3(-0.25f, 0.75f, 0.15f), new Vector3(0.22f, 0.12f, 0.08f), Accent());
            Prim(PrimitiveType.Cube, "TopPipe", v, new Vector3(0f, 1.45f, -0.15f), new Vector3(0.7f, 0.12f, 0.12f), MetalDark());
            // Machine only — no demo logs/bark props (Carlo: Stämme gehören nicht zur Maschine).
            Prim(PrimitiveType.Cube, "BarkChute", v, new Vector3(0.55f, 0.35f, 0.55f), new Vector3(0.45f, 0.12f, 0.35f), Hazard());
            BuildLamp(v, new Vector3(0.15f, 1.65f, 0.35f));
            BuildControlPanel(v, new Vector3(-0.45f, 1.15f, 0.55f));
        }

        private static void BuildAutoSeller(Transform root)
        {
            Transform v = NewVisualRoot(root);
            Prim(PrimitiveType.Cube, "Booth", v, new Vector3(0f, 0.7f, 0f), new Vector3(1.2f, 1.3f, 0.9f), Metal());
            Prim(PrimitiveType.Cube, "Counter", v, new Vector3(0f, 0.55f, 0.5f), new Vector3(1.3f, 0.12f, 0.35f), MetalDark());
            Prim(PrimitiveType.Cube, "Stripe", v, new Vector3(0f, 1.15f, 0.46f), new Vector3(1.0f, 0.12f, 0.05f), Hazard());
            BuildLamp(v, new Vector3(0f, 1.5f, 0.2f));
        }

        /// <summary>
        /// Placeholder Stammzerteiler until Tripo model lands. Named nodes: SawBlade, Roller_0..5
        /// match <see cref="FactoryMachineMotionSpec.StammzerteilerDefault"/>.
        /// </summary>
        private static void BuildStammzerteiler(Transform root)
        {
            Transform v = NewVisualRoot(root);
            Material olive = Olive();
            Material orange = SafetyOrange();

            // Concrete-ish base + dark legs.
            Prim(PrimitiveType.Cube, "BaseSlab", v, new Vector3(0f, 0.08f, 0f), new Vector3(5.6f, 0.16f, 2.4f), MetalDark());
            Prim(PrimitiveType.Cube, "LegL1", v, new Vector3(-2.2f, 0.35f, 0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());
            Prim(PrimitiveType.Cube, "LegL2", v, new Vector3(-2.2f, 0.35f, -0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());
            Prim(PrimitiveType.Cube, "LegR1", v, new Vector3(2.2f, 0.35f, 0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());
            Prim(PrimitiveType.Cube, "LegR2", v, new Vector3(2.2f, 0.35f, -0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());
            Prim(PrimitiveType.Cube, "LegM1", v, new Vector3(0f, 0.35f, 0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());
            Prim(PrimitiveType.Cube, "LegM2", v, new Vector3(0f, 0.35f, -0.9f), new Vector3(0.22f, 0.55f, 0.22f), MetalDark());

            // Side rails (safety orange).
            Prim(PrimitiveType.Cube, "RailFront", v, new Vector3(0f, 0.72f, 0.95f), new Vector3(5.4f, 0.12f, 0.1f), orange);
            Prim(PrimitiveType.Cube, "RailBack", v, new Vector3(0f, 0.72f, -0.95f), new Vector3(5.4f, 0.12f, 0.1f), orange);

            // Feed rollers along X (axis across belt = Z); named for motion.
            float[] rollerXs = { -2.2f, -1.4f, -0.7f, 0.7f, 1.4f, 2.2f };
            for (int i = 0; i < rollerXs.Length; i++)
            {
                Prim(
                    PrimitiveType.Cylinder,
                    "Roller_" + i,
                    v,
                    new Vector3(rollerXs[i], 0.58f, 0f),
                    new Vector3(0.28f, 0.85f, 0.28f),
                    Metal(),
                    Quaternion.Euler(90f, 0f, 0f));
            }

            // Olive gantry frame over the cut zone.
            Prim(PrimitiveType.Cube, "GantryLeft", v, new Vector3(-0.55f, 1.55f, 0f), new Vector3(0.35f, 1.9f, 1.6f), olive);
            Prim(PrimitiveType.Cube, "GantryRight", v, new Vector3(0.55f, 1.55f, 0f), new Vector3(0.35f, 1.9f, 1.6f), olive);
            Prim(PrimitiveType.Cube, "GantryTop", v, new Vector3(0f, 2.45f, 0f), new Vector3(1.5f, 0.28f, 1.5f), olive);
            Prim(PrimitiveType.Cube, "MotorHousing", v, new Vector3(0f, 2.75f, 0f), new Vector3(0.55f, 0.28f, 0.45f), MetalDark());

            // Orange blade arms + circular saw (spin axis = local Y after Z90 = world X).
            Prim(PrimitiveType.Cube, "ArmA", v, new Vector3(0f, 1.35f, 0.55f), new Vector3(0.18f, 0.55f, 0.18f), orange);
            Prim(PrimitiveType.Cube, "ArmB", v, new Vector3(0f, 1.35f, -0.55f), new Vector3(0.18f, 0.55f, 0.18f), orange);
            Prim(PrimitiveType.Cube, "ArmC", v, new Vector3(0f, 1.85f, 0.35f), new Vector3(0.16f, 0.35f, 0.16f), orange);
            Prim(
                PrimitiveType.Cylinder,
                "SawBlade",
                v,
                new Vector3(0f, 1.35f, 0f),
                new Vector3(1.35f, 0.06f, 1.35f),
                Blade(),
                Quaternion.Euler(0f, 0f, 90f));

            // Control panel on gantry.
            Prim(PrimitiveType.Cube, "ControlBox", v, new Vector3(0.85f, 1.55f, 0.55f), new Vector3(0.35f, 0.55f, 0.18f), MetalDark());
            Prim(PrimitiveType.Cube, "Screen", v, new Vector3(0.85f, 1.68f, 0.66f), new Vector3(0.22f, 0.14f, 0.02f), Lamp());
            Prim(PrimitiveType.Cylinder, "EStop", v, new Vector3(0.85f, 1.48f, 0.68f), new Vector3(0.1f, 0.04f, 0.1f), ButtonRed(),
                Quaternion.Euler(90f, 0f, 0f));

            // Machine only — no demo trunks/pieces (Carlo: Stämme auf Referenzbildern ≠ Teil der Maschine).
            BuildLamp(v, new Vector3(-0.55f, 2.55f, 0.55f));
        }

        private static void BuildGenericBay(Transform root, string id)
        {
            Transform v = NewVisualRoot(root);
            Prim(PrimitiveType.Cube, "Bay", v, new Vector3(0f, 0.6f, 0f), new Vector3(1.6f, 1.1f, 1.1f), Metal());
            Prim(PrimitiveType.Cube, "Stripe", v, new Vector3(0f, 0.35f, 0.56f), new Vector3(1.4f, 0.12f, 0.05f), Hazard());
            GameObject label = new GameObject("IdLabel");
            label.transform.SetParent(v, false);
            // Name encodes catalog id for debugging when no dedicated mesh exists yet.
            label.name = "Id_" + id;
        }

        private static void BuildLamp(Transform parent, Vector3 pos)
        {
            Prim(PrimitiveType.Cube, "LampArm", parent, pos + new Vector3(-0.15f, 0.05f, 0f), new Vector3(0.35f, 0.06f, 0.06f), MetalDark());
            Prim(PrimitiveType.Sphere, "Lamp", parent, pos + new Vector3(0.05f, -0.05f, 0f), new Vector3(0.22f, 0.16f, 0.22f), Lamp());
        }

        private static void BuildControlPanel(Transform parent, Vector3 pos)
        {
            Prim(PrimitiveType.Cube, "ControlBox", parent, pos, new Vector3(0.22f, 0.35f, 0.12f), MetalDark());
            Prim(PrimitiveType.Cylinder, "BtnRed", parent, pos + new Vector3(0f, 0.08f, 0.08f), new Vector3(0.06f, 0.02f, 0.06f), ButtonRed(),
                Quaternion.Euler(90f, 0f, 0f));
            Prim(PrimitiveType.Cylinder, "BtnGreen", parent, pos + new Vector3(0f, 0f, 0.08f), new Vector3(0.05f, 0.02f, 0.05f), ButtonGreen(),
                Quaternion.Euler(90f, 0f, 0f));
            Prim(PrimitiveType.Cylinder, "BtnBlue", parent, pos + new Vector3(0f, -0.08f, 0.08f), new Vector3(0.05f, 0.02f, 0.05f), ButtonBlue(),
                Quaternion.Euler(90f, 0f, 0f));
        }

        private static Transform NewVisualRoot(Transform root)
        {
            GameObject go = new GameObject(VisualRootName);
            go.transform.SetParent(root, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        private static void Prim(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 scale,
            Material mat,
            Quaternion? localRot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            go.transform.localScale = scale;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                // Disable immediately — Destroy() is deferred one frame and can shove the player.
                col.enabled = false;
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
        }

        private static void ApplyFactoryMaterials(GameObject visual)
        {
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    string n = shared[m] != null ? shared[m].name : string.Empty;
                    string obj = renderers[i].gameObject.name;
                    if (n.IndexOf("Hazard", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Hazard", StringComparison.OrdinalIgnoreCase) >= 0
                        || obj.IndexOf("Stripe", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Hazard();
                    }
                    else if (n.IndexOf("Accent", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Yellow", StringComparison.OrdinalIgnoreCase) >= 0
                             || obj.IndexOf("Chute", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Accent();
                    }
                    else if (n.IndexOf("Blade", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Saw", StringComparison.OrdinalIgnoreCase) >= 0
                             || obj.IndexOf("Wedge", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Drum", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Blade();
                    }
                    else if (n.IndexOf("WoodLight", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Plank", StringComparison.OrdinalIgnoreCase) >= 0
                             || obj.IndexOf("Firewood", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Chip", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = WoodLight();
                    }
                    else if (n.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Log", StringComparison.OrdinalIgnoreCase) >= 0
                             || obj.IndexOf("Scrap", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Wood();
                    }
                    else if (n.IndexOf("Lamp", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Lamp", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Lamp();
                    }
                    else if (n.IndexOf("Hose", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Hose", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = Hose();
                    }
                    else if (n.IndexOf("MetalDark", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Dark", StringComparison.OrdinalIgnoreCase) >= 0
                             || obj.IndexOf("Base", StringComparison.OrdinalIgnoreCase) >= 0 || obj.IndexOf("Bin", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = MetalDark();
                    }
                    else
                    {
                        shared[m] = Metal();
                    }
                }

                renderers[i].sharedMaterials = shared;
            }
        }

        private static Material Metal() => _metal ??= Flat("Mat_LP_FacMetal", new Color(0.55f, 0.57f, 0.60f));
        private static Material MetalDark() => _metalDark ??= Flat("Mat_LP_FacMetalDark", new Color(0.28f, 0.30f, 0.32f));
        private static Material Hazard() => _hazard ??= Flat("Mat_LP_FacHazard", new Color(0.95f, 0.78f, 0.10f));
        private static Material Accent() => _accent ??= Flat("Mat_LP_FacAccent", new Color(0.92f, 0.72f, 0.08f));
        private static Material Blade() => _blade ??= Flat("Mat_LP_FacBlade", new Color(0.78f, 0.80f, 0.84f));
        private static Material Wood() => _wood ??= Flat("Mat_LP_FacWood", new Color(0.48f, 0.30f, 0.16f));
        private static Material WoodLight() => _woodLight ??= Flat("Mat_LP_FacWoodLight", new Color(0.72f, 0.55f, 0.32f));
        private static Material Lamp() => _lamp ??= Flat("Mat_LP_FacLamp", new Color(1f, 0.90f, 0.35f));
        private static Material Hose() => _hose ??= Flat("Mat_LP_FacHose", new Color(0.08f, 0.08f, 0.09f));
        private static Material ButtonRed() => _buttonRed ??= Flat("Mat_LP_FacBtnRed", new Color(0.85f, 0.12f, 0.12f));
        private static Material ButtonGreen() => _buttonGreen ??= Flat("Mat_LP_FacBtnGreen", new Color(0.18f, 0.72f, 0.28f));
        private static Material ButtonBlue() => _buttonBlue ??= Flat("Mat_LP_FacBtnBlue", new Color(0.18f, 0.42f, 0.88f));
        private static Material Olive() => _olive ??= Flat("Mat_LP_FacOlive", new Color(0.42f, 0.48f, 0.28f));
        private static Material SafetyOrange() => _safetyOrange ??= Flat("Mat_LP_FacSafetyOrange", new Color(0.92f, 0.45f, 0.12f));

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
                if (shader != null && existing.shader != shader)
                {
                    existing.shader = shader;
                }

                ApplyColor(existing, color);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            Material mat = shader != null ? new Material(shader) : new Material(Shader.Find("Standard"));
            mat.name = name;
            ApplyColor(mat, color);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
#else
            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                            ?? Shader.Find("Standard");
            Material mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            mat.name = name;
            ApplyColor(mat, color);
            return mat;
#endif
        }

        private static void ApplyColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.color = color;
        }
    }
}
