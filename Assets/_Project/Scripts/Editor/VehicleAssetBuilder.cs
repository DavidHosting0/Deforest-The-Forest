#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Authors the 14 <c>VehicleDef_&lt;VehicleId&gt;.asset</c> ScriptableObjects and <c>VehicleFuelConfig.asset</c> from the
    /// Vehicle Overhaul design spec (sections 2, 3, 4 and 8): every stat, the 4-slot / 56 upgrades and the 5 liveries per vehicle.
    /// Re-running updates numbers in place and keeps previously bound prefabs, icons and livery textures.
    /// Stream E calls <see cref="BindAllPrefabsAndLiveries"/> once the Art streams have delivered prefabs and textures.
    /// </summary>
    public static class VehicleAssetBuilder
    {
        public const string DataFolder = "Assets/_Project/Data/Vehicles";
        public const string FuelConfigPath = DataFolder + "/VehicleFuelConfig.asset";
        public const string PrefabFolder = "Assets/_Project/Prefabs/Vehicles";
        public const string ModelFolder = "Assets/_Project/Art/Models/Vehicles";
        public const string IconFolder = "Assets/_Project/Art/UI/VehicleIcons";

        public static readonly string[] VehicleIds = { "LogTruck", "Tractor", "Skidder", "Pickup", "Forwarder", "Harvester", "ChipperTruck", "LongLogTruck", "HeavyLogTruck", "MobileSawmill", "BiomassTruck", "Skycrane", "TankerTruck", "ContainerTruck" };

        private struct Entry
        {
            public readonly string Id;
            public readonly Action<VehicleDefinitionSO> Define;

            public Entry(string id, Action<VehicleDefinitionSO> define)
            {
                Id = id;
                Define = define;
            }
        }

        private readonly struct LiveryRow
        {
            public readonly string Id;
            public readonly string De;
            public readonly string En;
            public readonly Color? Primary;
            public readonly Color? Accent;

            public LiveryRow(string id, string de, string en, Color? primary, Color? accent)
            {
                Id = id;
                De = de;
                En = en;
                Primary = primary;
                Accent = accent;
            }
        }

        private static readonly LiveryRow[] LiveryRows =
        {
            new LiveryRow("Default", "Werks-Lackierung", "Factory Default", null, null),
            new LiveryRow("ForestryGreen", "Forstgrün", "Forestry Green", new Color(0.14902f, 0.305882f, 0.211765f, 1f), new Color(0.788235f, 0.886275f, 0.235294f, 1f)),
            new LiveryRow("HazardYellow", "Warn-Gelb", "Industrial Yellow", new Color(0.898039f, 0.662745f, 0.101961f, 1f), new Color(0.14902f, 0.160784f, 0.180392f, 1f)),
            new LiveryRow("TimberRed", "Feuerwehr-Rot", "Timber Crimson", new Color(0.721569f, 0.160784f, 0.141176f, 1f), new Color(0.92549f, 0.917647f, 0.886275f, 1f)),
            new LiveryRow("SteelSlate", "Industriegrau", "Heavy Slate", new Color(0.239216f, 0.270588f, 0.309804f, 1f), new Color(0.94902f, 0.419608f, 0.113725f, 1f))
        };

        private static readonly Dictionary<VehicleTier, double[]> LiveryUnlockCosts = new Dictionary<VehicleTier, double[]>
        {
            { VehicleTier.Tier1, new double[] { 150d, 180d, 200d, 250d } },
            { VehicleTier.Tier2, new double[] { 400d, 450d, 500d, 650d } },
            { VehicleTier.Tier3, new double[] { 900d, 1000d, 1100d, 1400d } },
            { VehicleTier.Special, new double[] { 500d, 550d, 600d, 750d } }
        };

        private static readonly Entry[] Entries =
        {
            new Entry("LogTruck", Define_LogTruck),
            new Entry("Tractor", Define_Tractor),
            new Entry("Skidder", Define_Skidder),
            new Entry("Pickup", Define_Pickup),
            new Entry("Forwarder", Define_Forwarder),
            new Entry("Harvester", Define_Harvester),
            new Entry("ChipperTruck", Define_ChipperTruck),
            new Entry("LongLogTruck", Define_LongLogTruck),
            new Entry("HeavyLogTruck", Define_HeavyLogTruck),
            new Entry("MobileSawmill", Define_MobileSawmill),
            new Entry("BiomassTruck", Define_BiomassTruck),
            new Entry("Skycrane", Define_Skycrane),
            new Entry("TankerTruck", Define_TankerTruck),
            new Entry("ContainerTruck", Define_ContainerTruck),
        };

        public static string GetAssetPath(string vehicleId) => DataFolder + "/VehicleDef_" + vehicleId + ".asset";

        [MenuItem("Tools/Deforest/Vehicles/Build Vehicle Definitions")]
        public static void BuildAll()
        {
            EnsureFolder(DataFolder);
            int created = 0;
            int updated = 0;
            for (int i = 0; i < Entries.Length; i++)
            {
                string path = GetAssetPath(Entries[i].Id);
                VehicleDefinitionSO asset = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(path);
                bool isNew = asset == null;
                if (isNew)
                {
                    asset = ScriptableObject.CreateInstance<VehicleDefinitionSO>();
                    AssetDatabase.CreateAsset(asset, path);
                }

                GameObject keepPrefab = asset.vehiclePrefab;
                Sprite keepIcon = asset.icon;
                Texture2D[] keepTextures = new Texture2D[VehicleDefinitionSO.LiveryCount];
                if (asset.liveries != null)
                {
                    for (int l = 0; l < asset.liveries.Length && l < keepTextures.Length; l++)
                    {
                        keepTextures[l] = asset.liveries[l].baseColorTexture;
                    }
                }

                Entries[i].Define(asset);
                asset.handlingProfile = VehicleDefinitionSO.GetPresetHandlingProfile(asset.vehicleId, asset.isAircraft, asset.functionType);
                asset.cameraProfile = VehicleDefinitionSO.GetPresetCameraProfile(asset.vehicleId);
                asset.vehiclePrefab = keepPrefab;
                asset.icon = keepIcon;
                for (int l = 0; l < asset.liveries.Length; l++)
                {
                    asset.liveries[l].baseColorTexture = keepTextures[l];
                }

                EditorUtility.SetDirty(asset);
                if (isNew) created++; else updated++;
            }

            EnsureFuelConfig();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VehicleAssetBuilder] Vehicle definitions built: " + created + " created, " + updated + " updated.");
        }

        /// <summary>Batch-mode entry: <c>-executeMethod DeforestTheForest.EditorTools.VehicleAssetBuilder.BuildAllCli</c>.</summary>
        public static void BuildAllCli()
        {
            BuildAll();
            BindAllPrefabsAndLiveries();
            VerifyAll();
        }

        /// <summary>
        /// Binds <c>vehiclePrefab</c> (Prefabs/Vehicles/Vehicle_&lt;Id&gt;.prefab), <c>icon</c> (Art/UI/VehicleIcons/&lt;Id&gt;.png)
        /// and every livery <c>baseColorTexture</c> (Art/Models/Vehicles/&lt;Id&gt;/Textures/&lt;Id&gt;_&lt;Livery&gt;_basecolor.png).
        /// Missing files are reported but never clear existing references. Returns the number of unresolved references.
        /// </summary>
        [MenuItem("Tools/Deforest/Vehicles/Bind Prefabs And Liveries")]
        public static int BindAllPrefabsAndLiveries()
        {
            int missing = 0;
            int bound = 0;
            for (int i = 0; i < VehicleIds.Length; i++)
            {
                string id = VehicleIds[i];
                VehicleDefinitionSO def = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(GetAssetPath(id));
                if (def == null)
                {
                    Debug.LogWarning("[VehicleAssetBuilder] Missing definition asset for " + id + "; run Build Vehicle Definitions first.");
                    missing++;
                    continue;
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabFolder + "/Vehicle_" + id + ".prefab");
                if (prefab != null)
                {
                    def.vehiclePrefab = prefab;
                    bound++;
                }
                else
                {
                    missing++;
                    Debug.LogWarning("[VehicleAssetBuilder] Prefab not found for " + id + " at " + PrefabFolder + "/Vehicle_" + id + ".prefab");
                }

                Sprite icon = AssetDatabase.LoadAssetAtPath<Sprite>(IconFolder + "/" + id + ".png");
                if (icon != null)
                {
                    def.icon = icon;
                }

                if (def.liveries == null || def.liveries.Length != VehicleDefinitionSO.LiveryCount)
                {
                    continue;
                }

                for (int l = 0; l < def.liveries.Length; l++)
                {
                    string texPath = ModelFolder + "/" + id + "/Textures/" + id + "_" + def.liveries[l].liveryId + "_basecolor.png";
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                    if (tex != null)
                    {
                        def.liveries[l].baseColorTexture = tex;
                        bound++;
                    }
                    else
                    {
                        missing++;
                        Debug.LogWarning("[VehicleAssetBuilder] Livery texture not found: " + texPath);
                    }
                }

                EditorUtility.SetDirty(def);
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[VehicleAssetBuilder] Bound " + bound + " prefab/texture references, " + missing + " unresolved.");
            return missing;
        }

        /// <summary>Loads all 14 definitions in spec order (for assigning <c>VehicleFleetManager</c>'s catalog).</summary>
        public static VehicleDefinitionSO[] LoadAllDefinitions()
        {
            List<VehicleDefinitionSO> list = new List<VehicleDefinitionSO>(VehicleIds.Length);
            for (int i = 0; i < VehicleIds.Length; i++)
            {
                VehicleDefinitionSO def = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(GetAssetPath(VehicleIds[i]));
                if (def != null)
                {
                    list.Add(def);
                }
            }

            return list.ToArray();
        }

        public static VehicleFuelConfigSO LoadFuelConfig() => AssetDatabase.LoadAssetAtPath<VehicleFuelConfigSO>(FuelConfigPath);

        [MenuItem("Tools/Deforest/Vehicles/Verify Vehicle Definitions")]
        public static bool VerifyAll()
        {
            int problems = 0;
            if (LoadFuelConfig() == null)
            {
                Debug.LogError("[VehicleAssetBuilder] VehicleFuelConfig.asset missing.");
                problems++;
            }

            int slotTotal = 0;
            HashSet<string> ids = new HashSet<string>();
            for (int i = 0; i < VehicleIds.Length; i++)
            {
                VehicleDefinitionSO def = AssetDatabase.LoadAssetAtPath<VehicleDefinitionSO>(GetAssetPath(VehicleIds[i]));
                if (def == null)
                {
                    Debug.LogError("[VehicleAssetBuilder] Missing " + GetAssetPath(VehicleIds[i]));
                    problems++;
                    continue;
                }

                if (!ids.Add(def.vehicleId) || def.vehicleId != VehicleIds[i]) problems++;
                if (def.upgradeSlots == null || def.upgradeSlots.Length != VehicleDefinitionSO.UpgradeSlotCount) problems++;
                else slotTotal += def.upgradeSlots.Length;
                if (def.liveries == null || def.liveries.Length != VehicleDefinitionSO.LiveryCount) problems++;
                if (def.maxSpeedKmh <= 0f || def.driveTankCapacityLiters <= 0f || def.basePurchaseCost <= 0d) problems++;
            }

            if (slotTotal != 56)
            {
                Debug.LogError("[VehicleAssetBuilder] Expected 56 upgrades, found " + slotTotal);
                problems++;
            }

            Debug.Log(problems == 0
                ? "[VehicleAssetBuilder] Verify OK: 14 vehicles, 56 upgrades, 70 liveries."
                : "[VehicleAssetBuilder] Verify FAILED with " + problems + " problem(s).");
            return problems == 0;
        }

        private static void EnsureFuelConfig()
        {
            if (AssetDatabase.LoadAssetAtPath<VehicleFuelConfigSO>(FuelConfigPath) != null)
            {
                return;
            }

            VehicleFuelConfigSO config = ScriptableObject.CreateInstance<VehicleFuelConfigSO>();
            AssetDatabase.CreateAsset(config, FuelConfigPath);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            }
        }

        private static VehicleUpgradeSlotDef Slot(string slotId, string de, string en, VehicleUpgradeStat primary, float perLevel,
            VehicleUpgradeStat secondary, float secondaryPerLevel, int maxLevel, double baseCost)
        {
            return new VehicleUpgradeSlotDef
            {
                slotId = slotId,
                displayNameDe = de,
                displayNameEn = en,
                primaryStat = primary,
                valuePerLevel = perLevel,
                secondaryStat = secondary,
                secondaryPerLevel = secondaryPerLevel,
                maxLevel = maxLevel,
                baseCost = baseCost
            };
        }

        private static VehicleLiveryDef[] Liveries(VehicleTier tier, Color defaultPrimary, Color defaultAccent)
        {
            double[] costs = LiveryUnlockCosts[tier];
            VehicleLiveryDef[] result = new VehicleLiveryDef[LiveryRows.Length];
            for (int i = 0; i < LiveryRows.Length; i++)
            {
                LiveryRow row = LiveryRows[i];
                result[i] = new VehicleLiveryDef
                {
                    liveryId = row.Id,
                    displayNameDe = row.De,
                    displayNameEn = row.En,
                    swatchPrimary = row.Primary ?? defaultPrimary,
                    swatchAccent = row.Accent ?? defaultAccent,
                    baseColorTexture = null,
                    unlockCost = i == 0 ? 0d : costs[i - 1]
                };
            }

            return result;
        }

        private static void Define_LogTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "LogTruck";
            d.legacyIdAlias = "flatbed_hauler";
            d.displayNameDe = "Holztransporter";
            d.displayNameEn = "Log Truck";
            d.description = "Entry-level flatbed hauler with auto-collecting log bed.";
            d.tier = VehicleTier.Tier1;
            d.functionType = VehicleFunctionType.LogHauler;
            d.requiredGarageTier = 1;
            d.requiredPlayerLevel = 1;
            d.requiredStemsFelled = 12;
            d.basePurchaseCost = 450d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 35f;
            d.accelerationMps2 = 3.2f;
            d.brakeDecelMps2 = 8f;
            d.coastDecelMps2 = 2f;
            d.turnSpeedDegPerSec = 70f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0.25f;
            d.trailWearWeight = 1f;
            d.wheelRadiusMeters = 0.55f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 12f;
            d.idleFuelLitersPerHour = 1.8f;
            d.workFuelLitersPerHour = 3f;
            d.driveTankCapacityLiters = 120f;
            d.baseCargoCapacity = 8;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2 };
            d.upgradeSlots = new[]
            {
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.07f, VehicleUpgradeStat.None, 0f, 5, 120d),
                Slot("tank", "Tank", "Fuel Tank", VehicleUpgradeStat.FuelTankMult, 0.25f, VehicleUpgradeStat.None, 0f, 5, 95d),
                Slot("laderaum", "Laderaum", "Cargo Bed", VehicleUpgradeStat.CargoCapacityAdd, 2f, VehicleUpgradeStat.None, 0f, 5, 160d),
                Slot("allrad", "Allrad", "All-Wheel Drive", VehicleUpgradeStat.OffroadTractionAdd, 0.12f, VehicleUpgradeStat.None, 0f, 5, 140d),
            };
            d.liveries = Liveries(VehicleTier.Tier1, new Color(0.1f, 0.28f, 0.55f, 1f), new Color(0.95f, 0.52f, 0.12f, 1f));
        }

        private static void Define_Tractor(VehicleDefinitionSO d)
        {
            d.vehicleId = "Tractor";
            d.legacyIdAlias = "";
            d.displayNameDe = "Traktor";
            d.displayNameEn = "Utility Tractor";
            d.description = "Versatile farm tractor hauling mixed logs, planks and chips.";
            d.tier = VehicleTier.Tier1;
            d.functionType = VehicleFunctionType.MixedCargo;
            d.requiredGarageTier = 1;
            d.requiredPlayerLevel = 1;
            d.requiredStemsFelled = 12;
            d.basePurchaseCost = 300d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 25f;
            d.accelerationMps2 = 2.4f;
            d.brakeDecelMps2 = 6f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 80f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.6f;
            d.trailWearWeight = 0.8f;
            d.wheelRadiusMeters = 0.62f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 8f;
            d.idleFuelLitersPerHour = 1.4f;
            d.workFuelLitersPerHour = 3f;
            d.driveTankCapacityLiters = 90f;
            d.baseCargoCapacity = 6;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2, (FactoryItemType)3, (FactoryItemType)4, (FactoryItemType)8, (FactoryItemType)9, (FactoryItemType)12, (FactoryItemType)11, (FactoryItemType)14, (FactoryItemType)13 };
            d.upgradeSlots = new[]
            {
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.07f, VehicleUpgradeStat.None, 0f, 5, 90d),
                Slot("laderaum", "Laderaum-Verstärkung", "Reinforced Bed", VehicleUpgradeStat.CargoCapacityAdd, 2f, VehicleUpgradeStat.None, 0f, 5, 120d),
                Slot("verbrauch", "Verbrauch-Reduktion", "Fuel Saver", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.None, 0f, 5, 85d),
                Slot("gelaendereifen", "Geländereifen", "Off-Road Tires", VehicleUpgradeStat.OffroadTractionAdd, 0.08f, VehicleUpgradeStat.None, 0f, 5, 110d),
            };
            d.liveries = Liveries(VehicleTier.Tier1, new Color(0.36f, 0.42f, 0.18f, 1f), new Color(0.1f, 0.1f, 0.1f, 1f));
        }

        private static void Define_Skidder(VehicleDefinitionSO d)
        {
            d.vehicleId = "Skidder";
            d.legacyIdAlias = "chainsaw_skidder";
            d.displayNameDe = "Rückezug";
            d.displayNameEn = "Skidder";
            d.description = "Winch skidder dragging up to four logs out of the forest.";
            d.tier = VehicleTier.Tier1;
            d.functionType = VehicleFunctionType.SkidderWinch;
            d.requiredGarageTier = 1;
            d.requiredPlayerLevel = 2;
            d.requiredStemsFelled = 25;
            d.basePurchaseCost = 750d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 20f;
            d.accelerationMps2 = 2f;
            d.brakeDecelMps2 = 6f;
            d.coastDecelMps2 = 2f;
            d.turnSpeedDegPerSec = 75f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.65f;
            d.trailWearWeight = 1.3f;
            d.wheelRadiusMeters = 0.7f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 15f;
            d.idleFuelLitersPerHour = 2.2f;
            d.workFuelLitersPerHour = 8f;
            d.driveTankCapacityLiters = 140f;
            d.baseCargoCapacity = 4;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 16f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1 };
            d.upgradeSlots = new[]
            {
                Slot("winde", "Winde", "Winch", VehicleUpgradeStat.WinchPullCapacityAdd, 0.5f, VehicleUpgradeStat.WinchPrecisionMult, 0.12f, 5, 220d),
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.07f, VehicleUpgradeStat.None, 0f, 5, 180d),
                Slot("seil", "Seil-Verstärkung", "Reinforced Cable", VehicleUpgradeStat.WinchRangeMult, 0.15f, VehicleUpgradeStat.SuspensionStabilityAdd, 0.1f, 5, 170d),
                Slot("gelaendereifen", "Geländereifen", "Off-Road Tires", VehicleUpgradeStat.OffroadTractionAdd, 0.07f, VehicleUpgradeStat.None, 0f, 5, 160d),
            };
            d.liveries = Liveries(VehicleTier.Tier1, new Color(0.93f, 0.45f, 0.08f, 1f), new Color(0.1f, 0.1f, 0.1f, 1f));
        }

        private static void Define_Pickup(VehicleDefinitionSO d)
        {
            d.vehicleId = "Pickup";
            d.legacyIdAlias = "pickup_truck";
            d.displayNameDe = "Pickup";
            d.displayNameEn = "Off-Road Pickup";
            d.description = "Fast three-seat pickup: two logs or four small units.";
            d.tier = VehicleTier.Tier1;
            d.functionType = VehicleFunctionType.MixedCargo;
            d.requiredGarageTier = 1;
            d.requiredPlayerLevel = 1;
            d.requiredStemsFelled = 12;
            d.basePurchaseCost = 200d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 55f;
            d.accelerationMps2 = 4.5f;
            d.brakeDecelMps2 = 9f;
            d.coastDecelMps2 = 2f;
            d.turnSpeedDegPerSec = 95f;
            d.seatCount = 3;
            d.baseOffroadTraction = 0.35f;
            d.trailWearWeight = 0.6f;
            d.wheelRadiusMeters = 0.42f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 9f;
            d.idleFuelLitersPerHour = 1.2f;
            d.workFuelLitersPerHour = 3f;
            d.driveTankCapacityLiters = 70f;
            d.baseCargoCapacity = 2;
            d.secondaryCapacity = 4;
            d.secondaryCapacityPerCargoAdd = 2.666667f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2, (FactoryItemType)3, (FactoryItemType)4, (FactoryItemType)8, (FactoryItemType)9, (FactoryItemType)12, (FactoryItemType)11, (FactoryItemType)14, (FactoryItemType)13 };
            d.upgradeSlots = new[]
            {
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.07f, VehicleUpgradeStat.None, 0f, 5, 110d),
                Slot("allrad", "Allrad-Paket", "All-Wheel Package", VehicleUpgradeStat.OffroadTractionAdd, 0.13f, VehicleUpgradeStat.None, 0f, 5, 130d),
                Slot("laderaum", "Laderaum-Erweiterung", "Bed Extension", VehicleUpgradeStat.CargoCapacityAdd, 0.6f, VehicleUpgradeStat.None, 0f, 5, 100d),
                Slot("verbrauch", "Verbrauchsoptimierung", "Fuel Optimizer", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.FuelTankMult, 0.1f, 5, 85d),
            };
            d.liveries = Liveries(VehicleTier.Tier1, new Color(0.85f, 0.85f, 0.82f, 1f), new Color(0.55f, 0.12f, 0.1f, 1f));
        }

        private static void Define_Forwarder(VehicleDefinitionSO d)
        {
            d.vehicleId = "Forwarder";
            d.legacyIdAlias = "";
            d.displayNameDe = "Forwarder";
            d.displayNameEn = "Crane Forwarder";
            d.description = "Articulated crane auto-loads up to fourteen logs.";
            d.tier = VehicleTier.Tier2;
            d.functionType = VehicleFunctionType.ForwarderCrane;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 4;
            d.requiredStemsFelled = 120;
            d.basePurchaseCost = 2400d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 28f;
            d.accelerationMps2 = 2.2f;
            d.brakeDecelMps2 = 6f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 65f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.5f;
            d.trailWearWeight = 1.4f;
            d.wheelRadiusMeters = 0.65f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 18f;
            d.idleFuelLitersPerHour = 2.5f;
            d.workFuelLitersPerHour = 10f;
            d.driveTankCapacityLiters = 180f;
            d.baseCargoCapacity = 14;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 1.4f;
            d.workRangeMeters = 8f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2 };
            d.upgradeSlots = new[]
            {
                Slot("kran", "Kran-Reichweite", "Crane Reach", VehicleUpgradeStat.CraneRangeMult, 0.15f, VehicleUpgradeStat.None, 0f, 5, 520d),
                Slot("ladekapazitaet", "Ladekapazität", "Load Capacity", VehicleUpgradeStat.CargoCapacityAdd, 2f, VehicleUpgradeStat.None, 0f, 5, 640d),
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.None, 0f, 5, 480d),
                Slot("stabilitaet", "Stabilität / Geländegängigkeit", "Stability / Terrain", VehicleUpgradeStat.OffroadTractionAdd, 0.1f, VehicleUpgradeStat.SuspensionStabilityAdd, 0.12f, 5, 500d),
            };
            d.liveries = Liveries(VehicleTier.Tier2, new Color(0.95f, 0.8f, 0.1f, 1f), new Color(0.15f, 0.3f, 0.15f, 1f));
        }

        private static void Define_Harvester(VehicleDefinitionSO d)
        {
            d.vehicleId = "Harvester";
            d.legacyIdAlias = "forest_harvester;feller_buncher";
            d.displayNameDe = "Harvester";
            d.displayNameEn = "Auto Harvester";
            d.description = "Auto-felling and delimbing harvester head on a slow crane.";
            d.tier = VehicleTier.Tier2;
            d.functionType = VehicleFunctionType.HarvesterFell;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 5;
            d.requiredStemsFelled = 150;
            d.basePurchaseCost = 3800d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 15f;
            d.accelerationMps2 = 1.6f;
            d.brakeDecelMps2 = 6f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 60f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.5f;
            d.trailWearWeight = 1.5f;
            d.wheelRadiusMeters = 0.7f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPerHour;
            d.baseFuelConsumption = 25f;
            d.idleFuelLitersPerHour = 2.4f;
            d.workFuelLitersPerHour = 25f;
            d.driveTankCapacityLiters = 120f;
            d.baseCargoCapacity = 1;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 12f;
            d.workRangeMeters = 7.5f;
            d.toolTier = 3;
            d.acceptedItems = new FactoryItemType[] {  };
            d.upgradeSlots = new[]
            {
                Slot("saege", "Säge-Leistung", "Saw Power", VehicleUpgradeStat.FellTimeMult, -0.11f, VehicleUpgradeStat.None, 0f, 5, 850d),
                Slot("arm", "Arm-Reichweite", "Arm Reach", VehicleUpgradeStat.CraneRangeMult, 0.15f, VehicleUpgradeStat.None, 0f, 5, 680d),
                Slot("entasten", "Automatisches Entasten", "Auto Delimbing", VehicleUpgradeStat.AutoDelimbLevel, 1f, VehicleUpgradeStat.None, 0f, 5, 920d),
                Slot("effizienz", "Motor-Effizienz", "Engine Efficiency", VehicleUpgradeStat.FuelConsumptionMult, -0.09f, VehicleUpgradeStat.FuelTankMult, 0.15f, 5, 600d),
            };
            d.liveries = Liveries(VehicleTier.Tier2, new Color(0.15f, 0.5f, 0.18f, 1f), new Color(0.9f, 0.8f, 0.1f, 1f));
        }

        private static void Define_ChipperTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "ChipperTruck";
            d.legacyIdAlias = "";
            d.displayNameDe = "Häcksler-LKW";
            d.displayNameEn = "Chipper Truck";
            d.description = "Mobile chipper turning logs and brush into wood chips.";
            d.tier = VehicleTier.Tier2;
            d.functionType = VehicleFunctionType.MobileChipper;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 4;
            d.requiredStemsFelled = 120;
            d.basePurchaseCost = 2200d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 30f;
            d.accelerationMps2 = 2.4f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 65f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0.4f;
            d.trailWearWeight = 1.2f;
            d.wheelRadiusMeters = 0.55f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 20f;
            d.idleFuelLitersPerHour = 2.8f;
            d.workFuelLitersPerHour = 20f;
            d.driveTankCapacityLiters = 170f;
            d.baseCargoCapacity = 100;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 4.5f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)8, (FactoryItemType)12 };
            d.upgradeSlots = new[]
            {
                Slot("haeckseln", "Häckselgeschwindigkeit", "Chipping Speed", VehicleUpgradeStat.ChipSpeedMult, 0.2f, VehicleUpgradeStat.None, 0f, 5, 520d),
                Slot("trichter", "Trichter-Größe", "Hopper Size", VehicleUpgradeStat.HopperRadiusMult, 0.15f, VehicleUpgradeStat.None, 0f, 5, 460d),
                Slot("ladekapazitaet", "Ladekapazität", "Load Capacity", VehicleUpgradeStat.CargoCapacityAdd, 20f, VehicleUpgradeStat.None, 0f, 5, 580d),
                Slot("verbrauch", "Verbrauch-Reduktion", "Fuel Saver", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.None, 0f, 5, 420d),
            };
            d.liveries = Liveries(VehicleTier.Tier2, new Color(0.95f, 0.8f, 0.1f, 1f), new Color(0.1f, 0.1f, 0.1f, 1f));
        }

        private static void Define_LongLogTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "LongLogTruck";
            d.legacyIdAlias = "";
            d.displayNameDe = "Langholz-LKW";
            d.displayNameEn = "Long-Log Truck";
            d.description = "Long-haul timber truck with twenty-log stanchions.";
            d.tier = VehicleTier.Tier2;
            d.functionType = VehicleFunctionType.LogHauler;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 5;
            d.requiredStemsFelled = 180;
            d.basePurchaseCost = 3200d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 40f;
            d.accelerationMps2 = 2.6f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 55f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0.3f;
            d.trailWearWeight = 1.6f;
            d.wheelRadiusMeters = 0.55f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 22f;
            d.idleFuelLitersPerHour = 2.8f;
            d.workFuelLitersPerHour = 4f;
            d.driveTankCapacityLiters = 240f;
            d.baseCargoCapacity = 20;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2 };
            d.upgradeSlots = new[]
            {
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.None, 0f, 5, 700d),
                Slot("laderaum", "Laderaum-Verstärkung", "Reinforced Bunks", VehicleUpgradeStat.CargoCapacityAdd, 2f, VehicleUpgradeStat.None, 0f, 5, 820d),
                Slot("luftfederung", "Luftfederung", "Air Suspension", VehicleUpgradeStat.SuspensionStabilityAdd, 0.15f, VehicleUpgradeStat.None, 0f, 5, 640d),
                Slot("tank", "Tank-Erweiterung", "Tank Extension", VehicleUpgradeStat.FuelTankMult, 0.25f, VehicleUpgradeStat.None, 0f, 5, 540d),
            };
            d.liveries = Liveries(VehicleTier.Tier2, new Color(0.2f, 0.45f, 0.65f, 1f), new Color(0.9f, 0.6f, 0.1f, 1f));
        }

        private static void Define_HeavyLogTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "HeavyLogTruck";
            d.legacyIdAlias = "heavy_logging_truck";
            d.displayNameDe = "Schwerlast-Holztransporter";
            d.displayNameEn = "Heavy Log Truck";
            d.description = "Heavy-duty log hauler with triple-tier steel cage bunks.";
            d.tier = VehicleTier.Tier3;
            d.functionType = VehicleFunctionType.LogHauler;
            d.requiredGarageTier = 3;
            d.requiredPlayerLevel = 8;
            d.requiredStemsFelled = 450;
            d.basePurchaseCost = 9500d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 38f;
            d.accelerationMps2 = 2.2f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 50f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0.35f;
            d.trailWearWeight = 2f;
            d.wheelRadiusMeters = 0.65f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 28f;
            d.idleFuelLitersPerHour = 3.6f;
            d.workFuelLitersPerHour = 5f;
            d.driveTankCapacityLiters = 340f;
            d.baseCargoCapacity = 35;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2 };
            d.upgradeSlots = new[]
            {
                Slot("zwillingsmotor", "Zwillingsmotor", "Twin Engine", VehicleUpgradeStat.MoveSpeedMult, 0.07f, VehicleUpgradeStat.None, 0f, 5, 1900d),
                Slot("laderaum", "Verstärkter Laderaum", "Reinforced Bunks", VehicleUpgradeStat.CargoCapacityAdd, 3f, VehicleUpgradeStat.None, 0f, 5, 2200d),
                Slot("verbrauch", "Verbrauchsoptimierung", "Fuel Optimizer", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.None, 0f, 5, 1500d),
                Slot("allrad", "Allrad / Geländegängigkeit", "All-Wheel / Terrain", VehicleUpgradeStat.OffroadTractionAdd, 0.13f, VehicleUpgradeStat.None, 0f, 5, 1750d),
            };
            d.liveries = Liveries(VehicleTier.Tier3, new Color(0.55f, 0.12f, 0.1f, 1f), new Color(0.15f, 0.15f, 0.15f, 1f));
        }

        private static void Define_MobileSawmill(VehicleDefinitionSO d)
        {
            d.vehicleId = "MobileSawmill";
            d.legacyIdAlias = "mega_saw_crawler";
            d.displayNameDe = "Mobile Säge-Einheit";
            d.displayNameEn = "Mobile Sawmill";
            d.description = "Truck-mounted circular sawmill: one log into two planks.";
            d.tier = VehicleTier.Tier3;
            d.functionType = VehicleFunctionType.MobileSawmill;
            d.requiredGarageTier = 3;
            d.requiredPlayerLevel = 8;
            d.requiredStemsFelled = 450;
            d.basePurchaseCost = 11000d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 18f;
            d.accelerationMps2 = 1.8f;
            d.brakeDecelMps2 = 6f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 50f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0.35f;
            d.trailWearWeight = 1.4f;
            d.wheelRadiusMeters = 0.6f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPerHour;
            d.baseFuelConsumption = 30f;
            d.idleFuelLitersPerHour = 3f;
            d.workFuelLitersPerHour = 30f;
            d.driveTankCapacityLiters = 150f;
            d.baseCargoCapacity = 16;
            d.secondaryCapacity = 6;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 20f;
            d.workRangeMeters = 4f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2, (FactoryItemType)4 };
            d.upgradeSlots = new[]
            {
                Slot("saege", "Säge-Leistung", "Saw Power", VehicleUpgradeStat.SawProcessSpeedMult, 0.11f, VehicleUpgradeStat.None, 0f, 5, 2400d),
                Slot("einsaugen", "Einsaug-Geschwindigkeit", "Intake Speed", VehicleUpgradeStat.IntakeSpeedMult, 0.2f, VehicleUpgradeStat.HopperRadiusMult, 0.175f, 5, 1800d),
                Slot("ausgabe", "Ausgabegeschwindigkeit", "Output Speed", VehicleUpgradeStat.OutputSpeedMult, 0.25f, VehicleUpgradeStat.CargoCapacityAdd, 4f, 5, 1650d),
                Slot("energie", "Energieeffizienz", "Energy Efficiency", VehicleUpgradeStat.FuelConsumptionMult, -0.09f, VehicleUpgradeStat.FuelTankMult, 0.15f, 5, 1550d),
            };
            d.liveries = Liveries(VehicleTier.Tier3, new Color(0.9f, 0.7f, 0.12f, 1f), new Color(0.2f, 0.2f, 0.2f, 1f));
        }

        private static void Define_BiomassTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "BiomassTruck";
            d.legacyIdAlias = "";
            d.displayNameDe = "Biomasse-Transporter";
            d.displayNameEn = "Biomass Truck";
            d.description = "Tipper truck for bulk wood chips, pellets and peat.";
            d.tier = VehicleTier.Tier3;
            d.functionType = VehicleFunctionType.BiomassBulk;
            d.requiredGarageTier = 3;
            d.requiredPlayerLevel = 8;
            d.requiredStemsFelled = 450;
            d.basePurchaseCost = 8200d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 42f;
            d.accelerationMps2 = 2.6f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 55f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.35f;
            d.trailWearWeight = 1.5f;
            d.wheelRadiusMeters = 0.6f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 24f;
            d.idleFuelLitersPerHour = 3.2f;
            d.workFuelLitersPerHour = 8f;
            d.driveTankCapacityLiters = 280f;
            d.baseCargoCapacity = 400;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)8, (FactoryItemType)11, (FactoryItemType)15 };
            d.upgradeSlots = new[]
            {
                Slot("laderaum", "Laderaum-Erweiterung", "Bulk Extension", VehicleUpgradeStat.CargoCapacityAdd, 50f, VehicleUpgradeStat.None, 0f, 5, 1950d),
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.None, 0f, 5, 1600d),
                Slot("verbrauch", "Verbrauch-Reduktion", "Fuel Saver", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.None, 0f, 5, 1400d),
                Slot("bauweise", "Stabilere Bauweise", "Reinforced Build", VehicleUpgradeStat.SuspensionStabilityAdd, 0.15f, VehicleUpgradeStat.OffroadTractionAdd, 0.1f, 5, 1500d),
            };
            d.liveries = Liveries(VehicleTier.Tier3, new Color(0.25f, 0.55f, 0.2f, 1f), new Color(0.9f, 0.7f, 0.12f, 1f));
        }

        private static void Define_Skycrane(VehicleDefinitionSO d)
        {
            d.vehicleId = "Skycrane";
            d.legacyIdAlias = "";
            d.displayNameDe = "Helikopter / Skycrane";
            d.displayNameEn = "Skycrane Helicopter";
            d.description = "Heavy-lift helicopter airlifting logs with a belly winch.";
            d.tier = VehicleTier.Tier3;
            d.functionType = VehicleFunctionType.SkycraneAir;
            d.requiredGarageTier = 3;
            d.requiredPlayerLevel = 10;
            d.requiredStemsFelled = 700;
            d.basePurchaseCost = 24000d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 90f;
            d.accelerationMps2 = 6f;
            d.brakeDecelMps2 = 5f;
            d.coastDecelMps2 = 1.5f;
            d.turnSpeedDegPerSec = 70f;
            d.seatCount = 2;
            d.baseOffroadTraction = 0f;
            d.trailWearWeight = 0f;
            d.wheelRadiusMeters = 0.3f;
            d.isAircraft = true;
            d.fuelMode = FuelConsumptionMode.LitersPerHour;
            d.baseFuelConsumption = 80f;
            d.idleFuelLitersPerHour = 12f;
            d.workFuelLitersPerHour = 80f;
            d.driveTankCapacityLiters = 240f;
            d.baseCargoCapacity = 6;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 28f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)1, (FactoryItemType)2 };
            d.upgradeSlots = new[]
            {
                Slot("rotor", "Rotor-Leistung", "Rotor Power", VehicleUpgradeStat.RotorLiftAdd, 0.75f, VehicleUpgradeStat.None, 0f, 5, 4800d),
                Slot("tank", "Tank", "Fuel Tank", VehicleUpgradeStat.FuelTankMult, 0.25f, VehicleUpgradeStat.None, 0f, 5, 3600d),
                Slot("winde", "Präzisions-Winde", "Precision Winch", VehicleUpgradeStat.WinchPrecisionMult, 0.18f, VehicleUpgradeStat.WinchRangeMult, 0.142857f, 5, 3900d),
                Slot("geschwindigkeit", "Geschwindigkeit", "Airspeed", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.FuelConsumptionMult, -0.05f, 5, 4200d),
            };
            d.liveries = Liveries(VehicleTier.Tier3, new Color(0.85f, 0.15f, 0.1f, 1f), new Color(0.95f, 0.95f, 0.95f, 1f));
        }

        private static void Define_TankerTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "TankerTruck";
            d.legacyIdAlias = "";
            d.displayNameDe = "Tankwagen";
            d.displayNameEn = "Fuel Tanker";
            d.description = "Mobile diesel logistics: 5,000 L tank with radius pump.";
            d.tier = VehicleTier.Special;
            d.functionType = VehicleFunctionType.TankerRefuel;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 4;
            d.requiredStemsFelled = 100;
            d.basePurchaseCost = 2800d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 40f;
            d.accelerationMps2 = 2.6f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 60f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.3f;
            d.trailWearWeight = 1.3f;
            d.wheelRadiusMeters = 0.55f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 16f;
            d.idleFuelLitersPerHour = 2f;
            d.workFuelLitersPerHour = 12f;
            d.driveTankCapacityLiters = 220f;
            d.baseCargoCapacity = 0;
            d.secondaryCapacity = 5000;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 8f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] {  };
            d.upgradeSlots = new[]
            {
                Slot("tankgroesse", "Tankgröße", "Tank Size", VehicleUpgradeStat.TankerCargoMult, 0.16f, VehicleUpgradeStat.None, 0f, 5, 650d),
                Slot("pumpe", "Pumpen-Geschwindigkeit", "Pump Speed", VehicleUpgradeStat.PumpRateMult, 0.4f, VehicleUpgradeStat.HopperRadiusMult, 0.15f, 5, 550d),
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.OffroadTractionAdd, 0.08f, 5, 500d),
                Slot("reichweite", "Reichweite", "Range", VehicleUpgradeStat.FuelTankMult, 0.25f, VehicleUpgradeStat.FuelConsumptionMult, -0.07f, 5, 480d),
            };
            d.liveries = Liveries(VehicleTier.Special, new Color(0.8f, 0.12f, 0.1f, 1f), new Color(0.95f, 0.95f, 0.95f, 1f));
        }

        private static void Define_ContainerTruck(VehicleDefinitionSO d)
        {
            d.vehicleId = "ContainerTruck";
            d.legacyIdAlias = "";
            d.displayNameDe = "Container-LKW";
            d.displayNameEn = "Container Truck";
            d.description = "Container hauler for finished goods; upgrade for a second box.";
            d.tier = VehicleTier.Special;
            d.functionType = VehicleFunctionType.ContainerLogistics;
            d.requiredGarageTier = 2;
            d.requiredPlayerLevel = 6;
            d.requiredStemsFelled = 200;
            d.basePurchaseCost = 4600d;
            d.costGrowthFactor = 1.45d;
            d.maxSpeedKmh = 48f;
            d.accelerationMps2 = 2.8f;
            d.brakeDecelMps2 = 7f;
            d.coastDecelMps2 = 1.8f;
            d.turnSpeedDegPerSec = 55f;
            d.seatCount = 1;
            d.baseOffroadTraction = 0.35f;
            d.trailWearWeight = 1.6f;
            d.wheelRadiusMeters = 0.6f;
            d.isAircraft = false;
            d.fuelMode = FuelConsumptionMode.LitersPer100Km;
            d.baseFuelConsumption = 19f;
            d.idleFuelLitersPerHour = 2.6f;
            d.workFuelLitersPerHour = 4f;
            d.driveTankCapacityLiters = 260f;
            d.baseCargoCapacity = 40;
            d.secondaryCapacity = 0;
            d.secondaryCapacityPerCargoAdd = 0f;
            d.workCycleSeconds = 0f;
            d.workRangeMeters = 0f;
            d.toolTier = 0;
            d.acceptedItems = new FactoryItemType[] { (FactoryItemType)4, (FactoryItemType)5, (FactoryItemType)6, (FactoryItemType)3, (FactoryItemType)8, (FactoryItemType)7, (FactoryItemType)15, (FactoryItemType)16 };
            d.upgradeSlots = new[]
            {
                Slot("container", "Zweiter Container", "Second Container", VehicleUpgradeStat.ExtraContainerSlot, 1f, VehicleUpgradeStat.CargoCapacityAdd, 10f, 5, 1200d),
                Slot("motor", "Motor", "Engine", VehicleUpgradeStat.MoveSpeedMult, 0.06f, VehicleUpgradeStat.None, 0f, 5, 850d),
                Slot("verbrauch", "Verbrauch-Reduktion", "Fuel Saver", VehicleUpgradeStat.FuelConsumptionMult, -0.08f, VehicleUpgradeStat.None, 0f, 5, 720d),
                Slot("federung", "Stabilere Federung", "Reinforced Suspension", VehicleUpgradeStat.SuspensionStabilityAdd, 0.15f, VehicleUpgradeStat.OffroadTractionAdd, 0.1f, 5, 780d),
            };
            d.liveries = Liveries(VehicleTier.Special, new Color(0.15f, 0.35f, 0.6f, 1f), new Color(0.95f, 0.6f, 0.1f, 1f));
        }

    }
}
#endif
