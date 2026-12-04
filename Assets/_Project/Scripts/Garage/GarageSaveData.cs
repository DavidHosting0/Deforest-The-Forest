using System;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>Which tank of a garage a fuel order or draw refers to.</summary>
    public enum GarageFuelKind
    {
        GroundDiesel = 0,
        HeliFuel = 1
    }

    /// <summary>One line of the diesel order history shown at the laptop terminal.</summary>
    [Serializable]
    public class GarageOrderRecord
    {
        public int number;
        public long utcTicks;
        public int fuelKind;
        public float liters;
        public float pricePerLiter;
        public double total;

        public GarageFuelKind Kind => fuelKind == (int)GarageFuelKind.HeliFuel ? GarageFuelKind.HeliFuel : GarageFuelKind.GroundDiesel;
        public DateTime LocalTime => new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime();
    }

    [Serializable]
    public class GarageInstanceSaveData
    {
        public string garageId;
        public int number;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW = 1f;
        public float siloCapacity;
        public float siloStock;
        public float heliCapacity;
        public float heliStock;
        public int nextOrderNumber = 1;
        public GarageOrderRecord[] orders = Array.Empty<GarageOrderRecord>();
    }

    [Serializable]
    public class GarageLedgerData
    {
        public double dieselSpent;
        public double heliFuelSpent;
        public double repairSpent;
        public double upgradeSpent;
        public double paintSpent;
        public double vehiclesBought;
        public double vehiclesSoldIncome;
        public double garagesBought;
        public float dieselLitersOrdered;
        public float heliLitersOrdered;
        public float litersDispensed;
        public int repairsDone;
        public int vehiclesSold;

        public double OperatingCosts => dieselSpent + heliFuelSpent + repairSpent;
        public double Investments => upgradeSpent + paintSpent + vehiclesBought + garagesBought;
        public double NetCashFlow => vehiclesSoldIncome - OperatingCosts - Investments;
    }

    [Serializable]
    public class GarageSystemSaveData
    {
        public int version = 1;
        public int purchasedCount;
        public int pendingPlacements;
        public int nextGarageNumber = 1;
        public float dieselPricePerLiter = GarageManager.DefaultDieselPricePerLiter;
        public float heliFuelPricePerLiter = GarageManager.DefaultHeliFuelPricePerLiter;
        public GarageLedgerData ledger = new GarageLedgerData();
        public GarageInstanceSaveData[] garages = Array.Empty<GarageInstanceSaveData>();
    }
}
