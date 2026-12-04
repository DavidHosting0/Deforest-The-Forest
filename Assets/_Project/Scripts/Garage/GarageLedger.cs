using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    public enum GarageLedgerCategory
    {
        DieselOrder = 0,
        HeliFuelOrder = 1,
        Repair = 2,
        Upgrade = 3,
        Paint = 4,
        VehiclePurchase = 5,
        VehicleSale = 6,
        GaragePurchase = 7
    }

    /// <summary>
    /// Static entry point other systems (fleet manager, upgrade and livery components) use to report money flows.
    /// Calls are ignored when no <see cref="GarageManager"/> exists, so the vehicle code never depends on the garage being placed.
    /// </summary>
    public static class GarageLedger
    {
        public static void Record(GarageLedgerCategory category, double amount)
        {
            if (amount <= 0d)
            {
                return;
            }

            GarageManager manager = GarageManager.Instance;
            if (manager == null)
            {
                return;
            }

            GarageLedgerData data = manager.Ledger;
            switch (category)
            {
                case GarageLedgerCategory.DieselOrder: data.dieselSpent += amount; break;
                case GarageLedgerCategory.HeliFuelOrder: data.heliFuelSpent += amount; break;
                case GarageLedgerCategory.Repair: data.repairSpent += amount; data.repairsDone++; break;
                case GarageLedgerCategory.Upgrade: data.upgradeSpent += amount; break;
                case GarageLedgerCategory.Paint: data.paintSpent += amount; break;
                case GarageLedgerCategory.VehiclePurchase: data.vehiclesBought += amount; break;
                case GarageLedgerCategory.VehicleSale: data.vehiclesSoldIncome += amount; data.vehiclesSold++; break;
                case GarageLedgerCategory.GaragePurchase: data.garagesBought += amount; break;
            }

            manager.NotifyLedgerChanged();
        }

        public static void RecordDispensed(float liters)
        {
            GarageManager manager = GarageManager.Instance;
            if (manager != null && liters > 0f)
            {
                manager.Ledger.litersDispensed += liters;
            }
        }
    }
}
