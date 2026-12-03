using UnityEngine;

namespace DeforestTheForest.Machines
{
    /// <summary>
    /// Builds distinct primitive silhouettes per garage vehicle id so spawned units are readable at a glance.
    /// Used by Garage/CampShop runtime fallback and VerticalSliceBuilder prefab baking.
    /// </summary>
    public static class VehicleVisualFactory
    {
        private static Material _sharedLit;

        public static void BuildInto(GameObject root, string vehicleId)
        {
            if (root == null)
            {
                return;
            }

            ClearBuiltVisuals(root.transform);

            string id = string.IsNullOrEmpty(vehicleId) ? "pickup_truck" : vehicleId;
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

            EnsureSeat(root.transform);
            EnsureCargoAnchor(root.transform, id);
        }

        public static Color BodyColorFor(string vehicleId)
        {
            switch (vehicleId)
            {
                case "pickup_truck": return new Color(0.18f, 0.42f, 0.72f);
                case "flatbed_hauler": return new Color(0.22f, 0.55f, 0.28f);
                case "heavy_logging_truck": return new Color(0.28f, 0.22f, 0.18f);
                case "chainsaw_skidder": return new Color(0.85f, 0.45f, 0.12f);
                case "forest_harvester": return new Color(0.92f, 0.78f, 0.18f);
                case "feller_buncher": return new Color(0.72f, 0.16f, 0.14f);
                case "mega_saw_crawler": return new Color(0.25f, 0.32f, 0.18f);
                default: return new Color(0.45f, 0.45f, 0.48f);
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

        private static void EnsureSeat(Transform root)
        {
            if (root.Find("Seat") != null)
            {
                return;
            }

            GameObject seat = new GameObject("Seat");
            seat.transform.SetParent(root, false);
            seat.transform.localPosition = new Vector3(0f, 1.35f, 0.35f);
            seat.transform.localRotation = Quaternion.identity;
        }

        private static void EnsureCargoAnchor(Transform root, string vehicleId)
        {
            Transform existing = root.Find("CargoAnchor");
            if (existing != null)
            {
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
