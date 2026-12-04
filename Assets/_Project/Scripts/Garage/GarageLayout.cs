using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Single source of truth for the garage footprint and node names. The garage local space has +Z in front of the bay
    /// doors, +X to the right (seen from the front) and the origin on the floor in front of the workshop centre.
    /// The Tripo model parts and the primitive fallback both follow these names so <see cref="GarageAnimator"/> finds its targets.
    /// </summary>
    public static class GarageLayout
    {
        public const int BayCount = 4;
        public const float BayWidth = 5f;
        public const float BayCenterSpacing = 5f;

        public const float WorkshopHalfWidth = 10f;
        public const float WorkshopDepth = 14f;
        public const float WorkshopWallHeight = 6.5f;
        public const float RoofTopHeight = 6.9f;
        public const float DoorWidth = 4.2f;
        public const float DoorHeight = 4.4f;

        public const float OfficeMinX = -17f;
        public const float OfficeMaxX = -10f;
        public const float OfficeMinZ = -12f;
        public const float OfficeMaxZ = -2f;
        public const float OfficeHeight = 3.4f;

        public const float CanopyMinX = 12.5f;
        public const float CanopyMaxX = 22.5f;
        public const float CanopyMinZ = -1f;
        public const float CanopyMaxZ = 15f;
        public const float CanopyHeight = 5.6f;
        public const float LaneCenterX1 = 14.75f;
        public const float LaneCenterX2 = 20.25f;
        public const float IslandX = 17.5f;
        public const float IslandZ = 7f;
        public const float TruckPadLength = 12f;
        public const float TruckPadWidth = 4.6f;
        public const float TruckPadHeight = 3.8f;
        public const float TruckPadCenterZ = 7f;

        public static readonly Vector3 SiloCenter = new Vector3(27.5f, 0f, 6f);
        public const float SiloRadius = 2.7f;
        public const float SiloHeight = 11f;

        public static readonly Vector3 HeliPadCenter = new Vector3(0f, RoofTopHeight, -7f);
        public static readonly Vector2 HeliPadHalfExtents = new Vector2(8f, 6f);
        public const float HeliPadFuelVolumeHeight = 9f;
        public static readonly Vector3 HeliPumpPosition = new Vector3(8.2f, RoofTopHeight, -12.6f);

        public static readonly Vector3 LaptopPosition = new Vector3(-14f, 0.92f, -9.2f);
        public static readonly Vector3 ConsolePosition = new Vector3(-11.5f, 0f, 1.6f);
        public static readonly Vector3 WindsockBase = new Vector3(-9.2f, RoofTopHeight, -1.6f);

        public static readonly Vector3 ServicePadLocal = new Vector3(0f, 0f, 9f);
        public const float ServicePadRadius = 8.5f;

        public static readonly Vector3 FootprintCenter = new Vector3(6.6f, 0f, -0.25f);
        public static readonly Vector3 FootprintSize = new Vector3(47.6f, 14f, 31.5f);

        public static float BayCenterX(int index) => (index - (BayCount - 1) * 0.5f) * BayCenterSpacing;

        public static Vector3 BaySpawnLocal(int index) => new Vector3(BayCenterX(index), 0f, 5.5f);

        public static class Names
        {
            public const string Bay = "Bay";
            public const string DoorPanel = "DoorPanel";
            public const string Lamp = "Lamp";
            public const string Sock = "Sock";
            public const string SiloGauge = "SiloGauge";
            public const string HoseReel = "HoseReel";
            public const string HoseNozzle = "HoseNozzle";
            public const string Nozzle = "Nozzle";
            public const string Display = "Display";
            public const string LaptopScreen = "LaptopScreen";

            public const string Visual = "Visual";
            public const string ServicePad = "ServicePad";
            public const string SpawnBayPrefix = "SpawnBay";
            public const string HeliPadSurface = "HeliPadSurface";
            public const string DieselSilo = "DieselSilo";
            public const string HeliTank = "HeliTank";
            public const string PumpLane1 = "PumpLane1";
            public const string PumpLane2 = "PumpLane2";
            public const string HeliPump = "HeliPump";
            public const string Laptop = "Laptop";
            public const string Console = "WorkshopConsole";

            public static string BayName(int index) => Bay + (index + 1);
        }

        /// <summary>Part keys of the optional Tripo FBX parts (<c>Garage_&lt;key&gt;.fbx</c>) plus the combined model <c>Garage.fbx</c>.</summary>
        public static class PartKeys
        {
            public const string Combined = "";
            public const string Workshop = "Workshop";
            public const string Office = "Office";
            public const string Canopy = "Canopy";
            public const string Silo = "Silo";
            public const string Pump = "Pump";
            public const string HeliPad = "HeliPad";
            public const string Laptop = "Laptop";
            public const string Windsock = "Windsock";
            public static readonly string[] All = { Workshop, Office, Canopy, Silo, Pump, HeliPad, Laptop, Windsock };
        }

        public const string ModelFolder = "Assets/_Project/Art/Models/Environment/Garage";
    }
}
