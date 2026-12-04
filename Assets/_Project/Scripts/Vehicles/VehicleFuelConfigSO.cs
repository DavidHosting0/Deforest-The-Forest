using UnityEngine;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// World-to-gameplay diesel scaling shared by every vehicle (design spec section 3).
    /// Asset: Assets/_Project/Data/Vehicles/VehicleFuelConfig.asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/Vehicles/Vehicle Fuel Config", fileName = "VehicleFuelConfig")]
    public class VehicleFuelConfigSO : ScriptableObject
    {
        private static VehicleFuelConfigSO _active;
        private static VehicleFuelConfigSO _fallback;

        [Header("Consumption Scaling")]
        [Tooltip("1 real km driven = this many odometer km for L/100km vehicles.")]
        public float fuelDistanceScale = 40f;
        [Tooltip("1 real hour = this many working hours for L/hr vehicles (10 = 6 real minutes per fuel-hour).")]
        public float fuelTimeScale = 10f;
        [Tooltip("loadFactor = 1 + loadFactorPerFill * cargoFillRatio.")]
        public float loadFactorPerFill = 0.25f;
        [Tooltip("terrainDragFactor = Lerp(terrainDragWorst, terrainDragBest, surfaceSpeedMult).")]
        public float terrainDragWorst = 1.35f;
        public float terrainDragBest = 1.0f;
        [Tooltip("Upgrades can never push the burn rate below this multiple.")]
        public float minConsumptionMultiplier = 0.45f;
        [Tooltip("Unoccupied engines shut off after this many seconds unless a work module keeps running.")]
        public float unoccupiedShutoffSeconds = 5f;

        [Header("Fuel States")]
        [Range(0f, 1f)] public float lowFuelFraction = 0.20f;
        [Range(0f, 1f)] public float criticalFuelFraction = 0.08f;
        [Tooltip("Ground vehicles at 0 L creep at this fraction of max speed (<= 5 km/h).")]
        [Range(0.05f, 0.5f)] public float limpSpeedFraction = 0.15f;
        [Tooltip("Aircraft at 0 L descend at this vertical speed (m/s, negative = down).")]
        public float autoRotationDescentMps = -4.5f;
        public string lowFuelMessage = "Diesel niedrig - Tanken!";
        public string emptyFuelMessage = "Kein Diesel! Tankwagen rufen oder Garage-Abschlepp ($50)";

        [Header("Fuel Station Pad")]
        public Vector3 stationPadSize = new Vector3(5f, 2.5f, 6f);
        public float stationRefuelLitersPerSecond = 60f;
        public float stationTankerFillLitersPerSecond = 250f;
        public double stationPricePerLiter = 0.40d;
        public string bioFuelResourceId = "bio_fuel";
        public float litersPerBioFuel = 40f;

        [Header("Rescue & Consumables")]
        public double emergencyTowCost = 50d;
        public double jerrycanCost = 25d;
        public float jerrycanLiters = 25f;

        [Header("Tanker (Tankwagen) Defaults")]
        public float tankerBaseCargoLiters = 5000f;
        public float tankerBasePumpLitersPerSecond = 40f;
        public float tankerBasePumpRadiusMeters = 8f;
        public float tankerManualHoseMaxMeters = 12f;
        public float tankerDriveTransferLiters = 50f;
        public float tankerRefinerySiphonRadius = 6f;

        public static VehicleFuelConfigSO Active
        {
            get
            {
                if (_active != null)
                {
                    return _active;
                }

                if (_fallback == null)
                {
                    _fallback = CreateInstance<VehicleFuelConfigSO>();
                    _fallback.name = "VehicleFuelConfig_RuntimeDefaults";
                    _fallback.hideFlags = HideFlags.HideAndDontSave;
                }

                return _fallback;
            }
        }

        public static void SetActive(VehicleFuelConfigSO config)
        {
            _active = config;
        }

        public float ComputeLoadFactor(float cargoFill01)
        {
            return 1f + loadFactorPerFill * Mathf.Clamp01(cargoFill01);
        }

        public float ComputeTerrainDrag(float surfaceSpeedMult)
        {
            return Mathf.Lerp(terrainDragWorst, terrainDragBest, Mathf.Clamp01(surfaceSpeedMult));
        }

        /// <summary>Liters burned while covering <paramref name="distanceMeters"/> (L/100km vehicles).</summary>
        public float ComputeDistanceBurn(float distanceMeters, float litersPer100Km, float cargoFill01, float surfaceSpeedMult)
        {
            return distanceMeters / 1000f * fuelDistanceScale * (litersPer100Km / 100f)
                   * ComputeLoadFactor(cargoFill01) * ComputeTerrainDrag(surfaceSpeedMult);
        }

        /// <summary>Liters burned over <paramref name="dt"/> seconds at <paramref name="litersPerHour"/>.</summary>
        public float ComputeTimeBurn(float dt, float litersPerHour)
        {
            return dt / 3600f * fuelTimeScale * litersPerHour;
        }

        private void OnValidate()
        {
            fuelDistanceScale = Mathf.Max(0f, fuelDistanceScale);
            fuelTimeScale = Mathf.Max(0f, fuelTimeScale);
            minConsumptionMultiplier = Mathf.Clamp(minConsumptionMultiplier, 0.05f, 1f);
            criticalFuelFraction = Mathf.Min(criticalFuelFraction, lowFuelFraction);
        }
    }
}
