using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeforestTheForest.Machines
{
    /// <summary>
    /// Builds garage vehicle silhouettes. Prefers Blender low-poly FBX (Art/Vehicles) with FPS cockpits;
    /// falls back to primitives when the mesh asset is missing (runtime / older builds).
    /// </summary>
    public static class VehicleVisualFactory
    {
        private const string VehicleArtFolder = "Assets/_Project/Art/Vehicles/";
        private static Material _sharedLit;

        public static void BuildInto(GameObject root, string vehicleId)
        {
            if (root == null)
            {
                return;
            }

            ClearBuiltVisuals(root.transform);

            string id = string.IsNullOrEmpty(vehicleId) ? "pickup_truck" : vehicleId;
            bool builtFromFbx = TryBuildFromBlenderFbx(root.transform, id);
            if (!builtFromFbx)
            {
                switch (id)
                {
                    case "pickup_truck":
                        BuildPickup(root.transform);
                        break;
                    case "flatbed_hauler":
                        BuildFlatbed(root.transform);
                        break;
                    case "heavy_logging_truck":
                        BuildHeavyTruck(root.transform);
                        break;
                    case "chainsaw_skidder":
                        BuildSkidder(root.transform);
                        break;
                    case "forest_harvester":
                        BuildHarvester(root.transform);
                        break;
                    case "feller_buncher":
                        BuildFellerBuncher(root.transform);
                        break;
                    case "mega_saw_crawler":
                        BuildMegaCrawler(root.transform);
                        break;
                    case "hand_cart":
                        BuildHandCart(root.transform);
                        break;
                    default:
                        BuildPickup(root.transform);
                        break;
                }
            }

            EnsureSeat(root.transform, id);
            EnsureCargoAnchor(root.transform, id);
        }

        public static Color BodyColorFor(string vehicleId)
        {
            // Logging-camp toy palette (matches Blender Mat_LP_Veh* / style ref).
            switch (vehicleId)
            {
                case "pickup_truck": return new Color(0.16f, 0.42f, 0.86f);
                case "flatbed_hauler": return new Color(0.18f, 0.58f, 0.32f);
                case "heavy_logging_truck": return new Color(0.42f, 0.26f, 0.16f);
                case "chainsaw_skidder": return new Color(0.92f, 0.48f, 0.10f);
                case "forest_harvester": return new Color(0.95f, 0.78f, 0.12f);
                case "feller_buncher": return new Color(0.82f, 0.16f, 0.14f);
                case "mega_saw_crawler": return new Color(0.32f, 0.42f, 0.22f);
                default: return new Color(0.45f, 0.45f, 0.48f);
            }
        }

        public static string FbxAssetNameFor(string vehicleId)
        {
            switch (vehicleId)
            {
                case "pickup_truck": return "Vehicle_Pickup_Truck_LowPoly";
                case "flatbed_hauler": return "Vehicle_Flatbed_Hauler_LowPoly";
                case "heavy_logging_truck": return "Vehicle_Heavy_Logging_Truck_LowPoly";
                case "chainsaw_skidder": return "Vehicle_Chainsaw_Skidder_LowPoly";
                case "forest_harvester": return "Vehicle_Forest_Harvester_LowPoly";
                case "feller_buncher": return "Vehicle_Feller_Buncher_LowPoly";
                case "mega_saw_crawler": return "Vehicle_Mega_Saw_Crawler_LowPoly";
                default: return null;
            }
        }

        private static bool TryBuildFromBlenderFbx(Transform root, string vehicleId)
        {
#if UNITY_EDITOR
            string assetName = FbxAssetNameFor(vehicleId);
            if (string.IsNullOrEmpty(assetName))
            {
                return false;
            }

            string path = VehicleArtFolder + assetName + ".fbx";
            EnsureModelReadable(path);
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null)
            {
                return false;
            }

            // Instantiate (not PrefabUtility) so Seat promote + material assigns serialize as real
            // children/refs. Nested FBX PrefabInstances were saving null material overrides → pink.
            GameObject visual = UnityEngine.Object.Instantiate(source, root);
            visual.name = assetName;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;

            StripImportColliders(visual);
            ApplyVehicleLowPolyMaterials(visual);
            FitHumanScale(visual.transform, vehicleId);
            // Blender fleet is authored nose-toward -Z (Hood -Z, Bed +Z). Unity drive/seat
            // conventions use +Z forward, so yaw the mesh 180° before promoting markers.
            visual.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            PromoteMarker(visual.transform, root, "Seat");
            PromoteMarker(visual.transform, root, "CargoAnchor");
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

        private static void StripImportColliders(GameObject visual)
        {
            Collider[] cols = visual.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(cols[i]);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(cols[i]);
                }
            }
        }

        private static void PromoteMarker(Transform visualRoot, Transform vehicleRoot, string markerName)
        {
            Transform marker = FindNamed(visualRoot, markerName);
            if (marker == null)
            {
                return;
            }

            // Keep world pose while making Seat / CargoAnchor a direct child for VehicleAgent.Find.
            Vector3 worldPos = marker.position;
            marker.SetParent(vehicleRoot, true);
            marker.position = worldPos;
            // Force vehicle-forward (+Z) so the boarded FPS camera faces the nose, not the bed.
            marker.rotation = vehicleRoot.rotation;
            // FitHumanScale lives on the visual; never bake that lossyScale into marker localScale
            // or enter/exit parenting will grow the player every cycle.
            marker.localScale = Vector3.one;
            marker.name = markerName;
        }

        /// <summary>
        /// Blender fleet is toy-compact (~2.8m pickup). Scale so longest horizontal axis matches
        /// human-readable logging-camp sizes next to a 1.8m player.
        /// </summary>
        private static void FitHumanScale(Transform visual, string vehicleId)
        {
            if (visual == null)
            {
                return;
            }

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
            {
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            float longest = Mathf.Max(bounds.size.x, bounds.size.z);
            float target = TargetLengthFor(vehicleId);
            if (longest < 0.05f || target <= 0f)
            {
                return;
            }

            float scale = target / longest;
            // Only grow undersized meshes; leave already-large imports alone.
            if (scale > 1.05f && scale < 4f)
            {
                visual.localScale = Vector3.one * scale;
            }
        }

        private static float TargetLengthFor(string vehicleId)
        {
            switch (vehicleId)
            {
                case "pickup_truck": return 4.6f;
                case "flatbed_hauler": return 6.8f;
                case "heavy_logging_truck": return 8.0f;
                case "chainsaw_skidder": return 5.2f;
                case "forest_harvester": return 5.8f;
                case "feller_buncher": return 5.8f;
                case "mega_saw_crawler": return 7.2f;
                default: return 4.6f;
            }
        }

        private static Transform FindNamed(Transform root, string exactName)
        {
            if (root == null)
            {
                return null;
            }

            if (string.Equals(root.name, exactName, StringComparison.Ordinal)
                || root.name.StartsWith(exactName + ".", StringComparison.Ordinal))
            {
                // Prefer empties / non-mesh markers over SeatCushion / SeatBack meshes.
                if (root.GetComponent<MeshFilter>() == null)
                {
                    return root;
                }
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindNamed(root.GetChild(i), exactName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void ApplyVehicleLowPolyMaterials(GameObject visual)
        {
            Material bodyBlue = Flat("Mat_LP_VehBodyBlue", new Color(0.16f, 0.42f, 0.86f));
            Material bodyGreen = Flat("Mat_LP_VehBodyGreen", new Color(0.18f, 0.58f, 0.32f));
            Material bodyBrown = Flat("Mat_LP_VehBodyBrown", new Color(0.42f, 0.26f, 0.16f));
            Material bodyOrange = Flat("Mat_LP_VehBodyOrange", new Color(0.92f, 0.48f, 0.10f));
            Material bodyYellow = Flat("Mat_LP_VehBodyYellow", new Color(0.95f, 0.78f, 0.12f));
            Material bodyRed = Flat("Mat_LP_VehBodyRed", new Color(0.82f, 0.16f, 0.14f));
            Material bodyOlive = Flat("Mat_LP_VehBodyOlive", new Color(0.32f, 0.42f, 0.22f));
            Material cabDark = Flat("Mat_LP_VehCabDark", new Color(0.14f, 0.16f, 0.18f));
            Material metal = Flat("Mat_LP_VehMetal", new Color(0.58f, 0.60f, 0.63f));
            Material metalDark = Flat("Mat_LP_VehMetalDark", new Color(0.30f, 0.32f, 0.34f));
            Material tire = Flat("Mat_LP_VehTire", new Color(0.06f, 0.06f, 0.07f));
            Material hub = Flat("Mat_LP_VehHub", new Color(0.70f, 0.72f, 0.74f));
            Material glass = Flat("Mat_LP_VehGlass", new Color(0.45f, 0.68f, 0.88f));
            Material glassDark = Flat("Mat_LP_VehGlassDark", new Color(0.22f, 0.30f, 0.38f));
            Material interior = Flat("Mat_LP_VehInterior", new Color(0.28f, 0.24f, 0.18f));
            Material seat = Flat("Mat_LP_VehSeat", new Color(0.48f, 0.22f, 0.14f));
            Material dash = Flat("Mat_LP_VehDash", new Color(0.16f, 0.16f, 0.17f));
            Material accent = Flat("Mat_LP_VehAccent", new Color(0.98f, 0.82f, 0.12f));
            Material accentRed = Flat("Mat_LP_VehAccentRed", new Color(0.82f, 0.16f, 0.14f));
            Material roofWhite = Flat("Mat_LP_VehRoofWhite", new Color(0.92f, 0.93f, 0.94f));
            Material wood = Flat("Mat_LP_VehWood", new Color(0.58f, 0.40f, 0.24f));
            Material saw = Flat("Mat_LP_VehSaw", new Color(0.78f, 0.80f, 0.82f));
            Material light = Flat("Mat_LP_VehLight", new Color(1f, 0.90f, 0.35f));

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    string n = shared[m] != null ? shared[m].name : string.Empty;
                    if (n.IndexOf("BodyBlue", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyBlue;
                    else if (n.IndexOf("BodyGreen", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyGreen;
                    else if (n.IndexOf("BodyBrown", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyBrown;
                    else if (n.IndexOf("BodyOrange", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyOrange;
                    else if (n.IndexOf("BodyYellow", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyYellow;
                    else if (n.IndexOf("BodyRed", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyRed;
                    else if (n.IndexOf("BodyOlive", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = bodyOlive;
                    else if (n.IndexOf("CabDark", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = cabDark;
                    else if (n.IndexOf("AccentRed", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = accentRed;
                    else if (n.IndexOf("RoofWhite", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofWhite;
                    else if (n.IndexOf("VehWood", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Mat_LP_VehWood", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = wood;
                    else if (n.IndexOf("MetalDark", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = metalDark;
                    else if (n.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = metal;
                    else if (n.IndexOf("Tire", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = tire;
                    else if (n.IndexOf("Hub", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = hub;
                    else if (n.IndexOf("GlassDark", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = glassDark;
                    else if (n.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = glass;
                    else if (n.IndexOf("Interior", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = interior;
                    else if (n.IndexOf("Seat", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = seat;
                    else if (n.IndexOf("Dash", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = dash;
                    else if (n.IndexOf("Accent", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = accent;
                    else if (n.IndexOf("Saw", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = saw;
                    else if (n.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = light;
                    else
                    {
                        // FBX Default-Material / missing URP import → pink. Map by mesh name.
                        shared[m] = RemapByRendererName(renderers[i].gameObject.name, bodyBlue, metal, tire, hub, glass, interior, seat, dash, accent, wood, saw, light, cabDark);
                    }
                }

                renderers[i].sharedMaterials = shared;
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderers[i].receiveShadows = true;
            }
        }

        private static Material RemapByRendererName(
            string objectName,
            Material body, Material metal, Material tire, Material hub, Material glass,
            Material interior, Material seat, Material dash, Material accent, Material wood,
            Material saw, Material light, Material cabDark)
        {
            string n = objectName ?? string.Empty;
            if (n.IndexOf("Tire", StringComparison.OrdinalIgnoreCase) >= 0) return tire;
            if (n.IndexOf("Hub", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Sprocket", StringComparison.OrdinalIgnoreCase) >= 0) return hub;
            if (n.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0) return glass;
            if (n.IndexOf("Seat", StringComparison.OrdinalIgnoreCase) >= 0) return seat;
            if (n.IndexOf("Dash", StringComparison.OrdinalIgnoreCase) >= 0) return dash;
            if (n.IndexOf("Steer", StringComparison.OrdinalIgnoreCase) >= 0) return metal;
            if (n.IndexOf("Cabin", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Interior", StringComparison.OrdinalIgnoreCase) >= 0) return interior;
            if (n.IndexOf("Saw", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Cutter", StringComparison.OrdinalIgnoreCase) >= 0) return saw;
            if (n.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0) return light;
            if (n.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0) return wood;
            if (n.IndexOf("Accent", StringComparison.OrdinalIgnoreCase) >= 0) return accent;
            if (n.IndexOf("Cab", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Roof", StringComparison.OrdinalIgnoreCase) >= 0) return cabDark;
            if (n.IndexOf("Wheel", StringComparison.OrdinalIgnoreCase) >= 0) return tire;
            if (n.IndexOf("Track", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Grill", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Bed", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Boom", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Jaw", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Claw", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Bunk", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Stake", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Rops", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Cage", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Chassis", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Flatbed", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Tailgate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Bumper", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Pedal", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Column", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Mirror", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Mount", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Deck", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Hull", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Bridge", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Hood", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Engine", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return metal;
            }

            return body;
        }

        private static Material Flat(string name, Color color)
        {
#if UNITY_EDITOR
            // Persist URP Lit assets so prefab bake keeps real material refs (not pink null overrides).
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

                ApplyFlatColor(existing, color);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            Material mat = shader != null ? new Material(shader) : MakeMaterial(color);
            mat.name = name;
            ApplyFlatColor(mat, color);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
#else
            Material mat = MakeMaterial(color);
            mat.name = name;
            return mat;
#endif
        }

        private static void ApplyFlatColor(Material mat, Color color)
        {
            if (mat == null)
            {
                return;
            }

            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.color = color;
            }

            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", 0.08f);
            }
        }

        private static void BuildPickup(Transform root)
        {
            Color body = BodyColorFor("pickup_truck");
            Color cab = new Color(0.12f, 0.28f, 0.48f);
            Color metal = new Color(0.55f, 0.58f, 0.62f);
            Part(PrimitiveType.Cube, "Chassis", root, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.45f, 2.6f), body);
            Part(PrimitiveType.Cube, "Cab", root, new Vector3(0f, 1.05f, 0.55f), new Vector3(1.35f, 0.75f, 1.1f), cab);
            Part(PrimitiveType.Cube, "Bed", root, new Vector3(0f, 0.75f, -0.75f), new Vector3(1.4f, 0.25f, 1.2f), metal);
            Part(PrimitiveType.Cube, "Tailgate", root, new Vector3(0f, 0.85f, -1.35f), new Vector3(1.35f, 0.35f, 0.08f), metal);
            Wheels(root, 0.95f, 0.85f, 0.28f, metal);
        }

        private static void BuildFlatbed(Transform root)
        {
            Color body = BodyColorFor("flatbed_hauler");
            Color metal = new Color(0.5f, 0.52f, 0.55f);
            Part(PrimitiveType.Cube, "Cab", root, new Vector3(0f, 1.0f, 1.4f), new Vector3(1.5f, 1.0f, 1.2f), body);
            Part(PrimitiveType.Cube, "Hood", root, new Vector3(0f, 0.7f, 2.15f), new Vector3(1.4f, 0.45f, 0.7f), body);
            Part(PrimitiveType.Cube, "Flatbed", root, new Vector3(0f, 0.7f, -0.6f), new Vector3(1.7f, 0.18f, 3.4f), metal);
            Part(PrimitiveType.Cube, "StakeL", root, new Vector3(-0.8f, 1.05f, -0.4f), new Vector3(0.08f, 0.7f, 2.8f), metal);
            Part(PrimitiveType.Cube, "StakeR", root, new Vector3(0.8f, 1.05f, -0.4f), new Vector3(0.08f, 0.7f, 2.8f), metal);
            Wheels(root, 1.35f, 1.1f, 0.32f, metal);
            Part(PrimitiveType.Cylinder, "WheelMidL", root, new Vector3(-0.95f, 0.32f, -0.2f), new Vector3(0.12f, 0.32f, 0.32f), metal);
            Part(PrimitiveType.Cylinder, "WheelMidR", root, new Vector3(0.95f, 0.32f, -0.2f), new Vector3(0.12f, 0.32f, 0.32f), metal);
        }

        private static void BuildHeavyTruck(Transform root)
        {
            Color body = BodyColorFor("heavy_logging_truck");
            Color cab = new Color(0.35f, 0.18f, 0.12f);
            Color metal = new Color(0.42f, 0.44f, 0.46f);
            Part(PrimitiveType.Cube, "Cab", root, new Vector3(0f, 1.25f, 1.7f), new Vector3(1.8f, 1.3f, 1.4f), cab);
            Part(PrimitiveType.Cube, "Chassis", root, new Vector3(0f, 0.55f, -0.2f), new Vector3(1.7f, 0.4f, 4.2f), body);
            Part(PrimitiveType.Cube, "BunkFront", root, new Vector3(0f, 1.1f, 0.2f), new Vector3(1.85f, 0.9f, 0.2f), metal);
            Part(PrimitiveType.Cube, "BunkMid", root, new Vector3(0f, 1.1f, -1.0f), new Vector3(1.85f, 0.9f, 0.2f), metal);
            Part(PrimitiveType.Cube, "BunkRear", root, new Vector3(0f, 1.1f, -2.2f), new Vector3(1.85f, 0.9f, 0.2f), metal);
            Wheels(root, 1.55f, 1.3f, 0.38f, metal);
            Part(PrimitiveType.Cylinder, "DualL", root, new Vector3(-1.05f, 0.38f, -1.4f), new Vector3(0.14f, 0.38f, 0.38f), metal);
            Part(PrimitiveType.Cylinder, "DualR", root, new Vector3(1.05f, 0.38f, -1.4f), new Vector3(0.14f, 0.38f, 0.38f), metal);
        }

        private static void BuildSkidder(Transform root)
        {
            Color body = BodyColorFor("chainsaw_skidder");
            Color metal = new Color(0.35f, 0.36f, 0.38f);
            Color saw = new Color(0.7f, 0.72f, 0.75f);
            Part(PrimitiveType.Cube, "Body", root, new Vector3(0f, 0.75f, 0f), new Vector3(1.5f, 0.9f, 2.4f), body);
            Part(PrimitiveType.Cube, "RollCage", root, new Vector3(0f, 1.45f, 0.35f), new Vector3(1.2f, 0.7f, 1.0f), metal);
            Part(PrimitiveType.Cube, "Boom", root, new Vector3(0f, 1.35f, 1.5f), new Vector3(0.22f, 0.22f, 1.6f), metal);
            Part(PrimitiveType.Cylinder, "SawDisk", root, new Vector3(0f, 1.2f, 2.35f), new Vector3(0.08f, 0.55f, 0.55f), saw);
            Part(PrimitiveType.Cylinder, "WheelFL", root, new Vector3(-0.9f, 0.5f, 0.85f), new Vector3(0.2f, 0.5f, 0.5f), metal);
            Part(PrimitiveType.Cylinder, "WheelFR", root, new Vector3(0.9f, 0.5f, 0.85f), new Vector3(0.2f, 0.5f, 0.5f), metal);
            Part(PrimitiveType.Cylinder, "WheelRL", root, new Vector3(-0.9f, 0.5f, -0.85f), new Vector3(0.2f, 0.5f, 0.5f), metal);
            Part(PrimitiveType.Cylinder, "WheelRR", root, new Vector3(0.9f, 0.5f, -0.85f), new Vector3(0.2f, 0.5f, 0.5f), metal);
        }

        private static void BuildHarvester(Transform root)
        {
            Color body = BodyColorFor("forest_harvester");
            Color cab = new Color(0.75f, 0.62f, 0.12f);
            Color metal = new Color(0.4f, 0.42f, 0.45f);
            Part(PrimitiveType.Cube, "Chassis", root, new Vector3(0f, 0.55f, 0f), new Vector3(1.7f, 0.55f, 2.8f), body);
            Part(PrimitiveType.Cube, "Cab", root, new Vector3(0f, 1.35f, 0.2f), new Vector3(1.3f, 1.1f, 1.3f), cab);
            Part(PrimitiveType.Cube, "BoomBase", root, new Vector3(0f, 1.5f, 0.9f), new Vector3(0.35f, 0.35f, 0.35f), metal);
            Part(PrimitiveType.Cube, "BoomArm", root, new Vector3(0f, 1.85f, 1.8f), new Vector3(0.25f, 0.25f, 2.0f), metal);
            Part(PrimitiveType.Cube, "Head", root, new Vector3(0f, 1.55f, 2.85f), new Vector3(0.7f, 0.55f, 0.55f), metal);
            Part(PrimitiveType.Cylinder, "Cutter", root, new Vector3(0f, 1.35f, 3.15f), new Vector3(0.08f, 0.4f, 0.4f), new Color(0.65f, 0.68f, 0.7f));
            Wheels(root, 1.0f, 0.95f, 0.35f, metal);
        }

        private static void BuildFellerBuncher(Transform root)
        {
            Color body = BodyColorFor("feller_buncher");
            Color metal = new Color(0.38f, 0.4f, 0.42f);
            Part(PrimitiveType.Cube, "Body", root, new Vector3(0f, 0.85f, -0.2f), new Vector3(1.8f, 1.1f, 2.6f), body);
            Part(PrimitiveType.Cube, "Cab", root, new Vector3(0f, 1.7f, 0.1f), new Vector3(1.2f, 0.9f, 1.1f), new Color(0.55f, 0.12f, 0.1f));
            Part(PrimitiveType.Cube, "Arm", root, new Vector3(0f, 1.8f, 1.6f), new Vector3(0.3f, 0.3f, 2.2f), metal);
            Part(PrimitiveType.Cube, "ClawBase", root, new Vector3(0f, 1.5f, 2.8f), new Vector3(0.9f, 0.35f, 0.45f), metal);
            Part(PrimitiveType.Cube, "JawL", root, new Vector3(-0.45f, 1.2f, 3.15f), new Vector3(0.18f, 0.7f, 0.18f), metal);
            Part(PrimitiveType.Cube, "JawR", root, new Vector3(0.45f, 1.2f, 3.15f), new Vector3(0.18f, 0.7f, 0.18f), metal);
            Part(PrimitiveType.Cylinder, "TrackL", root, new Vector3(-0.95f, 0.35f, 0f), new Vector3(0.35f, 1.2f, 0.45f), metal);
            Part(PrimitiveType.Cylinder, "TrackR", root, new Vector3(0.95f, 0.35f, 0f), new Vector3(0.35f, 1.2f, 0.45f), metal);
        }

        private static void BuildMegaCrawler(Transform root)
        {
            Color body = BodyColorFor("mega_saw_crawler");
            Color metal = new Color(0.3f, 0.32f, 0.34f);
            Color saw = new Color(0.62f, 0.65f, 0.68f);
            Part(PrimitiveType.Cube, "Hull", root, new Vector3(0f, 0.95f, 0f), new Vector3(2.4f, 1.2f, 3.6f), body);
            Part(PrimitiveType.Cube, "Bridge", root, new Vector3(0f, 1.9f, 0.4f), new Vector3(1.6f, 0.9f, 1.5f), new Color(0.18f, 0.24f, 0.14f));
            Part(PrimitiveType.Cube, "SawMount", root, new Vector3(0f, 1.4f, 2.0f), new Vector3(2.0f, 0.35f, 0.4f), metal);
            Part(PrimitiveType.Cylinder, "SawL", root, new Vector3(-0.7f, 1.4f, 2.55f), new Vector3(0.1f, 0.7f, 0.7f), saw);
            Part(PrimitiveType.Cylinder, "SawR", root, new Vector3(0.7f, 1.4f, 2.55f), new Vector3(0.1f, 0.7f, 0.7f), saw);
            Part(PrimitiveType.Cube, "TrackL", root, new Vector3(-1.2f, 0.35f, 0f), new Vector3(0.45f, 0.55f, 3.4f), metal);
            Part(PrimitiveType.Cube, "TrackR", root, new Vector3(1.2f, 0.35f, 0f), new Vector3(0.45f, 0.55f, 3.4f), metal);
            Part(PrimitiveType.Cube, "CargoDeck", root, new Vector3(0f, 1.35f, -1.2f), new Vector3(2.0f, 0.2f, 1.6f), metal);
        }

        private static void BuildHandCart(Transform root)
        {
            Color wood = new Color(0.4f, 0.28f, 0.15f);
            Color metal = new Color(0.55f, 0.58f, 0.62f);
            Part(PrimitiveType.Cube, "Bed", root, new Vector3(0f, 0.45f, 0f), new Vector3(1.1f, 0.2f, 1.6f), wood);
            Part(PrimitiveType.Cube, "HandleBar", root, new Vector3(0f, 0.85f, -0.85f), new Vector3(0.7f, 0.08f, 0.08f), metal);
            Part(PrimitiveType.Cylinder, "WheelL", root, new Vector3(-0.55f, 0.28f, 0.35f), new Vector3(0.08f, 0.28f, 0.28f), metal);
            Part(PrimitiveType.Cylinder, "WheelR", root, new Vector3(0.55f, 0.28f, 0.35f), new Vector3(0.08f, 0.28f, 0.28f), metal);
        }

        private static void Wheels(Transform root, float zFront, float zRear, float radius, Color metal)
        {
            float y = radius;
            float x = 0.85f + radius * 0.2f;
            Part(PrimitiveType.Cylinder, "WheelFL", root, new Vector3(-x, y, zFront), new Vector3(0.12f, radius, radius), metal);
            Part(PrimitiveType.Cylinder, "WheelFR", root, new Vector3(x, y, zFront), new Vector3(0.12f, radius, radius), metal);
            Part(PrimitiveType.Cylinder, "WheelRL", root, new Vector3(-x, y, -zRear), new Vector3(0.12f, radius, radius), metal);
            Part(PrimitiveType.Cylinder, "WheelRR", root, new Vector3(x, y, -zRear), new Vector3(0.12f, radius, radius), metal);
        }

        private static void EnsureSeat(Transform root, string vehicleId)
        {
            Transform existing = root.Find("Seat");
            if (existing == null)
            {
                existing = FindNamed(root, "Seat");
            }

            if (existing != null)
            {
                if (existing.parent != root)
                {
                    existing.SetParent(root, true);
                }

                existing.name = "Seat";
                existing.localRotation = Quaternion.identity;
                existing.localScale = Vector3.one;
                return;
            }

            GameObject seat = new GameObject("Seat");
            seat.transform.SetParent(root, false);
            seat.transform.localPosition = SeatFallbackLocal(vehicleId);
            seat.transform.localRotation = Quaternion.identity;
            seat.transform.localScale = Vector3.one;
        }

        private static Vector3 SeatFallbackLocal(string vehicleId)
        {
            // Eye-height attach points (cushion + ~0.55m) facing vehicle +Z.
            switch (vehicleId)
            {
                case "flatbed_hauler": return new Vector3(0f, 1.80f, 1.35f);
                case "heavy_logging_truck": return new Vector3(0f, 2.00f, 1.55f);
                case "chainsaw_skidder": return new Vector3(0f, 1.90f, 0.2f);
                case "forest_harvester": return new Vector3(0f, 1.90f, 0.15f);
                case "feller_buncher": return new Vector3(0f, 2.10f, 0.05f);
                case "mega_saw_crawler": return new Vector3(0f, 2.30f, 0.35f);
                default: return new Vector3(0f, 1.70f, 0.35f);
            }
        }

        private static void EnsureCargoAnchor(Transform root, string vehicleId)
        {
            Transform existing = root.Find("CargoAnchor");
            if (existing == null)
            {
                existing = FindNamed(root, "CargoAnchor");
            }

            if (existing != null)
            {
                if (existing.parent != root)
                {
                    existing.SetParent(root, true);
                }

                existing.name = "CargoAnchor";
                existing.localScale = Vector3.one;
                return;
            }

            Vector3 local = vehicleId switch
            {
                "flatbed_hauler" => new Vector3(0f, 0.9f, -0.5f),
                "heavy_logging_truck" => new Vector3(0f, 1.0f, -1.0f),
                "mega_saw_crawler" => new Vector3(0f, 1.55f, -1.1f),
                "pickup_truck" => new Vector3(0f, 0.95f, -0.7f),
                _ => new Vector3(0f, 1.0f, -0.4f)
            };

            GameObject cargo = new GameObject("CargoAnchor");
            cargo.transform.SetParent(root, false);
            cargo.transform.localPosition = local;
        }

        private static void ClearBuiltVisuals(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Transform child = root.GetChild(i);
                if (child.name == "Seat" || child.name == "CargoAnchor")
                {
                    continue;
                }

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

        private static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.transform.localRotation = type == PrimitiveType.Cylinder
                ? Quaternion.Euler(0f, 0f, 90f)
                : Quaternion.identity;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(col);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(col);
                }
            }

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = MakeMaterial(color);
            }

            return go;
        }

        private static Material MakeMaterial(Color color)
        {
            if (_sharedLit == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                {
                    shader = Shader.Find("Standard");
                }

                if (shader == null)
                {
                    shader = Shader.Find("Sprites/Default");
                }

                _sharedLit = shader != null ? new Material(shader) : null;
            }

            Material mat = _sharedLit != null ? new Material(_sharedLit) : new Material(Shader.Find("Sprites/Default"));
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.color = color;
            }

            return mat;
        }
    }
}
