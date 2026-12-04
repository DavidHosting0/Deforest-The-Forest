using DeforestTheForest.Vehicles;
using TMPro;
using UnityEngine;
using Names = DeforestTheForest.GarageSystem.GarageLayout.Names;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Builds a complete garage (visuals, colliders, logic components) in the local space described by <see cref="GarageLayout"/>.
    /// Every part first asks the optional <see cref="PartProvider"/> for a real model (Tripo FBX); without one it builds
    /// coloured primitives, so the garage is fully playable before the models exist.
    /// A provided part must have its origin on the floor at the part centre and +Z facing the front, see the handoff.
    /// </summary>
    public static class GarageVisualFactory
    {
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

            GameObject combined = provider != null ? provider(GarageLayout.PartKeys.Combined) : null;
            if (combined != null)
            {
                Attach(combined, visual, GarageLayout.PartKeys.Combined, Vector3.zero, 0f);
            }
            else
            {
                if (!UsePart(provider, GarageLayout.PartKeys.Workshop, visual, Vector3.zero, 0f))
                {
                    BuildWorkshop(visual);
                }

                if (!UsePart(provider, GarageLayout.PartKeys.HeliPad, visual, GarageLayout.HeliPadCenter, 0f))
                {
                    BuildHeliPad(visual);
                }

                if (!UsePart(provider, GarageLayout.PartKeys.Windsock, visual, GarageLayout.WindsockBase, 0f))
                {
                    BuildWindsock(visual);
                }

                if (!UsePart(provider, GarageLayout.PartKeys.Office, visual, Vector3.zero, 0f))
                {
                    BuildOffice(visual);
                }

                if (!UsePart(provider, GarageLayout.PartKeys.Canopy, visual, Vector3.zero, 0f))
                {
                    BuildCanopy(visual);
                }

                if (!UsePart(provider, GarageLayout.PartKeys.Silo, visual, GarageLayout.SiloCenter, 0f))
                {
                    BuildSilo(visual);
                }

                BuildBeacons(visual);
            }

            GarageDieselSilo groundSilo = BuildTank(rootT, Names.DieselSilo, GarageFuelKind.GroundDiesel,
                GarageLayout.SiloCenter + new Vector3(0f, 2f, 0f), GarageDieselSilo.DefaultSiloCapacityLiters);
            GarageDieselSilo heliTank = BuildTank(rootT, Names.HeliTank, GarageFuelKind.HeliFuel,
                GarageLayout.HeliPumpPosition, GarageDieselSilo.DefaultHeliCapacityLiters);

            BuildLaptop(rootT, provider);
            BuildConsole(rootT);
            BuildPump(rootT, provider, Names.PumpLane1, new Vector3(GarageLayout.IslandX, 0.2f, GarageLayout.IslandZ - 1.2f), -90f,
                groundSilo, FuelPadFilter.GroundOnly, "Diesel", new Vector3(GarageLayout.LaneCenterX1, 0f, GarageLayout.TruckPadCenterZ));
            BuildPump(rootT, provider, Names.PumpLane2, new Vector3(GarageLayout.IslandX, 0.2f, GarageLayout.IslandZ + 1.2f), 90f,
                groundSilo, FuelPadFilter.GroundOnly, "Diesel", new Vector3(GarageLayout.LaneCenterX2, 0f, GarageLayout.TruckPadCenterZ));
            BuildPump(rootT, provider, Names.HeliPump, GarageLayout.HeliPumpPosition, -56f,
                heliTank, FuelPadFilter.AircraftOnly, "Heli-Treibstoff", GarageLayout.HeliPadCenter);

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
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                Node(root, Names.SpawnBayPrefix + (i + 1), GarageLayout.BaySpawnLocal(i));
            }

            Node(root, Names.HeliPadSurface, GarageLayout.HeliPadCenter);
        }

        private static void BuildApron(Transform visual)
        {
            Material concrete = GarageMaterials.Get("Concrete", new Color(0.52f, 0.53f, 0.51f), 0.1f);
            Material asphalt = GarageMaterials.Get("Asphalt", new Color(0.17f, 0.18f, 0.18f), 0.08f);
            Transform apron = Node(visual, "Apron", Vector3.zero);
            Box(apron, "Slab", new Vector3(6.5f, -0.7f, -0.25f), new Vector3(49f, 1.5f, 33.5f), concrete, true);
            Box(apron, "Forecourt", new Vector3(3f, 0.04f, 9.5f), new Vector3(32f, 0.06f, 13f), asphalt, false);
        }

        private static void BuildWorkshop(Transform visual)
        {
            Transform shop = Node(visual, "Workshop", Vector3.zero);
            Material wall = GarageMaterials.Get("WallPaint", new Color(0.80f, 0.78f, 0.70f), 0.12f);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Material roof = GarageMaterials.Get("RoofDark", new Color(0.20f, 0.23f, 0.22f), 0.15f);
            Material door = GarageMaterials.Get("Door", new Color(0.42f, 0.50f, 0.46f), 0.3f, 0.3f);
            Material slat = GarageMaterials.Get("DoorSlat", new Color(0.30f, 0.36f, 0.33f), 0.3f, 0.3f);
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

            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                Transform bay = Node(shop, Names.BayName(i), new Vector3(GarageLayout.BayCenterX(i), 0f, -0.75f));
                GameObject panel = Box(bay, Names.DoorPanel, new Vector3(0f, GarageLayout.DoorHeight * 0.5f, 0f),
                    new Vector3(GarageLayout.DoorWidth, GarageLayout.DoorHeight, 0.12f), door, true);
                for (int s = 1; s < 8; s++)
                {
                    Box(panel.transform, "Slat" + s, new Vector3(0f, -0.5f + s / 8f, 0.52f), new Vector3(1f, 0.012f, 0.35f), slat, false);
                }

                Box(bay, "BayNumberPlate", new Vector3(0f, GarageLayout.DoorHeight + 0.75f, 0.3f), new Vector3(0.8f, 0.8f, 0.05f), trim, false);
                TextMeshPro number = CreateText(bay, "BayNumber", (i + 1).ToString(), 3.2f, new Vector3(0f, GarageLayout.DoorHeight + 0.75f, 0.34f), 180f);
                number.color = Color.white;
            }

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
                Box(shop, "Stair" + (i + 1), new Vector3(-10.45f + 0.55f * (i + 0.5f), height * 0.5f, -14.95f), new Vector3(0.55f, height, 1.2f), step, true);
            }
        }

        private static void BuildHeliPad(Transform visual)
        {
            Transform pad = Node(visual, "HeliPad", GarageLayout.HeliPadCenter);
            Material asphalt = GarageMaterials.Get("PadAsphalt", new Color(0.22f, 0.23f, 0.24f), 0.1f);
            Material yellow = GarageMaterials.Get("PadYellow", new Color(0.95f, 0.76f, 0.12f), 0.1f);
            Material white = GarageMaterials.Get("PadWhite", new Color(0.92f, 0.92f, 0.9f), 0.1f);
            Box(pad, "PadSurface", new Vector3(0f, 0.012f, 0f), new Vector3(16f, 0.024f, 12f), asphalt, false);
            Cyl(pad, "RingOuter", new Vector3(0f, 0.03f, 0f), 4.9f, 0.012f, yellow, false, Vector3.zero);
            Cyl(pad, "RingInner", new Vector3(0f, 0.04f, 0f), 4.55f, 0.012f, asphalt, false, Vector3.zero);
            Box(pad, "HLeft", new Vector3(-1.1f, 0.055f, 0f), new Vector3(0.5f, 0.012f, 4.2f), white, false);
            Box(pad, "HRight", new Vector3(1.1f, 0.055f, 0f), new Vector3(0.5f, 0.012f, 4.2f), white, false);
            Box(pad, "HBar", new Vector3(0f, 0.055f, 0f), new Vector3(2.2f, 0.012f, 0.5f), white, false);
        }

        private static void BuildBeacons(Transform visual)
        {
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material lamp = GarageMaterials.GetEmissive("LampRed", new Color(0.7f, 0.1f, 0.08f), new Color(2.4f, 0.12f, 0.08f));
            Vector3[] posts =
            {
                new Vector3(-9.8f, GarageLayout.RoofTopHeight, -0.7f),
                new Vector3(9.8f, GarageLayout.RoofTopHeight, -0.7f),
                new Vector3(-9.8f, GarageLayout.RoofTopHeight, -13.4f),
                new Vector3(9.8f, GarageLayout.RoofTopHeight, -13.4f),
                GarageLayout.SiloCenter + new Vector3(0f, GarageLayout.SiloHeight, 0f)
            };

            for (int i = 0; i < posts.Length; i++)
            {
                Transform beacon = Node(visual, "Beacon" + (i + 1), posts[i]);
                Cyl(beacon, "Post", new Vector3(0f, 0.6f, 0f), 0.07f, 1.2f, steel, false, Vector3.zero);
                Sphere(beacon, Names.Lamp, new Vector3(0f, 1.38f, 0f), 0.46f, lamp);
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

            Box(office, "WallBack", new Vector3(cx, height * 0.5f, GarageLayout.OfficeMinZ), new Vector3(w + 0.3f, height, 0.3f), wall, true);
            Box(office, "WallLeft", new Vector3(GarageLayout.OfficeMinX, height * 0.5f, cz), new Vector3(0.3f, height, d + 0.3f), wall, true);
            Box(office, "WallFrontA", new Vector3(-15.75f, height * 0.5f, GarageLayout.OfficeMaxZ), new Vector3(2.5f, height, 0.3f), wall, true);
            Box(office, "WallFrontB", new Vector3(-11.25f, height * 0.5f, GarageLayout.OfficeMaxZ), new Vector3(2.5f, height, 0.3f), wall, true);
            Box(office, "Lintel", new Vector3(-13.5f, height - 0.45f, GarageLayout.OfficeMaxZ), new Vector3(2f, 0.9f, 0.3f), wall, false);
            Box(office, "Roof", new Vector3(cx, height + 0.12f, cz), new Vector3(w + 0.8f, 0.25f, d + 0.8f), trim, true);
            Box(office, "Floor", new Vector3(cx, 0.06f, cz), new Vector3(w - 0.2f, 0.02f, d - 0.2f), floor, false);

            Box(office, "Desk", new Vector3(-14f, 0.45f, -9.65f), new Vector3(2.6f, 0.9f, 0.9f), wood, true);
            Box(office, "Chair", new Vector3(-14f, 0.28f, -8.45f), new Vector3(0.55f, 0.55f, 0.55f), dark, false);
            Box(office, "ChairBack", new Vector3(-14f, 0.75f, -8.18f), new Vector3(0.55f, 0.6f, 0.08f), dark, false);
            Box(office, "Shelf", new Vector3(-16.6f, 1.0f, -7f), new Vector3(0.5f, 2f, 2.6f), wood, true);
        }

        private static void BuildCanopy(Transform visual)
        {
            Transform canopy = Node(visual, "Canopy", Vector3.zero);
            Material trim = GarageMaterials.Get("Trim", new Color(0.17f, 0.36f, 0.25f), 0.2f);
            Material steel = GarageMaterials.Get("Steel", new Color(0.62f, 0.65f, 0.66f), 0.5f, 0.6f);
            Material concrete = GarageMaterials.Get("Concrete", new Color(0.52f, 0.53f, 0.51f), 0.1f);
            Material light = GarageMaterials.GetEmissive("CanopyLight", new Color(0.9f, 0.9f, 0.8f), new Color(1.6f, 1.55f, 1.3f));
            float cx = (GarageLayout.CanopyMinX + GarageLayout.CanopyMaxX) * 0.5f;
            float cz = (GarageLayout.CanopyMinZ + GarageLayout.CanopyMaxZ) * 0.5f;
            float h = GarageLayout.CanopyHeight;

            Box(canopy, "Roof", new Vector3(cx, h + 0.15f, cz),
                new Vector3(GarageLayout.CanopyMaxX - GarageLayout.CanopyMinX + 1.4f, 0.3f, GarageLayout.CanopyMaxZ - GarageLayout.CanopyMinZ + 1.4f), trim, true);
            float[] zs = { -0.2f, 7f, 14.2f };
            for (int i = 0; i < zs.Length; i++)
            {
                Cyl(canopy, "ColumnL" + (i + 1), new Vector3(12.9f, h * 0.5f, zs[i]), 0.22f, h, steel, true, Vector3.zero);
                Cyl(canopy, "ColumnR" + (i + 1), new Vector3(22.1f, h * 0.5f, zs[i]), 0.22f, h, steel, true, Vector3.zero);
            }

            Box(canopy, "Island", new Vector3(GarageLayout.IslandX, 0.1f, GarageLayout.IslandZ), new Vector3(1.4f, 0.2f, 5.5f), concrete, true);
            for (int i = 0; i < 3; i++)
            {
                Box(canopy, "CanopyLight" + (i + 1), new Vector3(GarageLayout.IslandX, h - 0.02f, 1.5f + i * 5.5f), new Vector3(2.4f, 0.06f, 0.6f), light, false);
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

            Transform gauge = Node(silo, Names.SiloGauge, new Vector3(-GarageLayout.SiloRadius - 0.08f, 3.0f, 0f));
            Box(gauge, "Tube", new Vector3(0f, 1.8f, 0f), new Vector3(0.2f, 3.8f, 0.14f), glass, false);
            Transform fillPivot = Node(gauge, "GaugeFill", new Vector3(-0.02f, 0.06f, 0f));
            Box(fillPivot, "FillMesh", new Vector3(0f, 1.74f, 0f), new Vector3(0.12f, 3.48f, 0.08f), fill, false);
        }

        private static GarageDieselSilo BuildTank(Transform root, string name, GarageFuelKind kind, Vector3 localPos, float capacity)
        {
            Transform node = Node(root, name, localPos);
            GarageDieselSilo tank = node.gameObject.AddComponent<GarageDieselSilo>();
            tank.Configure(kind, capacity, 0f, kind == GarageFuelKind.GroundDiesel ? "Diesel-Silo" : "Heli-Treibstofftank");
            return tank;
        }

        private static void BuildLaptop(Transform root, GarageVisualFactory.PartProvider provider)
        {
            Transform laptop = Node(root, Names.Laptop, GarageLayout.LaptopPosition);
            if (!UsePart(provider, GarageLayout.PartKeys.Laptop, laptop, Vector3.zero, 0f))
            {
                Material body = GarageMaterials.Get("LaptopBody", new Color(0.14f, 0.15f, 0.17f), 0.5f, 0.4f);
                Material screen = GarageMaterials.GetEmissive("LaptopScreen", new Color(0.05f, 0.12f, 0.16f), new Color(0.2f, 0.85f, 1.1f));
                Box(laptop, "Base", Vector3.zero, new Vector3(0.42f, 0.025f, 0.3f), body, false);
                Transform hinge = Node(laptop, "ScreenHinge", new Vector3(0f, 0.0125f, -0.14f), new Vector3(-15f, 0f, 0f));
                Box(hinge, "Lid", new Vector3(0f, 0.14f, 0f), new Vector3(0.42f, 0.28f, 0.012f), body, false);
                Box(hinge, Names.LaptopScreen, new Vector3(0f, 0.14f, 0.008f), new Vector3(0.38f, 0.24f, 0.004f), screen, false);
            }

            BoxCollider box = laptop.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.17f, 0f);
            box.size = new Vector3(0.55f, 0.4f, 0.45f);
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

        private static void BuildPump(Transform root, PartProvider provider, string name, Vector3 localPos, float yaw,
            GarageDieselSilo source, FuelPadFilter filter, string label, Vector3 padLocalCenter)
        {
            Transform pump = Node(root, name, localPos, new Vector3(0f, yaw, 0f));
            if (!UsePart(provider, GarageLayout.PartKeys.Pump, pump, Vector3.zero, 0f))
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

            BoxCollider box = pump.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1f, 0f);
            box.size = new Vector3(0.9f, 2f, 0.7f);

            GameObject padObject = new GameObject(name + "Pad");
            padObject.transform.SetParent(root, false);
            padObject.transform.localPosition = padLocalCenter;
            FuelStationPad pad = padObject.AddComponent<FuelStationPad>();
            bool aircraft = filter == FuelPadFilter.AircraftOnly;
            Vector3 size = aircraft
                ? new Vector3(GarageLayout.HeliPadHalfExtents.x * 2f, GarageLayout.HeliPadFuelVolumeHeight, GarageLayout.HeliPadHalfExtents.y * 2f)
                : new Vector3(GarageLayout.TruckPadWidth, GarageLayout.TruckPadHeight, GarageLayout.TruckPadLength);
            pad.BindToSilo(source, filter, size, new Vector3(0f, size.y * 0.5f, 0f));

            GaragePumpPoint point = pump.gameObject.AddComponent<GaragePumpPoint>();
            point.Configure(pad, source, label);
        }

        private static bool UsePart(PartProvider provider, string key, Transform parent, Vector3 localPos, float yaw)
        {
            GameObject part = provider != null ? provider(key) : null;
            if (part == null)
            {
                return false;
            }

            Attach(part, parent, key, localPos, yaw);
            return true;
        }

        private static void Attach(GameObject part, Transform parent, string key, Vector3 localPos, float yaw)
        {
            part.name = string.IsNullOrEmpty(key) ? "Model" : key;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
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
