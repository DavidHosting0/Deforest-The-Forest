using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Builds the vertical slice for Unity 6.6 (6000.6.11f1). Layers are added to the existing
    /// ProjectSettings/TagManager.asset; the builder never creates that file itself.
    /// </summary>
    public static class VerticalSliceBuilder
    {
        internal const string Root = "Assets/_Project";
        private const string ScenePath = Root + "/Scenes/VerticalSlice.unity";
        private const string TagManagerPath = "ProjectSettings/TagManager.asset";
        private const int FirstUserLayer = 8;
        private const int MaxLayers = 32;

        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 TopMid = new Vector2(0.5f, 1f);
        private static readonly Vector2 TopRight = new Vector2(1f, 1f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 BottomRight = new Vector2(1f, 0f);

        private static int _created;
        private static Shader _shader;
        private static int _layerPlayer, _layerTree, _layerLog, _layerInteractable, _layerSellZone;
        private static Material _mBarkCedar, _mWoodCedar, _mBarkMahogany, _mWoodMahogany, _mPad, _mMetal, _mHandle;
        private static AudioEventChannel _channel;
        private static TreeDefinition _cedar, _mahogany;
        private static ToolDefinition _hands, _axe, _ironAxe, _spud;
        private static VehicleDefinition _handCart;
        private static readonly List<UpgradeDefinition> Upgrades = new List<UpgradeDefinition>();
        private static readonly List<ShopOfferDefinition> ShopOffers = new List<ShopOfferDefinition>();
        private static readonly List<ShopOfferDefinition> GarageOffers = new List<ShopOfferDefinition>();
        private static readonly Dictionary<string, VehicleDefinition> CatalogVehicles = new Dictionary<string, VehicleDefinition>();

        [MenuItem("Tools/Deforest/Build Vertical Slice")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                Debug.LogWarning("[Deforest] Exit Play Mode and wait for compilation to finish, then run Build Vertical Slice again.");
                return;
            }

            if (TMP_Settings.defaultFontAsset == null)
            {
                Debug.LogError("[Deforest] TextMeshPro Essential Resources are missing. Import them (Window > TextMeshPro > Import TMP Essential Resources) and run Build Vertical Slice again.");
                return;
            }

#if !ENABLE_LEGACY_INPUT_MANAGER && !ENABLE_INPUT_SYSTEM
            Debug.LogError("[Deforest] Neither the Input System package nor the legacy Input Manager is active. Enable one under Project Settings > Player > Other Settings > Active Input Handling, restart the Editor and run Build Vertical Slice again.");
            return;
#endif

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            _created = 0;
            _shader = null;
            Upgrades.Clear();
            ShopOffers.Clear();
            GarageOffers.Clear();
            CatalogVehicles.Clear();

            EnsureFolders();
            _layerPlayer = EnsureLayer("Player");
            _layerTree = EnsureLayer("Tree");
            _layerLog = EnsureLayer("Log");
            _layerInteractable = EnsureLayer("Interactable");
            _layerSellZone = EnsureLayer("SellZone");

            Scene workScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateMaterials();
            CreateDataAssets();
            JungleEnvironmentBuilder.Prepare();
            JungleEnvironmentBuilder.RebuildEnvironmentPrefabs();
            JungleEnvironmentBuilder.RefreshTerrainAsset();

            GameObject axeModel = GetPrefab("Tools/VM_StarterAxe", BuildAxeModel);
            GameObject ironAxeModel = GetPrefab("Tools/VM_IronAxe", BuildIronAxeModel);
            GameObject spudModel = GetPrefab("Tools/VM_DebarkingSpud", BuildSpudModel);
            GameObject handCartPrefab = GetPrefab("Machines/VehicleAgent_HandCart", BuildHandCartPrefab);
            SetRefIfNull(_axe, "viewModelPrefab", axeModel);
            SetRefIfNull(_ironAxe, "viewModelPrefab", ironAxeModel);
            SetRefIfNull(_spud, "viewModelPrefab", spudModel);
            if (_handCart != null)
            {
                SetRefIfNull(_handCart, "vehiclePrefab", handCartPrefab);
            }

            GameObject logPrefab = GetPrefab("TreesAndLogs/Log", BuildLog);
            GameObject scrapPrefab = GetPrefab("TreesAndLogs/BarkScrap", BuildBarkScrap);
            foreach (TreeDefinition def in new[] { _cedar, _mahogany })
            {
                SetRefIfNull(def, "logPiecePrefab", logPrefab);
                SetRefIfNull(def, "barkScrapPrefab", scrapPrefab);
            }

            AssetDatabase.DeleteAsset(Root + "/Prefabs/TreesAndLogs/Tree_JungleCedar.prefab");
            AssetDatabase.DeleteAsset(Root + "/Prefabs/TreesAndLogs/Tree_Mahogany.prefab");
            GameObject cedarVisual = JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_default");
            GameObject mahoganyVisual = JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_oak");
            GameObject cedarTree = SavePrefab("TreesAndLogs/ChopTree_JungleCedar", () => BuildTree("ChopTree_JungleCedar", _cedar, cedarVisual, 12f));
            GameObject mahoganyTree = SavePrefab("TreesAndLogs/ChopTree_Mahogany", () => BuildTree("ChopTree_Mahogany", _mahogany, mahoganyVisual, 14f));
            UiSkinBuilder.Ensure();
            GameObject rowPrefab = SavePrefab("UI/UpgradeRowUI", BuildUpgradeRow);
            GameObject shopRowPrefab = SavePrefab("UI/CampShopRowUI", BuildCampShopRow);
            GameObject popupPrefab = GetPrefab("UI/WorldSpaceFeedbackText", BuildFeedbackText);
            GetPrefab("Machines/VehicleAgent_Stub", BuildVehicleAgentStub);

            bool needsScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null;
            if (!needsScene)
            {
                EditorSceneManager.OpenScene(ScenePath);
                if (GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null)
                {
                    Debug.Log("[Deforest] Rebuilding VerticalSlice so the terrain, grounded trees and undergrowth match the current builder.");
                    workScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    AssetDatabase.DeleteAsset(ScenePath);
                    needsScene = true;
                }
            }

            if (needsScene)
            {
                BuildScene(
                    cedarTree,
                    mahoganyTree,
                    rowPrefab.GetComponent<UpgradeRowUI>(),
                    shopRowPrefab.GetComponent<CampShopRowUI>(),
                    popupPrefab.GetComponent<WorldSpaceFeedbackText>(),
                    handCartPrefab,
                    logPrefab);
                EditorSceneManager.SaveScene(workScene, ScenePath);
                _created++;
            }
            else
            {
                JungleEnvironmentBuilder.TunePlacedTerrain();
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            }

            AddSceneToBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[Deforest] Vertical slice ready: {_created} new item(s) created. Environment prefabs, chop-tree prefabs and JungleTerrainData were refreshed. Open {ScenePath} and press Play. " +
                      "To revert, delete Assets/_Project/{Data,Materials,Prefabs,Scenes} (the Art folder holds the imported third-party models and textures) and the five layers; asset creation is not covered by Ctrl+Z.");
        }

        private static void EnsureFolders()
        {
            string[] folders =
            {
                Root + "/Data", Root + "/Data/Audio", Root + "/Data/Tools", Root + "/Data/Trees", Root + "/Data/Upgrades",
                Root + "/Data/Shop", Root + "/Data/Machines", Root + "/Data/Vehicles", Root + "/Data/Recipes",
                Root + "/Data/Terrain", Root + "/Materials", Root + "/Prefabs", Root + "/Prefabs/Tools", Root + "/Prefabs/TreesAndLogs", Root + "/Prefabs/UI", Root + "/Prefabs/Machines", Root + "/Prefabs/Environment", Root + "/Prefabs/Environment/Meshes",
                Root + "/Scenes", Root + "/Art/UI"
            };

            foreach (string folder in folders)
            {
                if (AssetDatabase.IsValidFolder(folder))
                {
                    continue;
                }

                int split = folder.LastIndexOf('/');
                AssetDatabase.CreateFolder(folder.Substring(0, split), folder.Substring(split + 1));
            }
        }

        private static int EnsureLayer(string layerName)
        {
            int existing = LayerMask.NameToLayer(layerName);
            if (existing >= 0)
            {
                return existing;
            }

            Object[] settings = AssetDatabase.LoadAllAssetsAtPath(TagManagerPath);
            if (settings == null || settings.Length == 0)
            {
                Debug.LogWarning($"[Deforest] Could not open {TagManagerPath}; add layer '{layerName}' manually (Project Settings > Tags and Layers).");
                return 0;
            }

            SerializedObject tagManager = new SerializedObject(settings[0]);
            SerializedProperty layers = tagManager.FindProperty("layers");
            if (layers == null)
            {
                Debug.LogWarning($"[Deforest] 'layers' not found in {TagManagerPath}; add layer '{layerName}' manually.");
                return 0;
            }

            if (layers.arraySize < MaxLayers)
            {
                layers.arraySize = MaxLayers;
            }

            for (int i = FirstUserLayer; i < layers.arraySize; i++)
            {
                SerializedProperty slot = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(slot.stringValue))
                {
                    slot.stringValue = layerName;
                    tagManager.ApplyModifiedProperties();
                    _created++;
                    return i;
                }
            }

            Debug.LogWarning($"[Deforest] No free user layer for '{layerName}'; falling back to Default.");
            return 0;
        }

        private static void CreateMaterials()
        {
            _mBarkCedar = GetMaterial("Mat_BarkCedar", new Color(0.35f, 0.22f, 0.12f));
            _mWoodCedar = GetMaterial("Mat_WoodCedar", new Color(0.82f, 0.62f, 0.38f));
            _mBarkMahogany = GetMaterial("Mat_BarkMahogany", new Color(0.28f, 0.12f, 0.08f));
            _mWoodMahogany = GetMaterial("Mat_WoodMahogany", new Color(0.65f, 0.30f, 0.20f));
            _mPad = GetMaterial("Mat_SellPad", new Color(0.90f, 0.75f, 0.20f));
            _mMetal = GetMaterial("Mat_ToolMetal", new Color(0.60f, 0.62f, 0.65f));
            _mHandle = GetMaterial("Mat_ToolHandle", new Color(0.40f, 0.28f, 0.15f));
        }

        private static void CreateDataAssets()
        {
            _channel = GetAsset<AudioEventChannel>("Data/Audio/AudioEventChannel", null);

            _cedar = GetAsset<TreeDefinition>("Data/Trees/TreeDef_JungleCedar", so =>
            {
                Set(so, "treeId", "jungle_cedar");
                Set(so, "displayName", "Jungle Cedar");
                Set(so, "requiredToolTier", 1);
                Set(so, "maxHealth", 60f);
                Set(so, "buckingHealthPerCut", 20f);
                Set(so, "logSegmentCount", 3);
                Set(so, "logLength", 2.2f);
                Set(so, "debarkWorkRequired", 30f);
                Set(so, "baseLogValue", 15d);
                Set(so, "debarkedValueMultiplier", 1.8f);
                Set(so, "barkScrapValue", 4d);
                Set(so, "toppleForce", 8f);
                Set(so, "toppleTorque", 18f);
                Set(so, "barkMaterial", _mBarkCedar);
                Set(so, "debarkedWoodMaterial", _mWoodCedar);
            });

            _mahogany = GetAsset<TreeDefinition>("Data/Trees/TreeDef_Mahogany", so =>
            {
                Set(so, "treeId", "jungle_mahogany");
                Set(so, "displayName", "Jungle Mahogany");
                Set(so, "requiredToolTier", 1);
                Set(so, "maxHealth", 100f);
                Set(so, "buckingHealthPerCut", 30f);
                Set(so, "logSegmentCount", 4);
                Set(so, "logLength", 2.2f);
                Set(so, "debarkWorkRequired", 45f);
                Set(so, "baseLogValue", 40d);
                Set(so, "debarkedValueMultiplier", 1.8f);
                Set(so, "barkScrapValue", 8d);
                Set(so, "toppleForce", 10f);
                Set(so, "toppleTorque", 22f);
                Set(so, "barkMaterial", _mBarkMahogany);
                Set(so, "debarkedWoodMaterial", _mWoodMahogany);
            });

            // Bare hands first — weak punch chop so early game works before buying an axe.
            _hands = GetAsset<ToolDefinition>("Data/Tools/ToolDef_BareHands", so =>
            {
                Set(so, "toolId", "bare_hands");
                Set(so, "displayName", "Bare Hands");
                Set(so, "category", (int)ToolCategory.Hands);
                Set(so, "toolTier", 1);
                Set(so, "basePower", 5f);
                Set(so, "baseSwingCooldown", 0.75f);
                Set(so, "hitDelaySeconds", 0.12f);
                Set(so, "hitRange", 2.4f);
                Set(so, "hitSphereRadius", 0.12f);
                Set(so, "staminaCost", 4f);
                Set(so, "cameraImpulseStrength", 0.04f);
            });

            _axe = GetAsset<ToolDefinition>("Data/Tools/ToolDef_StarterAxe", so =>
            {
                Set(so, "toolId", "starter_axe");
                Set(so, "displayName", "Starter Axe");
                Set(so, "category", (int)ToolCategory.Axe);
                Set(so, "toolTier", 1);
                Set(so, "basePower", 15f);
                Set(so, "baseSwingCooldown", 0.6f);
                Set(so, "hitDelaySeconds", 0.14f);
                Set(so, "hitRange", 16f);
                Set(so, "hitSphereRadius", 0.15f);
                Set(so, "staminaCost", 6f);
                Set(so, "cameraImpulseStrength", 0.08f);
            });

            _ironAxe = GetAsset<ToolDefinition>("Data/Tools/ToolDef_IronAxe", so =>
            {
                Set(so, "toolId", "iron_axe");
                Set(so, "displayName", "Iron Axe");
                Set(so, "category", (int)ToolCategory.Axe);
                Set(so, "toolTier", 2);
                Set(so, "basePower", 28f);
                Set(so, "baseSwingCooldown", 0.55f);
                Set(so, "hitDelaySeconds", 0.13f);
                Set(so, "hitRange", 3.4f);
                Set(so, "hitSphereRadius", 0.16f);
                Set(so, "staminaCost", 7f);
                Set(so, "cameraImpulseStrength", 0.1f);
            });

            _spud = GetAsset<ToolDefinition>("Data/Tools/ToolDef_DebarkingSpud", so =>
            {
                Set(so, "toolId", "debarking_spud");
                Set(so, "displayName", "Debarking Spud");
                Set(so, "category", (int)ToolCategory.Debarker);
                Set(so, "toolTier", 1);
                Set(so, "basePower", 10f);
                Set(so, "baseSwingCooldown", 0.45f);
                Set(so, "hitDelaySeconds", 0.10f);
                Set(so, "hitRange", 3.0f);
                Set(so, "hitSphereRadius", 0.18f);
                Set(so, "staminaCost", 3f);
                Set(so, "cameraImpulseStrength", 0.04f);
            });

            Upgrades.Add(MakeUpgrade("UpgradeDef_ChopDamage", "chop_damage", "Sharper Axe Edge", "+25% chop damage per level.", UpgradeStatType.ChopDamage, 0.25f, 25d, ProgressionFormulas.StatsGrowthFactor));
            Upgrades.Add(MakeUpgrade("UpgradeDef_DebarkSpeed", "debark_speed", "Honed Spud Blade", "+25% debarking speed per level.", UpgradeStatType.DebarkSpeed, 0.25f, 35d, ProgressionFormulas.StatsGrowthFactor));
            Upgrades.Add(MakeUpgrade("UpgradeDef_SwingSpeed", "swing_speed", "Lumberjack Rhythm", "+15% swing speed per level.", UpgradeStatType.SwingSpeed, 0.15f, 40d, ProgressionFormulas.StatsGrowthFactor));
            Upgrades.Add(MakeUpgrade("UpgradeDef_LogValue", "log_value", "Timber Market Ties", "+20% sale value per level.", UpgradeStatType.LogValueMultiplier, 0.20f, 60d, ProgressionFormulas.StatsGrowthFactor));

            CreateStep1CatalogAssets();
            CreateCampShopOffers();
            CreateGarageOffers();
        }

        private static void CreateCampShopOffers()
        {
            // Prefer catalog hand cart when present (seeded in CreateStep1CatalogAssets).
            if (!CatalogVehicles.TryGetValue("hand_cart", out _handCart) || _handCart == null)
            {
                _handCart = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(Root + "/Data/Vehicles/VehicleDef_Hand_Cart.asset");
            }

            if (_handCart == null)
            {
                _handCart = GetAsset<VehicleDefinition>("Data/Vehicles/VehicleDef_Hand_Cart", so =>
                {
                    Set(so, "vehicleId", "hand_cart");
                    Set(so, "displayName", "Hand Cart");
                    Set(so, "description", "Push cart for hauling a couple of logs from the clearing.");
                    Set(so, "basePurchaseCost", 50d);
                    Set(so, "playerDriven", true);
                    Set(so, "role", (int)VehicleRole.Transport);
                    Set(so, "costGrowthFactor", ProgressionFormulas.VehicleMachineBayGrowthFactor);
                    Set(so, "workDurationSeconds", 4f);
                    Set(so, "unloadDurationSeconds", 1f);
                    Set(so, "cargoCapacity", 2);
                    Set(so, "moveSpeed", 3.5f);
                });
            }
            else
            {
                Apply(_handCart, so =>
                {
                    Set(so, "playerDriven", true);
                    Set(so, "role", (int)VehicleRole.Transport);
                });
            }

            CatalogVehicles["hand_cart"] = _handCart;

            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_StarterAxe", "starter_axe", "Starter Axe",
                "Basic felling axe. Much stronger than bare hands.",
                ShopOfferKind.Tool, 40d, 1, _axe, null));
            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_IronAxe", "iron_axe", "Iron Axe",
                "Tier 2 axe for denser timber.",
                ShopOfferKind.Tool, 150d, 1, _ironAxe, null));
            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_DebarkingSpud", "debarking_spud", "Debarking Spud",
                "Strip bark for higher log sale value.",
                ShopOfferKind.Tool, 25d, 1, _spud, null));
            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_HandCart", "hand_cart", "Hand Cart",
                "Basic log transport. Spawns a push cart near the shop.",
                ShopOfferKind.Vehicle, 50d, 1, null, _handCart));
        }

        private static void CreateGarageOffers()
        {
            for (int i = 0; i < GameDataCatalog.Vehicles.Length; i++)
            {
                GameDataCatalog.VehicleSeed seed = GameDataCatalog.Vehicles[i];
                if (!seed.SoldInGarage)
                {
                    continue;
                }

                if (!CatalogVehicles.TryGetValue(seed.VehicleId, out VehicleDefinition vehicle) || vehicle == null)
                {
                    continue;
                }

                string file = "ShopOffer_" + seed.DisplayName.Replace(' ', '_');
                string blurb = seed.Role == VehicleRole.TreeFell
                    ? "Tree-fell vehicle. Spawns near the garage bay."
                    : "Transport vehicle. Spawns near the garage bay.";
                GarageOffers.Add(MakeShopOffer(
                    file,
                    seed.VehicleId,
                    seed.DisplayName,
                    seed.Description + " " + blurb,
                    ShopOfferKind.Vehicle,
                    seed.BasePurchaseCost,
                    0,
                    null,
                    vehicle));
            }
        }

        private static ShopOfferDefinition MakeShopOffer(
            string file,
            string id,
            string title,
            string description,
            ShopOfferKind kind,
            double cost,
            int maxPurchases,
            ToolDefinition tool,
            VehicleDefinition vehicle)
        {
            ShopOfferDefinition offer = GetAsset<ShopOfferDefinition>("Data/Shop/" + file, so =>
            {
                Set(so, "offerId", id);
                Set(so, "displayName", title);
                Set(so, "description", description);
                Set(so, "offerKind", (int)kind);
                Set(so, "baseCost", cost);
                Set(so, "maxPurchases", maxPurchases);
                Set(so, "costGrowthFactor", ProgressionFormulas.VehicleMachineBayGrowthFactor);
            });

            // Always refresh fulfillment refs so re-running the builder rewires tools/vehicles.
            Apply(offer, so =>
            {
                Set(so, "unlockTool", tool);
                Set(so, "unlockVehicle", vehicle);
                Set(so, "offerKind", (int)kind);
                Set(so, "baseCost", cost);
                Set(so, "maxPurchases", maxPurchases);
            });
            return offer;
        }

        private static void CreateStep1CatalogAssets()
        {
            for (int i = 0; i < GameDataCatalog.Trees.Length; i++)
            {
                GameDataCatalog.TreeSeed seed = GameDataCatalog.Trees[i];
                GetAsset<TreeDefinition>("Data/Trees/TreeDef_" + seed.DisplayName, so =>
                {
                    Set(so, "treeId", seed.TreeId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "speciesTier", (int)seed.Tier);
                    Set(so, "requiredToolTier", seed.RequiredToolTier);
                    Set(so, "maxHealth", seed.MaxHealth);
                    Set(so, "buckingHealthPerCut", seed.BuckingHealthPerCut);
                    Set(so, "logSegmentCount", seed.LogSegmentCount);
                    Set(so, "logLength", 2.2f);
                    Set(so, "debarkWorkRequired", seed.DebarkWorkRequired);
                    Set(so, "baseLogValue", seed.BaseLogValue);
                    Set(so, "debarkedValueMultiplier", seed.DebarkedValueMultiplier);
                    Set(so, "barkScrapValue", seed.BarkScrapValue);
                });
            }

            for (int i = 0; i < GameDataCatalog.Vehicles.Length; i++)
            {
                GameDataCatalog.VehicleSeed seed = GameDataCatalog.Vehicles[i];
                string file = "VehicleDef_" + seed.DisplayName.Replace(' ', '_');
                VehicleDefinition vehicle = GetAsset<VehicleDefinition>("Data/Vehicles/" + file, so =>
                {
                    Set(so, "vehicleId", seed.VehicleId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "description", seed.Description);
                    Set(so, "role", (int)seed.Role);
                    Set(so, "basePurchaseCost", seed.BasePurchaseCost);
                    Set(so, "costGrowthFactor", ProgressionFormulas.VehicleMachineBayGrowthFactor);
                    Set(so, "workDurationSeconds", seed.WorkDurationSeconds);
                    Set(so, "unloadDurationSeconds", seed.UnloadDurationSeconds);
                    Set(so, "cargoCapacity", seed.CargoCapacity);
                    Set(so, "moveSpeed", seed.MoveSpeed);
                    Set(so, "playerDriven", seed.VehicleId == "hand_cart");
                });

                // Keep role / pricing fresh when the builder re-runs.
                Apply(vehicle, so =>
                {
                    Set(so, "role", (int)seed.Role);
                    Set(so, "basePurchaseCost", seed.BasePurchaseCost);
                    Set(so, "description", seed.Description);
                    Set(so, "playerDriven", seed.VehicleId == "hand_cart");
                });
                CatalogVehicles[seed.VehicleId] = vehicle;
            }

            for (int i = 0; i < GameDataCatalog.Recipes.Length; i++)
            {
                GameDataCatalog.RecipeSeed seed = GameDataCatalog.Recipes[i];
                string file = "RecipeDef_" + seed.DisplayName.Replace(' ', '_').Replace('-', '_');
                GetAsset<RecipeDefinition>("Data/Recipes/" + file, so =>
                {
                    Set(so, "recipeId", seed.RecipeId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "description", seed.Description);
                    Set(so, "craftTimeSeconds", seed.CraftTimeSeconds);
                    Set(so, "inputKind", (int)seed.InputKind);
                    Set(so, "inputAmount", seed.InputAmount);
                    Set(so, "outputValue", seed.OutputValue);
                });
            }

            for (int i = 0; i < GameDataCatalog.Machines.Length; i++)
            {
                GameDataCatalog.MachineSeed seed = GameDataCatalog.Machines[i];
                string file = "MachineDef_" + seed.DisplayName.Replace(' ', '_').Replace('.', '_').Replace('-', '_');
                GetAsset<MachineDefinition>("Data/Machines/" + file, so =>
                {
                    Set(so, "machineId", seed.MachineId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "description", seed.Description);
                    Set(so, "role", (int)seed.Role);
                    Set(so, "basePurchaseCost", seed.BasePurchaseCost);
                    Set(so, "costGrowthFactor", ProgressionFormulas.VehicleMachineBayGrowthFactor);
                    Set(so, "baseCycleSeconds", seed.BaseCycleSeconds);
                    Set(so, "outputValueMultiplier", seed.OutputValueMultiplier);
                    Set(so, "inputCapacity", seed.InputCapacity);
                    Set(so, "boundRecipeId", seed.BoundRecipeId ?? string.Empty);
                });
            }
        }

        private static UpgradeDefinition MakeUpgrade(string file, string id, string title, string description, UpgradeStatType stat, float effect, double baseCost, double growth)
        {
            return GetAsset<UpgradeDefinition>("Data/Upgrades/" + file, so =>
            {
                Set(so, "upgradeId", id);
                Set(so, "displayName", title);
                Set(so, "description", description);
                Set(so, "statType", (int)stat);
                Set(so, "effectPerLevel", effect);
                Set(so, "isAdditiveBonus", false);
                Set(so, "maxLevel", 0);
                Set(so, "baseCost", baseCost);
                Set(so, "costGrowthFactor", growth);
                Set(so, "linearCostIncrement", 0d);
            });
        }

        private static GameObject BuildVehicleAgentStub()
        {
            GameObject root = new GameObject("VehicleAgent_Stub");
            Prim(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.6f, 0f), new Vector3(1.6f, 0.8f, 2.4f), _mMetal, false);
            Prim(PrimitiveType.Cube, "Cab", root.transform, new Vector3(0f, 1.2f, 0.55f), new Vector3(1.4f, 0.7f, 1.0f), _mHandle, false);
            root.AddComponent<VehicleAgent>();
            return root;
        }

        private static GameObject BuildHandCartPrefab()
        {
            GameObject root = new GameObject("VehicleAgent_HandCart");
            Prim(PrimitiveType.Cube, "Bed", root.transform, new Vector3(0f, 0.45f, 0f), new Vector3(1.1f, 0.2f, 1.6f), _mHandle, false);
            Prim(PrimitiveType.Cube, "HandleBar", root.transform, new Vector3(0f, 0.85f, -0.85f), new Vector3(0.7f, 0.08f, 0.08f), _mMetal, false);
            Prim(PrimitiveType.Cylinder, "WheelL", root.transform, new Vector3(-0.55f, 0.28f, 0.35f), new Vector3(0.08f, 0.28f, 0.28f), _mMetal, false);
            Prim(PrimitiveType.Cylinder, "WheelR", root.transform, new Vector3(0.55f, 0.28f, 0.35f), new Vector3(0.08f, 0.28f, 0.28f), _mMetal, false);

            BoxCollider hit = root.AddComponent<BoxCollider>();
            hit.center = new Vector3(0f, 0.55f, -0.1f);
            hit.size = new Vector3(1.3f, 1.1f, 2.0f);

            BoxCollider dump = root.AddComponent<BoxCollider>();
            dump.isTrigger = true;
            dump.center = new Vector3(0f, 0.45f, 0.1f);
            dump.size = new Vector3(1.4f, 0.9f, 1.8f);

            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            GameObject cargo = new GameObject("CargoAnchor");
            cargo.transform.SetParent(root.transform, false);
            cargo.transform.localPosition = new Vector3(0f, 0.55f, 0.1f);

            VehicleAgent agent = root.AddComponent<VehicleAgent>();
            if (_handCart != null)
            {
                Apply(agent, so =>
                {
                    Set(so, "definition", _handCart);
                    Set(so, "cargoAnchor", cargo.transform);
                    Set(so, "audioChannel", _channel);
                });
            }

            SetLayer(root, _layerInteractable);
            return root;
        }

        private static GameObject BuildAxeModel()
        {
            GameObject root = new GameObject("VM_StarterAxe");
            Prim(PrimitiveType.Cube, "Handle", root.transform, Vector3.zero, new Vector3(0.06f, 0.6f, 0.06f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Head", root.transform, new Vector3(0.09f, 0.26f, 0f), new Vector3(0.22f, 0.14f, 0.04f), _mMetal, false);
            return root;
        }

        private static GameObject BuildIronAxeModel()
        {
            GameObject root = new GameObject("VM_IronAxe");
            Prim(PrimitiveType.Cube, "Handle", root.transform, Vector3.zero, new Vector3(0.07f, 0.68f, 0.07f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Head", root.transform, new Vector3(0.11f, 0.3f, 0f), new Vector3(0.28f, 0.16f, 0.05f), _mMetal, false);
            Prim(PrimitiveType.Cube, "Poll", root.transform, new Vector3(-0.06f, 0.3f, 0f), new Vector3(0.1f, 0.12f, 0.08f), _mMetal, false);
            return root;
        }

        private static GameObject BuildSpudModel()
        {
            GameObject root = new GameObject("VM_DebarkingSpud");
            Prim(PrimitiveType.Cube, "Handle", root.transform, Vector3.zero, new Vector3(0.05f, 0.7f, 0.05f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Blade", root.transform, new Vector3(0f, 0.38f, 0.02f), new Vector3(0.12f, 0.08f, 0.015f), _mMetal, false);
            return root;
        }

        private static GameObject BuildLog()
        {
            GameObject root = new GameObject("Log");
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 12f;
            body.collisionDetectionMode = CollisionDetectionMode.Continuous;

            GameObject mesh = Prim(PrimitiveType.Cylinder, "LogMesh", root.transform, Vector3.zero, new Vector3(0.45f, 1.1f, 0.45f), _mBarkCedar, true);
            LogPiece piece = root.AddComponent<LogPiece>();
            Apply(piece, so =>
            {
                Set(so, "treeDefinition", _cedar);
                Set(so, "logRigidbody", body);
                SetArray(so, "logColliders", mesh.GetComponent<Collider>());
                Set(so, "logRenderer", mesh.GetComponent<Renderer>());
                Set(so, "audioChannel", _channel);
                Set(so, "carryWeight", 1f);
            });

            SetLayer(root, _layerLog);
            return root;
        }

        private static GameObject BuildBarkScrap()
        {
            GameObject root = new GameObject("BarkScrap");
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 0.5f;

            GameObject mesh = Prim(PrimitiveType.Cube, "ScrapMesh", root.transform, Vector3.zero, new Vector3(0.4f, 0.08f, 0.25f), _mBarkCedar, true);
            BarkScrap scrap = root.AddComponent<BarkScrap>();
            Apply(scrap, so =>
            {
                Set(so, "treeDefinition", _cedar);
                Set(so, "scrapRigidbody", body);
                SetArray(so, "scrapColliders", mesh.GetComponent<Collider>());
                Set(so, "carryWeight", 0.25f);
            });

            SetLayer(root, _layerLog);
            return root;
        }

        private static GameObject BuildTree(string name, TreeDefinition def, GameObject visualPrefab, float height)
        {
            GameObject root = new GameObject(name);
            GameObject stumpPrefab = JungleEnvironmentBuilder.LoadEnvironmentPrefab("Stump_stump_round");
            GameObject stump;
            if (stumpPrefab != null)
            {
                stump = (GameObject)PrefabUtility.InstantiatePrefab(stumpPrefab, root.transform);
                stump.name = "Stump";
                stump.transform.localPosition = Vector3.zero;
                stump.transform.localRotation = Quaternion.identity;
                stump.transform.localScale = Vector3.one * 0.45f;
            }
            else
            {
                stump = Prim(PrimitiveType.Cylinder, "Stump", root.transform, new Vector3(0f, 0.225f, 0f), new Vector3(0.28f, 0.225f, 0.28f), JungleEnvironmentBuilder.TrunkBark, true);
            }

            stump.SetActive(false);

            GameObject pivot = new GameObject("TrunkPivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            Rigidbody body = pivot.AddComponent<Rigidbody>();
            body.mass = 80f;
            body.isKinematic = true;

            if (visualPrefab != null)
            {
                GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, pivot.transform);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one * height;
            }
            else
            {
                Debug.LogError($"[Deforest] {name} has no tree visual prefab.");
            }

            GameObject trunkCollider = new GameObject("TrunkCollider");
            trunkCollider.transform.SetParent(pivot.transform, false);
            CapsuleCollider capsule = trunkCollider.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = 0.32f;
            capsule.height = height;
            capsule.center = new Vector3(0f, height * 0.5f, 0f);

            ChopableTree tree = root.AddComponent<ChopableTree>();
            Apply(tree, so =>
            {
                Set(so, "treeDefinition", def);
                Set(so, "trunkPivot", pivot.transform);
                Set(so, "trunkRigidbody", body);
                Set(so, "stumpObject", stump);
                Set(so, "audioChannel", _channel);
            });

            SetLayer(root, _layerTree);
            return root;
        }

        private static GameObject BuildUpgradeRow()
        {
            Image background = Box("UpgradeRowUI", null, new Color(0.10f, 0.14f, 0.11f, 1f), UiSkinBuilder.Rounded());
            background.type = Image.Type.Sliced;
            background.gameObject.AddComponent<LayoutElement>().preferredHeight = 96f;
            Transform row = background.transform;

            TextMeshProUGUI title = Label("TitleText", row, "Upgrade", 28f, TextAlignmentOptions.Left);
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(20f, -10f), new Vector2(480f, 34f));
            TextMeshProUGUI description = Label("DescriptionText", row, "Description", 18f, TextAlignmentOptions.TopLeft, new Color(0.8f, 0.8f, 0.8f));
            Place(description.rectTransform, TopLeft, TopLeft, new Vector2(20f, -46f), new Vector2(520f, 40f));
            TextMeshProUGUI level = Label("LevelText", row, "Lv. 0", 22f, TextAlignmentOptions.Right);
            Place(level.rectTransform, TopRight, TopRight, new Vector2(-200f, -12f), new Vector2(160f, 30f));

            Button buy = MakeButton("BuyButton", row, "$0", 26f, out TextMeshProUGUI cost);
            Image buyImage = buy.GetComponent<Image>();
            buyImage.sprite = UiSkinBuilder.Rounded();
            buyImage.type = Image.Type.Sliced;
            buyImage.color = new Color(0.82f, 0.66f, 0.30f, 1f);
            cost.color = new Color(0.14f, 0.11f, 0.06f);
            cost.fontStyle = FontStyles.Bold;
            Place((RectTransform)buy.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(170f, 60f));

            UpgradeRowUI ui = background.gameObject.AddComponent<UpgradeRowUI>();
            Apply(ui, so =>
            {
                Set(so, "titleText", title);
                Set(so, "descriptionText", description);
                Set(so, "levelText", level);
                Set(so, "costText", cost);
                Set(so, "buyButton", buy);
            });

            return background.gameObject;
        }

        private static GameObject BuildCampShopRow()
        {
            Image background = Box("CampShopRowUI", null, new Color(0.10f, 0.14f, 0.11f, 1f), UiSkinBuilder.Rounded());
            background.type = Image.Type.Sliced;
            background.gameObject.AddComponent<LayoutElement>().preferredHeight = 96f;
            Transform row = background.transform;

            TextMeshProUGUI title = Label("TitleText", row, "Offer", 28f, TextAlignmentOptions.Left);
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(20f, -10f), new Vector2(480f, 34f));
            TextMeshProUGUI description = Label("DescriptionText", row, "Description", 18f, TextAlignmentOptions.TopLeft, new Color(0.8f, 0.8f, 0.8f));
            Place(description.rectTransform, TopLeft, TopLeft, new Vector2(20f, -46f), new Vector2(520f, 40f));
            TextMeshProUGUI status = Label("StatusText", row, "Tool", 22f, TextAlignmentOptions.Right);
            Place(status.rectTransform, TopRight, TopRight, new Vector2(-200f, -12f), new Vector2(160f, 30f));

            Button buy = MakeButton("BuyButton", row, "$0", 26f, out TextMeshProUGUI cost);
            Image buyImage = buy.GetComponent<Image>();
            buyImage.sprite = UiSkinBuilder.Rounded();
            buyImage.type = Image.Type.Sliced;
            buyImage.color = new Color(0.82f, 0.66f, 0.30f, 1f);
            cost.color = new Color(0.14f, 0.11f, 0.06f);
            cost.fontStyle = FontStyles.Bold;
            Place((RectTransform)buy.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(170f, 60f));

            CampShopRowUI ui = background.gameObject.AddComponent<CampShopRowUI>();
            Apply(ui, so =>
            {
                Set(so, "titleText", title);
                Set(so, "descriptionText", description);
                Set(so, "statusText", status);
                Set(so, "costText", cost);
                Set(so, "buyButton", buy);
            });

            return background.gameObject;
        }

        private static GameObject BuildFeedbackText()
        {
            GameObject root = new GameObject("WorldSpaceFeedbackText", typeof(RectTransform), typeof(Canvas));
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            RectTransform rect = (RectTransform)root.transform;
            rect.sizeDelta = new Vector2(300f, 120f);
            rect.localScale = Vector3.one * 0.01f;

            TextMeshProUGUI label = Label("Label", root.transform, "+$0", 48f, TextAlignmentOptions.Center);
            label.fontStyle = FontStyles.Bold;
            Stretch(label.rectTransform, 0f, 0f, 0f, 0f);

            WorldSpaceFeedbackText feedback = root.AddComponent<WorldSpaceFeedbackText>();
            Apply(feedback, so => Set(so, "labelText", label));
            return root;
        }

        private static void BuildScene(
            GameObject cedarTree,
            GameObject mahoganyTree,
            UpgradeRowUI rowPrefab,
            CampShopRowUI shopRowPrefab,
            WorldSpaceFeedbackText popupPrefab,
            GameObject handCartPrefab,
            GameObject logPrefab)
        {
            new GameObject(JungleEnvironmentBuilder.SceneStamp);
            JungleEnvironmentBuilder.BuildTerrain();

            GameObject sun = new GameObject("Directional Light");
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            JungleEnvironmentBuilder.ApplyAtmosphere(light);

            GameObject managers = new GameObject("GameManagers");
            EconomyManager economy = managers.AddComponent<EconomyManager>();
            UpgradeManager upgrades = managers.AddComponent<UpgradeManager>();
            SaveSystem saveSystem = managers.AddComponent<SaveSystem>();
            GameManager gameManager = managers.AddComponent<GameManager>();
            AudioEventListener audioListener = managers.AddComponent<AudioEventListener>();
            SalePopupSpawner popups = managers.AddComponent<SalePopupSpawner>();
            Apply(economy, so => Set(so, "audioChannel", _channel));
            Apply(upgrades, so =>
            {
                Set(so, "economyManager", economy);
                SetArray(so, "availableUpgrades", Upgrades.ToArray());
                Set(so, "audioChannel", _channel);
            });
            Apply(gameManager, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "saveSystem", saveSystem);
                Set(so, "startingLevel", 1);
                Set(so, "audioChannel", _channel);
            });
            Apply(audioListener, so => Set(so, "audioChannel", _channel));
            Apply(popups, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "feedbackPrefab", popupPrefab);
            });

            SellZone sellZone = BuildSellZone(economy, upgrades);

            GameObject player = BuildPlayer(upgrades, out FirstPersonController controller, out PlayerInteractionController interaction,
                out PlayerCarryController carry, out ToolController tools, out Camera viewCamera, out Transform cameraRest);

            DevCheats devCheats = managers.AddComponent<DevCheats>();
            Apply(devCheats, so =>
            {
                Set(so, "gameManager", gameManager);
                Set(so, "sellZone", sellZone);
                Set(so, "player", player.transform);
                Set(so, "logPrefab", logPrefab);
                Set(so, "logTreeDefinition", _cedar);
                Set(so, "showOnScreenHint", true);
            });

            RainforestMist mist = new GameObject("RainforestMist").AddComponent<RainforestMist>();
            Apply(mist, so => Set(so, "follow", player.transform));

            CampShop campShop = BuildCampShop(economy, tools, handCartPrefab);
            Garage garage = BuildGarage(economy, tools, sellZone, handCartPrefab);
            UpgradeStation[] upgradeStations = BuildUpgradeStations(upgrades);

            ForestZoneStreamer forest = new GameObject("ForestZones").AddComponent<ForestZoneStreamer>();
            Apply(forest, so =>
            {
                Set(so, "cedarPrefab", cedarTree);
                Set(so, "mahoganyPrefab", mahoganyTree);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "gameManager", gameManager);
                Set(so, "player", player.transform);
            });

            BuildHud(rowPrefab, shopRowPrefab, economy, upgrades, controller, interaction, carry, tools, gameManager, forest, viewCamera, cameraRest, campShop, garage, upgradeStations);

            new GameObject("EventSystem", typeof(EventSystem), typeof(UiInputModuleBootstrap));

            Vector3[] treeSpots =
            {
                new Vector3(-6f, 0f, 6f), new Vector3(-2f, 0f, 10f), new Vector3(4f, 0f, 7f), new Vector3(8f, 0f, 12f),
                new Vector3(-9f, 0f, 13f), new Vector3(1f, 0f, 15f), new Vector3(11f, 0f, 5f), new Vector3(-12f, 0f, 8f)
            };

            for (int i = 0; i < treeSpots.Length; i++)
            {
                GameObject prefab = i % 2 == 0 ? cedarTree : mahoganyTree;
                GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                tree.transform.position = new Vector3(treeSpots[i].x, JungleEnvironmentBuilder.GroundY(treeSpots[i].x, treeSpots[i].z), treeSpots[i].z);
                tree.transform.rotation = Quaternion.Euler(0f, i * 47f, 0f);
            }

            player.transform.position = new Vector3(0f, JungleEnvironmentBuilder.GroundY(0f, -8f) + 0.2f, -8f);

            JungleEnvironmentBuilder.ScatterUndergrowth();
        }

        private static CampShop BuildCampShop(EconomyManager economy, ToolController tools, GameObject handCartPrefab)
        {
            // Near spawn / sell pad in the camp clearing.
            float x = -5f;
            float z = -5f;
            float y = JungleEnvironmentBuilder.GroundY(x, z);

            GameObject shop = new GameObject("CampShop");
            shop.transform.position = new Vector3(x, y, z);

            BoxCollider hitbox = shop.AddComponent<BoxCollider>();
            hitbox.size = new Vector3(2.2f, 2.2f, 2.2f);
            hitbox.center = new Vector3(0f, 1.1f, 0f);

            Prim(PrimitiveType.Cube, "Counter", shop.transform, new Vector3(0f, 0.55f, 0f), new Vector3(2f, 1.1f, 1.1f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Awning", shop.transform, new Vector3(0f, 1.45f, 0.15f), new Vector3(2.2f, 0.08f, 1.4f), _mPad, false);
            Prim(PrimitiveType.Cylinder, "PostL", shop.transform, new Vector3(-0.85f, 0.9f, -0.35f), new Vector3(0.12f, 0.9f, 0.12f), _mHandle, false);
            Prim(PrimitiveType.Cylinder, "PostR", shop.transform, new Vector3(0.85f, 0.9f, -0.35f), new Vector3(0.12f, 0.9f, 0.12f), _mHandle, false);

            GameObject spawn = new GameObject("VehicleSpawnPoint");
            spawn.transform.SetParent(shop.transform, false);
            spawn.transform.localPosition = new Vector3(0f, 0.05f, 2.4f);

            CampShop campShop = shop.AddComponent<CampShop>();
            Apply(campShop, so =>
            {
                SetArray(so, "offers", ShopOffers.ToArray());
                Set(so, "economyManager", economy);
                Set(so, "toolController", tools);
                Set(so, "vehicleSpawnPoint", spawn.transform);
                Set(so, "defaultVehiclePrefab", handCartPrefab);
                Set(so, "interactionPrompt", "[E] Open Tool Shop");
                Set(so, "shopTitle", "Tool Shop");
                Set(so, "audioChannel", _channel);
            });

            SetLayer(shop, _layerInteractable);
            return campShop;
        }

        private static UpgradeStation[] BuildUpgradeStations(UpgradeManager upgrades)
        {
            UpgradeDefinition chop = FindUpgrade("chop_damage");
            UpgradeDefinition debark = FindUpgrade("debark_speed");
            UpgradeDefinition swing = FindUpgrade("swing_speed");
            UpgradeDefinition logValue = FindUpgrade("log_value");

            UpgradeStation axeBench = BuildUpgradeStation(
                "UpgradeStation_AxeBench",
                "Axe Upgrade Bench",
                "[E] Upgrade Axe",
                new Vector3(-2.5f, 0f, -6.5f),
                upgrades,
                FilterUpgrades(chop, swing),
                new Color(0.55f, 0.42f, 0.28f, 1f));

            UpgradeStation spudBench = BuildUpgradeStation(
                "UpgradeStation_SpudBench",
                "Spud Upgrade Bench",
                "[E] Upgrade Spud",
                new Vector3(1.5f, 0f, -6.5f),
                upgrades,
                FilterUpgrades(debark),
                new Color(0.42f, 0.48f, 0.38f, 1f));

            UpgradeStation timberBoard = BuildUpgradeStation(
                "UpgradeStation_TimberBoard",
                "Timber Market Board",
                "[E] Upgrade Sales",
                new Vector3(4.5f, 0f, -7.5f),
                upgrades,
                FilterUpgrades(logValue),
                new Color(0.48f, 0.36f, 0.22f, 1f));

            return new[] { axeBench, spudBench, timberBoard };
        }

        private static UpgradeDefinition FindUpgrade(string upgradeId)
        {
            for (int i = 0; i < Upgrades.Count; i++)
            {
                UpgradeDefinition def = Upgrades[i];
                if (def != null && def.UpgradeId == upgradeId)
                {
                    return def;
                }
            }

            return null;
        }

        private static UpgradeDefinition[] FilterUpgrades(params UpgradeDefinition[] defs)
        {
            List<UpgradeDefinition> list = new List<UpgradeDefinition>(defs.Length);
            for (int i = 0; i < defs.Length; i++)
            {
                if (defs[i] != null)
                {
                    list.Add(defs[i]);
                }
            }

            return list.ToArray();
        }

        private static UpgradeStation BuildUpgradeStation(
            string objectName,
            string title,
            string prompt,
            Vector3 xz,
            UpgradeManager upgrades,
            UpgradeDefinition[] stationUpgrades,
            Color topColor)
        {
            float x = xz.x;
            float z = xz.z;
            float y = JungleEnvironmentBuilder.GroundY(x, z);

            GameObject root = new GameObject(objectName);
            root.transform.position = new Vector3(x, y, z);

            BoxCollider hitbox = root.AddComponent<BoxCollider>();
            hitbox.size = new Vector3(1.8f, 1.6f, 1.4f);
            hitbox.center = new Vector3(0f, 0.8f, 0f);

            Prim(PrimitiveType.Cube, "Table", root.transform, new Vector3(0f, 0.55f, 0f), new Vector3(1.5f, 0.12f, 1.0f), _mHandle, false);
            Prim(PrimitiveType.Cube, "LegFL", root.transform, new Vector3(-0.55f, 0.25f, -0.35f), new Vector3(0.12f, 0.5f, 0.12f), _mHandle, false);
            Prim(PrimitiveType.Cube, "LegFR", root.transform, new Vector3(0.55f, 0.25f, -0.35f), new Vector3(0.12f, 0.5f, 0.12f), _mHandle, false);
            Prim(PrimitiveType.Cube, "LegBL", root.transform, new Vector3(-0.55f, 0.25f, 0.35f), new Vector3(0.12f, 0.5f, 0.12f), _mHandle, false);
            Prim(PrimitiveType.Cube, "LegBR", root.transform, new Vector3(0.55f, 0.25f, 0.35f), new Vector3(0.12f, 0.5f, 0.12f), _mHandle, false);

            Material accent = GetMaterial(objectName + "_Accent", topColor);
            Prim(PrimitiveType.Cube, "ToolRest", root.transform, new Vector3(0f, 0.72f, 0f), new Vector3(0.9f, 0.08f, 0.35f), accent, false);
            Prim(PrimitiveType.Cylinder, "Post", root.transform, new Vector3(0f, 1.15f, 0.45f), new Vector3(0.08f, 0.55f, 0.08f), _mMetal, false);
            Prim(PrimitiveType.Cube, "Sign", root.transform, new Vector3(0f, 1.55f, 0.45f), new Vector3(1.1f, 0.35f, 0.06f), accent, false);

            UpgradeStation station = root.AddComponent<UpgradeStation>();
            Apply(station, so =>
            {
                Set(so, "stationTitle", title);
                Set(so, "interactionPrompt", prompt);
                SetArray(so, "stationUpgrades", stationUpgrades);
                Set(so, "upgradeManager", upgrades);
            });

            SetLayer(root, _layerInteractable);
            return station;
        }

        private static SellZone BuildSellZone(EconomyManager economy, UpgradeManager upgrades)
        {
            GameObject zone = new GameObject("SellZone");
            zone.transform.position = new Vector3(7f, JungleEnvironmentBuilder.GroundY(7f, -5f), -5f);

            BoxCollider trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(4f, 2.5f, 4f);
            trigger.center = new Vector3(0f, 1.25f, 0f);

            Prim(PrimitiveType.Cube, "Pad", zone.transform, new Vector3(0f, 0.05f, 0f), new Vector3(4f, 0.1f, 4f), _mPad, false);
            GameObject feedback = new GameObject("FeedbackSpawnPoint");
            feedback.transform.SetParent(zone.transform, false);
            feedback.transform.localPosition = new Vector3(0f, 1.5f, 0f);

            SellZone sell = zone.AddComponent<SellZone>();
            Apply(sell, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "upgradeManager", upgrades);
                Set(so, "sellHeldItems", false);
                Set(so, "audioChannel", _channel);
                Set(so, "feedbackSpawnPoint", feedback.transform);
            });

            SetLayer(zone, _layerSellZone);
            return sell;
        }

        private static Garage BuildGarage(EconomyManager economy, ToolController tools, SellZone sellZone, GameObject defaultVehiclePrefab)
        {
            // East of the sell pad so deposits and the bay read as one camp cluster.
            float x = 12f;
            float z = -3f;
            float y = JungleEnvironmentBuilder.GroundY(x, z);

            GameObject garageRoot = new GameObject("Garage");
            garageRoot.transform.position = new Vector3(x, y, z);

            BoxCollider hitbox = garageRoot.AddComponent<BoxCollider>();
            hitbox.size = new Vector3(4.2f, 3.2f, 3.6f);
            hitbox.center = new Vector3(0f, 1.5f, 0f);

            GameObject locked = new GameObject("LockedVisual");
            locked.transform.SetParent(garageRoot.transform, false);
            Prim(PrimitiveType.Cube, "BayFloor", locked.transform, new Vector3(0f, 0.05f, 0f), new Vector3(4f, 0.1f, 3.4f), _mPad, false);
            Prim(PrimitiveType.Cube, "BackWall", locked.transform, new Vector3(0f, 1.4f, 1.5f), new Vector3(4f, 2.6f, 0.2f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Roof", locked.transform, new Vector3(0f, 2.75f, 0.2f), new Vector3(4.2f, 0.12f, 3.6f), _mMetal, false);
            Prim(PrimitiveType.Cube, "GateBar", locked.transform, new Vector3(0f, 1.2f, -1.55f), new Vector3(3.6f, 0.18f, 0.18f), _mMetal, false);
            Prim(PrimitiveType.Cube, "GatePostL", locked.transform, new Vector3(-1.7f, 1.2f, -1.55f), new Vector3(0.2f, 2.2f, 0.2f), _mHandle, false);
            Prim(PrimitiveType.Cube, "GatePostR", locked.transform, new Vector3(1.7f, 1.2f, -1.55f), new Vector3(0.2f, 2.2f, 0.2f), _mHandle, false);

            GameObject unlocked = new GameObject("UnlockedVisual");
            unlocked.transform.SetParent(garageRoot.transform, false);
            unlocked.SetActive(false);
            Prim(PrimitiveType.Cube, "OpenBayFloor", unlocked.transform, new Vector3(0f, 0.05f, 0f), new Vector3(4f, 0.1f, 3.4f), _mPad, false);
            Prim(PrimitiveType.Cube, "OpenBackWall", unlocked.transform, new Vector3(0f, 1.4f, 1.5f), new Vector3(4f, 2.6f, 0.2f), _mHandle, false);
            Prim(PrimitiveType.Cube, "OpenRoof", unlocked.transform, new Vector3(0f, 2.75f, 0.2f), new Vector3(4.2f, 0.12f, 3.6f), _mMetal, false);
            Prim(PrimitiveType.Cube, "SignBoard", unlocked.transform, new Vector3(0f, 2.2f, -1.6f), new Vector3(2.4f, 0.5f, 0.1f), _mPad, false);

            GameObject spawn = new GameObject("VehicleSpawnPoint");
            spawn.transform.SetParent(garageRoot.transform, false);
            spawn.transform.localPosition = new Vector3(0f, 0.05f, -3.2f);

            GameObject progress = new GameObject("ProgressLabel", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            progress.transform.SetParent(garageRoot.transform, false);
            progress.transform.localPosition = new Vector3(0f, 2.35f, -1.7f);
            progress.transform.localRotation = Quaternion.identity;
            progress.transform.localScale = Vector3.one * 0.01f;
            Canvas progressCanvas = progress.GetComponent<Canvas>();
            progressCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform progressRect = (RectTransform)progress.transform;
            progressRect.sizeDelta = new Vector2(320f, 64f);

            TextMeshProUGUI progressText = Label("Label", progress.transform, "LOGS 0/" + Garage.DefaultUnlockLogStemThreshold, 28f, TextAlignmentOptions.Center);
            progressText.fontStyle = FontStyles.Bold;
            Stretch(progressText.rectTransform, 0f, 0f, 0f, 0f);
            GarageProgressLabel progressLabel = progress.AddComponent<GarageProgressLabel>();
            Apply(progressLabel, so => Set(so, "label", progressText));

            Garage garage = garageRoot.AddComponent<Garage>();
            Apply(garage, so =>
            {
                Set(so, "unlockLogStemThreshold", Garage.DefaultUnlockLogStemThreshold);
                Set(so, "sellZone", sellZone);
                SetArray(so, "offers", GarageOffers.ToArray());
                Set(so, "economyManager", economy);
                Set(so, "toolController", tools);
                Set(so, "vehicleSpawnPoint", spawn.transform);
                Set(so, "defaultVehiclePrefab", defaultVehiclePrefab);
                Set(so, "lockedVisual", locked);
                Set(so, "unlockedVisual", unlocked);
                Set(so, "progressLabelBehaviour", progressLabel);
                Set(so, "unlockedPrompt", "[E] Open Garage");
                Set(so, "shopTitle", "Garage");
                Set(so, "audioChannel", _channel);
            });

            SetLayer(garageRoot, _layerInteractable);
            return garage;
        }

        private static GameObject BuildPlayer(UpgradeManager upgrades, out FirstPersonController controller, out PlayerInteractionController interaction,
            out PlayerCarryController carry, out ToolController tools, out Camera viewCamera, out Transform cameraRest)
        {
            GameObject player = new GameObject("Player");
            player.tag = "Player";
            CharacterController character = player.AddComponent<CharacterController>();
            character.height = 1.8f;
            character.radius = 0.4f;
            character.center = new Vector3(0f, 0.9f, 0f);
            character.stepOffset = 0.4f;
            character.slopeLimit = 50f;

            Transform pivot = Child("CameraPivot", player.transform, new Vector3(0f, 1.65f, 0f));
            Transform shake = Child("CameraShakeTarget", pivot, Vector3.zero);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(shake, false);
            cameraObject.transform.localPosition = new Vector3(0f, 0.06f, 0.02f);
            cameraObject.transform.localRotation = Quaternion.identity;
            Camera camera = cameraObject.AddComponent<Camera>();
            viewCamera = camera;
            cameraRest = shake;
            camera.nearClipPlane = 0.12f;
            camera.farClipPlane = 1600f;
            cameraObject.AddComponent<AudioListener>();

            Transform holdAnchor = Child("HoldAnchor", player.transform, new Vector3(0.15f, 1.15f, 0.85f));
            holdAnchor.localRotation = Quaternion.Euler(80f, 0f, 0f);
            Transform rigTransform = Child("ToolRig", player.transform, new Vector3(0.34f, 1.2f, 0.55f));
            Transform socket = Child("ToolSocket", rigTransform, Vector3.zero);

            controller = player.AddComponent<FirstPersonController>();
            interaction = player.AddComponent<PlayerInteractionController>();
            carry = player.AddComponent<PlayerCarryController>();
            tools = player.AddComponent<ToolController>();
            player.AddComponent<PlayerSpawnGuard>();
            FirstPersonToolRig rig = rigTransform.gameObject.AddComponent<FirstPersonToolRig>();

            FirstPersonController fpc = controller;
            PlayerInteractionController inter = interaction;
            PlayerCarryController carryController = carry;
            ToolController toolController = tools;

            int interactMask = (1 << 0) | (1 << _layerTree) | (1 << _layerLog) | (1 << _layerInteractable);
            int toolMask = (1 << 0) | (1 << _layerTree) | (1 << _layerLog);

            Apply(fpc, so =>
            {
                Set(so, "cameraPivot", pivot);
                Set(so, "cameraShakeTarget", shake);
                Set(so, "upgradeManager", upgrades);
                Set(so, "lockCursorOnStart", false);
            });
            Apply(rig, so =>
            {
                Set(so, "toolSocket", socket);
                Set(so, "playerController", fpc);
            });
            Apply(carryController, so =>
            {
                Set(so, "holdAnchor", holdAnchor);
                Set(so, "cameraTransform", cameraObject.transform);
                Set(so, "toolRig", rig);
                Set(so, "upgradeManager", upgrades);
                Set(so, "audioChannel", _channel);
            });
            Apply(inter, so =>
            {
                Set(so, "cameraTransform", cameraObject.transform);
                Set(so, "playerController", fpc);
                Set(so, "carryController", carryController);
                Set(so, "interactRange", 16f);
                Set(so, "interactionLayerMask", interactMask);
            });
            Apply(toolController, so =>
            {
                // Carlo rule: start bare-handed. Axes / spud are camp-shop purchases.
                SetArray(so, "unlockedTools", _hands);
                Set(so, "cameraTransform", cameraObject.transform);
                Set(so, "toolHitMask", toolMask);
                Set(so, "toolRig", rig);
                Set(so, "playerController", fpc);
                Set(so, "carryController", carryController);
                Set(so, "upgradeManager", upgrades);
                Set(so, "audioChannel", _channel);
            });

            SetLayer(player, _layerPlayer);
            PlayerAvatarBuilder.Attach(player.transform, controller);
            return player;
        }

        private static void BuildHud(UpgradeRowUI rowPrefab, CampShopRowUI shopRowPrefab, EconomyManager economy, UpgradeManager upgrades, FirstPersonController controller,
            PlayerInteractionController interaction, PlayerCarryController carry, ToolController tools, GameManager gameManager, ForestZoneStreamer forest,
            Camera viewCamera, Transform cameraRest, CampShop campShop, Garage garage, UpgradeStation[] upgradeStations)
        {
            Sprite rounded = UiSkinBuilder.Rounded();
            Color cream = new Color(0.93f, 0.95f, 0.90f, 1f);
            Color muted = new Color(0.68f, 0.76f, 0.70f, 1f);
            Color gold = new Color(0.95f, 0.82f, 0.46f, 1f);
            Color card = new Color(0.05f, 0.08f, 0.06f, 0.90f);

            GameObject canvasObject = new GameObject("HUDCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Transform canvas = canvasObject.transform;

            RectTransform menu = MakeRect("MainMenu", canvas);
            Stretch(menu, 0f, 0f, 0f, 0f);
            Image scrim = Box("Scrim", menu, new Color(0.02f, 0.05f, 0.03f, 0.78f), UiSkinBuilder.Scrim());
            scrim.rectTransform.anchorMin = Vector2.zero;
            scrim.rectTransform.anchorMax = new Vector2(0f, 1f);
            scrim.rectTransform.pivot = new Vector2(0f, 0.5f);
            scrim.rectTransform.anchoredPosition = Vector2.zero;
            scrim.rectTransform.sizeDelta = new Vector2(920f, 0f);

            TextMeshProUGUI title = Label("GameTitle", menu, "Deforest the Forest", 68f, TextAlignmentOptions.Left, cream);
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 1.5f;
            Place(title.rectTransform, BottomLeft, BottomLeft, new Vector2(72f, 250f), new Vector2(820f, 90f));
            TextMeshProUGUI subtitle = Label("Subtitle", menu, "A rainforest, one tree at a time.", 26f, TextAlignmentOptions.Left, muted);
            Place(subtitle.rectTransform, BottomLeft, BottomLeft, new Vector2(76f, 210f), new Vector2(700f, 40f));

            Button play = MakeButton("PlayButton", menu, "Play", 32f, out TextMeshProUGUI playLabel);
            Image playImage = play.GetComponent<Image>();
            playImage.sprite = rounded;
            playImage.type = Image.Type.Sliced;
            playImage.color = new Color(0.84f, 0.68f, 0.32f, 1f);
            playLabel.color = new Color(0.14f, 0.11f, 0.06f);
            playLabel.fontStyle = FontStyles.Bold;
            Place((RectTransform)play.transform, BottomLeft, BottomLeft, new Vector2(72f, 120f), new Vector2(280f, 68f));

            Button quit = MakeButton("QuitButton", menu, "Quit", 24f, out TextMeshProUGUI quitLabel);
            Image quitImage = quit.GetComponent<Image>();
            quitImage.sprite = rounded;
            quitImage.type = Image.Type.Sliced;
            quitImage.color = new Color(0.10f, 0.14f, 0.11f, 0.92f);
            quitLabel.color = cream;
            Place((RectTransform)quit.transform, BottomLeft, BottomLeft, new Vector2(72f, 48f), new Vector2(160f, 52f));

            RectTransform gameplay = MakeRect("GameplayRoot", canvas);
            Stretch(gameplay, 0f, 0f, 0f, 0f);
            CanvasGroup gameplayGroup = gameplay.gameObject.AddComponent<CanvasGroup>();
            gameplayGroup.alpha = 0f;
            gameplayGroup.interactable = false;
            gameplayGroup.blocksRaycasts = false;

            Image progressCard = Box("ForestProgress", gameplay, card, rounded);
            progressCard.type = Image.Type.Sliced;
            Place(progressCard.rectTransform, TopMid, TopMid, new Vector2(0f, -22f), new Vector2(520f, 58f));
            TextMeshProUGUI progressCaption = Label("ProgressCaption", progressCard.transform, "Rainforest", 15f, TextAlignmentOptions.Left, muted);
            Place(progressCaption.rectTransform, TopLeft, TopLeft, new Vector2(16f, -6f), new Vector2(220f, 18f));
            TextMeshProUGUI progressText = Label("ProgressText", progressCard.transform, "0 / 100,000", 18f, TextAlignmentOptions.Right, gold);
            progressText.fontStyle = FontStyles.Bold;
            Place(progressText.rectTransform, TopRight, TopRight, new Vector2(-16f, -4f), new Vector2(260f, 22f));
            RectTransform progressBar = Bar("ProgressBar", progressCard.transform, new Color(0f, 0f, 0f, 0.45f), new Color(0.42f, 0.78f, 0.38f, 1f), out Image progressFill);
            Place(progressBar, BottomLeft, BottomLeft, new Vector2(16f, 10f), new Vector2(488f, 16f));
            progressFill.fillAmount = 0f;

            Image crosshairX = Box("Crosshair", gameplay, new Color(1f, 1f, 1f, 0.9f));
            Place(crosshairX.rectTransform, Mid, Mid, Vector2.zero, new Vector2(6f, 6f));

            Image cashCard = Box("CashCard", gameplay, card, rounded);
            cashCard.type = Image.Type.Sliced;
            Place(cashCard.rectTransform, TopLeft, TopLeft, new Vector2(28f, -24f), new Vector2(460f, 188f));
            Image cashAccent = Box("Accent", cashCard.transform, gold);
            Place(cashAccent.rectTransform, TopLeft, TopLeft, new Vector2(18f, -16f), new Vector2(72f, 3f));
            TextMeshProUGUI cashLabel = Label("CashLabel", cashCard.transform, "Cash", 16f, TextAlignmentOptions.Left, muted);
            Place(cashLabel.rectTransform, TopLeft, TopLeft, new Vector2(22f, -24f), new Vector2(120f, 24f));
            TextMeshProUGUI money = Label("MoneyText", cashCard.transform, "$0", 46f, TextAlignmentOptions.Left, gold);
            money.fontStyle = FontStyles.Bold;
            Place(money.rectTransform, TopLeft, TopLeft, new Vector2(20f, -48f), new Vector2(400f, 58f));

            TextMeshProUGUI level = Label("LevelText", cashCard.transform, "Level 1", 22f, TextAlignmentOptions.Left, cream);
            level.fontStyle = FontStyles.Bold;
            Place(level.rectTransform, TopLeft, TopLeft, new Vector2(22f, -112f), new Vector2(90f, 30f));
            RectTransform xpBar = Bar("XpBar", cashCard.transform, new Color(0f, 0f, 0f, 0.45f), new Color(0.42f, 0.78f, 0.40f, 1f), out Image xpFill);
            Place(xpBar, TopLeft, TopLeft, new Vector2(112f, -116f), new Vector2(320f, 16f));

            TextMeshProUGUI felledLabel = Label("FelledLabel", cashCard.transform, "Felled", 14f, TextAlignmentOptions.Left, muted);
            Place(felledLabel.rectTransform, TopLeft, TopLeft, new Vector2(22f, -148f), new Vector2(80f, 22f));
            TextMeshProUGUI felled = Label("FelledText", cashCard.transform, "0", 22f, TextAlignmentOptions.Left, cream);
            felled.fontStyle = FontStyles.Bold;
            Place(felled.rectTransform, TopLeft, TopLeft, new Vector2(100f, -148f), new Vector2(80f, 26f));
            TextMeshProUGUI logsLabel = Label("LogsLabel", cashCard.transform, "Logs", 14f, TextAlignmentOptions.Left, muted);
            Place(logsLabel.rectTransform, TopLeft, TopLeft, new Vector2(190f, -148f), new Vector2(70f, 22f));
            TextMeshProUGUI logs = Label("LogsText", cashCard.transform, "0", 22f, TextAlignmentOptions.Left, cream);
            logs.fontStyle = FontStyles.Bold;
            Place(logs.rectTransform, TopLeft, TopLeft, new Vector2(258f, -148f), new Vector2(80f, 26f));
            TextMeshProUGUI holding = Label("HoldingText", cashCard.transform, "Log in hand", 16f, TextAlignmentOptions.Right, gold);
            Place(holding.rectTransform, TopRight, TopRight, new Vector2(-16f, -148f), new Vector2(140f, 24f));
            holding.gameObject.SetActive(false);

            Image toolCard = Box("ToolCard", gameplay, card, rounded);
            toolCard.type = Image.Type.Sliced;
            Place(toolCard.rectTransform, BottomRight, BottomRight, new Vector2(-28f, 28f), new Vector2(360f, 72f));
            TextMeshProUGUI toolName = Label("ActiveToolText", toolCard.transform, "Tool", 26f, TextAlignmentOptions.Right, cream);
            toolName.fontStyle = FontStyles.Bold;
            Place(toolName.rectTransform, Mid, Mid, Vector2.zero, new Vector2(320f, 40f));

            Image staminaCard = Box("StaminaCard", gameplay, card, rounded);
            staminaCard.type = Image.Type.Sliced;
            Place(staminaCard.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 32f), new Vector2(520f, 78f));
            TextMeshProUGUI staminaLabel = Label("StaminaLabel", staminaCard.transform, "Stamina", 16f, TextAlignmentOptions.Left, muted);
            Place(staminaLabel.rectTransform, TopLeft, TopLeft, new Vector2(20f, -12f), new Vector2(180f, 24f));
            RectTransform staminaBar = Bar("StaminaBar", staminaCard.transform, new Color(1f, 1f, 1f, 0.14f), new Color(0.49f, 0.93f, 0.62f, 1f), out Image staminaFill);
            Place(staminaBar, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(476f, 22f));

            Image promptCard = Box("PromptContainer", gameplay, new Color(0.04f, 0.07f, 0.05f, 0.82f), rounded);
            promptCard.type = Image.Type.Sliced;
            Place(promptCard.rectTransform, Mid, Mid, new Vector2(0f, -62f), new Vector2(480f, 48f));
            TextMeshProUGUI interactPrompt = Label("InteractPromptText", promptCard.transform, string.Empty, 26f, TextAlignmentOptions.Center, cream);
            Place(interactPrompt.rectTransform, TopMid, TopMid, new Vector2(0f, -12f), new Vector2(600f, 34f));
            TextMeshProUGUI toolPrompt = Label("ToolActionPromptText", promptCard.transform, string.Empty, 22f, TextAlignmentOptions.Center, gold);
            Place(toolPrompt.rectTransform, TopMid, TopMid, new Vector2(0f, -48f), new Vector2(600f, 32f));
            promptCard.gameObject.SetActive(false);

            RectTransform debarkBar = Bar("DebarkProgressBar", gameplay, new Color(0.04f, 0.07f, 0.05f, 0.82f), new Color(0.95f, 0.75f, 0.3f, 1f), out Image debarkFill);
            Place(debarkBar, Mid, Mid, new Vector2(0f, -150f), new Vector2(360f, 28f));
            TextMeshProUGUI debarkText = Label("DebarkProgressText", debarkBar, "Debarking 0%", 18f, TextAlignmentOptions.Center, cream);
            Stretch(debarkText.rectTransform, 0f, 0f, 0f, 0f);
            debarkBar.gameObject.SetActive(false);

            Image toastCard = Box("SaleToast", gameplay, card, rounded);
            toastCard.type = Image.Type.Sliced;
            Place(toastCard.rectTransform, TopMid, TopMid, new Vector2(0f, -78f), new Vector2(520f, 64f));
            CanvasGroup toastGroup = toastCard.gameObject.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.interactable = false;
            TextMeshProUGUI toast = Label("SaleToastText", toastCard.transform, string.Empty, 30f, TextAlignmentOptions.Center, gold);
            toast.fontStyle = FontStyles.Bold;
            Stretch(toast.rectTransform, 12f, 8f, 12f, 8f);
            toastCard.gameObject.SetActive(false);

            Image noticeCard = Box("Notice", gameplay, card, rounded);
            noticeCard.type = Image.Type.Sliced;
            Place(noticeCard.rectTransform, TopMid, TopMid, new Vector2(0f, -150f), new Vector2(720f, 52f));
            CanvasGroup noticeGroup = noticeCard.gameObject.AddComponent<CanvasGroup>();
            noticeGroup.blocksRaycasts = false;
            noticeGroup.interactable = false;
            TextMeshProUGUI notice = Label("NoticeText", noticeCard.transform, string.Empty, 22f, TextAlignmentOptions.Center, cream);
            Stretch(notice.rectTransform, 16f, 6f, 16f, 6f);
            noticeCard.gameObject.SetActive(false);

            // Madajo cleaner control line + Carlo bare-hands / tool shop / upgrade benches / cart verbs.
            TextMeshProUGUI hint = Label("ControlsHint", gameplay, "WASD to walk    ·    Shift to sprint    ·    Click punches or chops    ·    E tool shop / upgrade benches / cart    ·    F cart load", 15f,
                TextAlignmentOptions.Center, new Color(0.93f, 0.95f, 0.90f, 0.45f));
            Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(1400f, 24f));

            Image panel = Box("UpgradeMenuPanel", gameplay, new Color(0.04f, 0.07f, 0.05f, 0.96f), rounded);
            panel.type = Image.Type.Sliced;
            panel.raycastTarget = true;
            Place(panel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(960f, 700f));
            Image panelAccent = Box("Accent", panel.transform, gold);
            Place(panelAccent.rectTransform, TopLeft, TopLeft, new Vector2(28f, -22f), new Vector2(84f, 4f));
            TextMeshProUGUI panelTitle = Label("Title", panel.transform, "Upgrade Bench", 40f, TextAlignmentOptions.Left, cream);
            panelTitle.fontStyle = FontStyles.Bold;
            Place(panelTitle.rectTransform, TopLeft, TopLeft, new Vector2(28f, -32f), new Vector2(460f, 52f));
            TextMeshProUGUI balance = Label("BalanceText", panel.transform, "$0", 30f, TextAlignmentOptions.Right, gold);
            balance.fontStyle = FontStyles.Bold;
            Place(balance.rectTransform, TopRight, TopRight, new Vector2(-108f, -36f), new Vector2(280f, 40f));
            Button close = MakeButton("CloseButton", panel.transform, "X", 28f, out TextMeshProUGUI closeLabel);
            Image closeImage = close.GetComponent<Image>();
            closeImage.sprite = rounded;
            closeImage.type = Image.Type.Sliced;
            closeImage.color = new Color(0.16f, 0.20f, 0.16f, 1f);
            closeLabel.color = cream;
            Place((RectTransform)close.transform, TopRight, TopRight, new Vector2(-22f, -22f), new Vector2(64f, 52f));

            RectTransform rows = MakeRect("RowsContainer", panel.transform);
            Stretch(rows, 28f, 28f, 28f, 112f);
            VerticalLayoutGroup layout = rows.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Image shopPanel = Box("CampShopPanel", gameplay, new Color(0.04f, 0.07f, 0.05f, 0.96f), rounded);
            shopPanel.type = Image.Type.Sliced;
            shopPanel.raycastTarget = true;
            Place(shopPanel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(960f, 700f));
            Image shopAccent = Box("Accent", shopPanel.transform, gold);
            Place(shopAccent.rectTransform, TopLeft, TopLeft, new Vector2(28f, -22f), new Vector2(84f, 4f));
            TextMeshProUGUI shopTitle = Label("Title", shopPanel.transform, "Tool Shop", 40f, TextAlignmentOptions.Left, cream);
            shopTitle.fontStyle = FontStyles.Bold;
            Place(shopTitle.rectTransform, TopLeft, TopLeft, new Vector2(28f, -32f), new Vector2(460f, 52f));
            TextMeshProUGUI shopBalance = Label("BalanceText", shopPanel.transform, "$0", 30f, TextAlignmentOptions.Right, gold);
            shopBalance.fontStyle = FontStyles.Bold;
            Place(shopBalance.rectTransform, TopRight, TopRight, new Vector2(-108f, -36f), new Vector2(280f, 40f));
            Button shopClose = MakeButton("CloseButton", shopPanel.transform, "X", 28f, out TextMeshProUGUI shopCloseLabel);
            Image shopCloseImage = shopClose.GetComponent<Image>();
            shopCloseImage.sprite = rounded;
            shopCloseImage.type = Image.Type.Sliced;
            shopCloseImage.color = new Color(0.16f, 0.20f, 0.16f, 1f);
            shopCloseLabel.color = cream;
            Place((RectTransform)shopClose.transform, TopRight, TopRight, new Vector2(-22f, -22f), new Vector2(64f, 52f));

            RectTransform shopRows = MakeRect("RowsContainer", shopPanel.transform);
            Stretch(shopRows, 28f, 28f, 28f, 112f);
            VerticalLayoutGroup shopLayout = shopRows.gameObject.AddComponent<VerticalLayoutGroup>();
            shopLayout.spacing = 12f;
            shopLayout.childControlWidth = true;
            shopLayout.childControlHeight = true;
            shopLayout.childForceExpandWidth = true;
            shopLayout.childForceExpandHeight = false;

            GameplayHudController hud = canvasObject.AddComponent<GameplayHudController>();
            Apply(hud, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "toolController", tools);
                Set(so, "playerController", controller);
                Set(so, "interactionController", interaction);
                Set(so, "carryController", carry);
                Set(so, "moneyText", money);
                Set(so, "activeToolNameText", toolName);
                Set(so, "crosshairImage", crosshairX);
                Set(so, "promptContainer", promptCard.gameObject);
                Set(so, "interactPromptText", interactPrompt);
                Set(so, "toolActionPromptText", toolPrompt);
                Set(so, "debarkProgressContainer", debarkBar.gameObject);
                Set(so, "debarkProgressFill", debarkFill);
                Set(so, "debarkProgressText", debarkText);
                Set(so, "staminaFillImage", staminaFill);
                Set(so, "saleToastText", toast);
                Set(so, "saleToastGroup", toastGroup);
                Set(so, "gameManager", gameManager);
                Set(so, "forestZones", forest);
                Set(so, "levelText", level);
                Set(so, "xpFillImage", xpFill);
                Set(so, "felledText", felled);
                Set(so, "logsText", logs);
                Set(so, "holdingText", holding);
                Set(so, "noticeText", notice);
                Set(so, "noticeGroup", noticeGroup);
                Set(so, "forestProgressFill", progressFill);
                Set(so, "forestProgressText", progressText);
                Set(so, "juiceParent", cashCard.rectTransform);
                Set(so, "moneyBaseColor", gold);
                Set(so, "levelBaseColor", cream);
                Set(so, "xpFillBaseColor", new Color(0.42f, 0.78f, 0.40f, 1f));
            });

            RainforestIntro intro = canvasObject.AddComponent<RainforestIntro>();
            Apply(intro, so =>
            {
                Set(so, "playerController", controller);
                Set(so, "cameraRestParent", cameraRest);
                Set(so, "viewCamera", viewCamera);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "menuRoot", menu.gameObject);
                Set(so, "playButtonRect", (RectTransform)play.transform);
                Set(so, "playButton", play);
                Set(so, "quitButton", quit);
                Set(so, "gameplayGroup", gameplayGroup);
                Set(so, "flyDuration", 2.6f);
            });

            UpgradeMenuUI menuUi = canvasObject.AddComponent<UpgradeMenuUI>();
            Apply(menuUi, so =>
            {
                Set(so, "upgradeManager", upgrades);
                Set(so, "economyManager", economy);
                Set(so, "playerController", controller);
                Set(so, "menuRoot", panel.gameObject);
                Set(so, "rowsContainer", rows);
                Set(so, "rowPrefab", rowPrefab);
                Set(so, "balanceText", balance);
                Set(so, "titleText", panelTitle);
                Set(so, "closeButton", close);
                Set(so, "rainforestIntro", intro);
                Set(so, "allowHotkeyToggle", false);
            });

            CampShopUI shopUi = canvasObject.AddComponent<CampShopUI>();
            Apply(shopUi, so =>
            {
                Set(so, "campShop", campShop);
                Set(so, "economyManager", economy);
                Set(so, "playerController", controller);
                Set(so, "menuRoot", shopPanel.gameObject);
                Set(so, "rowsContainer", shopRows);
                Set(so, "rowPrefab", shopRowPrefab);
                Set(so, "balanceText", shopBalance);
                Set(so, "titleText", shopTitle);
                Set(so, "closeButton", shopClose);
                Set(so, "rainforestIntro", intro);
            });

            if (campShop != null)
            {
                Apply(campShop, so => Set(so, "shopUiBehaviour", shopUi));
            }

            if (garage != null)
            {
                Apply(garage, so => Set(so, "shopUiBehaviour", shopUi));
            }

            if (upgradeStations != null)
            {
                for (int i = 0; i < upgradeStations.Length; i++)
                {
                    UpgradeStation station = upgradeStations[i];
                    if (station != null)
                    {
                        Apply(station, so => Set(so, "upgradeUiBehaviour", menuUi));
                    }
                }
            }

            panel.gameObject.SetActive(false);
            shopPanel.gameObject.SetActive(false);
        }

        private static void AddSceneToBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.Exists(s => s.path == ScenePath))
            {
                return;
            }

            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        internal static Shader LitShader()
        {
            if (_shader == null)
            {
                GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _shader = probe.GetComponent<Renderer>().sharedMaterial.shader;
                Object.DestroyImmediate(probe);
            }

            return _shader;
        }

        internal static Material GetMaterial(string name, Color color)
        {
            string path = $"{Root}/Materials/{name}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
            {
                return material;
            }

            material = new Material(LitShader()) { color = color };
            AssetDatabase.CreateAsset(material, path);
            _created++;
            return material;
        }

        private static T GetAsset<T>(string relativePath, System.Action<SerializedObject> init) where T : ScriptableObject
        {
            string path = $"{Root}/{relativePath}.asset";
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            _created++;
            if (init != null)
            {
                Apply(asset, init);
            }

            return asset;
        }

        internal static GameObject GetPrefab(string relativePath, System.Func<GameObject> build)
        {
            string path = $"{Root}/Prefabs/{relativePath}.prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                return existing;
            }

            return SavePrefab(relativePath, build);
        }

        internal static GameObject SavePrefab(string relativePath, System.Func<GameObject> build)
        {
            string path = $"{Root}/Prefabs/{relativePath}.prefab";
            bool existed = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
            GameObject instance = build();
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(instance, path);
            Object.DestroyImmediate(instance);
            if (!existed)
            {
                _created++;
            }

            return saved;
        }

        private static void Apply(Object target, System.Action<SerializedObject> edit)
        {
            SerializedObject so = new SerializedObject(target);
            edit(so);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetRefIfNull(Object target, string field, Object value)
        {
            Apply(target, so =>
            {
                SerializedProperty property = so.FindProperty(field);
                if (property != null && property.objectReferenceValue == null)
                {
                    property.objectReferenceValue = value;
                }
            });
        }

        private static void Set(SerializedObject so, string field, object value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Debug.LogWarning($"[Deforest] Serialized field '{field}' not found on {so.targetObject.GetType().Name}.");
                return;
            }

            switch (property.propertyType)
            {
                case SerializedPropertyType.Float:
                    property.doubleValue = System.Convert.ToDouble(value);
                    break;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.LayerMask:
                    property.intValue = System.Convert.ToInt32(value);
                    break;
                case SerializedPropertyType.Enum:
                    property.enumValueIndex = System.Convert.ToInt32(value);
                    break;
                case SerializedPropertyType.Boolean:
                    property.boolValue = (bool)value;
                    break;
                case SerializedPropertyType.String:
                    property.stringValue = (string)value;
                    break;
                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = (Object)value;
                    break;
                default:
                    Debug.LogWarning($"[Deforest] Unsupported property type {property.propertyType} for '{field}'.");
                    break;
            }
        }

        private static void SetArray(SerializedObject so, string field, params Object[] items)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Debug.LogWarning($"[Deforest] Serialized field '{field}' not found on {so.targetObject.GetType().Name}.");
                return;
            }

            property.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            }
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
            {
                SetLayer(child.gameObject, layer);
            }
        }

        private static Transform Child(string name, Transform parent, Vector3 localPosition)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            return go.transform;
        }

        private static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Material material, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            go.transform.localPosition = position;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            if (!keepCollider)
            {
                Object.DestroyImmediate(go.GetComponent<Collider>());
            }

            return go;
        }

        private static Sprite UiSprite()
        {
            return AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        }

        private static RectTransform MakeRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static TextMeshProUGUI Label(string name, Transform parent, string text, float size, TextAlignmentOptions alignment, Color? color = null)
        {
            TextMeshProUGUI label = MakeRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.alignment = alignment;
            label.color = color ?? Color.white;
            label.raycastTarget = false;
            return label;
        }

        private static Image Box(string name, Transform parent, Color color, Sprite sprite = null)
        {
            Image image = MakeRect(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform Bar(string name, Transform parent, Color back, Color fill, out Image fillImage)
        {
            Image background = Box(name, parent, back);
            fillImage = Box("Fill", background.transform, fill, UiSprite());
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            fillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImage.fillAmount = 1f;
            Stretch(fillImage.rectTransform, 2f, 2f, 2f, 2f);
            return background.rectTransform;
        }

        private static Button MakeButton(string name, Transform parent, string caption, float fontSize, out TextMeshProUGUI captionText)
        {
            Image image = Box(name, parent, new Color(0.2f, 0.5f, 0.25f, 1f), UiSprite());
            image.type = Image.Type.Sliced;
            image.raycastTarget = true;
            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            captionText = Label("Label", image.transform, caption, fontSize, TextAlignmentOptions.Center);
            Stretch(captionText.rectTransform, 4f, 4f, 4f, 4f);
            return button;
        }
    }
}
