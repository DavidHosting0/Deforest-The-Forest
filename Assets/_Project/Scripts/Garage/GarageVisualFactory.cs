using DeforestTheForest.Vehicles;
using TMPro;
using UnityEngine;
using Names = DeforestTheForest.GarageSystem.GarageLayout.Names;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Builds a complete garage (visuals, colliders, logic components) in the local space described by <see cref="GarageLayout"/>.
    /// Every part first asks the optional <see cref="PartProvider"/> for the real model (Tripo FBX, one per
    /// <see cref="GarageLayout.PartKeys"/> entry); without one it builds coloured primitives at the same positions, so the
    /// garage stays fully playable. Real parts are not fitted or scaled: they are placed at the positions from GarageFootprint.json.
    /// </summary>
    public static class GarageVisualFactory
    {
        /// <summary>Returns a fresh instance of the part (pivot on the floor at the part centre, +Z front) or null.</summary>
        public delegate GameObject PartProvider(string partKey);

        public static GameObject CreateGarage(string objectName = "PlaceableGarage", PartProvider provider = null)
        {
            GameObject root = new GameObject(objectName);
            Populate(root, provider);
            return root;
        }

        public static PlaceableGarage Populate(GameObject root, PartProvider provider)
        {
            Transform rootT = root.transform;
            Transform visual = Node(rootT, Names.Visual, Vector3.zero);

            BuildAnchors(rootT);
            BuildApron(visual);

            if (!UsePart(provider, GarageLayout.PartKeys.Building, visual, GarageLayout.PartKeys.Building, Vector3.zero, 0f))
            {
                BuildWorkshop(visual);
                BuildOffice(visual);
            }

            BuildBays(visual, provider);

            if (!UsePart(provider, GarageLayout.PartKeys.HeliPad, visual, GarageLayout.PartKeys.HeliPad, GarageLayout.HeliPadCenter, 0f))
            {
                BuildHeliPad(visual);
            }

            if (!UsePart(provider, GarageLayout.PartKeys.Windsock, visual, GarageLayout.PartKeys.Windsock, GarageLayout.WindsockBase, 0f))
            {
                BuildWindsock(visual);
            }

            if (!UsePart(provider, GarageLayout.PartKeys.Canopy, visual, GarageLayout.PartKeys.Canopy, GarageLayout.CanopyCenter, 0f))
            {
                BuildCanopy(visual);
            }

            if (!UsePart(provider, GarageLayout.PartKeys.Silo, visual, GarageLayout.PartKeys.Silo, GarageLayout.SiloCenter, 0f))
            {
                BuildSilo(visual);
            }

            BuildBeacons(visual, provider);
            BuildBollards(visual, provider);

            GarageDieselSilo groundSilo = BuildTank(rootT, Names.DieselSilo, GarageFuelKind.GroundDiesel,
                GarageLayout.SiloCenter + new Vector3(0f, 2f, 0f), GarageDieselSilo.DefaultSiloCapacityLiters);
            GarageDieselSilo heliTank = BuildTank(rootT, Names.HeliTank, GarageFuelKind.HeliFuel,
                GarageLayout.HeliPumpAnchor, GarageDieselSilo.DefaultHeliCapacityLiters);

            BuildLaptop(rootT);
            BuildConsole(rootT);

            FuelStationPad[] lanePads =
            {
                BuildLanePad(rootT, Names.LanePadPrefix + "1", GarageLayout.LaneCenterX(0), groundSilo),
                BuildLanePad(rootT, Names.LanePadPrefix + "2", GarageLayout.LaneCenterX(1), groundSilo)
            };

            for (int i = 0; i < GarageLayout.PumpSlots.Length; i++)
            {
                GarageLayout.PumpSlot slot = GarageLayout.PumpSlots[i];
                BuildPump(rootT, provider, GarageLayout.PartKeys.Pump, Names.PumpPrefix + (i + 1), slot.Position, slot.Yaw,
                    lanePads[slot.Lane], groundSilo, "Diesel");
            }

            FuelStationPad heliPad = BuildHeliFuelPad(rootT, heliTank);
            BuildPump(rootT, provider, GarageLayout.PartKeys.HeliPump, Names.HeliPump, GarageLayout.HeliPumpAnchor, 0f,
                heliPad, heliTank, "Heli-Treibstoff");

            PlaceableGarage garage = root.GetComponent<PlaceableGarage>();
            if (garage == null)
            {
                garage = root.AddComponent<PlaceableGarage>();
            }

            garage.AutoWire();
            if (root.GetComponent<GarageAnimator>() == null)
            {
                root.AddComponent<GarageAnimator>();
            }

            return garage;
        }

        private static void BuildAnchors(Transform root)
        {
            Node(root, Names.ServicePad, GarageLayout.ServicePadLocal);
            Node(root, Names.LaptopStand, GarageLayout.LaptopStand);
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                Node(root, Names.SpawnBayPrefix + (i + 1), GarageLayout.BaySpawnLocal(i));
                Node(root, Names.ParkBayPrefix + (i + 1), GarageLayout.BayParkLocal(i));
            }

            Node(root, Names.HeliPadSurface, GarageLayout.HeliTouchdown);
        }

        private static void BuildApron(Transform visual)
        {
            Material concrete = GarageMaterials.Get("Concrete", new Color(0.52f, 0.53f, 0.51f), 0.1f);
            Material asphalt = GarageMaterials.Get("Asphalt", new Color(0.17f, 0.18f, 0.18f), 0.08f);
            Transform apron = Node(visual, "Apron", Vector3.zero);
            Vector3 c = GarageLayout.FootprintCenter;
            Vector3 size = GarageLayout.FootprintSize;
            Box(apron, "Slab", new Vector3(c.x, -0.78f, c.z), new Vector3(size.x + 1.4f, 1.5f, size.z + 1.4f), concrete, true);
            float x0 = GarageLayout.WorkshopMinX;
            float x1 = GarageLayout.OfficeMaxX;
            float z0 = 0.6f;
            float z1 = GarageLayout.FootprintMax.z;
            Box(apron, "Forecourt", new Vector3((x0 + x1) * 0.5f, -0.035f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, 0.06f, z1 - z0), asphalt, false);
        }

        private static void BuildBays(Transform visual, PartProvider provider)
        {
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                Vector3 pos = GarageLayout.BayThresholdLocal(i);
                if (!UsePart(provider, GarageLayout.PartKeys.BayDoor, visual, Names.BayDoorName(i), pos, 0f))
                {
                    BuildPrimitiveBay(visual, i, pos);
                }
            }
        }

        private static void BuildPrimitiveBay(Transform visual, int index, Vector3 pos)
        {
            Material door = GarageMaterials.Get("Door", new Color(0.42f, 0.50f, 0.46f), 0.3f, 0.3f);
            Material slat = GarageMaterials.Get("DoorSlat", new Color(0.30f, 0.36f, 0.33f), 0.3f, 0.3f);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Transform bay = Node(visual, Names.BayDoorName(index), pos);
            GameObject panel = Box(bay, Names.DoorPanel, new Vector3(0f, GarageLayout.DoorHeight * 0.5f, 0f),
                new Vector3(GarageLayout.DoorWidth, GarageLayout.DoorHeight, 0.12f), door, true);
            for (int s = 1; s < 8; s++)
            {
                Box(panel.transform, "Slat" + s, new Vector3(0f, -0.5f + s / 8f, 0.52f), new Vector3(1f, 0.012f, 0.35f), slat, false);
            }

            Box(bay, "BayNumberPlate", new Vector3(0f, GarageLayout.DoorHeight + 0.75f, 0.3f), new Vector3(0.8f, 0.8f, 0.05f), trim, false);
            TextMeshPro number = CreateText(bay, "BayNumber", (index + 1).ToString(), 3.2f, new Vector3(0f, GarageLayout.DoorHeight + 0.75f, 0.34f), 180f);
            number.color = Color.white;
        }

        private static void BuildWorkshop(Transform visual)
        {
            Transform shop = Node(visual, "Workshop", Vector3.zero);
            Material wall = GarageMaterials.Get("WallPaint", new Color(0.80f, 0.78f, 0.70f), 0.12f);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Material roof = GarageMaterials.Get("RoofDark", new Color(0.20f, 0.23f, 0.22f), 0.15f);
                        float h = GarageLayout.WorkshopWallHeight;

            Box(shop, "WallBack", new Vector3(0f, h * 0.5f, -13.8f), new Vector3(20.4f, h, 0.4f), wall, true);
            Box(shop, "WallLeft", new Vector3(-10f, h * 0.5f, -7f), new Vector3(0.4f, h, 14f), wall, true);
            Box(shop, "WallRight", new Vector3(10f, h * 0.5f, -7f), new Vector3(0.4f, h, 14f), wall, true);

            float[] pillarX = { -9.8f, -5f, 0f, 5f, 9.8f };
            float[] pillarW = { 0.4f, 0.8f, 0.8f, 0.8f, 0.4f };
            for (int i = 0; i < pillarX.Length; i++)
            {
                Box(shop, "Pillar" + (i + 1), new Vector3(pillarX[i], h * 0.5f, -0.25f), new Vector3(pillarW[i], h, 0.5f), trim, true);
            }

            float headerBottom = GarageLayout.DoorHeight;
            Box(shop, "Header", new Vector3(0f, (headerBottom + h) * 0.5f, -0.25f), new Vector3(20f, h - headerBottom, 0.5f), wall, true);
            Box(shop, "HeaderTrim", new Vector3(0f, headerBottom + 0.1f, 0.03f), new Vector3(20f, 0.2f, 0.08f), trim, false);

            Box(shop, "RoofSlab", new Vector3(0f, 6.7f, -7f), new Vector3(20.8f, 0.4f, 14.4f), roof, true);
            Box(shop, "ParapetFront", new Vector3(0f, 7.3f, -0.1f), new Vector3(20.8f, 0.8f, 0.2f), trim, true);
            Box(shop, "ParapetLeft", new Vector3(-10.3f, 7.3f, -7f), new Vector3(0.2f, 0.8f, 14.4f), trim, true);
            Box(shop, "ParapetRight", new Vector3(10.3f, 7.3f, -7f), new Vector3(0.2f, 0.8f, 14.4f), trim, true);
            Box(shop, "ParapetBackA", new Vector3(-5.8f, 7.3f, -14.1f), new Vector3(8.8f, 0.8f, 0.2f), trim, true);
            Box(shop, "ParapetBackB", new Vector3(5.8f, 7.3f, -14.1f), new Vector3(8.8f, 0.8f, 0.2f), trim, true);

            TextMeshPro sign = CreateText(shop, "Sign", "GARAGE", 9f, new Vector3(0f, 5.45f, 0.1f), 180f);
            sign.color = new Color(0.95f, 0.92f, 0.8f);

            Material step = GarageMaterials.Get("StairConcrete", new Color(0.46f, 0.47f, 0.45f), 0.1f);
            const int steps = 19;
            float rise = GarageLayout.RoofTopHeight / steps;
            for (int i = 0; i < steps; i++)
            {
                float height = rise * (i + 1);
                Box(shop, "Stair" + (i + 1), new Vector3(10.45f - 0.55f * (i + 0.5f), height * 0.5f, -14.5f), new Vector3(0.55f, height, 1f), step, true);
            }
        }

        private static void BuildHeliPad(Transform visual)
        {
            Transform pad = Node(visual, "HeliPad", GarageLayout.HeliPadCenter);
            Material asphalt = GarageMaterials.Get("PadAsphalt", new Color(0.22f, 0.23f, 0.24f), 0.1f);
            Material yellow = GarageMaterials.Get("PadYellow", new Color(0.95f, 0.76f, 0.12f), 0.1f);
            Material white = GarageMaterials.Get("PadWhite", new Color(0.92f, 0.92f, 0.9f), 0.1f);
            Box(pad, "PadSurface", new Vector3(0f, 0.012f, 0f), new Vector3(GarageLayout.HeliPadHalfExtents.x * 2f, 0.024f, GarageLayout.HeliPadHalfExtents.y * 2f), asphalt, false);
            Cyl(pad, "RingOuter", new Vector3(0f, 0.03f, 0f), 4.9f, 0.012f, yellow, false, Vector3.zero);
            Cyl(pad, "RingInner", new Vector3(0f, 0.04f, 0f), 4.55f, 0.012f, asphalt, false, Vector3.zero);
            Box(pad, "HLeft", new Vector3(-1.1f, 0.055f, 0f), new Vector3(0.5f, 0.012f, 4.2f), white, false);
            Box(pad, "HRight", new Vector3(1.1f, 0.055f, 0f), new Vector3(0.5f, 0.012f, 4.2f), white, false);
            Box(pad, "HBar", new Vector3(0f, 0.055f, 0f), new Vector3(2.2f, 0.012f, 0.5f), white, false);
            Node(pad, Names.HeliPumpAnchor, GarageLayout.HeliPumpAnchor - GarageLayout.HeliPadCenter);
        }

        private static void BuildBeacons(Transform visual, PartProvider provider)
        {
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material lamp = GarageMaterials.GetEmissive("LampRed", new Color(0.7f, 0.1f, 0.08f), new Color(2.4f, 0.12f, 0.08f));

            for (int i = 0; i < GarageLayout.BeaconPositions.Length; i++)
            {
                Vector3 pos = GarageLayout.BeaconPositions[i];
                string name = "Beacon" + (i + 1);
                if (UsePart(provider, GarageLayout.PartKeys.Beacon, visual, name, pos, 0f))
                {
                    continue;
                }

                if (pos.y < GarageLayout.SiloHeight - 0.5f)
                {
                    pos.y = GarageLayout.RoofTopHeight;
                }

                Transform beacon = Node(visual, name, pos);
                Cyl(beacon, "Post", new Vector3(0f, 0.6f, 0f), 0.07f, 1.2f, steel, false, Vector3.zero);
                Sphere(beacon, Names.Lamp, new Vector3(0f, 1.38f, 0f), 0.46f, lamp);
            }
        }

        private static void BuildBollards(Transform visual, PartProvider provider)
        {
            Material yellow = GarageMaterials.Get("PadYellow", new Color(0.95f, 0.76f, 0.12f), 0.1f);
            for (int i = 0; i < GarageLayout.BollardPositions.Length; i++)
            {
                Vector3 pos = GarageLayout.BollardPositions[i];
                string name = "Bollard" + (i + 1);
                if (UsePart(provider, GarageLayout.PartKeys.Bollard, visual, name, pos, 0f))
                {
                    continue;
                }

                Transform bollard = Node(visual, name, pos);
                Cyl(bollard, "Post", new Vector3(0f, 0.5f, 0f), 0.14f, 1f, yellow, true, Vector3.zero);
            }
        }

        private static void BuildWindsock(Transform visual)
        {
            Transform root = Node(visual, "Windsock", GarageLayout.WindsockBase);
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material orange = GarageMaterials.Get("SockOrange", new Color(0.96f, 0.45f, 0.1f), 0.1f);
            Material white = GarageMaterials.Get("SockWhite", new Color(0.95f, 0.95f, 0.92f), 0.1f);
            Cyl(root, "Pole", new Vector3(0f, 1.6f, 0f), 0.06f, 3.2f, steel, false, Vector3.zero);
            Transform sock = Node(root, Names.Sock, new Vector3(0f, 3.1f, 0f));
            float[] radius = { 0.22f, 0.18f, 0.14f, 0.10f };
            for (int i = 0; i < radius.Length; i++)
            {
                Cyl(sock, "Segment" + (i + 1), new Vector3(0f, 0f, 0.2f + i * 0.4f), radius[i], 0.4f,
                    i % 2 == 0 ? orange : white, false, new Vector3(90f, 0f, 0f));
            }
        }

        private static void BuildOffice(Transform visual)
        {
            Transform office = Node(visual, "Office", Vector3.zero);
            Material wall = GarageMaterials.Get("WallPaint", new Color(0.80f, 0.78f, 0.70f), 0.12f);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Material wood = GarageMaterials.Get("OfficeWood", new Color(0.50f, 0.34f, 0.18f), 0.2f);
            Material floor = GarageMaterials.Get("OfficeFloor", new Color(0.38f, 0.30f, 0.20f), 0.1f);
            Material dark = GarageMaterials.Get("OfficeDark", new Color(0.12f, 0.13f, 0.14f), 0.2f);
            float height = GarageLayout.OfficeHeight;
            float cx = (GarageLayout.OfficeMinX + GarageLayout.OfficeMaxX) * 0.5f;
            float cz = (GarageLayout.OfficeMinZ + GarageLayout.OfficeMaxZ) * 0.5f;
            float w = GarageLayout.OfficeMaxX - GarageLayout.OfficeMinX;
            float d = GarageLayout.OfficeMaxZ - GarageLayout.OfficeMinZ;
            float doorX = GarageLayout.LaptopPosition.x;
            const float doorHalf = 1f;
            float leftEdge = GarageLayout.OfficeMinX - 0.15f;
            float rightEdge = GarageLayout.OfficeMaxX + 0.15f;

            Box(office, "WallBack", new Vector3(cx, height * 0.5f, GarageLayout.OfficeMinZ), new Vector3(w + 0.3f, height, 0.3f), wall, true);
            Box(office, "WallOuter", new Vector3(GarageLayout.OfficeMaxX, height * 0.5f, cz), new Vector3(0.3f, height, d + 0.3f), wall, true);
            float aWidth = doorX - doorHalf - leftEdge;
            float bWidth = rightEdge - (doorX + doorHalf);
            Box(office, "WallFrontA", new Vector3(leftEdge + aWidth * 0.5f, height * 0.5f, GarageLayout.OfficeMaxZ), new Vector3(aWidth, height, 0.3f), wall, true);
            Box(office, "WallFrontB", new Vector3(rightEdge - bWidth * 0.5f, height * 0.5f, GarageLayout.OfficeMaxZ), new Vector3(bWidth, height, 0.3f), wall, true);
            Box(office, "Lintel", new Vector3(doorX, height - 0.45f, GarageLayout.OfficeMaxZ), new Vector3(doorHalf * 2f, 0.9f, 0.3f), wall, false);
            Box(office, "Roof", new Vector3(cx, height + 0.12f, cz), new Vector3(w + 0.8f, 0.25f, d + 0.8f), trim, true);
            Box(office, "Floor", new Vector3(cx, 0.06f, cz), new Vector3(w - 0.2f, 0.02f, d - 0.2f), floor, false);

            Box(office, "Desk", new Vector3(doorX, 0.45f, GarageLayout.LaptopPosition.z - 0.3f), new Vector3(2.6f, 0.9f, 0.9f), wood, true);
            Box(office, "Chair", new Vector3(doorX, 0.28f, GarageLayout.LaptopPosition.z - 1.4f), new Vector3(0.55f, 0.55f, 0.55f), dark, false);
            Box(office, "ChairBack", new Vector3(doorX, 0.75f, GarageLayout.LaptopPosition.z - 1.67f), new Vector3(0.55f, 0.6f, 0.08f), dark, false);
            Box(office, "Shelf", new Vector3(GarageLayout.OfficeMaxX - 0.5f, 1.0f, -8f), new Vector3(0.5f, 2f, 2.6f), wood, true);
        }

        private static void BuildCanopy(Transform visual)
        {
            Transform canopy = Node(visual, "Canopy", Vector3.zero);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material concrete = GarageMaterials.Get("Concrete", new Color(0.52f, 0.53f, 0.51f), 0.1f);
            Material light = GarageMaterials.GetEmissive("CanopyLight", new Color(0.9f, 0.9f, 0.8f), new Color(1.6f, 1.55f, 1.3f));
            float cx = GarageLayout.CanopyCenter.x;
            float cz = GarageLayout.CanopyCenter.z;
            float h = GarageLayout.CanopyHeight;

            Box(canopy, "Roof", new Vector3(cx, h + 0.15f, cz),
                new Vector3(GarageLayout.CanopyMaxX - GarageLayout.CanopyMinX + 1.4f, 0.3f, GarageLayout.CanopyMaxZ - GarageLayout.CanopyMinZ + 1.4f), trim, true);
            float[] zs = { GarageLayout.CanopyMinZ + 0.1f, cz, GarageLayout.CanopyMaxZ - 0.1f };
            for (int i = 0; i < zs.Length; i++)
            {
                Cyl(canopy, "ColumnL" + (i + 1), new Vector3(GarageLayout.CanopyMaxX - 0.4f, h * 0.5f, zs[i]), 0.22f, h, steel, true, Vector3.zero);
                Cyl(canopy, "ColumnR" + (i + 1), new Vector3(GarageLayout.CanopyMinX + 0.4f, h * 0.5f, zs[i]), 0.22f, h, steel, true, Vector3.zero);
            }

            Box(canopy, "Island", new Vector3(GarageLayout.IslandX, GarageLayout.IslandTopY * 0.5f, GarageLayout.IslandZ), new Vector3(1.4f, GarageLayout.IslandTopY, 5.5f), concrete, true);
            for (int i = 0; i < 3; i++)
            {
                Box(canopy, "CanopyLight" + (i + 1), new Vector3(GarageLayout.IslandX, h - 0.02f, cz - 5.5f + i * 5.5f), new Vector3(2.4f, 0.06f, 0.6f), light, false);
            }
        }

        private static void BuildSilo(Transform visual)
        {
            Transform silo = Node(visual, "Silo", GarageLayout.SiloCenter);
            Material steel = GarageMaterials.Get("SiloSteel", new Color(0.70f, 0.72f, 0.72f), 0.55f, 0.55f);
            Material band = GarageMaterials.Get("PadYellow", new Color(0.95f, 0.76f, 0.12f), 0.1f);
            Material glass = GarageMaterials.Get("GaugeGlass", new Color(0.08f, 0.1f, 0.12f), 0.8f);
            Material fill = GarageMaterials.GetEmissive("GaugeFill", new Color(0.2f, 0.75f, 0.35f), new Color(0.3f, 1.5f, 0.5f));
            Cyl(silo, "Tank", new Vector3(0f, GarageLayout.SiloHeight * 0.5f, 0f), GarageLayout.SiloRadius, GarageLayout.SiloHeight, steel, true, Vector3.zero);
            Cyl(silo, "Band", new Vector3(0f, 2.2f, 0f), GarageLayout.SiloRadius + 0.03f, 0.5f, band, false, Vector3.zero);
            Cyl(silo, "Band2", new Vector3(0f, 8.2f, 0f), GarageLayout.SiloRadius + 0.03f, 0.5f, band, false, Vector3.zero);

            Transform gauge = Node(silo, Names.SiloGauge, new Vector3(GarageLayout.SiloRadius + 0.08f, 3.0f, 0f));
            Box(gauge, "Tube", new Vector3(0f, 1.8f, 0f), new Vector3(0.2f, 3.8f, 0.14f), glass, false);
            Transform fillPivot = Node(gauge, "GaugeFill", new Vector3(0.02f, 0.06f, 0f));
            Box(fillPivot, "FillMesh", new Vector3(0f, 1.74f, 0f), new Vector3(0.12f, 3.48f, 0.08f), fill, false);
        }

        private static GarageDieselSilo BuildTank(Transform root, string name, GarageFuelKind kind, Vector3 localPos, float capacity)
        {
            Transform node = Node(root, name, localPos);
            GarageDieselSilo tank = node.gameObject.AddComponent<GarageDieselSilo>();
            tank.Configure(kind, capacity, 0f, kind == GarageFuelKind.GroundDiesel ? "Diesel-Silo" : "Heli-Treibstofftank");
            return tank;
        }

        /// <summary>
        /// The interaction node sits at the laptop position from GarageFootprint.json. With the real building the visible laptop
        /// (OfficeLaptop / LaptopScreen) belongs to the building mesh; the primitive fallback draws its own.
        /// </summary>
        private static void BuildLaptop(Transform root)
        {
            Transform laptop = Node(root, Names.Laptop, GarageLayout.LaptopPosition);
            if (PlaceableGarage.FindDeep(root, Names.LaptopScreen) == null)
            {
                Material body = GarageMaterials.Get("LaptopBody", new Color(0.14f, 0.15f, 0.17f), 0.5f, 0.4f);
                Material screen = GarageMaterials.GetEmissive("LaptopScreen", new Color(0.05f, 0.12f, 0.16f), new Color(0.2f, 0.85f, 1.1f));
                Box(laptop, "Base", Vector3.zero, new Vector3(0.42f, 0.025f, 0.3f), body, false);
                Transform hinge = Node(laptop, "ScreenHinge", new Vector3(0f, 0.0125f, -0.14f), new Vector3(-15f, 0f, 0f));
                Box(hinge, "Lid", new Vector3(0f, 0.14f, 0f), new Vector3(0.42f, 0.28f, 0.012f), body, false);
                Box(hinge, Names.LaptopScreen, new Vector3(0f, 0.14f, 0.008f), new Vector3(0.38f, 0.24f, 0.004f), screen, false);
            }

            BoxCollider box = laptop.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.2f, 0f);
            box.size = new Vector3(0.7f, 0.5f, 0.6f);
            laptop.gameObject.AddComponent<GarageLaptopTerminal>();
        }

        private static void BuildConsole(Transform root)
        {
            Transform console = Node(root, Names.Console, GarageLayout.ConsolePosition);
            Material body = GarageMaterials.Get("ConsoleBody", new Color(0.17f, 0.36f, 0.25f), 0.3f, 0.2f);
            Material screen = GarageMaterials.GetEmissive("ConsoleScreen", new Color(0.05f, 0.12f, 0.16f), new Color(0.3f, 0.9f, 0.6f));
            Box(console, "Pedestal", new Vector3(0f, 0.55f, 0f), new Vector3(0.9f, 1.1f, 0.6f), body, true);
            Transform head = Node(console, "ConsoleHead", new Vector3(0f, 1.2f, 0.05f), new Vector3(-30f, 0f, 0f));
            Box(head, "Frame", Vector3.zero, new Vector3(0.9f, 0.55f, 0.1f), body, false);
            Box(head, "ConsoleScreen", new Vector3(0f, 0f, 0.055f), new Vector3(0.78f, 0.43f, 0.01f), screen, false);
            console.gameObject.AddComponent<GarageWorkshopConsole>();
        }

        private static FuelStationPad BuildLanePad(Transform root, string name, float laneX, GarageDieselSilo source)
        {
            GameObject padObject = new GameObject(name);
            padObject.transform.SetParent(root, false);
            padObject.transform.localPosition = new Vector3(laneX, 0f, GarageLayout.TruckPadCenterZ);
            FuelStationPad pad = padObject.AddComponent<FuelStationPad>();
            Vector3 size = new Vector3(GarageLayout.TruckPadWidth, GarageLayout.TruckPadHeight, GarageLayout.TruckPadLength);
            pad.BindToSilo(source, FuelPadFilter.GroundOnly, size, new Vector3(0f, size.y * 0.5f, 0f));
            return pad;
        }

        private static FuelStationPad BuildHeliFuelPad(Transform root, GarageDieselSilo source)
        {
            GameObject padObject = new GameObject(Names.LanePadPrefix + "Heli");
            padObject.transform.SetParent(root, false);
            padObject.transform.localPosition = GarageLayout.HeliTouchdown;
            FuelStationPad pad = padObject.AddComponent<FuelStationPad>();
            Vector3 size = new Vector3(GarageLayout.HeliPadHalfExtents.x * 2f, GarageLayout.HeliPadFuelVolumeHeight, GarageLayout.HeliPadHalfExtents.y * 2f);
            pad.BindToSilo(source, FuelPadFilter.AircraftOnly, size, new Vector3(0f, size.y * 0.5f, 0f));
            return pad;
        }

        private static void BuildPump(Transform root, PartProvider provider, string partKey, string name, Vector3 localPos, float yaw,
            FuelStationPad pad, GarageDieselSilo source, string label)
        {
            Transform pump = Node(root, name, localPos, new Vector3(0f, yaw, 0f));
            if (!UsePart(provider, partKey, pump, partKey, Vector3.zero, 0f))
            {
                BuildPrimitivePump(pump);
            }

            BoxCollider box = pump.gameObject.AddComponent<BoxCollider>();
            bool heli = partKey == GarageLayout.PartKeys.HeliPump;
            box.center = new Vector3(0f, heli ? 0.85f : 1f, 0f);
            box.size = heli ? new Vector3(1.5f, 1.7f, 1.5f) : new Vector3(1.3f, 2.1f, 0.9f);

            GaragePumpPoint point = pump.gameObject.AddComponent<GaragePumpPoint>();
            point.Configure(pad, source, label);
        }

        private static void BuildPrimitivePump(Transform pump)
        {
            Material body = GarageMaterials.Get("PumpBody", new Color(0.82f, 0.18f, 0.14f), 0.4f, 0.2f);
            Material dark = GarageMaterials.Get("PumpDark", new Color(0.08f, 0.09f, 0.1f), 0.3f);
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material display = GarageMaterials.GetEmissive("PumpDisplay", new Color(0.04f, 0.1f, 0.05f), new Color(0.1f, 1.1f, 0.3f));

            Box(pump, "Body", new Vector3(0f, 1f, 0f), new Vector3(0.7f, 2f, 0.5f), body, false);
            Box(pump, "Cap", new Vector3(0f, 2.05f, 0f), new Vector3(0.78f, 0.12f, 0.58f), dark, false);
            Box(pump, Names.Display, new Vector3(0f, 1.5f, 0.26f), new Vector3(0.45f, 0.28f, 0.03f), display, false);

            Transform reel = Node(pump, Names.HoseReel, new Vector3(0.45f, 1.2f, 0f));
            Cyl(reel, "ReelMesh", Vector3.zero, 0.22f, 0.2f, steel, false, new Vector3(0f, 0f, 90f));
            Box(reel, "ReelSpoke", Vector3.zero, new Vector3(0.22f, 0.05f, 0.05f), dark, false);

            Transform hoseNozzle = Node(pump, Names.HoseNozzle, new Vector3(0.38f, 0.95f, 0.22f));
            Transform nozzle = Node(hoseNozzle, Names.Nozzle, Vector3.zero);
            Box(nozzle, "Grip", new Vector3(0f, -0.04f, 0f), new Vector3(0.05f, 0.12f, 0.05f), dark, false);
            Box(nozzle, "Barrel", new Vector3(0f, 0.02f, 0.1f), new Vector3(0.05f, 0.05f, 0.24f), steel, false);
        }

        private static bool UsePart(PartProvider provider, string key, Transform parent, string nodeName, Vector3 localPos, float yaw)
        {
            GameObject part = provider != null ? provider(key) : null;
            if (part == null)
            {
                return false;
            }

            part.name = nodeName;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return true;
        }

        private static Transform Node(Transform parent, string name, Vector3 localPos, Vector3 euler = default)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(euler);
            return go.transform;
        }

        private static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material material, bool collider)
        {
            return Prim(parent, name, PrimitiveType.Cube, pos, size, material, collider, Vector3.zero);
        }

        private static GameObject Cyl(Transform parent, string name, Vector3 pos, float radius, float height, Material material, bool collider, Vector3 euler)
        {
            return Prim(parent, name, PrimitiveType.Cylinder, pos, new Vector3(radius * 2f, height * 0.5f, radius * 2f), material, collider, euler);
        }

        private static GameObject Sphere(Transform parent, string name, Vector3 pos, float diameter, Material material)
        {
            return Prim(parent, name, PrimitiveType.Sphere, pos, Vector3.one * diameter, material, false, Vector3.zero);
        }

        private static GameObject Prim(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material material, bool collider, Vector3 euler)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = GarageMaterials.GetMesh(type);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (collider)
            {
                BoxCollider box = go.AddComponent<BoxCollider>();
                box.size = type == PrimitiveType.Cylinder ? new Vector3(1f, 2f, 1f) : Vector3.one;
            }

            return go;
        }

        private static TextMeshPro CreateText(Transform parent, string name, string text, float fontSize, Vector3 pos, float yaw)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            TextMeshPro tmp = go.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(12f, 2f);
            return tmp;
        }
    }
}
