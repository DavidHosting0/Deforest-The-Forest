using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Single source of truth for the garage footprint, anchors and node names. Mirrors
    /// <c>Assets/_Project/Art/Models/Environment/Garage/GarageFootprint.json</c> (schemaVersion 3).
    /// Garage local space: Unity left-handed, Y up, origin on the floor at the workshop front centre, +Z is the apron in
    /// front of the bays. Seen from the front: +X is the office wing, -X holds the fuel canopy and the diesel silo.
    /// The Tripo FBX parts have their pivot on the floor at the part centre and +Z facing the front, so each part is simply
    /// placed at the position listed here. The primitive fallback follows the same positions and node names.
    /// </summary>
    public static class GarageLayout
    {
        public const int BayCount = 4;
        public const float BayWidth = 5f;
        public const float BayCenterSpacing = 5f;
        public const float BayFrontZ = -0.35f;
        public const float BayApproachZ = 5.5f;
        public const float BayParkZ = -7f;

        public const float WorkshopMinX = -10.65f;
        public const float WorkshopMaxX = 10f;
        public const float WorkshopDepth = 14.4f;
        public const float WorkshopWallHeight = 6.5f;
        public const float RoofTopHeight = 6.9f;
        public const float DoorWidth = 4.35f;
        public const float DoorHeight = 4.95f;

        public const float OfficeMinX = 10f;
        public const float OfficeMaxX = 17.4f;
        public const float OfficeMinZ = -12f;
        public const float OfficeMaxZ = -2f;
        public const float OfficeHeight = 3.4f;

        public const float CanopyMinX = -22.7f;
        public const float CanopyMaxX = -12.3f;
        public const float CanopyMinZ = -0.1f;
        public const float CanopyMaxZ = 14.1f;
        public const float CanopyHeight = 5.6f;
        public static readonly Vector3 CanopyCenter = new Vector3(-17.5f, 0f, 7f);
        public const float LaneCenterX1 = -20.4f;
        public const float LaneCenterX2 = -14.6f;
        public const float IslandX = -17.5f;
        public const float IslandZ = 7f;
        public const float IslandTopY = 0.22f;
        public const float TruckPadLength = 12f;
        public const float TruckPadWidth = 4.1f;
        public const float TruckPadHeight = 4.5f;
        public const float TruckPadCenterZ = 7f;
        public const float FuelLaneEntryZ = 15.5f;
        public const float FuelLaneExitZ = -1.5f;

        public static readonly Vector3 SiloCenter = new Vector3(-27.5f, 0f, 6f);
        public const float SiloRadius = 2.7f;
        public const float SiloHeight = 10.8f;

        public static readonly Vector3 HeliPadCenter = new Vector3(0f, RoofTopHeight, -7f);
        public static readonly Vector3 HeliTouchdown = new Vector3(0f, 7.226f, -7f);
        public static readonly Vector2 HeliPadHalfExtents = new Vector2(6.8f, 5.8f);
        public const float HeliPadFuelVolumeHeight = 9f;
        public const float HeliLandingDiameter = 9.8f;
        public static readonly Vector3 HeliPumpAnchor = new Vector3(-5.55f, 7.226f, -11.45f);
        public static readonly Vector3 HeliPumpPosition = HeliPumpAnchor;

        public static readonly Vector3 LaptopPosition = new Vector3(13.6f, 0.88f, -4.6f);
        public static readonly Vector3 LaptopStand = new Vector3(13.6f, 0f, -1.8f);
        public const float LaptopRadius = 2.4f;
        public static readonly Vector3 ConsolePosition = new Vector3(11.5f, 0f, 1.6f);
        public static readonly Vector3 WindsockBase = new Vector3(9.2f, RoofTopHeight, -1.6f);

        public static readonly Vector3 ServicePadLocal = new Vector3(0f, 0f, 9f);
        public const float ServicePadRadius = 8.5f;

        /// <summary>Overall bounds of the garage from GarageFootprint.json (boundsMin_unity / boundsMax_unity).</summary>
        public static readonly Vector3 FootprintMin = new Vector3(-30.2f, 0f, -14.4f);
        public static readonly Vector3 FootprintMax = new Vector3(17.4f, 10.8f, 14.1f);
        public static readonly Vector3 FootprintCenter = (FootprintMin + FootprintMax) * 0.5f - new Vector3(0f, (FootprintMin.y + FootprintMax.y) * 0.5f, 0f);
        public static readonly Vector3 FootprintSize = FootprintMax - FootprintMin;

        public readonly struct PumpSlot
        {
            public readonly string Name;
            public readonly Vector3 Position;
            public readonly float Yaw;
            public readonly int Lane;

            public PumpSlot(string name, Vector3 position, float yaw, int lane)
            {
                Name = name;
                Position = position;
                Yaw = yaw;
                Lane = lane;
            }
        }

        /// <summary>FuelCanopy PumpSlot_1..4: lane 0 pumps face -X (lane at x -20.4), lane 1 pumps face +X (lane at x -14.6).</summary>
        public static readonly PumpSlot[] PumpSlots =
        {
            new PumpSlot("PumpSlot_1", new Vector3(-17.86f, IslandTopY, 5.35f), -90f, 0),
            new PumpSlot("PumpSlot_2", new Vector3(-17.86f, IslandTopY, 8.65f), -90f, 0),
            new PumpSlot("PumpSlot_3", new Vector3(-17.14f, IslandTopY, 5.35f), 90f, 1),
            new PumpSlot("PumpSlot_4", new Vector3(-17.14f, IslandTopY, 8.65f), 90f, 1)
        };

        public static readonly Vector3[] BeaconPositions =
        {
            new Vector3(9.8f, 8f, -0.4f),
            new Vector3(-9.8f, 8f, -0.4f),
            new Vector3(9.8f, 8f, -13.6f),
            new Vector3(-9.8f, 8f, -13.6f),
            new Vector3(-27.5f, 10.8f, 6f)
        };

        public static readonly Vector3[] BollardPositions =
        {
            new Vector3(-12.3f, 0f, 14.1f),
            new Vector3(-22.7f, 0f, 14.1f),
            new Vector3(-12.3f, 0f, -0.1f),
            new Vector3(-22.7f, 0f, -0.1f),
            new Vector3(-24.4f, 0f, 8.5f),
            new Vector3(-24.4f, 0f, 3.5f)
        };

        /// <summary>Bay1 is next to the office (+X), Bay4 next to the canopy (-X).</summary>
        public static float BayCenterX(int index) => ((BayCount - 1) * 0.5f - index) * BayCenterSpacing;

        public static Vector3 BaySpawnLocal(int index) => new Vector3(BayCenterX(index), 0f, BayApproachZ);

        public static Vector3 BayThresholdLocal(int index) => new Vector3(BayCenterX(index), 0f, BayFrontZ);

        public static Vector3 BayParkLocal(int index) => new Vector3(BayCenterX(index), 0f, BayParkZ);

        public static float LaneCenterX(int lane) => lane == 0 ? LaneCenterX1 : LaneCenterX2;

        public static class Names
        {
            public const string Bay = "Bay";
            public const string BayDoor = "BayDoor";
            public const string DoorPanel = "DoorPanel";
            public const string Lamp = "Lamp";
            public const string Sock = "Sock";
            public const string SiloGauge = "SiloGauge";
            public const string HoseReel = "HoseReel";
            public const string HoseNozzle = "HoseNozzle";
            public const string Nozzle = "Nozzle";
            public const string Display = "Display";
            public const string LaptopScreen = "LaptopScreen";
            public const string HeliPumpAnchor = "HeliPumpAnchor";

            public const string Visual = "Visual";
            public const string ServicePad = "ServicePad";
            public const string SpawnBayPrefix = "SpawnBay";
            public const string ParkBayPrefix = "ParkBay";
            public const string HeliPadSurface = "HeliPadSurface";
            public const string DieselSilo = "GroundDieselTank";
            public const string HeliTank = "HeliTank";
            public const string PumpPrefix = "Pump_";
            public const string LanePadPrefix = "FuelLanePad";
            public const string HeliPump = "HeliPump";
            public const string Laptop = "Laptop";
            public const string LaptopStand = "LaptopStand";
            public const string Console = "WorkshopConsole";

            public static string BayName(int index) => Bay + (index + 1);

            public static string BayDoorName(int index) => BayDoor + (index + 1);
        }

        /// <summary>
        /// Part keys equal the FBX file names in <see cref="ModelFolder"/> (<c>&lt;Key&gt;/&lt;Key&gt;.fbx</c>). A part provider returns
        /// a fresh instance on every call (doors, pumps, beacons and bollards are placed several times).
        /// </summary>
        public static class PartKeys
        {
            public const string Building = "GarageBuilding";
            public const string BayDoor = "GarageBayDoor";
            public const string Canopy = "FuelCanopy";
            public const string Pump = "FuelPump";
            public const string Silo = "DieselSilo";
            public const string HeliPad = "HelipadDeck";
            public const string HeliPump = "HeliPumpUnit";
            public const string Windsock = "Windsock";
            public const string Beacon = "Beacon";
            public const string Bollard = "Bollard";
            public static readonly string[] All = { Building, BayDoor, Canopy, Pump, Silo, HeliPad, HeliPump, Windsock, Beacon, Bollard };
        }

        public const string ModelFolder = "Assets/_Project/Art/Models/Environment/Garage";
        public const string FootprintJson = ModelFolder + "/GarageFootprint.json";
    }
}
