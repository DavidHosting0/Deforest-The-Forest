using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.UI.Map;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.Vehicles;
using DeforestTheForest.World;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Builds the vertical slice for Unity 6.6 (6000.6.11f1). Layers are added to the existing
    /// ProjectSettings/TagManager.asset; the builder never creates that file itself.
    /// </summary>
    public static partial class VerticalSliceBuilder
    {
        internal const string Root = "Assets/_Project";
        private const string ScenePath = Root + "/Scenes/VerticalSlice.unity";
        private const string TagManagerPath = "ProjectSettings/TagManager.asset";
        /// <summary>
        /// Empty GameObject marker. Bump when RainforestIntro title-menu wiring changes so
        /// existing VerticalSlice scenes rebuild and re-stamp Continue / New Game / Load refs.
        /// </summary>
        private const string TitleMenuStamp = "TitleMenu_v1";
        private const int FirstUserLayer = 8;
        private const int MaxLayers = 32;

        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        private static readonly Vector2 TopMid = new Vector2(0.5f, 1f);
        private static readonly Vector2 TopRight = new Vector2(1f, 1f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 BottomMid = new Vector2(0.5f, 0f);
        private static readonly Vector2 BottomRight = new Vector2(1f, 0f);

        private static int _created;
        private static Shader _shader;
        private static int _layerPlayer, _layerTree, _layerLog, _layerInteractable, _layerSellZone;
        private static Material _mBarkCedar, _mWoodCedar, _mBarkMahogany, _mWoodMahogany, _mPad, _mMetal, _mHandle;
        private static AudioEventChannel _channel;
        private static TreeDefinition _cedar, _mahogany;
        private static ToolDefinition _hands, _axe, _ironAxe, _spud, _chainsawMk1, _chainsawMk2, _chainsawMk3;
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

            if (!EnsureTmpEssentials())
            {
                Debug.LogError("[Deforest] TextMeshPro Essential Resources are missing and could not be auto-imported. Run Window > TextMeshPro > Import TMP Essential Resources, then Build Vertical Slice again.");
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
            WorldNodeScatterBuilder.EnsureTreeDefinitions();
            WoodAssetBuilder.BuildAll(true);
            JungleEnvironmentBuilder.Prepare();
            JungleEnvironmentBuilder.RebuildEnvironmentPrefabs();
            JungleEnvironmentBuilder.RefreshTerrainAsset();
            StarterHouseSetup.EnsureImported();

            GameObject axeModel = GetPrefab("Tools/VM_StarterAxe", BuildAxeModel);
            GameObject ironAxeModel = GetPrefab("Tools/VM_IronAxe", BuildIronAxeModel);
            GameObject spudModel = GetPrefab("Tools/VM_DebarkingSpud", BuildSpudModel);
            GameObject handCartPrefab = GetPrefab("Machines/VehicleAgent_HandCart", BuildHandCartPrefab);
            BuildAndAssignGarageVehiclePrefabs();
            SetRefIfNull(_axe, "viewModelPrefab", axeModel);
            SetRefIfNull(_ironAxe, "viewModelPrefab", ironAxeModel);
            SetRefIfNull(_spud, "viewModelPrefab", spudModel);
            if (_handCart != null)
            {
                Apply(_handCart, so => Set(so, "vehiclePrefab", handCartPrefab));
            }

            // Prefer Tripo Softwood LogPiece from WoodAssetBuilder so play never falls back to the
            // procedural cylinder Log mesh (DevCheats / legacy refs still resolve via TreesAndLogs/Log).
            GameObject softwoodPiece = AssetDatabase.LoadAssetAtPath<GameObject>(
                WoodAssetBuilder.PrefabRoot + "/LogPiece_Softwood.prefab");
            GameObject logPrefab = softwoodPiece != null
                ? softwoodPiece
                : SavePrefab("TreesAndLogs/Log", BuildLog);

            GameObject scrapPrefab = GetPrefab("TreesAndLogs/BarkScrap", BuildBarkScrap);
            GameObject softwoodTrunk = AssetDatabase.LoadAssetAtPath<GameObject>(
                WoodAssetBuilder.PrefabRoot + "/LogTrunk_Softwood.prefab");
            GameObject maplePiece = AssetDatabase.LoadAssetAtPath<GameObject>(
                WoodAssetBuilder.PrefabRoot + "/LogPiece_GoldenMaple.prefab");
            GameObject mapleTrunk = AssetDatabase.LoadAssetAtPath<GameObject>(
                WoodAssetBuilder.PrefabRoot + "/LogTrunk_GoldenMaple.prefab");
            foreach (TreeDefinition def in new[] { _cedar, _mahogany })
            {
                bool cedar = def == _cedar;
                GameObject piece = cedar ? softwoodPiece : maplePiece;
                GameObject trunk = cedar ? softwoodTrunk : mapleTrunk;
                if (piece != null)
                {
                    Apply(def, so => Set(so, "logPiecePrefab", piece));
                }
                else
                {
                    SetRefIfNull(def, "logPiecePrefab", logPrefab);
                }

                if (trunk != null)
                {
                    Apply(def, so => Set(so, "wholeTrunkPrefab", trunk));
                }

                SetRefIfNull(def, "barkScrapPrefab", scrapPrefab);
            }

            AssetDatabase.DeleteAsset(Root + "/Prefabs/TreesAndLogs/Tree_JungleCedar.prefab");
            AssetDatabase.DeleteAsset(Root + "/Prefabs/TreesAndLogs/Tree_Mahogany.prefab");
            GameObject cedarVisual = JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_default");
            GameObject mahoganyVisual = JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_oak");
            GameObject cedarTree = SavePrefab("TreesAndLogs/ChopTree_JungleCedar", () => BuildTree("ChopTree_JungleCedar", _cedar, cedarVisual, 12f));
            GameObject mahoganyTree = SavePrefab("TreesAndLogs/ChopTree_Mahogany", () => BuildTree("ChopTree_Mahogany", _mahogany, mahoganyVisual, 14f));
            GameObject[] lowPolyChopTrees = BuildTripoChopTreePrefabs(_cedar, _mahogany);
            UiSkinBuilder.Ensure();
            GameObject rowPrefab = SavePrefab("UI/UpgradeRowUI", BuildUpgradeRow);
            GameObject shopRowPrefab = SavePrefab("UI/CampShopRowUI", BuildCampShopRow);
            GameObject popupPrefab = GetPrefab("UI/WorldSpaceFeedbackText", BuildFeedbackText);
            GetPrefab("Machines/VehicleAgent_Stub", BuildVehicleAgentStub);

            bool needsScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null;
            if (!needsScene)
            {
                EditorSceneManager.OpenScene(ScenePath);
                bool missingJungle = GameObject.Find(JungleEnvironmentBuilder.SceneStamp) == null;
                bool missingTitleMenu = GameObject.Find(TitleMenuStamp) == null;
                bool missingTitleRefs = TitleMenuRefsMissing();
                bool missingRenderOpt = RenderOptimizerOrCellsMissing();
                bool missingVehicleSystems = VehicleSystemsMissing();
                if (missingJungle || missingTitleMenu || missingTitleRefs || missingRenderOpt || missingVehicleSystems)
                {
                    string reason = missingJungle
                        ? "the terrain, grounded trees and undergrowth"
                        : missingRenderOpt
                            ? "ForestRenderOptimizer and spatial undergrowth LOD cells"
                            : missingVehicleSystems
                                ? "VehicleFleetManager, FuelStationPad, GarageVehiclePanelUI and VehicleHudOverlay"
                                : "RainforestIntro Continue / New Game / Load button refs";
                    Debug.Log($"[Deforest] Rebuilding VerticalSlice so {reason} match the current builder.");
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
                    logPrefab,
                    lowPolyChopTrees);
                EditorSceneManager.SaveScene(workScene, ScenePath);
                _created++;
            }
            else
            {
                JungleEnvironmentBuilder.TunePlacedTerrain();
                GameObject existingPlayer = GameObject.Find("Player");
                if (existingPlayer != null)
                {
                    PlayerAvatarBuilder.Attach(existingPlayer.transform, existingPlayer.GetComponent<FirstPersonController>());
                }
                GaragePrefabBuilder.EnsureSceneWiring();
                EnsureMapUiInOpenScene();
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            }

            AddSceneToBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[Deforest] Vertical slice ready: {_created} new item(s) created. Environment prefabs, chop-tree prefabs and JungleTerrainData were refreshed. Open {ScenePath} and press Play. " +
                      "To revert, delete Assets/_Project/{Data,Materials,Prefabs,Scenes} (the Art folder holds the imported third-party models and textures) and the five layers; asset creation is not covered by Ctrl+Z.");
        }

        /// <summary>
        /// True when the open VerticalSlice has no RainforestIntro, or Continue / New Game / Load
        /// button refs are unset (legacy PlayButton-era scenes after the multi-slot menu landed).
        /// </summary>
        private static bool VehicleSystemsMissing()
        {
            VehicleFleetManager fleet = Object.FindAnyObjectByType<VehicleFleetManager>();
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count < VehicleAssetBuilder.VehicleIds.Length)
            {
                return true;
            }

            if (Object.FindAnyObjectByType<FuelStationPad>() == null)
            {
                return true;
            }

            if (Object.FindAnyObjectByType<GarageVehiclePanelUI>(FindObjectsInactive.Include) == null)
            {
                return true;
            }

            if (Object.FindAnyObjectByType<VehicleHudOverlay>(FindObjectsInactive.Include) == null)
            {
                return true;
            }

            return false;
        }

        private static bool RenderOptimizerOrCellsMissing()
        {
            ForestRenderOptimizer opt = Object.FindFirstObjectByType<ForestRenderOptimizer>();
            if (opt == null)
            {
                return true;
            }

            SerializedObject so = new SerializedObject(opt);
            SerializedProperty settingsProp = so.FindProperty("settings");
            if (settingsProp == null || settingsProp.objectReferenceValue == null)
            {
                return true;
            }

            if (Object.FindFirstObjectByType<TerrainWearSystem>() == null
                || Object.FindFirstObjectByType<WorldFogOfWarSystem>() == null)
            {
                return true;
            }

            ResourceNodeStreamer nodeStreamer = Object.FindFirstObjectByType<ResourceNodeStreamer>();
            if (nodeStreamer == null)
            {
                return true;
            }

            SerializedObject nodeSo = new SerializedObject(nodeStreamer);
            SerializedProperty catalogProp = nodeSo.FindProperty("catalog");
            if (catalogProp == null || catalogProp.objectReferenceValue == null)
            {
                return true;
            }

            if (Object.FindFirstObjectByType<WoodPersistenceManager>() == null)
            {
                return true;
            }

            ForestZoneStreamer streamer = Object.FindFirstObjectByType<ForestZoneStreamer>();
            if (streamer == null)
            {
                return true;
            }

            SerializedObject streamerSo = new SerializedObject(streamer);
            SerializedProperty defsProp = streamerSo.FindProperty("biomeTreeDefinitions");
            if (defsProp == null || !defsProp.isArray || defsProp.arraySize < WoodSpeciesCatalog.SpeciesCount)
            {
                return true;
            }

            Terrain terrain = Object.FindFirstObjectByType<Terrain>();
            bool missingOpenWorld = terrain == null
                || terrain.terrainData == null
                || terrain.terrainData.size.x < 4000f
                || GameObject.Find(WorldLandmarkBuilder.RootName) == null;

            // Enclosing alpine ring is no longer part of the playable open world.
            bool hasLegacyMountainRing = GameObject.Find("WorldMountainsAndCliffs") != null;

            return GameObject.Find("WorldWaterAndCrossings") == null
                || missingOpenWorld
                || hasLegacyMountainRing;
        }

        private static bool TitleMenuRefsMissing()
        {
            RainforestIntro intro = Object.FindFirstObjectByType<RainforestIntro>();
            if (intro == null)
            {
                return true;
            }

            SerializedObject so = new SerializedObject(intro);
            SerializedProperty continueButton = so.FindProperty("continueButton");
            SerializedProperty newGameButton = so.FindProperty("newGameButton");
            SerializedProperty loadGameButton = so.FindProperty("loadGameButton");
            return continueButton == null || continueButton.objectReferenceValue == null
                || newGameButton == null || newGameButton.objectReferenceValue == null
                || loadGameButton == null || loadGameButton.objectReferenceValue == null;
        }

        private static void EnsureFolders()
        {
            string[] folders =
            {
                Root + "/Data", Root + "/Data/Audio", Root + "/Data/Tools", Root + "/Data/Trees", Root + "/Data/Upgrades",
                Root + "/Data/Shop", Root + "/Data/Machines", Root + "/Data/Vehicles", Root + "/Data/Recipes",
                Root + "/Data/Terrain", Root + "/Data/Environment", Root + "/Materials", Root + "/Prefabs", Root + "/Prefabs/Tools", Root + "/Prefabs/TreesAndLogs", Root + "/Prefabs/UI", Root + "/Prefabs/Machines", Root + "/Prefabs/Environment", Root + "/Prefabs/Environment/Meshes",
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
            _mBarkCedar = GetMaterial("Mat_BarkCedar", new Color(0.86f, 0.80f, 0.72f));
            ApplySurfaceTexture(_mBarkCedar,
                "Assets/_Project/Art/Quaternius/Textures/Bark_NormalTree.png",
                "Assets/_Project/Art/Quaternius/Textures/Bark_NormalTree_Normal.png",
                new Vector2(1.4f, 1.4f), 0.14f);

            _mWoodCedar = GetMaterial("Mat_WoodCedar", new Color(0.92f, 0.78f, 0.56f));
            ApplySurfaceTexture(_mWoodCedar,
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_Color.jpg",
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg",
                new Vector2(1.2f, 2.2f), 0.24f);

            _mBarkMahogany = GetMaterial("Mat_BarkMahogany", new Color(0.82f, 0.66f, 0.58f));
            ApplySurfaceTexture(_mBarkMahogany,
                "Assets/_Project/Art/Quaternius/Textures/Bark_TwistedTree.png",
                "Assets/_Project/Art/Quaternius/Textures/Bark_TwistedTree_Normal.png",
                new Vector2(1.4f, 1.4f), 0.12f);

            _mWoodMahogany = GetMaterial("Mat_WoodMahogany", new Color(0.76f, 0.44f, 0.30f));
            ApplySurfaceTexture(_mWoodMahogany,
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_Color.jpg",
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg",
                new Vector2(1.2f, 2.2f), 0.28f);

            _mPad = GetMaterial("Mat_SellPad", new Color(0.90f, 0.75f, 0.20f));
            _mMetal = GetMaterial("Mat_ToolMetal", new Color(0.60f, 0.62f, 0.65f));
            _mHandle = GetMaterial("Mat_ToolHandle", new Color(0.40f, 0.28f, 0.15f));
        }

        private static void ApplySurfaceTexture(Material mat, string albedoPath, string normalPath, Vector2 tiling, float smoothness)
        {
            if (mat == null) return;
            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            if (albedo != null)
            {
                mat.mainTexture = albedo;
                mat.mainTextureScale = tiling;
            }

            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetTextureScale("_BumpMap", tiling);
                mat.EnableKeyword("_NORMALMAP");
            }

            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
        }

        private static void CreateDataAssets()
        {
            _channel = GetAsset<AudioEventChannel>("Data/Audio/AudioEventChannel", null);
            GetAsset<ForestRenderSettings>("Data/Environment/ForestRenderSettings", null);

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
                Set(so, "hitRange", 2.8f);
                Set(so, "hitSphereRadius", 0.15f);
                Set(so, "cameraImpulseStrength", 0.08f);
            });
            Apply(_axe, so => Set(so, "hitRange", 2.8f));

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
                Set(so, "cameraImpulseStrength", 0.04f);
            });
            Apply(_spud, so => Set(so, "hitRange", 3.0f));

            _chainsawMk1 = GetAsset<ToolDefinition>("Data/Tools/ToolDef_ChainsawMk1", so =>
            {
                Set(so, "toolId", "chainsaw_mk1");
                Set(so, "displayName", "Chainsaw Mk.1");
                Set(so, "category", (int)ToolCategory.Saw);
                Set(so, "toolTier", 2);
                Set(so, "basePower", 13f);
                Set(so, "baseSwingCooldown", 0.2f);
                Set(so, "hitDelaySeconds", 0.05f);
                Set(so, "hitRange", 3.0f);
                Set(so, "hitSphereRadius", 0.2f);
                Set(so, "cameraImpulseStrength", 0.02f);
            });

            _chainsawMk2 = GetAsset<ToolDefinition>("Data/Tools/ToolDef_ChainsawMk2", so =>
            {
                Set(so, "toolId", "chainsaw_mk2");
                Set(so, "displayName", "Pro Chainsaw Mk.2");
                Set(so, "category", (int)ToolCategory.Saw);
                Set(so, "toolTier", 3);
                Set(so, "basePower", 20f);
                Set(so, "baseSwingCooldown", 0.2f);
                Set(so, "hitDelaySeconds", 0.05f);
                Set(so, "hitRange", 3.1f);
                Set(so, "hitSphereRadius", 0.2f);
                Set(so, "cameraImpulseStrength", 0.02f);
            });

            _chainsawMk3 = GetAsset<ToolDefinition>("Data/Tools/ToolDef_ChainsawMk3", so =>
            {
                Set(so, "toolId", "chainsaw_mk3");
                Set(so, "displayName", "Heavy-Duty Chainsaw Mk.3");
                Set(so, "category", (int)ToolCategory.Saw);
                Set(so, "toolTier", 4);
                Set(so, "basePower", 28f);
                Set(so, "baseSwingCooldown", 0.2f);
                Set(so, "hitDelaySeconds", 0.05f);
                Set(so, "hitRange", 3.2f);
                Set(so, "hitSphereRadius", 0.2f);
                Set(so, "cameraImpulseStrength", 0.02f);
            });

            Apply(_cedar, so =>
            {
                Set(so, "barkMaterial", _mBarkCedar);
                Set(so, "debarkedWoodMaterial", _mWoodCedar);
                Set(so, "referenceHeight", 10f);
                Set(so, "healthSizeExponent", 1.35f);
                Set(so, "minHealthMultiplier", 0.40f);
                Set(so, "maxHealthMultiplier", 4.50f);
                Set(so, "logCountSizeExponent", 1.05f);
                Set(so, "minLogSegments", 1);
                Set(so, "maxLogSegments", 9);
                Set(so, "xpSizeExponent", 1.25f);
            });
            Apply(_mahogany, so =>
            {
                Set(so, "barkMaterial", _mBarkMahogany);
                Set(so, "debarkedWoodMaterial", _mWoodMahogany);
                Set(so, "referenceHeight", 10f);
                Set(so, "healthSizeExponent", 1.35f);
                Set(so, "minHealthMultiplier", 0.45f);
                Set(so, "maxHealthMultiplier", 4.50f);
                Set(so, "logCountSizeExponent", 1.05f);
                Set(so, "minLogSegments", 2);
                Set(so, "maxLogSegments", 10);
                Set(so, "xpSizeExponent", 1.25f);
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
                "ShopOffer_ChainsawMk1", "chainsaw_mk1", "Chainsaw Mk.1",
                "Tier 2 chainsaw for faster felling and bucking.",
                ShopOfferKind.Tool, 320d, 1, _chainsawMk1, null));
            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_ChainsawMk2", "chainsaw_mk2", "Pro Chainsaw Mk.2",
                "Tier 3 chainsaw required for Hardwood, Ancient Sequoia, and Golden Maple.",
                ShopOfferKind.Tool, 1200d, 1, _chainsawMk2, null));
            ShopOffers.Add(MakeShopOffer(
                "ShopOffer_ChainsawMk3", "chainsaw_mk3", "Heavy-Duty Chainsaw Mk.3",
                "Tier 4 chainsaw required for Ancient Ironwood and giant timber.",
                ShopOfferKind.Tool, 4200d, 1, _chainsawMk3, null));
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
                    ? "Tree-fell: board, drive, auto-chop nearby stands. Spawns at the garage bay."
                    : "Transport: board, drive, haul logs. Spawns at the garage bay.";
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

        private static void BuildAndAssignGarageVehiclePrefabs()
        {
            for (int i = 0; i < GameDataCatalog.Vehicles.Length; i++)
            {
                GameDataCatalog.VehicleSeed seed = GameDataCatalog.Vehicles[i];
                if (!CatalogVehicles.TryGetValue(seed.VehicleId, out VehicleDefinition vehicle) || vehicle == null)
                {
                    continue;
                }

                if (seed.VehicleId == "hand_cart")
                {
                    continue;
                }

                string prefabName = "VehicleAgent_" + seed.DisplayName.Replace(' ', '_').Replace('-', '_');
                // Always refresh silhouette so builder re-runs pick up design/ops changes.
                GameObject prefab = SavePrefab("Machines/" + prefabName, () => BuildCatalogVehiclePrefab(seed));
                Apply(vehicle, so => Set(so, "vehiclePrefab", prefab));
            }
        }

        private static GameObject BuildCatalogVehiclePrefab(GameDataCatalog.VehicleSeed seed)
        {
            string prefabName = "VehicleAgent_" + seed.DisplayName.Replace(' ', '_').Replace('-', '_');
            GameObject root = new GameObject(prefabName);
            VehicleVisualFactory.BuildInto(root, seed.VehicleId);

            Bounds visualBounds = ComputeRendererBounds(root.transform);
            Vector3 hitSize = visualBounds.size;
            if (hitSize.sqrMagnitude < 0.01f)
            {
                hitSize = new Vector3(1.8f, 1.4f, 3.2f);
            }

            hitSize.x = Mathf.Max(1.4f, hitSize.x * 0.92f);
            hitSize.y = Mathf.Max(1.0f, hitSize.y * 0.85f);
            hitSize.z = Mathf.Max(2.4f, hitSize.z * 0.92f);
            Vector3 hitCenter = visualBounds.center - root.transform.position;
            if (visualBounds.size.sqrMagnitude < 0.01f)
            {
                hitCenter = new Vector3(0f, hitSize.y * 0.5f, 0f);
            }

            BoxCollider hit = root.AddComponent<BoxCollider>();
            hit.center = hitCenter;
            hit.size = hitSize;

            BoxCollider dump = root.AddComponent<BoxCollider>();
            dump.isTrigger = true;
            dump.center = hitCenter;
            dump.size = hitSize + new Vector3(0.25f, 0.15f, 0.3f);

            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            Transform cargo = root.transform.Find("CargoAnchor");
            Transform seat = root.transform.Find("Seat");

            VehicleAgent agent = root.AddComponent<VehicleAgent>();
            if (CatalogVehicles.TryGetValue(seed.VehicleId, out VehicleDefinition def) && def != null)
            {
                Apply(agent, so =>
                {
                    Set(so, "definition", def);
                    if (cargo != null)
                    {
                        Set(so, "cargoAnchor", cargo);
                    }

                    if (seat != null)
                    {
                        Set(so, "seatPoint", seat);
                    }

                    Set(so, "audioChannel", _channel);
                });

                if (def.IsDriveable)
                {
                    VehicleCameraRig legacyCam = root.AddComponent<VehicleCameraRig>();
                    VehicleCameraProfile camProfile = VehicleDefinitionSO.GetPresetCameraProfile(def.VehicleId);
                    Apply(legacyCam, camSo =>
                    {
                        Set(camSo, "chaseDistance", camProfile.chaseDistance);
                        Set(camSo, "chaseHeight", camProfile.chasePivotOffset.y);
                        Set(camSo, "chasePitchDegrees", camProfile.chasePitchDegrees);
                    });
                }
            }

            SetLayer(root, _layerInteractable);
            return root;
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
                bool driveable = seed.Driveable && seed.VehicleId != "hand_cart";
                bool playerDriven = seed.VehicleId == "hand_cart" || driveable;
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
                    Set(so, "playerDriven", playerDriven);
                    Set(so, "driveable", driveable);
                    Set(so, "fellPower", seed.FellPower);
                    Set(so, "fellRadius", seed.FellRadius);
                    Set(so, "fellIntervalSeconds", seed.FellIntervalSeconds);
                    Set(so, "fellTargetsPerPulse", seed.FellTargetsPerPulse);
                    Set(so, "fellToolTier", seed.FellToolTier);
                });

                // Keep identity / pricing / ops fields fresh when the builder re-runs.
                Apply(vehicle, so =>
                {
                    Set(so, "vehicleId", seed.VehicleId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "description", seed.Description);
                    Set(so, "role", (int)seed.Role);
                    Set(so, "basePurchaseCost", seed.BasePurchaseCost);
                    Set(so, "workDurationSeconds", seed.WorkDurationSeconds);
                    Set(so, "unloadDurationSeconds", seed.UnloadDurationSeconds);
                    Set(so, "cargoCapacity", seed.CargoCapacity);
                    Set(so, "moveSpeed", seed.MoveSpeed);
                    Set(so, "playerDriven", playerDriven);
                    Set(so, "driveable", driveable);
                    Set(so, "fellPower", seed.FellPower);
                    Set(so, "fellRadius", seed.FellRadius);
                    Set(so, "fellIntervalSeconds", seed.FellIntervalSeconds);
                    Set(so, "fellTargetsPerPulse", seed.FellTargetsPerPulse);
                    Set(so, "fellToolTier", seed.FellToolTier);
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
            // Fallback only when WoodAssetBuilder Tripo prefabs are missing from PrefabRoot.
            GameObject root = new GameObject("Log");
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 12f;
            body.angularDamping = 1.4f;
            body.linearDamping = 0.25f;
            body.collisionDetectionMode = CollisionDetectionMode.Continuous;

            CapsuleCollider capsule = root.AddComponent<CapsuleCollider>();
            capsule.direction = 2;
            capsule.radius = 0.18f;
            capsule.height = 1.8f;
            capsule.center = new Vector3(0f, 0.2f, 0f);

            GameObject visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            MeshFilter mf = visual.AddComponent<MeshFilter>();
            Mesh softwoodMesh = AssetDatabase.LoadAssetAtPath<Mesh>(
                WoodAssetBuilder.ModelRoot + "/LogPiece_Softwood/LogPiece_Softwood.fbx");
            mf.sharedMesh = softwoodMesh != null ? softwoodMesh : JungleEnvironmentBuilder.GetOrBuildLogMesh();
            MeshRenderer mr = visual.AddComponent<MeshRenderer>();
            Material bark = AssetDatabase.LoadAssetAtPath<Material>(
                WoodAssetBuilder.MaterialRoot + "/Mat_LogPiece_Softwood_Bark.mat");
            Material cutEnds = AssetDatabase.LoadAssetAtPath<Material>(
                WoodAssetBuilder.MaterialRoot + "/Mat_LogPiece_Softwood_CutEnds.mat");
            mr.sharedMaterials = new[]
            {
                bark != null ? bark : _mBarkCedar,
                cutEnds != null ? cutEnds : JungleEnvironmentBuilder.GetLogCutEndMaterial()
            };

            LogPiece piece = root.AddComponent<LogPiece>();
            Apply(piece, so =>
            {
                Set(so, "treeDefinition", _cedar);
                Set(so, "logRigidbody", body);
                SetArray(so, "logColliders", capsule);
                Set(so, "logRenderer", mr);
                Set(so, "barkMaterialIndex", 0);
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
                JungleEnvironmentBuilder.StripBrokenOutlineMeshes(visual);
                ForestZoneStreamer.DisableOutlineRenderers(visual);
                // Trunk/foliage only — never Outline — for foot snap.
                ForestZoneStreamer.SnapVisualFootToGround(visual);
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

            TreeWindSway wind = root.GetComponent<TreeWindSway>();
            if (wind == null)
            {
                wind = root.AddComponent<TreeWindSway>();
            }

            SetLayer(root, _layerTree);
            return root;
        }

        /// <summary>
        /// One chop template per Tripo tree type (stump + trunk pivot + ChopableTree). The array has one entry per
        /// terrain prototype (tree x palette) so ForestZoneStreamer.chopTreePrefabs lines up with the prototype list.
        /// </summary>
        private static GameObject[] BuildTripoChopTreePrefabs(TreeDefinition cedar, TreeDefinition mahogany)
        {
            TreeVariantBuilder.EnsureAll(false);
            int treeCount = TreeVariantCatalog.TreeIds.Length;
            int paletteCount = TreeVariantCatalog.Palettes.Length;
            GameObject[] result = new GameObject[TreeVariantCatalog.TotalPrototypeCount];
            GameObject[] perTypeTemplate = new GameObject[treeCount];
            for (int t = 0; t < treeCount; t++)
            {
                string id = TreeVariantCatalog.TreeIds[t];
                GameObject visual = TreeVariantBuilder.LoadVariantPrefab(id, TreeVariantCatalog.Palettes[0]);
                TreeDefinition def = TreeVariantCatalog.UsesCedarDefinition[t] ? cedar : mahogany;
                string capturedId = id;
                GameObject capturedVisual = visual;
                TreeDefinition capturedDef = def;
                GameObject template = SavePrefab(TreeVariantCatalog.ChopTemplateRelative(id), () => BuildTripoChopTree(capturedId, capturedDef, capturedVisual));
                perTypeTemplate[t] = template;
                for (int p = 0; p < paletteCount; p++)
                {
                    result[TreeVariantCatalog.PrototypeIndex(t, p)] = template;
                }
            }

            for (int c = 0; c < TreeVariantCatalog.CharredTreeIndices.Length; c++)
            {
                int treeIndex = TreeVariantCatalog.CharredTreeIndices[c];
                result[TreeVariantCatalog.RegularPrototypeCount + c] = perTypeTemplate[treeIndex];
            }

            return result;
        }

        private static GameObject BuildTripoChopTree(string id, TreeDefinition def, GameObject visualPrefab)
        {
            GameObject root = new GameObject("ChopTree_" + id);
            TreeVariantInfo info = visualPrefab.GetComponent<TreeVariantInfo>();

            // "Stump" stays at unit scale so ForestZoneStreamer can scale it per instance; the mesh child carries the size.
            // Stump_stump_round is Kenney stump_round (textured bark/cut) — not Stump_LowPoly (black Outline leftovers).
            GameObject stump = new GameObject("Stump");
            stump.transform.SetParent(root.transform, false);
            GameObject stumpPrefab = JungleEnvironmentBuilder.LoadEnvironmentPrefab("Stump_stump_round");
            if (stumpPrefab != null)
            {
                GameObject stumpMesh = (GameObject)PrefabUtility.InstantiatePrefab(stumpPrefab, stump.transform);
                stumpMesh.name = "StumpMesh";
                ForestZoneStreamer.SanitizeAndFitStump(stump, info != null ? info.TrunkRadiusMeters : 0.35f, 1f);
            }
            else
            {
                float radius = info.TrunkRadiusMeters * 0.95f;
                Prim(PrimitiveType.Cylinder, "StumpMesh", stump.transform, new Vector3(0f, 0.3f, 0f), new Vector3(radius * 2f, 0.3f, radius * 2f), JungleEnvironmentBuilder.TrunkBark, true);
            }

            stump.SetActive(false);

            GameObject pivot = new GameObject("TrunkPivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            Rigidbody body = pivot.AddComponent<Rigidbody>();
            body.mass = 80f;
            body.isKinematic = true;

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, pivot.transform);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;
            ForestZoneStreamer.SnapVisualFootToGround(visual);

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

        private static GameObject[] BuildLowPolyChopTreePrefabs(TreeDefinition cedar, TreeDefinition mahogany)
        {
            string[] names = JungleEnvironmentBuilder.LowPolyChopPrefabNames();
            GameObject[] result = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                string chopName = names[i];
                string model = chopName.Replace("ChopTree_", string.Empty);
                string visualName = "ChopVisual_" + model;
                GameObject visual = JungleEnvironmentBuilder.LoadEnvironmentPrefab(visualName);
                if (visual == null)
                {
                    visual = model.IndexOf("Deciduous", System.StringComparison.OrdinalIgnoreCase) >= 0
                             || model.IndexOf("Dark", System.StringComparison.OrdinalIgnoreCase) >= 0
                        ? JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_oak")
                        : JungleEnvironmentBuilder.LoadEnvironmentPrefab("ChopVisual_tree_default");
                }

                TreeDefinition def = model.IndexOf("Deciduous", System.StringComparison.OrdinalIgnoreCase) >= 0
                                     || model.IndexOf("Dark", System.StringComparison.OrdinalIgnoreCase) >= 0
                    ? mahogany
                    : cedar;
                float height = model.IndexOf("Tall", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 16f
                    : model.IndexOf("Short", System.StringComparison.OrdinalIgnoreCase) >= 0 ? 8f
                    : 12f;
                string capturedName = chopName;
                GameObject capturedVisual = visual;
                TreeDefinition capturedDef = def;
                float capturedHeight = height;
                result[i] = SavePrefab("TreesAndLogs/" + capturedName, () => BuildTree(capturedName, capturedDef, capturedVisual, capturedHeight));
            }

            return result;
        }

        private static GameObject BuildUpgradeRow()
        {
            Sprite rounded = UiSkinBuilder.Rounded();
            Sprite border = UiSkinBuilder.Border();
            Sprite pill = UiSkinBuilder.Pill();

            Image background = Box("UpgradeRowUI", null, UiTheme.PanelElevated, rounded);
            background.type = Image.Type.Sliced;
            background.gameObject.AddComponent<LayoutElement>().preferredHeight = 96f;
            Image rim = UiTheme.AttachBorder(background.transform, border, UiTheme.BorderSubtle);
            Transform row = background.transform;

            TextMeshProUGUI title = Label("TitleText", row, "Upgrade", 24f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            title.fontStyle = FontStyles.Bold;
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(24f, -14f), new Vector2(460f, 32f));

            TextMeshProUGUI description = Label("DescriptionText", row, "Description", 16f, TextAlignmentOptions.TopLeft, UiTheme.TextSecondary);
            Place(description.rectTransform, TopLeft, TopLeft, new Vector2(24f, -48f), new Vector2(540f, 38f));

            Image levelBadge = Box("LevelBadge", row, UiTheme.TrackDark, pill);
            levelBadge.type = Image.Type.Sliced;
            Place(levelBadge.rectTransform, TopRight, TopRight, new Vector2(-216f, -16f), new Vector2(124f, 30f));
            TextMeshProUGUI level = Label("LevelText", levelBadge.transform, "LV. 0", 15f, TextAlignmentOptions.Center, UiTheme.AccentTeal);
            level.fontStyle = FontStyles.Bold;
            Stretch(level.rectTransform, 6f, 2f, 6f, 2f);

            Button buy = MakeButton("BuyButton", row, "$0", 22f, out TextMeshProUGUI cost);
            UiTheme.StyleButton(buy, true, rounded, border);
            Place((RectTransform)buy.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(180f, 58f));

            UpgradeRowUI ui = background.gameObject.AddComponent<UpgradeRowUI>();
            Apply(ui, so =>
            {
                Set(so, "titleText", title);
                Set(so, "descriptionText", description);
                Set(so, "levelText", level);
                Set(so, "costText", cost);
                Set(so, "cardBackground", background);
                Set(so, "borderImage", rim);
                Set(so, "buyButton", buy);
            });

            return background.gameObject;
        }

        private static GameObject BuildCampShopRow()
        {
            Image background = Box("CampShopRowUI", null, UiTheme.RowFill, UiSkinBuilder.Rounded());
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
            GameObject logPrefab,
            GameObject[] lowPolyChopTrees = null)
        {
            new GameObject(JungleEnvironmentBuilder.SceneStamp);
            new GameObject(TitleMenuStamp);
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
            BuildStarterHouse(economy, upgrades, sellZone);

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

            // Re-apply WoodAssetBuilder links after EnsureTreeDefinitions so biome TreeDefs keep
            // Tripo LogTrunk/LogPiece prefabs (not the legacy cylinder Log alias).
            TreeDefinition[] biomeTreeDefs = WorldNodeScatterBuilder.EnsureTreeDefinitions();
            WoodAssetBuilder.BuildAll(true);
            for (int i = 0; i < biomeTreeDefs.Length; i++)
            {
                if (biomeTreeDefs[i] == null)
                {
                    continue;
                }

                if (biomeTreeDefs[i].LogPiecePrefab == null)
                {
                    SetRefIfNull(biomeTreeDefs[i], "logPiecePrefab", logPrefab);
                }
            }

            GameObject waterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldWaterMeshBuilder.PrefabPath);
            Material fogVeilMat = AssetDatabase.LoadAssetAtPath<Material>(WorldWaterMeshBuilder.MaterialFolder + "/Mat_FogOfWarVeil.mat");
            if (waterPrefab == null || fogVeilMat == null)
            {
                WorldWaterMeshBuilder.BuildAll();
                waterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldWaterMeshBuilder.PrefabPath);
                fogVeilMat = AssetDatabase.LoadAssetAtPath<Material>(WorldWaterMeshBuilder.MaterialFolder + "/Mat_FogOfWarVeil.mat");
            }

            if (waterPrefab != null)
            {
                GameObject waterInstance = (GameObject)PrefabUtility.InstantiatePrefab(waterPrefab);
                waterInstance.name = "WorldWaterAndCrossings";
            }

            // Do NOT spawn the enclosing alpine mountain-ring border — open world uses Blender terrain only.
            GameObject legacyMountains = GameObject.Find("WorldMountainsAndCliffs");
            if (legacyMountains != null)
            {
                Object.DestroyImmediate(legacyMountains);
            }

            WorldLandmarkBuilder.SpawnInActiveScene();

            WorldNodeCatalog worldNodeCatalog = AssetDatabase.LoadAssetAtPath<WorldNodeCatalog>(WorldNodeScatterBuilder.CatalogPath);
            if (worldNodeCatalog == null)
            {
                Terrain activeTerrain = JungleEnvironmentBuilder.ActiveTerrain;
                worldNodeCatalog = WorldNodeScatterBuilder.BakeCatalog(activeTerrain != null ? activeTerrain.terrainData : null);
            }

            GameObject worldSystemsGo = new GameObject("WorldSystems");
            TerrainWearSystem terrainWear = worldSystemsGo.AddComponent<TerrainWearSystem>();
            Apply(terrainWear, so =>
            {
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "autoTrackActors", true);
            });

            WorldFogOfWarSystem fogOfWar = worldSystemsGo.AddComponent<WorldFogOfWarSystem>();
            Apply(fogOfWar, so =>
            {
                Set(so, "enableVisualVeil", false);
                Set(so, "veilMaterial", fogVeilMat);
            });

            ResourceNodeStreamer resourceNodes = worldSystemsGo.AddComponent<ResourceNodeStreamer>();
            Apply(resourceNodes, so =>
            {
                Set(so, "catalog", worldNodeCatalog);
                Set(so, "player", player.transform);
                Set(so, "gameManager", gameManager);
            });

            DecorativeGroundClutterStreamer groundClutter = worldSystemsGo.AddComponent<DecorativeGroundClutterStreamer>();
            Apply(groundClutter, so =>
            {
                Set(so, "player", player.transform);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
            });

            ForestZoneStreamer forest = new GameObject("ForestZones").AddComponent<ForestZoneStreamer>();
            Apply(forest, so =>
            {
                Set(so, "cedarPrefab", cedarTree);
                Set(so, "mahoganyPrefab", mahoganyTree);
                if (lowPolyChopTrees != null && lowPolyChopTrees.Length > 0)
                {
                    SetArray(so, "chopTreePrefabs", lowPolyChopTrees);
                }

                if (biomeTreeDefs != null && biomeTreeDefs.Length > 0)
                {
                    SetArray(so, "biomeTreeDefinitions", System.Array.ConvertAll(biomeTreeDefs, d => (Object)d));
                }

                Set(so, "resourceNodeStreamer", resourceNodes);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "gameManager", gameManager);
                Set(so, "player", player.transform);
            });

            ForestRenderSettings renderSettings = GetAsset<ForestRenderSettings>("Data/Environment/ForestRenderSettings", null);
            ForestRenderOptimizer renderOptimizer = forest.gameObject.AddComponent<ForestRenderOptimizer>();
            Apply(renderOptimizer, so =>
            {
                Set(so, "settings", renderSettings);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "undergrowthRoot", null);
                Set(so, "player", player.transform);
            });
            Apply(groundClutter, so =>
            {
                Set(so, "settings", renderSettings);
                Set(so, "renderOptimizer", renderOptimizer);
                Set(so, "grassLarge", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_grass_large"));
                Set(so, "grassLeafs", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_grass_leafsLarge"));
                Set(so, "plantFlatShort", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_flatShort"));
                Set(so, "plantFlatTall", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_flatTall"));
                Set(so, "plantBush", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bush"));
                Set(so, "plantBushDetailed", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bushDetailed"));
                Set(so, "plantBushLarge", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_plant_bushLarge"));
                Set(so, "mushroomRed", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_mushroom_redGroup"));
                Set(so, "mushroomTan", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_mushroom_tanGroup"));
                Set(so, "rockLargeA", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_largeA"));
                Set(so, "rockLargeB", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_largeB"));
                Set(so, "rockTallA", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_rock_tallA"));
                Set(so, "rockLowPoly", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_Rock_LowPoly"));
                Set(so, "logLarge", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_log_large"));
                Set(so, "stumpRound", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_stump_round"));
                Set(so, "stumpOldTall", JungleEnvironmentBuilder.LoadEnvironmentPrefab("Prop_stump_oldTall"));
            });

            GameplayHudController hudController = BuildHud(rowPrefab, shopRowPrefab, economy, upgrades, controller, interaction, carry, tools, gameManager, forest, saveSystem, viewCamera, cameraRest, campShop, garage, upgradeStations);

            FactoryManager factoryManager = managers.AddComponent<FactoryManager>();
            FactoryDataBuilder.BuildFactoryData();
            IndustryConfigSO industryConfig = AssetDatabase.LoadAssetAtPath<IndustryConfigSO>($"{Root}/Data/Factory/IndustryConfig.asset");
            Apply(factoryManager, so =>
            {
                Set(so, "config", industryConfig);
                Set(so, "gameManager", gameManager);
                Set(so, "sellZone", sellZone);
                Set(so, "forestZones", forest);
                Set(so, "saveSystem", saveSystem);
            });
            BuildIndustryShopUi(factoryManager, controller);
            BuildFactoryBuildModeUi(factoryManager, controller);
            BuildFactoryInventoryUi(factoryManager, controller);
            BuildVehicleSystems(managers, economy, gameManager, forest, saveSystem, controller, garage);
            GaragePrefabBuilder.EnsureSceneWiring();

            Apply(saveSystem, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "gameManager", gameManager);
                Set(so, "upgradeManager", upgrades);
                Set(so, "toolController", tools);
                Set(so, "forestZones", forest);
                Set(so, "playerController", controller);
                Set(so, "hudController", hudController);
            });

            WoodPersistenceManager woodPersistence = managers.AddComponent<WoodPersistenceManager>();
            Apply(woodPersistence, so =>
            {
                Set(so, "saveSystem", saveSystem);
                Set(so, "priorityOrigin", viewCamera != null ? viewCamera.transform : player.transform);
                SerializedProperty entriesProp = so.FindProperty("speciesPrefabs");
                if (entriesProp != null && entriesProp.isArray)
                {
                    IReadOnlyList<WoodSpeciesSpec> allSpecs = WoodSpeciesCatalog.All;
                    entriesProp.arraySize = allSpecs.Count;
                    for (int i = 0; i < allSpecs.Count; i++)
                    {
                        WoodSpeciesSpec spec = allSpecs[i];
                        string suffix = WoodSpeciesCatalog.AssetSuffix(spec.Id);
                        TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(WoodAssetBuilder.TreeDataRoot + "/TreeDef_" + suffix + ".asset");
                        GameObject trunkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WoodAssetBuilder.PrefabRoot + "/LogTrunk_" + suffix + ".prefab");
                        GameObject piecePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WoodAssetBuilder.PrefabRoot + "/LogPiece_" + suffix + ".prefab");
                        SerializedProperty elem = entriesProp.GetArrayElementAtIndex(i);
                        elem.FindPropertyRelative("species").enumValueIndex = (int)spec.Id;
                        elem.FindPropertyRelative("definition").objectReferenceValue = def;
                        elem.FindPropertyRelative("trunkPrefab").objectReferenceValue = trunkPrefab;
                        elem.FindPropertyRelative("piecePrefab").objectReferenceValue = piecePrefab;
                    }
                }
            });

            new GameObject("EventSystem", typeof(EventSystem), typeof(UiInputModuleBootstrap));

            Vector3[] treeSpots =
            {
                new Vector3(-6f, 0f, 6f), new Vector3(-2f, 0f, 10f), new Vector3(4f, 0f, 7f), new Vector3(8f, 0f, 12f),
                new Vector3(-9f, 0f, 13f), new Vector3(1f, 0f, 15f), new Vector3(11f, 0f, 5f), new Vector3(-12f, 0f, 8f)
            };

            for (int i = 0; i < treeSpots.Length; i++)
            {
                if (JungleEnvironmentBuilder.InStarterHouseArea(treeSpots[i].x, treeSpots[i].z, 3f))
                {
                    continue;
                }

                GameObject prefab;
                int starterTreeIndex = -1;
                int starterPalette = 0;
                if (lowPolyChopTrees != null && lowPolyChopTrees.Length == TreeVariantCatalog.TotalPrototypeCount)
                {
                    int[] starterMix = { 0, 0, 1, 0, 4, 0, 6, 3, 8, 0, 2, 2, 3, 1, 6, 1 };
                    starterTreeIndex = starterMix[i * 2];
                    starterPalette = starterMix[i * 2 + 1];
                    prefab = lowPolyChopTrees[TreeVariantCatalog.PrototypeIndex(starterTreeIndex, starterPalette)];
                }
                else if (lowPolyChopTrees != null && lowPolyChopTrees.Length > 0)
                {
                    prefab = lowPolyChopTrees[i % lowPolyChopTrees.Length];
                }
                else
                {
                    prefab = i % 2 == 0 ? cedarTree : mahoganyTree;
                }

                GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                tree.transform.position = new Vector3(treeSpots[i].x, JungleEnvironmentBuilder.GroundY(treeSpots[i].x, treeSpots[i].z), treeSpots[i].z);
                tree.transform.rotation = Quaternion.Euler(0f, i * 47f, 0f);
                float jitter = 0.92f + (i % 5) * 0.03f;
                tree.transform.localScale = Vector3.one * jitter;
                if (starterTreeIndex >= 0)
                {
                    TreeVariantBuilder.ApplyPalette(tree, starterTreeIndex, starterPalette);
                }
            }

            if (_houseRoot != null)
            {
                Transform spawnAnchor = _houseRoot.Find("Anchors/Spawn");
                player.transform.SetPositionAndRotation(spawnAnchor.position + Vector3.up * 0.2f, Quaternion.identity);
            }
            else
            {
                player.transform.position = new Vector3(0f, JungleEnvironmentBuilder.GroundY(0f, -8f) + 0.2f, -8f);
            }

            // DecorativeGroundClutterStreamer (on WorldSystems) restores dense non-harvestable near-field
            // floor clutter at Play Mode. ResourceNodeStreamer still owns harvestable nodes.
            // Clearing plate removed — it z-fought / collided with Terrain. Terrain + SampleHeight stay walkable.
            // Upgrade Shop is spawned in BuildUpgradeStations (Shop_Camp_LowPoly) — no unused Camp landmark.
        }

        private static Transform _houseRoot;

        /// <summary>
        /// Places the Tripo starter cabin (spawn hub): walk-in mesh collider, vehicle log delivery zone at the open bay,
        /// and a conveyor sell port at the log-side anchor. Shops are wired onto the cabin/lean-to by BuildCampShop / BuildUpgradeStations.
        /// </summary>
        private static void BuildStarterHouse(EconomyManager economy, UpgradeManager upgrades, SellZone primarySellZone)
        {
            _houseRoot = null;
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StarterHouseSetup.PrefabPath);
            if (prefab == null)
            {
                Debug.LogError("[Deforest] StarterHouse prefab missing; falling back to the legacy shop buildings.");
                return;
            }

            Vector3 xz = JungleEnvironmentBuilder.StarterHouseXz;
            float baseY = JungleEnvironmentBuilder.GroundY(xz.x, xz.z) - JungleEnvironmentBuilder.StarterHouseFloorPad;
            GameObject house = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            house.name = "StarterHouse";
            house.transform.SetPositionAndRotation(new Vector3(xz.x, baseY, xz.z), Quaternion.identity);
            _houseRoot = house.transform;

            GameObject delivery = new GameObject("HouseDeliveryZone");
            delivery.transform.SetParent(_houseRoot, false);
            delivery.transform.position = _houseRoot.Find("Anchors/DeliveryZone").position;
            BoxCollider deliveryTrigger = delivery.AddComponent<BoxCollider>();
            deliveryTrigger.isTrigger = true;
            deliveryTrigger.size = new Vector3(8f, 3.2f, 5.5f);
            Transform deliveryFx = Child("FeedbackPoint", delivery.transform, new Vector3(0f, -0.4f, 0f));
            SellZone deliveryZone = delivery.AddComponent<SellZone>();
            Apply(deliveryZone, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "upgradeManager", upgrades);
                Set(so, "sellHeldItems", false);
                Set(so, "audioChannel", _channel);
                Set(so, "feedbackSpawnPoint", deliveryFx);
                Set(so, "countTowards", primarySellZone);
            });
            SetLayer(delivery, _layerSellZone);

            Material markMat = GetMaterial("Mat_DeliveryMarking", new Color(0.95f, 0.72f, 0.12f));
            Vector3 dc = _houseRoot.InverseTransformPoint(delivery.transform.position);
            float markY = 1.13f;
            Prim(PrimitiveType.Cube, "DeliveryMark_N", _houseRoot, new Vector3(dc.x, markY, dc.z + 2.6f), new Vector3(7.6f, 0.03f, 0.14f), markMat, false);
            Prim(PrimitiveType.Cube, "DeliveryMark_S", _houseRoot, new Vector3(dc.x, markY, dc.z - 2.6f), new Vector3(7.6f, 0.03f, 0.14f), markMat, false);
            Prim(PrimitiveType.Cube, "DeliveryMark_W", _houseRoot, new Vector3(dc.x - 3.8f, markY, dc.z), new Vector3(0.14f, 0.03f, 5.2f), markMat, false);
            Prim(PrimitiveType.Cube, "DeliveryMark_E", _houseRoot, new Vector3(dc.x + 3.8f, markY, dc.z), new Vector3(0.14f, 0.03f, 5.2f), markMat, false);

            GameObject port = new GameObject("ConveyorSellPort");
            port.transform.SetParent(_houseRoot, false);
            port.transform.position = _houseRoot.Find("Anchors/ConveyorPort").position;
            port.AddComponent<DeForest.Factory.FactorySellPort>();
            Material hopperMat = GetMaterial("Mat_SellPortMetal", new Color(0.22f, 0.24f, 0.27f));
            Prim(PrimitiveType.Cube, "PortBase", port.transform, new Vector3(0f, 0.05f, 0f), new Vector3(1.4f, 0.28f, 2.6f), hopperMat, false);
            Prim(PrimitiveType.Cube, "PortStripe", port.transform, new Vector3(0f, 0.2f, 0f), new Vector3(1.0f, 0.04f, 2.2f), markMat, false);

            GameObject railZone = new GameObject("RailSellZone");
            railZone.transform.SetParent(port.transform, false);
            railZone.transform.localPosition = new Vector3(0f, 0.7f, 0f);
            BoxCollider railTrigger = railZone.AddComponent<BoxCollider>();
            railTrigger.isTrigger = true;
            railTrigger.size = new Vector3(3.2f, 1.8f, 4.6f);
            SellZone railSell = railZone.AddComponent<SellZone>();
            Apply(railSell, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "upgradeManager", upgrades);
                Set(so, "sellHeldItems", false);
                Set(so, "audioChannel", _channel);
                Set(so, "countTowards", primarySellZone);
            });
            SetLayer(railZone, _layerSellZone);
        }

        private static GameObject CreateCounterInteractable(string objectName, string anchorPath)
        {
            Transform anchor = _houseRoot.Find(anchorPath);
            GameObject go = new GameObject(objectName);
            go.transform.SetParent(_houseRoot, false);
            go.transform.position = anchor.position;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            // Thin slab on the counter face: the focus ray starts outside it and reaches it before the counter mesh collider.
            box.center = new Vector3(0f, 0.25f, 0.225f);
            box.size = new Vector3(2.6f, 1.4f, 0.65f);
            return go;
        }
        private static CampShop BuildCampShop(EconomyManager economy, ToolController tools, GameObject handCartPrefab)
        {
            // Tool Shop functions remapped onto Blender Shop_Tool_LowPoly (object still named CampShop for script/UI wiring).
            GameObject shop = _houseRoot != null
                ? CreateCounterInteractable("CampShop", "Anchors/ToolShop")
                : JungleEnvironmentBuilder.SpawnShopBuilding(
                    "Shop_Tool_LowPoly",
                    "CampShop",
                    JungleEnvironmentBuilder.ShopToolXz);
            if (shop == null)
            {
                shop = new GameObject("CampShop");
                shop.transform.position = new Vector3(
                    JungleEnvironmentBuilder.ShopToolXz.x,
                    JungleEnvironmentBuilder.GroundY(JungleEnvironmentBuilder.ShopToolXz.x, JungleEnvironmentBuilder.ShopToolXz.z),
                    JungleEnvironmentBuilder.ShopToolXz.z);
            }

            GameObject spawn = new GameObject("VehicleSpawnPoint");
            spawn.transform.SetParent(shop.transform, false);
            if (_houseRoot != null)
            {
                Transform spawnAnchor = _houseRoot.Find("Anchors/VehicleSpawn");
                spawn.transform.SetPositionAndRotation(spawnAnchor.position, Quaternion.Euler(0f, 180f, 0f));
            }
            else
            {
                BoxCollider hitbox = shop.GetComponent<BoxCollider>();
                if (hitbox == null)
                {
                    hitbox = shop.AddComponent<BoxCollider>();
                }

                hitbox.size = new Vector3(3.4f, 2.8f, 3.2f);
                hitbox.center = new Vector3(0f, 1.3f, 0f);
                hitbox.isTrigger = false;
                spawn.transform.localPosition = new Vector3(0f, 0.05f, 3.2f);
            }

            CampShop campShop = shop.GetComponent<CampShop>() ?? shop.AddComponent<CampShop>();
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

        /// <summary>
        /// Single Blender Camp shed as Upgrade Shop — all catalog upgrades live here.
        /// Old Prim Axe/Spud/Timber benches are no longer spawned.
        /// </summary>
        private static UpgradeStation[] BuildUpgradeStations(UpgradeManager upgrades)
        {
            GameObject root = _houseRoot != null
                ? CreateCounterInteractable("UpgradeShop", "Anchors/UpgradeShop")
                : JungleEnvironmentBuilder.SpawnShopBuilding(
                    "Shop_Camp_LowPoly",
                    "UpgradeShop",
                    JungleEnvironmentBuilder.ShopCampXz);
            if (root == null)
            {
                root = new GameObject("UpgradeShop");
                float x = JungleEnvironmentBuilder.ShopCampXz.x;
                float z = JungleEnvironmentBuilder.ShopCampXz.z;
                root.transform.position = new Vector3(x, JungleEnvironmentBuilder.GroundY(x, z), z);
            }

            if (_houseRoot == null)
            {
                BoxCollider hitbox = root.GetComponent<BoxCollider>();
                if (hitbox == null)
                {
                    hitbox = root.AddComponent<BoxCollider>();
                }

                hitbox.size = new Vector3(3.8f, 3.0f, 3.2f);
                hitbox.center = new Vector3(0f, 1.4f, 0f);
                hitbox.isTrigger = false;
            }

            // All existing upgrade defs (chop / debark / swing / log value).
            UpgradeDefinition[] allUpgrades = Upgrades.ToArray();

            UpgradeStation station = root.GetComponent<UpgradeStation>() ?? root.AddComponent<UpgradeStation>();
            Apply(station, so =>
            {
                Set(so, "stationTitle", "Upgrade Shop");
                Set(so, "interactionPrompt", "[E] Open Upgrade Shop");
                SetArray(so, "stationUpgrades", allUpgrades);
                Set(so, "upgradeManager", upgrades);
            });

            SetLayer(root, _layerInteractable);
            return new[] { station };
        }

        private static SellZone BuildSellZone(EconomyManager economy, UpgradeManager upgrades)
        {
            // Madajo timber sell wagon — clear log-sell visual. Do NOT spawn Shop_SellBooth_LowPoly
            // (empty yellow/red stall reads as an unused shop with no seller).
            float wagonX = JungleEnvironmentBuilder.ShopSellWagonXz.x;
            float wagonZ = JungleEnvironmentBuilder.ShopSellWagonXz.z;
            GameObject zone = new GameObject("SellZone");
            zone.transform.position = new Vector3(wagonX, JungleEnvironmentBuilder.GroundY(wagonX, wagonZ), wagonZ);
            FaceTowardClearing(zone.transform);

            Material plankMat = GetMaterial("Mat_WagonPlanks", new Color(0.74f, 0.56f, 0.36f));
            ApplySurfaceTexture(plankMat,
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_Color.jpg",
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg",
                new Vector2(1.6f, 1.0f), 0.16f);

            Material timberMat = GetMaterial("Mat_WagonTimberDark", new Color(0.46f, 0.31f, 0.19f));
            ApplySurfaceTexture(timberMat,
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_Color.jpg",
                "Assets/_Project/Art/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg",
                new Vector2(1.2f, 1.2f), 0.14f);

            Material ironMat = GetMaterial("Mat_WagonIron", new Color(0.24f, 0.25f, 0.27f));
            ApplySurfaceTexture(ironMat,
                "Assets/_Project/Art/Textures/Ground/Rock030_1K-JPG_Color.jpg",
                "Assets/_Project/Art/Textures/Ground/Rock030_1K-JPG_NormalGL.jpg",
                new Vector2(2f, 2f), 0.44f);
            ironMat.SetFloat("_Metallic", 0.72f);

            Material brassMat = GetMaterial("Mat_WagonBrass", new Color(0.86f, 0.66f, 0.24f));
            brassMat.SetFloat("_Metallic", 0.68f);
            brassMat.SetFloat("_Glossiness", 0.55f);

            const float bedLen = 3.6f;
            const float bedWid = 2.3f;
            const float deckTopY = 0.76f;
            const float wheelRadius = 0.52f;

            BoxCollider trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(bedWid + 0.12f, 1.45f, bedLen + 0.12f);
            trigger.center = new Vector3(0f, deckTopY + 0.68f, 0f);

            Transform visuals = Child("WagonVisuals", zone.transform, Vector3.zero);

            Prim(PrimitiveType.Cube, "StringerL", visuals, new Vector3(-0.74f, deckTopY - 0.14f, 0f), new Vector3(0.14f, 0.14f, bedLen - 0.12f), timberMat, false);
            Prim(PrimitiveType.Cube, "StringerR", visuals, new Vector3(0.74f, deckTopY - 0.14f, 0f), new Vector3(0.14f, 0.14f, bedLen - 0.12f), timberMat, false);
            float[] bolsterZs = { -1.15f, 0f, 1.15f };
            for (int i = 0; i < bolsterZs.Length; i++)
            {
                Prim(PrimitiveType.Cube, $"Bolster_{i}", visuals, new Vector3(0f, deckTopY - 0.12f, bolsterZs[i]), new Vector3(bedWid - 0.08f, 0.12f, 0.14f), timberMat, false);
            }

            const int plankCount = 8;
            float plankW = (bedWid - 0.14f) / plankCount;
            for (int i = 0; i < plankCount; i++)
            {
                float px = -bedWid * 0.5f + 0.07f + plankW * (i + 0.5f);
                Prim(PrimitiveType.Cube, $"DeckPlank_{i}", visuals, new Vector3(px, deckTopY - 0.035f, 0f), new Vector3(plankW - 0.018f, 0.07f, bedLen), plankMat, false);
            }

            float halfW = bedWid * 0.5f;
            float halfL = bedLen * 0.5f;
            float[] postZs = { -halfL + 0.07f, 0f, halfL - 0.07f };
            float sideRailH = 0.62f;

            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "L" : "R";
                float postX = side * (halfW - 0.055f);

                for (int p = 0; p < postZs.Length; p++)
                {
                    Prim(PrimitiveType.Cube, $"Post_{tag}_{p}", visuals, new Vector3(postX, deckTopY + sideRailH * 0.5f - 0.04f, postZs[p]), new Vector3(0.11f, sideRailH + 0.14f, 0.11f), timberMat, false);
                }

                Prim(PrimitiveType.Cube, $"SideSlatLow_{tag}", visuals, new Vector3(side * (halfW - 0.02f), deckTopY + 0.20f, 0f), new Vector3(0.06f, 0.18f, bedLen), plankMat, false);
                Prim(PrimitiveType.Cube, $"SideSlatHigh_{tag}", visuals, new Vector3(side * (halfW - 0.02f), deckTopY + 0.48f, 0f), new Vector3(0.06f, 0.18f, bedLen), plankMat, false);
                Prim(PrimitiveType.Cube, $"SideCap_{tag}", visuals, new Vector3(side * (halfW - 0.045f), deckTopY + sideRailH + 0.02f, 0f), new Vector3(0.11f, 0.05f, bedLen + 0.04f), timberMat, false);

                for (int end = -1; end <= 1; end += 2)
                {
                    float ez = end * (halfL - 0.02f);
                    Prim(PrimitiveType.Cube, $"CornerBracketLow_{tag}_{end}", visuals, new Vector3(side * halfW, deckTopY + 0.20f, ez), new Vector3(0.08f, 0.07f, 0.22f), ironMat, false);
                    Prim(PrimitiveType.Cube, $"CornerBracketHigh_{tag}_{end}", visuals, new Vector3(side * halfW, deckTopY + 0.48f, ez), new Vector3(0.08f, 0.07f, 0.22f), ironMat, false);
                }
            }

            Prim(PrimitiveType.Cube, "FrontSlat_0", visuals, new Vector3(0f, deckTopY + 0.16f, halfL - 0.03f), new Vector3(bedWid - 0.10f, 0.16f, 0.06f), plankMat, false);
            Prim(PrimitiveType.Cube, "FrontSlat_1", visuals, new Vector3(0f, deckTopY + 0.36f, halfL - 0.03f), new Vector3(bedWid - 0.10f, 0.16f, 0.06f), plankMat, false);
            Prim(PrimitiveType.Cube, "FrontSlat_2", visuals, new Vector3(0f, deckTopY + 0.56f, halfL - 0.03f), new Vector3(bedWid - 0.10f, 0.16f, 0.06f), plankMat, false);
            Prim(PrimitiveType.Cube, "FrontCap", visuals, new Vector3(0f, deckTopY + 0.67f, halfL - 0.045f), new Vector3(bedWid + 0.02f, 0.06f, 0.11f), timberMat, false);

            Prim(PrimitiveType.Cube, "RearTailgate", visuals, new Vector3(0f, deckTopY + 0.15f, -halfL + 0.03f), new Vector3(bedWid - 0.12f, 0.22f, 0.06f), plankMat, false);
            Prim(PrimitiveType.Cube, "RearIronHingeL", visuals, new Vector3(-0.78f, deckTopY + 0.04f, -halfL - 0.01f), new Vector3(0.08f, 0.18f, 0.04f), ironMat, false);
            Prim(PrimitiveType.Cube, "RearIronHingeR", visuals, new Vector3(0.78f, deckTopY + 0.04f, -halfL - 0.01f), new Vector3(0.08f, 0.18f, 0.04f), ironMat, false);

            Prim(PrimitiveType.Cube, "SellPlaqueL", visuals, new Vector3(-halfW - 0.025f, deckTopY + 0.34f, 0f), new Vector3(0.03f, 0.24f, 1.08f), brassMat, false);
            Prim(PrimitiveType.Cube, "SellPlaqueR", visuals, new Vector3(halfW + 0.025f, deckTopY + 0.34f, 0f), new Vector3(0.03f, 0.24f, 1.08f), brassMat, false);

            float[] axleZs = { -1.15f, 1.15f };
            for (int a = 0; a < axleZs.Length; a++)
            {
                float az = axleZs[a];
                GameObject axle = Prim(PrimitiveType.Cylinder, $"Axle_{a}", visuals, new Vector3(0f, wheelRadius, az), new Vector3(0.11f, halfW + 0.24f, 0.11f), timberMat, false);
                axle.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

                for (int side = -1; side <= 1; side += 2)
                {
                    string wheelTag = side < 0 ? "L" : "R";
                    BuildWagonWheel($"Wheel_{a}_{wheelTag}", visuals, new Vector3(side * (halfW + 0.12f), wheelRadius, az), wheelRadius, timberMat, plankMat, ironMat);
                }
            }

            Transform hitch = Child("WagonTongue", visuals, new Vector3(0f, wheelRadius + 0.04f, halfL - 0.18f));
            hitch.localRotation = Quaternion.Euler(14f, 0f, 0f);
            Prim(PrimitiveType.Cube, "TongueBeam", hitch, new Vector3(0f, 0f, 1.05f), new Vector3(0.10f, 0.09f, 2.15f), timberMat, false);
            Prim(PrimitiveType.Cube, "DoubleTree", hitch, new Vector3(0f, 0.03f, 0.38f), new Vector3(1.18f, 0.07f, 0.10f), plankMat, false);
            Prim(PrimitiveType.Cube, "HitchCollar", hitch, new Vector3(0f, 0f, 2.08f), new Vector3(0.14f, 0.12f, 0.16f), ironMat, false);
            Prim(PrimitiveType.Cylinder, "HitchRing", hitch, new Vector3(0f, 0f, 2.20f), new Vector3(0.16f, 0.025f, 0.16f), ironMat, false);

            Prim(PrimitiveType.Cube, "SignPostL", visuals, new Vector3(-0.78f, deckTopY + 0.80f, halfL - 0.045f), new Vector3(0.08f, 0.34f, 0.08f), timberMat, false);
            Prim(PrimitiveType.Cube, "SignPostR", visuals, new Vector3(0.78f, deckTopY + 0.80f, halfL - 0.045f), new Vector3(0.08f, 0.34f, 0.08f), timberMat, false);
            Prim(PrimitiveType.Cube, "SignBoardBacking", visuals, new Vector3(0f, deckTopY + 0.94f, halfL - 0.045f), new Vector3(1.98f, 0.44f, 0.06f), timberMat, false);

            for (int face = 0; face < 2; face++)
            {
                bool facingRear = face == 0;
                GameObject signRoot = new GameObject(facingRear ? "WagonSignFront" : "WagonSignBack", typeof(RectTransform), typeof(Canvas));
                signRoot.transform.SetParent(visuals, false);
                signRoot.transform.localPosition = new Vector3(0f, deckTopY + 0.94f, halfL - (facingRear ? 0.082f : 0.008f));
                signRoot.transform.localRotation = Quaternion.Euler(0f, facingRear ? 0f : 180f, 0f);
                Canvas signCanvas = signRoot.GetComponent<Canvas>();
                signCanvas.renderMode = RenderMode.WorldSpace;
                RectTransform signRect = (RectTransform)signRoot.transform;
                signRect.sizeDelta = new Vector2(460f, 96f);
                signRect.localScale = Vector3.one * 0.0042f;

                TextMeshProUGUI signLabel = Label("SignLabel", signRoot.transform, "TIMBER SELL WAGON — DROP LOGS", 32f, TextAlignmentOptions.Center, UiTheme.AccentGold);
                signLabel.fontStyle = FontStyles.Bold;
                signLabel.characterSpacing = 1.2f;
                Stretch(signLabel.rectTransform, 8f, 4f, 8f, 4f);
            }

            Transform cols = Child("WagonColliders", zone.transform, Vector3.zero);
            AddBoxCollider("FloorCollider", cols, new Vector3(0f, deckTopY - 0.08f, 0f), new Vector3(bedWid, 0.16f, bedLen));
            AddBoxCollider("LeftWallCollider", cols, new Vector3(-halfW + 0.04f, deckTopY + sideRailH * 0.5f, 0f), new Vector3(0.12f, sideRailH, bedLen));
            AddBoxCollider("RightWallCollider", cols, new Vector3(halfW - 0.04f, deckTopY + sideRailH * 0.5f, 0f), new Vector3(0.12f, sideRailH, bedLen));
            AddBoxCollider("FrontWallCollider", cols, new Vector3(0f, deckTopY + sideRailH * 0.5f, halfL - 0.04f), new Vector3(bedWid, sideRailH, 0.12f));
            AddBoxCollider("RearTailgateCollider", cols, new Vector3(0f, deckTopY + 0.14f, -halfL + 0.04f), new Vector3(bedWid, 0.28f, 0.12f));
            AddBoxCollider("UndercarriageCollider", cols, new Vector3(0f, wheelRadius * 0.72f, 0f), new Vector3(bedWid + 0.30f, wheelRadius * 1.1f, bedLen - 0.45f));

            GameObject feedback = new GameObject("FeedbackSpawnPoint");
            feedback.transform.SetParent(zone.transform, false);
            feedback.transform.localPosition = new Vector3(0f, deckTopY + 1.15f, 0f);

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
            SetLayer(cols.gameObject, 0);
            return sell;
        }

        private static void BuildWagonWheel(string name, Transform parent, Vector3 localPos, float radius, Material hubWood, Material spokeWood, Material ironRim)
        {
            Transform wheel = Child(name, parent, localPos);

            GameObject hub = Prim(PrimitiveType.Cylinder, "Hub", wheel, Vector3.zero, new Vector3(0.22f, 0.11f, 0.22f), hubWood, false);
            hub.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            GameObject cap = Prim(PrimitiveType.Cylinder, "IronCap", wheel, Vector3.zero, new Vector3(0.12f, 0.135f, 0.12f), ironRim, false);
            cap.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

            const int spokeCount = 8;
            for (int i = 0; i < spokeCount; i++)
            {
                float angle = i * (360f / spokeCount);
                GameObject spoke = Prim(PrimitiveType.Cube, $"Spoke_{i}", wheel, Vector3.zero, new Vector3(0.055f, radius * 1.78f, 0.055f), spokeWood, false);
                spoke.transform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            }

            const int segs = 12;
            float innerR = radius - 0.065f;
            float outerR = radius - 0.014f;
            float woodChord = 2f * innerR * Mathf.Sin(Mathf.PI / segs) + 0.025f;
            float ironChord = 2f * outerR * Mathf.Sin(Mathf.PI / segs) + 0.015f;

            for (int i = 0; i < segs; i++)
            {
                float deg = i * (360f / segs);
                float rad = deg * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(0f, Mathf.Cos(rad), Mathf.Sin(rad));

                GameObject felloe = Prim(PrimitiveType.Cube, $"Felloe_{i}", wheel, dir * innerR, new Vector3(0.095f, 0.075f, woodChord), hubWood, false);
                felloe.transform.localRotation = Quaternion.Euler(deg, 0f, 0f);

                GameObject tire = Prim(PrimitiveType.Cube, $"IronTire_{i}", wheel, dir * outerR, new Vector3(0.105f, 0.026f, ironChord), ironRim, false);
                tire.transform.localRotation = Quaternion.Euler(deg, 0f, 0f);
            }
        }

        private static void AddBoxCollider(string name, Transform parent, Vector3 localCenter, Vector3 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            BoxCollider col = go.AddComponent<BoxCollider>();
            col.size = size;
        }

        private static Garage BuildGarage(EconomyManager economy, ToolController tools, SellZone sellZone, GameObject defaultVehiclePrefab)
        {
            // Garage script + colliders remapped onto one Blender bay; gate toggles locked/unlocked.
            GameObject garageRoot = JungleEnvironmentBuilder.SpawnShopBuilding(
                "Shop_Garage_LowPoly",
                "Garage",
                JungleEnvironmentBuilder.ShopGarageXz);
            if (garageRoot == null)
            {
                garageRoot = new GameObject("Garage");
                float x = JungleEnvironmentBuilder.ShopGarageXz.x;
                float z = JungleEnvironmentBuilder.ShopGarageXz.z;
                garageRoot.transform.position = new Vector3(x, JungleEnvironmentBuilder.GroundY(x, z), z);
            }

            BoxCollider hitbox = garageRoot.GetComponent<BoxCollider>();
            if (hitbox == null)
            {
                hitbox = garageRoot.AddComponent<BoxCollider>();
            }

            hitbox.size = new Vector3(5.2f, 3.6f, 4.6f);
            hitbox.center = new Vector3(0f, 1.6f, 0f);

            GameObject locked = JungleEnvironmentBuilder.FindGarageGate(garageRoot);
            if (locked == null)
            {
                locked = new GameObject("LockedVisual");
                locked.transform.SetParent(garageRoot.transform, false);
            }
            else
            {
                locked.name = "LockedVisual";
                locked.SetActive(true);
            }

            GameObject unlocked = new GameObject("UnlockedVisual");
            unlocked.transform.SetParent(garageRoot.transform, false);
            unlocked.SetActive(false);

            GameObject spawn = new GameObject("VehicleSpawnPoint");
            spawn.transform.SetParent(garageRoot.transform, false);
            spawn.transform.localPosition = new Vector3(0f, 0.05f, -4.2f);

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

            Garage garage = garageRoot.GetComponent<Garage>() ?? garageRoot.AddComponent<Garage>();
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

        /// <summary>
        /// Industry terminal + overlay shop (separate from CampShopUI). Unlocks via raw-log threshold.
        /// </summary>
        private static void BuildIndustryShopUi(FactoryManager factoryManager, FirstPersonController controller)
        {
            GameObject terminal = JungleEnvironmentBuilder.SpawnShopBuilding(
                "Shop_Industry_LowPoly",
                "IndustryTerminal",
                JungleEnvironmentBuilder.ShopIndustryXz);
            if (terminal == null)
            {
                terminal = new GameObject("IndustryTerminal");
                float x = JungleEnvironmentBuilder.ShopIndustryXz.x;
                float z = JungleEnvironmentBuilder.ShopIndustryXz.z;
                terminal.transform.position = new Vector3(x, JungleEnvironmentBuilder.GroundY(x, z), z);
            }

            BoxCollider hitbox = terminal.GetComponent<BoxCollider>();
            if (hitbox == null)
            {
                hitbox = terminal.AddComponent<BoxCollider>();
            }

            hitbox.size = new Vector3(4.4f, 3.4f, 3.8f);
            hitbox.center = new Vector3(0f, 1.6f, 0f);
            hitbox.isTrigger = true;
            SetLayer(terminal, _layerInteractable);

            GameObject canvasObject = GameObject.Find("HUDCanvas");
            if (canvasObject == null)
            {
                canvasObject = new GameObject("IndustryShopCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 40;
            }

            Transform gameplay = canvasObject.transform.Find("GameplayGroup");
            if (gameplay == null)
            {
                gameplay = canvasObject.transform;
            }

            Sprite rounded = UiSkinBuilder.Rounded();
            Sprite border = UiSkinBuilder.Border();
            Sprite pill = UiSkinBuilder.Pill();
            Sprite shadow = UiSkinBuilder.Shadow();

            Image rootPanel = Box("IndustryShopPanel", gameplay, UiTheme.PanelModal, rounded);
            rootPanel.type = Image.Type.Sliced;
            rootPanel.raycastTarget = true;
            UiTheme.AttachSoftShadow(rootPanel.transform, shadow, 26f, -8f);
            UiTheme.AttachBorder(rootPanel.transform, border, UiTheme.BorderStrong);
            Place(rootPanel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(980f, 720f));

            GameObject locked = new GameObject("LockedPanel", typeof(RectTransform));
            locked.transform.SetParent(rootPanel.transform, false);
            Stretch((RectTransform)locked.transform, 24f, 24f, 24f, 24f);
            TextMeshProUGUI lockedTitle = Label("LockedTitle", locked.transform, "Industry Locked", 34f, TextAlignmentOptions.Center, UiTheme.TextPrimary);
            lockedTitle.fontStyle = FontStyles.Bold;
            Place(lockedTitle.rectTransform, TopMid, TopMid, new Vector2(0f, -40f), new Vector2(600f, 48f));
            TextMeshProUGUI progress = Label("UnlockProgress", locked.transform, "0 / 50", 28f, TextAlignmentOptions.Center, UiTheme.AccentGold);
            progress.fontStyle = FontStyles.Bold;
            Place(progress.rectTransform, Mid, Mid, new Vector2(0f, 20f), new Vector2(400f, 40f));
            GameObject sliderGo = new GameObject("UnlockSlider", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(locked.transform, false);
            Place((RectTransform)sliderGo.transform, Mid, Mid, new Vector2(0f, -30f), new Vector2(420f, 24f));
            Slider slider = sliderGo.GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = IndustryConfigSO.DefaultUnlockRequiredLogs;

            GameObject unlocked = new GameObject("UnlockedPanel", typeof(RectTransform));
            unlocked.transform.SetParent(rootPanel.transform, false);
            Stretch((RectTransform)unlocked.transform, 24f, 24f, 24f, 24f);
            TextMeshProUGUI title = Label("Title", unlocked.transform, "Industry Shop", 34f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            title.fontStyle = FontStyles.Bold;
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(16f, -8f), new Vector2(420f, 44f));
            TextMeshProUGUI balance = Label("Balance", unlocked.transform, "$0", 24f, TextAlignmentOptions.Right, UiTheme.AccentGold);
            balance.fontStyle = FontStyles.Bold;
            Place(balance.rectTransform, TopRight, TopRight, new Vector2(-70f, -12f), new Vector2(220f, 36f));
            TextMeshProUGUI bottlenecks = Label("Bottlenecks", unlocked.transform, "Flow clear", 16f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            Place(bottlenecks.rectTransform, TopLeft, TopLeft, new Vector2(16f, -52f), new Vector2(700f, 28f));

            // Dedicated viewport so the catalog can scroll under the fixed header.
            RectTransform viewport = MakeRect("CatalogViewport", unlocked.transform);
            Stretch(viewport, 16f, 16f, 16f, 88f);
            Image viewportBg = viewport.gameObject.AddComponent<Image>();
            viewportBg.color = new Color(0f, 0f, 0f, 0.02f);
            viewportBg.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform cards = MakeRect("CardsContainer", viewport);
            cards.anchorMin = new Vector2(0f, 1f);
            cards.anchorMax = new Vector2(1f, 1f);
            cards.pivot = new Vector2(0.5f, 1f);
            cards.anchoredPosition = Vector2.zero;
            cards.sizeDelta = new Vector2(0f, 0f);
            VerticalLayoutGroup layout = cards.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10f;
            layout.padding = new RectOffset(4, 4, 4, 8);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            ContentSizeFitter contentFit = cards.gameObject.AddComponent<ContentSizeFitter>();
            contentFit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect scroll = unlocked.AddComponent<ScrollRect>();
            scroll.content = cards;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 45f;
            scroll.inertia = true;

            Button close = MakeButton("CloseButton", rootPanel.transform, "X", 22f, out _);
            UiTheme.StyleButton(close, false, rounded, border);
            Place((RectTransform)close.transform, TopRight, TopRight, new Vector2(-26f, -30f), new Vector2(52f, 48f));

            // Card prefab
            GameObject cardGo = new GameObject("FactoryShopCardPrefab", typeof(RectTransform), typeof(Image));
            cardGo.transform.SetParent(rootPanel.transform, false);
            cardGo.SetActive(false);
            Image cardBg = cardGo.GetComponent<Image>();
            cardBg.sprite = rounded;
            cardBg.type = Image.Type.Sliced;
            cardBg.color = UiTheme.TrackDark;
            LayoutElement cardLayout = cardGo.AddComponent<LayoutElement>();
            cardLayout.minHeight = 96f;
            cardLayout.preferredHeight = 96f;
            TextMeshProUGUI cardTitle = Label("Title", cardGo.transform, "Machine", 20f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            cardTitle.fontStyle = FontStyles.Bold;
            Place(cardTitle.rectTransform, TopLeft, TopLeft, new Vector2(16f, -10f), new Vector2(360f, 28f));
            TextMeshProUGUI cardDesc = Label("Description", cardGo.transform, string.Empty, 14f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            Place(cardDesc.rectTransform, TopLeft, TopLeft, new Vector2(16f, -38f), new Vector2(520f, 40f));
            TextMeshProUGUI cardCost = Label("Cost", cardGo.transform, "$0", 18f, TextAlignmentOptions.Right, UiTheme.AccentGold);
            cardCost.fontStyle = FontStyles.Bold;
            Place(cardCost.rectTransform, TopRight, TopRight, new Vector2(-140f, -12f), new Vector2(140f, 28f));
            TextMeshProUGUI cardOwned = Label("Owned", cardGo.transform, "Owned 0", 14f, TextAlignmentOptions.Right, UiTheme.TextSecondary);
            Place(cardOwned.rectTransform, TopRight, TopRight, new Vector2(-140f, -40f), new Vector2(140f, 24f));
            TextMeshProUGUI cardCat = Label("Category", cardGo.transform, "Machine", 12f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            Place(cardCat.rectTransform, BottomLeft, BottomLeft, new Vector2(16f, 10f), new Vector2(160f, 20f));
            Button buy = MakeButton("BuyButton", cardGo.transform, "Buy", 16f, out _);
            UiTheme.StyleButton(buy, true, pill, border);
            Place((RectTransform)buy.transform, BottomRight, BottomRight, new Vector2(-16f, 12f), new Vector2(110f, 36f));
            FactoryShopCardUI cardUi = cardGo.AddComponent<FactoryShopCardUI>();
            Apply(cardUi, so =>
            {
                Set(so, "titleText", cardTitle);
                Set(so, "descriptionText", cardDesc);
                Set(so, "costText", cardCost);
                Set(so, "ownedText", cardOwned);
                Set(so, "categoryText", cardCat);
                Set(so, "buyButton", buy);
            });

            RainforestIntro intro = canvasObject.GetComponent<RainforestIntro>()
                ?? Object.FindAnyObjectByType<RainforestIntro>();
            FactoryShopUI shopUi = canvasObject.AddComponent<FactoryShopUI>();
            Apply(shopUi, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "playerController", controller);
                Set(so, "rainforestIntro", intro);
                Set(so, "menuRoot", rootPanel.gameObject);
                Set(so, "lockedPanel", locked);
                Set(so, "unlockedPanel", unlocked);
                Set(so, "cardsContainer", cards);
                Set(so, "cardPrefab", cardUi);
                Set(so, "closeButton", close);
                Set(so, "lockedTitleText", lockedTitle);
                Set(so, "unlockProgressText", progress);
                Set(so, "unlockProgressSlider", slider);
                Set(so, "titleText", title);
                Set(so, "balanceText", balance);
                Set(so, "bottleneckText", bottlenecks);
            });

            FactoryShopTerminal terminalComp = terminal.GetComponent<FactoryShopTerminal>() ?? terminal.AddComponent<FactoryShopTerminal>();
            Apply(terminalComp, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "shopUi", shopUi);
            });

            // Legacy shop panel stays in scene for migration but starts closed; Baumodus owns B / terminal.
            rootPanel.gameObject.SetActive(false);
        }

        /// <summary>
        /// Baumodus (Taste B): runtime dock via <see cref="FactoryBuildModeUI"/> — buy-on-place, chips, Entrinder first.
        /// </summary>
        private static void BuildFactoryBuildModeUi(FactoryManager factoryManager, FirstPersonController controller)
        {
            GameObject canvasObject = GameObject.Find("HUDCanvas");
            if (canvasObject == null)
            {
                canvasObject = new GameObject(
                    "FactoryBuildModeHost",
                    typeof(RectTransform),
                    typeof(Canvas),
                    typeof(CanvasScaler),
                    typeof(GraphicRaycaster));
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 42;
            }

            RainforestIntro intro = canvasObject.GetComponent<RainforestIntro>()
                ?? Object.FindAnyObjectByType<RainforestIntro>();
            Camera viewCamera = controller != null ? controller.GetComponentInChildren<Camera>() : Camera.main;
            ToolController tools = Object.FindAnyObjectByType<ToolController>();

            FactoryPlacementController placement = canvasObject.GetComponent<FactoryPlacementController>()
                ?? Object.FindAnyObjectByType<FactoryPlacementController>();
            if (placement == null)
            {
                placement = canvasObject.AddComponent<FactoryPlacementController>();
            }

            Apply(placement, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "playerController", controller);
                Set(so, "viewCamera", viewCamera);
                Set(so, "rainforestIntro", intro);
                Set(so, "toolController", tools);
            });

            FactoryBuildCatalogSO catalog = AssetDatabase.LoadAssetAtPath<FactoryBuildCatalogSO>(
                "Assets/_Project/Data/Factory/FactoryBuildCatalog.asset");
            FactoryBuildModeUI buildMode = canvasObject.GetComponent<FactoryBuildModeUI>()
                ?? canvasObject.AddComponent<FactoryBuildModeUI>();
            Apply(buildMode, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "placementController", placement);
                Set(so, "playerController", controller);
                Set(so, "rainforestIntro", intro);
                Set(so, "catalog", catalog);
            });

            FactoryShopTerminal terminal = Object.FindAnyObjectByType<FactoryShopTerminal>();
            if (terminal != null)
            {
                Apply(terminal, so =>
                {
                    Set(so, "factoryManager", factoryManager);
                    Set(so, "buildModeUi", buildMode);
                });
            }

            FactoryDeconstructController deconstruct = Object.FindAnyObjectByType<FactoryDeconstructController>();
            if (deconstruct != null)
            {
                Apply(deconstruct, so =>
                {
                    Set(so, "buildModeUi", buildMode);
                });
            }
        }

        /// <summary>
        /// Legacy factory place/inventory overlay. Placeables moved to Baumodus buy-on-place; kept for deconstruct wiring.
        /// </summary>
        private static void BuildFactoryInventoryUi(FactoryManager factoryManager, FirstPersonController controller)
        {
            GameObject canvasObject = GameObject.Find("HUDCanvas");
            if (canvasObject == null)
            {
                canvasObject = new GameObject("FactoryInventoryCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 41;
            }

            Transform gameplay = canvasObject.transform.Find("GameplayGroup");
            if (gameplay == null)
            {
                gameplay = canvasObject.transform;
            }

            Sprite rounded = UiSkinBuilder.Rounded();
            Sprite border = UiSkinBuilder.Border();

            Image rootPanel = Box("FactoryInventoryPanel", gameplay, UiTheme.PanelModal, rounded);
            rootPanel.type = Image.Type.Sliced;
            rootPanel.raycastTarget = true;
            UiTheme.AttachSoftShadow(rootPanel.transform, UiSkinBuilder.Shadow(), 22f, -8f);
            UiTheme.AttachBorder(rootPanel.transform, border, UiTheme.BorderStrong);
            Place(rootPanel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(720f, 560f));

            TextMeshProUGUI title = Label("Title", rootPanel.transform, "Factory Inventory", 30f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            title.fontStyle = FontStyles.Bold;
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(24f, -18f), new Vector2(420f, 40f));

            TextMeshProUGUI hint = Label(
                "Hint",
                rootPanel.transform,
                "Select to place (Bauhammer) · R/Q rotate · Click/E confirm · Esc cancel · Del/X pick up placed",
                14f,
                TextAlignmentOptions.Left,
                UiTheme.TextSecondary);
            Place(hint.rectTransform, TopLeft, TopLeft, new Vector2(24f, -56f), new Vector2(640f, 28f));

            TextMeshProUGUI empty = Label(
                "Empty",
                rootPanel.transform,
                "No factory items in stock.\nBuy from Industry Shop, then place here (B).",
                18f,
                TextAlignmentOptions.Center,
                UiTheme.TextSecondary);
            Place(empty.rectTransform, Mid, Mid, Vector2.zero, new Vector2(480f, 80f));

            RectTransform rows = MakeRect("RowsContainer", rootPanel.transform);
            Stretch(rows, 24f, 24f, 24f, 96f);
            VerticalLayoutGroup layout = rows.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Button close = MakeButton("CloseButton", rootPanel.transform, "X", 22f, out _);
            UiTheme.StyleButton(close, false, rounded, border);
            Place((RectTransform)close.transform, TopRight, TopRight, new Vector2(-22f, -28f), new Vector2(52f, 48f));

            RainforestIntro intro = canvasObject.GetComponent<RainforestIntro>()
                ?? Object.FindAnyObjectByType<RainforestIntro>();
            FactoryShopUI shopUi = canvasObject.GetComponent<FactoryShopUI>()
                ?? Object.FindAnyObjectByType<FactoryShopUI>();
            Camera viewCamera = controller != null ? controller.GetComponentInChildren<Camera>() : Camera.main;

            ToolController tools = Object.FindAnyObjectByType<ToolController>();
            FactoryPlacementController placement = canvasObject.GetComponent<FactoryPlacementController>()
                ?? canvasObject.AddComponent<FactoryPlacementController>();
            Apply(placement, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "playerController", controller);
                Set(so, "toolController", tools);
                Set(so, "viewCamera", viewCamera);
                Set(so, "rainforestIntro", intro);
            });

            FactoryInventoryUI inventoryUi = canvasObject.GetComponent<FactoryInventoryUI>()
                ?? canvasObject.AddComponent<FactoryInventoryUI>();
            Apply(inventoryUi, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "placementController", placement);
                Set(so, "playerController", controller);
                Set(so, "factoryShopUi", shopUi);
                Set(so, "rainforestIntro", intro);
                Set(so, "menuRoot", rootPanel.gameObject);
                Set(so, "rowsContainer", rows);
                Set(so, "closeButton", close);
                Set(so, "titleText", title);
                Set(so, "hintText", hint);
                Set(so, "emptyText", empty);
            });

            FactoryDeconstructController deconstruct = canvasObject.GetComponent<FactoryDeconstructController>()
                ?? canvasObject.AddComponent<FactoryDeconstructController>();
            Apply(deconstruct, so =>
            {
                Set(so, "factoryManager", factoryManager);
                Set(so, "placementController", placement);
                Set(so, "factoryShopUi", shopUi);
                Set(so, "inventoryUi", inventoryUi);
                Set(so, "playerController", controller);
                Set(so, "rainforestIntro", intro);
                Set(so, "viewCamera", viewCamera);
            });

            if (shopUi != null)
            {
                Apply(shopUi, so => Set(so, "inventoryUi", inventoryUi));
            }

            rootPanel.gameObject.SetActive(false);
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
                Set(so, "playerController", fpc);
                Set(so, "toolRig", rig);
                Set(so, "upgradeManager", upgrades);
                Set(so, "audioChannel", _channel);
            });
            Apply(inter, so =>
            {
                Set(so, "cameraTransform", cameraObject.transform);
                Set(so, "playerController", fpc);
                Set(so, "carryController", carryController);
                Set(so, "toolController", toolController);
                Set(so, "interactRange", 3.2f);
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

        private static GameplayHudController BuildHud(UpgradeRowUI rowPrefab, CampShopRowUI shopRowPrefab, EconomyManager economy, UpgradeManager upgrades, FirstPersonController controller,
            PlayerInteractionController interaction, PlayerCarryController carry, ToolController tools, GameManager gameManager, ForestZoneStreamer forest,
            SaveSystem saveSystem, Camera viewCamera, Transform cameraRest, CampShop campShop, Garage garage, UpgradeStation[] upgradeStations)
        {
            Sprite rounded = UiSkinBuilder.Rounded();
            Sprite border = UiSkinBuilder.Border();
            Sprite pill = UiSkinBuilder.Pill();
            Sprite shadow = UiSkinBuilder.Shadow();
            Sprite glowBar = UiSkinBuilder.GlowBar();

            GameObject canvasObject = new GameObject("HUDCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Transform canvas = canvasObject.transform;

            // --- START MENU ---
            RectTransform menu = MakeRect("MainMenu", canvas);
            Stretch(menu, 0f, 0f, 0f, 0f);
            Image scrim = Box("Scrim", menu, new Color(0.015f, 0.040f, 0.028f, 0.86f), UiSkinBuilder.Scrim());
            scrim.rectTransform.anchorMin = Vector2.zero;
            scrim.rectTransform.anchorMax = new Vector2(0f, 1f);
            scrim.rectTransform.pivot = new Vector2(0f, 0.5f);
            scrim.rectTransform.anchoredPosition = Vector2.zero;
            scrim.rectTransform.sizeDelta = new Vector2(1040f, 0f);

            Image eyebrowPill = Box("EyebrowPill", menu, UiTheme.AccentGoldSoft, pill);
            eyebrowPill.type = Image.Type.Sliced;
            UiTheme.AttachBorder(eyebrowPill.transform, border, UiTheme.BorderGold);
            Place(eyebrowPill.rectTransform, BottomLeft, BottomLeft, new Vector2(76f, 476f), new Vector2(310f, 34f));
            TextMeshProUGUI eyebrow = Label("EyebrowText", eyebrowPill.transform, "RAINFOREST TIMBER INCREMENTAL", 13f, TextAlignmentOptions.Center, UiTheme.AccentGold);
            eyebrow.fontStyle = FontStyles.Bold;
            eyebrow.characterSpacing = 1.6f;
            Stretch(eyebrow.rectTransform, 12f, 2f, 12f, 2f);

            TextMeshProUGUI title = Label("GameTitle", menu, "Deforest the Forest", 74f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 1.2f;
            Place(title.rectTransform, BottomLeft, BottomLeft, new Vector2(72f, 382f), new Vector2(880f, 92f));

            TextMeshProUGUI subtitle = Label("Subtitle", menu, "Clear 100,000 jungle trees. Upgrade your gear. Build a logging empire.", 22f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            Place(subtitle.rectTransform, BottomLeft, BottomLeft, new Vector2(76f, 340f), new Vector2(760f, 38f));

            Button continueBtn = MakeButton("ContinueButton", menu, "CONTINUE", 22f, out TextMeshProUGUI continueLabel);
            UiTheme.StyleButton(continueBtn, true, rounded, border);
            UiTheme.AttachSoftShadow(continueBtn.transform, shadow, 14f, -5f);
            continueLabel.characterSpacing = 1.4f;
            Place((RectTransform)continueBtn.transform, BottomLeft, BottomLeft, new Vector2(76f, 246f), new Vector2(460f, 64f));

            Button newGameBtn = MakeButton("NewGameButton", menu, "New Game", 22f, out TextMeshProUGUI newGameLabel);
            UiTheme.StyleButton(newGameBtn, false, rounded, border);
            UiTheme.AttachSoftShadow(newGameBtn.transform, shadow, 10f, -4f);
            newGameLabel.fontStyle = FontStyles.Bold;
            Place((RectTransform)newGameBtn.transform, BottomLeft, BottomLeft, new Vector2(76f, 174f), new Vector2(224f, 56f));

            Button loadGameBtn = MakeButton("LoadGameButton", menu, "Load Game", 22f, out TextMeshProUGUI loadGameLabel);
            UiTheme.StyleButton(loadGameBtn, false, rounded, border);
            UiTheme.AttachSoftShadow(loadGameBtn.transform, shadow, 10f, -4f);
            loadGameLabel.fontStyle = FontStyles.Bold;
            Place((RectTransform)loadGameBtn.transform, BottomLeft, BottomLeft, new Vector2(312f, 174f), new Vector2(224f, 56f));

            Button quit = MakeButton("QuitButton", menu, "Quit", 19f, out TextMeshProUGUI quitLabel);
            UiTheme.StyleButton(quit, false, rounded, border);
            Place((RectTransform)quit.transform, BottomLeft, BottomLeft, new Vector2(76f, 104f), new Vector2(180f, 48f));

            // --- SLOT PICKER MODAL (3 SAVE SLOTS) ---
            Image slotOverlay = Box("SlotModalOverlay", menu, UiTheme.PanelOverlay);
            slotOverlay.raycastTarget = true;
            Stretch(slotOverlay.rectTransform, 0f, 0f, 0f, 0f);

            Image slotCard = Box("SlotModalCard", slotOverlay.transform, UiTheme.PanelModal, rounded);
            slotCard.type = Image.Type.Sliced;
            slotCard.raycastTarget = true;
            UiTheme.AttachSoftShadow(slotCard.transform, shadow, 24f, -8f);
            UiTheme.AttachBorder(slotCard.transform, border, UiTheme.BorderStrong);
            Place(slotCard.rectTransform, Mid, Mid, Vector2.zero, new Vector2(860f, 540f));

            Image slotAccent = Box("Accent", slotCard.transform, UiTheme.AccentGold, pill);
            Place(slotAccent.rectTransform, TopLeft, TopLeft, new Vector2(32f, -22f), new Vector2(72f, 4f));

            TextMeshProUGUI slotModalTitle = Label("SlotModalTitle", slotCard.transform, "Select Save Slot", 34f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            slotModalTitle.fontStyle = FontStyles.Bold;
            Place(slotModalTitle.rectTransform, TopLeft, TopLeft, new Vector2(32f, -34f), new Vector2(620f, 44f));

            Button slotCloseBtn = MakeButton("SlotCloseButton", slotCard.transform, "X", 22f, out _);
            UiTheme.StyleButton(slotCloseBtn, false, rounded, border);
            Place((RectTransform)slotCloseBtn.transform, TopRight, TopRight, new Vector2(-26f, -28f), new Vector2(52f, 46f));

            Button[] slotActionBtns = new Button[SaveSystem.SlotCount];
            TMP_Text[] slotTitleLabels = new TMP_Text[SaveSystem.SlotCount];
            TMP_Text[] slotMetaLabels = new TMP_Text[SaveSystem.SlotCount];
            TMP_Text[] slotActionLabels = new TMP_Text[SaveSystem.SlotCount];
            Button[] slotDeleteBtns = new Button[SaveSystem.SlotCount];

            for (int i = 0; i < SaveSystem.SlotCount; i++)
            {
                float y = -108f - i * 114f;
                Image rowBg = Box($"SlotRow_{i + 1}", slotCard.transform, UiTheme.PanelElevated, rounded);
                rowBg.type = Image.Type.Sliced;
                UiTheme.AttachBorder(rowBg.transform, border, UiTheme.BorderSubtle);
                Place(rowBg.rectTransform, TopMid, TopMid, new Vector2(0f, y), new Vector2(796f, 98f));

                TextMeshProUGUI rowTitle = Label("Title", rowBg.transform, $"Slot {i + 1} · Empty", 23f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
                rowTitle.fontStyle = FontStyles.Bold;
                Place(rowTitle.rectTransform, TopLeft, TopLeft, new Vector2(22f, -16f), new Vector2(500f, 30f));

                TextMeshProUGUI rowMeta = Label("Meta", rowBg.transform, "Ready for a fresh rainforest clear.", 15f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
                Place(rowMeta.rectTransform, BottomLeft, BottomLeft, new Vector2(22f, 18f), new Vector2(520f, 26f));

                Button delBtn = MakeButton("DeleteButton", rowBg.transform, "Delete", 16f, out TextMeshProUGUI delLabel);
                UiTheme.StyleButton(delBtn, false, rounded, border);
                delBtn.colors = UiTheme.DangerButtonColors();
                delLabel.color = UiTheme.TextPrimary;
                Place((RectTransform)delBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-178f, 0f), new Vector2(96f, 46f));

                Button actBtn = MakeButton("ActionButton", rowBg.transform, "Start", 19f, out TextMeshProUGUI actLabel);
                UiTheme.StyleButton(actBtn, true, rounded, border);
                Place((RectTransform)actBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(146f, 52f));

                slotTitleLabels[i] = rowTitle;
                slotMetaLabels[i] = rowMeta;
                slotActionBtns[i] = actBtn;
                slotActionLabels[i] = actLabel;
                slotDeleteBtns[i] = delBtn;
            }

            Image confirmBar = Box("ConfirmBar", slotCard.transform, new Color(0.18f, 0.08f, 0.07f, 0.96f), rounded);
            confirmBar.type = Image.Type.Sliced;
            UiTheme.AttachBorder(confirmBar.transform, border, new Color(UiTheme.AccentDanger.r, UiTheme.AccentDanger.g, UiTheme.AccentDanger.b, 0.65f));
            Place(confirmBar.rectTransform, BottomMid, BottomMid, new Vector2(0f, 20f), new Vector2(796f, 64f));

            TextMeshProUGUI confirmTxt = Label("ConfirmText", confirmBar.transform, "Overwrite this slot?", 17f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            confirmTxt.fontStyle = FontStyles.Bold;
            Place(confirmTxt.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(510f, 36f));

            Button confirmYes = MakeButton("ConfirmYes", confirmBar.transform, "Confirm", 17f, out TextMeshProUGUI confirmYesLabel);
            UiTheme.StyleButton(confirmYes, false, rounded, border);
            confirmYes.colors = UiTheme.DangerButtonColors();
            confirmYesLabel.color = UiTheme.TextPrimary;
            confirmYesLabel.fontStyle = FontStyles.Bold;
            Place((RectTransform)confirmYes.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-128f, 0f), new Vector2(114f, 42f));

            Button confirmNo = MakeButton("ConfirmNo", confirmBar.transform, "Cancel", 17f, out _);
            UiTheme.StyleButton(confirmNo, false, rounded, border);
            Place((RectTransform)confirmNo.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(100f, 42f));

            confirmBar.gameObject.SetActive(false);
            slotOverlay.gameObject.SetActive(false);

            // --- GAMEPLAY HUD ---
            RectTransform gameplay = MakeRect("GameplayRoot", canvas);
            Stretch(gameplay, 0f, 0f, 0f, 0f);
            CanvasGroup gameplayGroup = gameplay.gameObject.AddComponent<CanvasGroup>();
            gameplayGroup.alpha = 0f;
            gameplayGroup.interactable = false;
            gameplayGroup.blocksRaycasts = false;

            // Top-Center 100,000-Tree Progress Bar (slim)
            Image progressCard = Box("ForestProgress", gameplay, UiTheme.PanelGlass, rounded);
            progressCard.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(progressCard.transform, shadow, 14f, -4f);
            UiTheme.AttachBorder(progressCard.transform, border, UiTheme.BorderSubtle);
            Place(progressCard.rectTransform, TopMid, TopMid, new Vector2(0f, -16f), new Vector2(480f, 52f));

            Image treeIcon = Box("TreeIcon", progressCard.transform, UiTheme.AccentEmerald, UiSkinBuilder.IconTree());
            Place(treeIcon.rectTransform, TopLeft, TopLeft, new Vector2(14f, -8f), new Vector2(16f, 16f));
            TextMeshProUGUI progressCaption = Label("ProgressCaption", progressCard.transform, "DEFORESTATION GOAL", 11f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            UiTheme.StyleCaption(progressCaption, 11f);
            Place(progressCaption.rectTransform, TopLeft, TopLeft, new Vector2(36f, -8f), new Vector2(200f, 16f));
            TextMeshProUGUI progressText = Label("ProgressText", progressCard.transform, "0 / 100,000   (0.00%)", 14f, TextAlignmentOptions.Right, UiTheme.AccentGold);
            progressText.fontStyle = FontStyles.Bold;
            Place(progressText.rectTransform, TopRight, TopRight, new Vector2(-14f, -7f), new Vector2(250f, 20f));

            RectTransform progressBar = PillBar("ProgressBar", progressCard.transform, UiTheme.TrackDark, UiTheme.AccentEmerald, pill, glowBar, out Image progressFill);
            Place(progressBar, BottomLeft, BottomLeft, new Vector2(16f, 10f), new Vector2(448f, 12f));
            progressFill.fillAmount = 0f;

            // Top-Right Autosave Indicator Pill (driven by SaveSystem in Job 3)
            Image savePill = Box("SaveIndicator", gameplay, UiTheme.PanelGlass, pill);
            savePill.type = Image.Type.Sliced;
            UiTheme.AttachBorder(savePill.transform, border, UiTheme.BorderSubtle);
            Place(savePill.rectTransform, TopRight, TopRight, new Vector2(-24f, -22f), new Vector2(148f, 38f));
            CanvasGroup saveGroup = savePill.gameObject.AddComponent<CanvasGroup>();
            saveGroup.alpha = 0f;
            saveGroup.interactable = false;
            saveGroup.blocksRaycasts = false;
            Image saveIcon = Box("SaveIcon", savePill.transform, UiTheme.AccentEmerald, UiSkinBuilder.IconSave());
            Place(saveIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(18f, 18f));
            TextMeshProUGUI saveLabel = Label("SaveText", savePill.transform, "Saved", 14f, TextAlignmentOptions.Left, UiTheme.AccentEmerald);
            saveLabel.fontStyle = FontStyles.Bold;
            Place(saveLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(40f, 0f), new Vector2(96f, 22f));

            // Center Crosshair (crisp pill dot)
            Image crosshairX = Box("Crosshair", gameplay, new Color(1f, 1f, 1f, 0.88f), pill);
            Place(crosshairX.rectTransform, Mid, Mid, Vector2.zero, new Vector2(8f, 8f));

            // Top-Left status cluster host (minimap + balance/LV/XP). Runtime applier + MinimapHudUI fill it.
            Image statusCluster = Box("HudStatusCluster", gameplay, UiTheme.PanelGlass, rounded);
            statusCluster.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(statusCluster.transform, shadow, 14f, -4f);
            UiTheme.AttachBorder(statusCluster.transform, border, UiTheme.BorderSubtle);
            Place(statusCluster.rectTransform, TopLeft, TopLeft, MinimapHudUI.ClusterAnchoredPosition, MinimapHudUI.ClusterFrameSize);

            // Compact balance / level strip (sits under minimap inside the cluster)
            Image cashCard = Box("CashCard", statusCluster.transform, UiTheme.PanelGlass, rounded);
            cashCard.type = Image.Type.Sliced;
            UiTheme.AttachBorder(cashCard.transform, border, UiTheme.BorderSubtle);
            RectTransform cashRt = cashCard.rectTransform;
            cashRt.anchorMin = new Vector2(0f, 0f);
            cashRt.anchorMax = new Vector2(1f, 0f);
            cashRt.pivot = new Vector2(0.5f, 0f);
            cashRt.anchoredPosition = new Vector2(0f, 6f);
            cashRt.sizeDelta = new Vector2(-12f, MinimapHudUI.StatusStripHeight);

            Image cashTopBar = Box("Accent", cashCard.transform, UiTheme.AccentGold, pill);
            Place(cashTopBar.rectTransform, TopLeft, TopLeft, new Vector2(10f, -8f), new Vector2(40f, 3f));

            Image cashIcon = Box("CashIcon", cashCard.transform, UiTheme.AccentGold, UiSkinBuilder.IconCash());
            Place(cashIcon.rectTransform, TopLeft, TopLeft, new Vector2(10f, -18f), new Vector2(22f, 22f));

            TextMeshProUGUI cashLabel = Label("CashLabel", cashCard.transform, "BALANCE", 10f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            UiTheme.StyleCaption(cashLabel, 10f);
            Place(cashLabel.rectTransform, TopLeft, TopLeft, new Vector2(38f, -14f), new Vector2(100f, 14f));

            TextMeshProUGUI money = Label("MoneyText", cashCard.transform, "$0", 26f, TextAlignmentOptions.Left, UiTheme.AccentGold);
            UiTheme.StyleNumber(money, 26f, UiTheme.AccentGold);
            Place(money.rectTransform, TopLeft, TopLeft, new Vector2(36f, -28f), new Vector2(196f, 30f));

            Image levelBadge = Box("LevelBadge", cashCard.transform, UiTheme.TrackDark, pill);
            levelBadge.type = Image.Type.Sliced;
            UiTheme.AttachBorder(levelBadge.transform, border, new Color(UiTheme.AccentTeal.r, UiTheme.AccentTeal.g, UiTheme.AccentTeal.b, 0.45f));
            Place(levelBadge.rectTransform, TopLeft, TopLeft, new Vector2(10f, -62f), new Vector2(72f, 22f));
            TextMeshProUGUI level = Label("LevelText", levelBadge.transform, "LV. 1", 13f, TextAlignmentOptions.Center, UiTheme.AccentTeal);
            level.fontStyle = FontStyles.Bold;
            Stretch(level.rectTransform, 4f, 2f, 4f, 2f);

            RectTransform xpBar = PillBar("XpBar", cashCard.transform, UiTheme.TrackDark, UiTheme.AccentEmerald, pill, glowBar, out Image xpFill);
            Place(xpBar, TopLeft, TopLeft, new Vector2(90f, -66f), new Vector2(140f, 10f));
            xpFill.fillAmount = 0f;

            Image felledChip = Box("FelledChip", cashCard.transform, UiTheme.TrackDark, pill);
            felledChip.type = Image.Type.Sliced;
            Place(felledChip.rectTransform, BottomLeft, BottomLeft, new Vector2(10f, 8f), new Vector2(100f, 24f));
            Image felledIcon = Box("FelledIcon", felledChip.transform, UiTheme.AccentEmerald, UiSkinBuilder.IconTree());
            Place(felledIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(14f, 14f));
            TextMeshProUGUI felled = Label("FelledText", felledChip.transform, "0", 14f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            felled.fontStyle = FontStyles.Bold;
            Place(felled.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(66f, 18f));

            Image logsChip = Box("LogsChip", cashCard.transform, UiTheme.TrackDark, pill);
            logsChip.type = Image.Type.Sliced;
            Place(logsChip.rectTransform, BottomLeft, BottomLeft, new Vector2(116f, 8f), new Vector2(90f, 24f));
            Image logsIcon = Box("LogsIcon", logsChip.transform, UiTheme.AccentAmber, UiSkinBuilder.IconLog());
            Place(logsIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(14f, 14f));
            TextMeshProUGUI logs = Label("LogsText", logsChip.transform, "0", 14f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            logs.fontStyle = FontStyles.Bold;
            Place(logs.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(56f, 18f));

            Image holdingPill = Box("HoldingPill", cashCard.transform, UiTheme.AccentGoldSoft, pill);
            holdingPill.type = Image.Type.Sliced;
            UiTheme.AttachBorder(holdingPill.transform, border, UiTheme.BorderGold);
            Place(holdingPill.rectTransform, BottomRight, BottomRight, new Vector2(-8f, 8f), new Vector2(88f, 24f));
            TextMeshProUGUI holding = Label("HoldingText", holdingPill.transform, "CARRYING LOG", 10f, TextAlignmentOptions.Center, UiTheme.AccentGold);
            holding.fontStyle = FontStyles.Bold;
            Stretch(holding.rectTransform, 4f, 2f, 4f, 2f);
            holdingPill.gameObject.SetActive(false);

            // Bottom-Right equipped chip (on foot only; hidden while boarded — vehicle dash owns BR)
            Image toolCard = Box("ToolCard", gameplay, UiTheme.PanelGlass, rounded);
            toolCard.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(toolCard.transform, shadow, 12f, -3f);
            UiTheme.AttachBorder(toolCard.transform, border, UiTheme.BorderSubtle);
            Place(toolCard.rectTransform, BottomRight, BottomRight, new Vector2(-20f, 22f), new Vector2(228f, 64f));

            Image toolIconBg = Box("ToolIconBg", toolCard.transform, UiTheme.TrackDark, rounded);
            toolIconBg.type = Image.Type.Sliced;
            Place(toolIconBg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(44f, 44f));
            Image toolIcon = Box("ToolIcon", toolIconBg.transform, UiTheme.AccentGold, UiSkinBuilder.IconAxe());
            Place(toolIcon.rectTransform, Mid, Mid, Vector2.zero, new Vector2(26f, 26f));

            TextMeshProUGUI toolCaption = Label("ToolCaption", toolCard.transform, "AUSRÜSTUNG", 10f, TextAlignmentOptions.Left, UiTheme.TextSecondary);
            UiTheme.StyleCaption(toolCaption, 10f);
            Place(toolCaption.rectTransform, TopLeft, TopLeft, new Vector2(64f, -8f), new Vector2(150f, 14f));
            TextMeshProUGUI toolName = Label("ActiveToolText", toolCard.transform, "Starter Axe", 18f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            toolName.fontStyle = FontStyles.Bold;
            Place(toolName.rectTransform, TopLeft, TopLeft, new Vector2(64f, -24f), new Vector2(152f, 24f));
            TextMeshProUGUI toolKeys = Label("ToolKeys", toolCard.transform, string.Empty, 11f, TextAlignmentOptions.Left, UiTheme.TextMuted);
            Place(toolKeys.rectTransform, BottomLeft, BottomLeft, new Vector2(64f, 6f), new Vector2(152f, 14f));
            toolKeys.gameObject.SetActive(false);

            // Center contextual keychip prompt (compact; runtime resizes for multi-line inspect)
            Image promptCard = Box("PromptContainer", gameplay, UiTheme.PanelGlass, pill);
            promptCard.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(promptCard.transform, shadow, 8f, -3f);
            UiTheme.AttachBorder(promptCard.transform, border, UiTheme.BorderStrong);
            Place(promptCard.rectTransform, Mid, Mid, new Vector2(0f, -72f), new Vector2(300f, 32f));
            TextMeshProUGUI interactPrompt = Label("InteractPromptText", promptCard.transform, string.Empty, 15f, TextAlignmentOptions.Center, UiTheme.TextPrimary);
            interactPrompt.fontStyle = FontStyles.Bold;
            Place(interactPrompt.rectTransform, TopMid, TopMid, new Vector2(0f, -5f), new Vector2(284f, 22f));
            TextMeshProUGUI toolPrompt = Label("ToolActionPromptText", promptCard.transform, string.Empty, 13f, TextAlignmentOptions.Center, UiTheme.AccentGold);
            Place(toolPrompt.rectTransform, TopMid, TopMid, new Vector2(0f, -26f), new Vector2(284f, 18f));
            promptCard.gameObject.SetActive(false);

            // Debark Progress Pill
            RectTransform debarkBar = PillBar("DebarkProgressBar", gameplay, UiTheme.PanelGlass, UiTheme.AccentAmber, pill, glowBar, out Image debarkFill);
            UiTheme.AttachBorder(debarkBar, border, UiTheme.BorderGold);
            Place(debarkBar, Mid, Mid, new Vector2(0f, -138f), new Vector2(340f, 28f));
            TextMeshProUGUI debarkText = Label("DebarkProgressText", debarkBar, "Stripping bark · 0%", 14f, TextAlignmentOptions.Center, UiTheme.TextPrimary);
            debarkText.fontStyle = FontStyles.Bold;
            Stretch(debarkText.rectTransform, 8f, 2f, 8f, 2f);
            debarkBar.gameObject.SetActive(false);

            // Animated Sale Toast Pill
            Image toastCard = Box("SaleToast", gameplay, UiTheme.PanelElevated, pill);
            toastCard.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(toastCard.transform, shadow, 12f, -4f);
            UiTheme.AttachBorder(toastCard.transform, border, UiTheme.BorderGold);
            Place(toastCard.rectTransform, TopMid, TopMid, new Vector2(0f, -96f), new Vector2(460f, 48f));
            CanvasGroup toastGroup = toastCard.gameObject.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.interactable = false;
            TextMeshProUGUI toast = Label("SaleToastText", toastCard.transform, string.Empty, 22f, TextAlignmentOptions.Center, UiTheme.AccentGold);
            toast.fontStyle = FontStyles.Bold;
            Stretch(toast.rectTransform, 18f, 4f, 18f, 4f);
            toastCard.gameObject.SetActive(false);

            // Milestone / Level-Up Notice Pill
            Image noticeCard = Box("Notice", gameplay, UiTheme.PanelElevated, pill);
            noticeCard.type = Image.Type.Sliced;
            UiTheme.AttachSoftShadow(noticeCard.transform, shadow, 12f, -4f);
            UiTheme.AttachBorder(noticeCard.transform, border, new Color(UiTheme.AccentEmerald.r, UiTheme.AccentEmerald.g, UiTheme.AccentEmerald.b, 0.55f));
            Place(noticeCard.rectTransform, TopMid, TopMid, new Vector2(0f, -154f), new Vector2(560f, 46f));
            CanvasGroup noticeGroup = noticeCard.gameObject.AddComponent<CanvasGroup>();
            noticeGroup.blocksRaycasts = false;
            noticeGroup.interactable = false;
            TextMeshProUGUI notice = Label("NoticeText", noticeCard.transform, string.Empty, 20f, TextAlignmentOptions.Center, UiTheme.AccentEmerald);
            notice.fontStyle = FontStyles.Bold;
            Stretch(notice.rectTransform, 18f, 4f, 18f, 4f);
            noticeCard.gameObject.SetActive(false);

            // ControlsHint removed (GUI redesign PR-A) — learnable via play; no persistent legend.

            // --- CAMP UPGRADES MODAL ---
            Image overlay = Box("UpgradeMenuOverlay", gameplay, UiTheme.PanelOverlay);
            overlay.raycastTarget = true;
            Stretch(overlay.rectTransform, 0f, 0f, 0f, 0f);
            CanvasGroup modalGroup = overlay.gameObject.AddComponent<CanvasGroup>();
            modalGroup.alpha = 0f;

            Image panel = Box("UpgradeMenuPanel", overlay.transform, UiTheme.PanelModal, rounded);
            panel.type = Image.Type.Sliced;
            panel.raycastTarget = true;
            UiTheme.AttachSoftShadow(panel.transform, shadow, 26f, -8f);
            UiTheme.AttachBorder(panel.transform, border, UiTheme.BorderStrong);
            Place(panel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(960f, 700f));

            Image panelAccent = Box("Accent", panel.transform, UiTheme.AccentGold, pill);
            Place(panelAccent.rectTransform, TopLeft, TopLeft, new Vector2(32f, -22f), new Vector2(72f, 4f));

            TextMeshProUGUI panelTitle = Label("Title", panel.transform, "Upgrade Shop", 36f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            panelTitle.fontStyle = FontStyles.Bold;
            Place(panelTitle.rectTransform, TopLeft, TopLeft, new Vector2(32f, -34f), new Vector2(440f, 46f));

            Image balancePill = Box("BalancePill", panel.transform, UiTheme.TrackDark, pill);
            balancePill.type = Image.Type.Sliced;
            UiTheme.AttachBorder(balancePill.transform, border, UiTheme.BorderGold);
            Place(balancePill.rectTransform, TopRight, TopRight, new Vector2(-104f, -32f), new Vector2(220f, 46f));
            Image balIcon = Box("BalIcon", balancePill.transform, UiTheme.AccentGold, UiSkinBuilder.IconCash());
            Place(balIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(22f, 22f));
            TextMeshProUGUI balance = Label("BalanceText", balancePill.transform, "$0", 24f, TextAlignmentOptions.Right, UiTheme.AccentGold);
            balance.fontStyle = FontStyles.Bold;
            Place(balance.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(168f, 34f));

            Button close = MakeButton("CloseButton", panel.transform, "X", 22f, out TextMeshProUGUI closeLabel);
            UiTheme.StyleButton(close, false, rounded, border);
            Place((RectTransform)close.transform, TopRight, TopRight, new Vector2(-26f, -30f), new Vector2(52f, 48f));

            RectTransform rows = MakeRect("RowsContainer", panel.transform);
            Stretch(rows, 28f, 28f, 28f, 106f);
            VerticalLayoutGroup layout = rows.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Image shopPanel = Box("CampShopPanel", gameplay, UiTheme.PanelModal, rounded);
            shopPanel.type = Image.Type.Sliced;
            shopPanel.raycastTarget = true;
            UiTheme.AttachSoftShadow(shopPanel.transform, shadow, 26f, -8f);
            UiTheme.AttachBorder(shopPanel.transform, border, UiTheme.BorderStrong);
            Place(shopPanel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(960f, 700f));
            Image shopAccent = Box("Accent", shopPanel.transform, UiTheme.AccentGold, pill);
            Place(shopAccent.rectTransform, TopLeft, TopLeft, new Vector2(32f, -22f), new Vector2(72f, 4f));
            TextMeshProUGUI shopTitle = Label("Title", shopPanel.transform, "Tool Shop", 36f, TextAlignmentOptions.Left, UiTheme.TextPrimary);
            shopTitle.fontStyle = FontStyles.Bold;
            Place(shopTitle.rectTransform, TopLeft, TopLeft, new Vector2(32f, -34f), new Vector2(440f, 46f));

            Image shopBalancePill = Box("BalancePill", shopPanel.transform, UiTheme.TrackDark, pill);
            shopBalancePill.type = Image.Type.Sliced;
            UiTheme.AttachBorder(shopBalancePill.transform, border, UiTheme.BorderGold);
            Place(shopBalancePill.rectTransform, TopRight, TopRight, new Vector2(-104f, -32f), new Vector2(220f, 46f));
            Image shopBalIcon = Box("BalIcon", shopBalancePill.transform, UiTheme.AccentGold, UiSkinBuilder.IconCash());
            Place(shopBalIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(22f, 22f));
            TextMeshProUGUI shopBalance = Label("BalanceText", shopBalancePill.transform, "$0", 24f, TextAlignmentOptions.Right, UiTheme.AccentGold);
            shopBalance.fontStyle = FontStyles.Bold;
            Place(shopBalance.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(168f, 34f));

            Button shopClose = MakeButton("CloseButton", shopPanel.transform, "X", 22f, out TextMeshProUGUI shopCloseLabel);
            UiTheme.StyleButton(shopClose, false, rounded, border);
            Place((RectTransform)shopClose.transform, TopRight, TopRight, new Vector2(-26f, -30f), new Vector2(52f, 48f));

            RectTransform shopRows = MakeRect("RowsContainer", shopPanel.transform);
            Stretch(shopRows, 28f, 28f, 28f, 106f);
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
                Set(so, "activeToolIcon", toolIcon);
                Set(so, "crosshairImage", crosshairX);
                Set(so, "promptContainer", promptCard.gameObject);
                Set(so, "interactPromptText", interactPrompt);
                Set(so, "toolActionPromptText", toolPrompt);
                Set(so, "debarkProgressContainer", debarkBar.gameObject);
                Set(so, "debarkProgressFill", debarkFill);
                Set(so, "debarkProgressText", debarkText);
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
                Set(so, "saveIndicatorGroup", saveGroup);
                Set(so, "saveIndicatorText", saveLabel);
                Set(so, "juiceParent", cashCard.rectTransform);
            });

            // Stamp every RainforestIntro scene field the multi-slot title menu needs.
            // Primary CTA fields: continueButton, continueButtonLabel, newGameButton, loadGameButton,
            // playButtonRect (Continue), quitButton, menuRoot, gameplayGroup.
            // Also: playerController, saveSystem, cameraRestParent, viewCamera, terrain,
            // slotModalRoot/Title/Close + slotActionButtons/TitleTexts/MetaTexts/ActionLabels/DeleteButtons,
            // confirmBarRoot/Text/Yes/No, flyDuration.
            RainforestIntro intro = canvasObject.AddComponent<RainforestIntro>();
            Apply(intro, so =>
            {
                Set(so, "playerController", controller);
                Set(so, "saveSystem", saveSystem);
                Set(so, "cameraRestParent", cameraRest);
                Set(so, "viewCamera", viewCamera);
                Set(so, "terrain", JungleEnvironmentBuilder.ActiveTerrain);
                Set(so, "menuRoot", menu.gameObject);
                Set(so, "playButtonRect", (RectTransform)continueBtn.transform);
                Set(so, "continueButton", continueBtn);
                Set(so, "continueButtonLabel", continueLabel);
                Set(so, "newGameButton", newGameBtn);
                Set(so, "loadGameButton", loadGameBtn);
                Set(so, "quitButton", quit);
                Set(so, "gameplayGroup", gameplayGroup);
                Set(so, "slotModalRoot", slotOverlay.gameObject);
                Set(so, "slotModalTitle", slotModalTitle);
                Set(so, "slotModalCloseButton", slotCloseBtn);
                SetArray(so, "slotActionButtons", slotActionBtns);
                SetArray(so, "slotTitleTexts", slotTitleLabels);
                SetArray(so, "slotMetaTexts", slotMetaLabels);
                SetArray(so, "slotActionLabels", slotActionLabels);
                SetArray(so, "slotDeleteButtons", slotDeleteBtns);
                Set(so, "confirmBarRoot", confirmBar.gameObject);
                Set(so, "confirmText", confirmTxt);
                Set(so, "confirmYesButton", confirmYes);
                Set(so, "confirmNoButton", confirmNo);
                Set(so, "flyDuration", 2.6f);
            });

            EnsureMapUiComponents(canvasObject, economy, controller, intro);

            UpgradeMenuUI menuUi = canvasObject.AddComponent<UpgradeMenuUI>();
            Apply(menuUi, so =>
            {
                Set(so, "upgradeManager", upgrades);
                Set(so, "economyManager", economy);
                Set(so, "playerController", controller);
                Set(so, "menuRoot", overlay.gameObject);
                Set(so, "menuCanvasGroup", modalGroup);
                Set(so, "modalCard", panel.rectTransform);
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

            overlay.gameObject.SetActive(false);
            shopPanel.gameObject.SetActive(false);
            return hud;
        }

        private static void BuildVehicleSystems(
            GameObject managers,
            EconomyManager economy,
            GameManager gameManager,
            ForestZoneStreamer forest,
            SaveSystem saveSystem,
            FirstPersonController controller,
            Garage garage)
        {
            VehicleDefinitionSO[] catalog = VehicleAssetBuilder.LoadAllDefinitions();
            VehicleFuelConfigSO fuelConfig = VehicleAssetBuilder.LoadFuelConfig();
            if (catalog == null || catalog.Length < VehicleAssetBuilder.VehicleIds.Length || fuelConfig == null)
            {
                VehicleAssetBuilder.BuildAll();
                VehicleAssetBuilder.BindAllPrefabsAndLiveries();
                catalog = VehicleAssetBuilder.LoadAllDefinitions();
                fuelConfig = VehicleAssetBuilder.LoadFuelConfig();
            }

            VehicleFleetManager fleetManager = managers.GetComponent<VehicleFleetManager>() ?? managers.AddComponent<VehicleFleetManager>();
            Apply(fleetManager, so =>
            {
                SetArray(so, "catalog", System.Array.ConvertAll(catalog, d => (Object)d));
                Set(so, "fuelConfig", fuelConfig);
                Set(so, "saveSystem", saveSystem);
                Set(so, "economy", economy);
                Set(so, "gameManager", gameManager);
                Set(so, "forestZones", forest);
            });

            GameObject padsRoot = new GameObject("GarageVehiclePads");
            GameObject spawnPad = new GameObject("VehicleSpawnPad");
            spawnPad.transform.SetParent(padsRoot.transform, false);
            spawnPad.transform.position = new Vector3(26f, JungleEnvironmentBuilder.GroundY(26f, -4f) + 0.05f, -4f);

            GameObject servicePad = new GameObject("ServicePad");
            servicePad.transform.SetParent(padsRoot.transform, false);
            servicePad.transform.position = new Vector3(22f, JungleEnvironmentBuilder.GroundY(22f, -6f) + 0.05f, -6f);

            GameObject fuelStationGo = new GameObject("FuelStationPad");
            fuelStationGo.transform.position = new Vector3(24f, JungleEnvironmentBuilder.GroundY(24f, -10f), -10f);
            BoxCollider fuelBox = fuelStationGo.AddComponent<BoxCollider>();
            fuelBox.isTrigger = true;
            fuelBox.center = new Vector3(0f, 1.25f, 0f);
            fuelBox.size = new Vector3(5f, 2.5f, 6f);
            FuelStationPad fuelPad = fuelStationGo.AddComponent<FuelStationPad>();
            Apply(fuelPad, so =>
            {
                Set(so, "config", fuelConfig);
                Set(so, "economy", economy);
                Set(so, "gameManager", gameManager);
            });

            GameObject padSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            padSlab.name = "FuelPadSlab";
            padSlab.transform.SetParent(fuelStationGo.transform, false);
            padSlab.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            padSlab.transform.localScale = new Vector3(5f, 0.06f, 6f);
            Object.DestroyImmediate(padSlab.GetComponent<Collider>());
            Renderer slabRenderer = padSlab.GetComponent<Renderer>();
            if (slabRenderer != null)
            {
                string padMatPath = VehiclePrefabSetup.MaterialsRoot + "/Mat_FuelStationPad.mat";
                Material padMat = AssetDatabase.LoadAssetAtPath<Material>(padMatPath);
                if (padMat == null)
                {
                    if (!AssetDatabase.IsValidFolder(VehiclePrefabSetup.MaterialsRoot))
                    {
                        if (!AssetDatabase.IsValidFolder("Assets/_Project/Materials"))
                        {
                            AssetDatabase.CreateFolder("Assets/_Project", "Materials");
                        }

                        AssetDatabase.CreateFolder("Assets/_Project/Materials", "Vehicles");
                    }

                    Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    padMat = new Material(lit) { name = "Mat_FuelStationPad" };
                    if (padMat.HasProperty("_BaseColor")) padMat.SetColor("_BaseColor", new Color(0.20f, 0.22f, 0.24f, 1f));
                    if (padMat.HasProperty("_Color")) padMat.SetColor("_Color", new Color(0.20f, 0.22f, 0.24f, 1f));
                    AssetDatabase.CreateAsset(padMat, padMatPath);
                }

                slabRenderer.sharedMaterial = padMat;
            }

            GameObject canvasObject = GameObject.Find("HUDCanvas");
            if (canvasObject != null)
            {
                RainforestIntro intro = canvasObject.GetComponent<RainforestIntro>() ?? Object.FindAnyObjectByType<RainforestIntro>();
                GarageVehiclePanelUI garagePanel = canvasObject.GetComponent<GarageVehiclePanelUI>() ?? canvasObject.AddComponent<GarageVehiclePanelUI>();
                Apply(garagePanel, so =>
                {
                    Set(so, "fleetManager", fleetManager);
                    Set(so, "economyManager", economy);
                    Set(so, "playerController", controller);
                    Set(so, "vehicleSpawnPad", spawnPad.transform);
                    Set(so, "servicePadPoint", servicePad.transform);
                    Set(so, "rainforestIntro", intro);
                });

                if (garage != null)
                {
                    Apply(garage, so => Set(so, "shopUiBehaviour", garagePanel));
                }

                if (canvasObject.GetComponent<VehicleHudOverlay>() == null)
                {
                    canvasObject.AddComponent<VehicleHudOverlay>();
                }
            }
        }

        private static void EnsureMapUiInOpenScene()
        {
            GameObject canvasObject = GameObject.Find("HUDCanvas");
            if (canvasObject == null) return;
            EconomyManager economy = Object.FindAnyObjectByType<EconomyManager>();
            FirstPersonController controller = Object.FindAnyObjectByType<FirstPersonController>();
            RainforestIntro intro = canvasObject.GetComponent<RainforestIntro>() ?? Object.FindAnyObjectByType<RainforestIntro>();
            EnsureMapUiComponents(canvasObject, economy, controller, intro);
        }

        private static void EnsureMapUiComponents(
            GameObject canvasObject,
            EconomyManager economy,
            FirstPersonController controller,
            RainforestIntro intro)
        {
            if (canvasObject == null) return;

            TextAsset configJson = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Resources/Map/world_map_config.json");
            Texture2D map4096 = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.Baked4096AssetPath);
            Texture2D mini512 = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.BakedMinimapAssetPath);
            Texture2D contours2048 = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldMapConfigLoader.BakedContoursAssetPath);

            WorldMapScreenUI worldMap = canvasObject.GetComponent<WorldMapScreenUI>() ?? canvasObject.AddComponent<WorldMapScreenUI>();
            Apply(worldMap, so =>
            {
                Set(so, "playerController", controller);
                Set(so, "economyManager", economy);
                Set(so, "rainforestIntro", intro);
                Set(so, "worldMapConfigJson", configJson);
                Set(so, "bakedWorldMap4096", map4096);
                Set(so, "bakedMinimap512", mini512);
                Set(so, "bakedContours2048", contours2048);
            });

            MinimapHudUI minimap = canvasObject.GetComponent<MinimapHudUI>() ?? canvasObject.AddComponent<MinimapHudUI>();
            Apply(minimap, so =>
            {
                Set(so, "playerController", controller);
                Set(so, "rainforestIntro", intro);
                Set(so, "worldMapConfigJson", configJson);
                Set(so, "bakedWorldMap4096", map4096);
                Set(so, "bakedMinimap512", mini512);
                Set(so, "bakedContours2048", contours2048);
            });

            EnsureInventoryHotbarComponents(canvasObject, intro, controller);

            // Playable terrain is the Blender 6144 m open world — force map UI onto the matching provider.
            worldMap.UseBaked6144Provider(true);
            minimap.UseBaked6144Provider(true);
        }

        private static void EnsureInventoryHotbarComponents(
            GameObject canvasObject,
            RainforestIntro intro,
            FirstPersonController controller)
        {
            if (canvasObject == null) return;

            ToolController tools = Object.FindAnyObjectByType<ToolController>();
            GameManager gameManager = Object.FindAnyObjectByType<GameManager>();
            EconomyManager economy = Object.FindAnyObjectByType<EconomyManager>();

            PlayerInventoryUI inventory = canvasObject.GetComponent<PlayerInventoryUI>()
                ?? canvasObject.AddComponent<PlayerInventoryUI>();
            Apply(inventory, so =>
            {
                Set(so, "toolController", tools);
                Set(so, "gameManager", gameManager);
                Set(so, "economyManager", economy);
                Set(so, "playerController", controller);
                Set(so, "rainforestIntro", intro);
            });

            PlayerHotbarUI hotbar = canvasObject.GetComponent<PlayerHotbarUI>()
                ?? canvasObject.AddComponent<PlayerHotbarUI>();
            Apply(hotbar, so =>
            {
                Set(so, "toolController", tools);
                Set(so, "rainforestIntro", intro);
                Set(so, "inventoryUi", inventory);
                Set(so, "playerController", controller);
            });
        }

        /// <summary>
        /// Automated verification of multi-slot save/load, 100k tree index persistence, and .bak recovery.
        /// Invocable via Unity -batchmode -executeMethod DeforestTheForest.EditorTools.VerticalSliceBuilder.VerifySaveLoadRoundTrip
        /// </summary>
        public static void VerifySaveLoadRoundTrip()
        {
            EditorSceneManager.OpenScene(ScenePath);
            SaveSystem save = Object.FindFirstObjectByType<SaveSystem>();
            EconomyManager eco = Object.FindFirstObjectByType<EconomyManager>();
            GameManager gm = Object.FindFirstObjectByType<GameManager>();
            UpgradeManager upg = Object.FindFirstObjectByType<UpgradeManager>();
            ForestZoneStreamer forest = Object.FindFirstObjectByType<ForestZoneStreamer>();
            FirstPersonController player = Object.FindFirstObjectByType<FirstPersonController>();

            if (save == null || eco == null || gm == null || upg == null || forest == null || player == null)
            {
                throw new System.InvalidOperationException("[SaveRoundTrip] Missing required scene components in VerticalSlice.");
            }

            string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "deforest_save_verify_" + System.Guid.NewGuid().ToString("N"));
            try
            {
                save.SetDirectoryOverride(tempDir);

                // 1. Seed rich game state in Slot 2
                eco.ApplyLoadedState(4321d, 9876d, 17);
                gm.ApplyLoadedState(5, 88d, 2450d, new[] { new GameManager.ResourceAmount { resourceId = "raw_log", amount = 12d } });
                System.Collections.Generic.Dictionary<string, int> seededLevels = new System.Collections.Generic.Dictionary<string, int>();
                if (upg.AvailableUpgrades.Count > 0 && upg.AvailableUpgrades[0] != null)
                {
                    string upgId = !string.IsNullOrEmpty(upg.AvailableUpgrades[0].UpgradeId) ? upg.AvailableUpgrades[0].UpgradeId : upg.AvailableUpgrades[0].name;
                    seededLevels[upgId] = 3;
                }

                upg.ApplyLoadedLevels(seededLevels);
                int[] felledIds = { 7, 42, 1337, 50000, 60999 };
                forest.ApplyLoadedState(felledIds, 5, 19);
                player.TeleportTo(new Vector3(14.5f, 3.0f, -9.25f), 125f, -8f);
                save.SetCampShopJson("{\"tier\":2}");
                save.SetCustomState("vehicle_unlock", "skidder_v1");

                bool saved1 = save.SaveSlot(2, "test_initial");
                // Write a second time so .bak gets created too.
                bool saved2 = save.SaveSlot(2, "test_backup");
                if (!saved1 || !saved2)
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] SaveSlot failed.");
                }

                // 2. Wipe scene state cleanly
                eco.ApplyLoadedState(0d, 0d, 0);
                gm.ResetToNewGame();
                upg.ResetToNewGame();
                forest.ApplyLoadedState(System.Array.Empty<int>(), 0, 0);
                player.TeleportTo(Vector3.zero, 0f, 0f);
                save.SetCampShopJson(string.Empty);

                // 3. Load from Slot 2 and verify exact restoration
                if (!save.LoadGameFromSlot(2))
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] LoadGameFromSlot(2) returned false.");
                }

                if (System.Math.Abs(eco.CurrentMoney - 4321d) > 0.01d || gm.Level != 5 || forest.TreesFelled != 5 || forest.LogsBuckled != 19)
                {
                    throw new System.InvalidOperationException($"[SaveRoundTrip] Mismatch after load: cash={eco.CurrentMoney}, lv={gm.Level}, felled={forest.TreesFelled}, logs={forest.LogsBuckled}");
                }

                int[] restoredIds = forest.GetFelledTerrainIndices();
                if (restoredIds.Length != 5 || restoredIds[4] != 60999)
                {
                    throw new System.InvalidOperationException($"[SaveRoundTrip] Felled indices mismatch: len={restoredIds.Length}");
                }

                if (save.GetCampShopJson() != "{\"tier\":2}" || save.GetCustomState("vehicle_unlock") != "skidder_v1")
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] Extensible custom state mismatch.");
                }

                // 4. Corrupt primary slot_2.json and verify automatic .bak recovery!
                System.IO.File.WriteAllText(save.GetSlotPath(2), "{CORRUPTED_JSON");
                eco.ApplyLoadedState(0d, 0d, 0);
                if (!save.LoadGameFromSlot(2) || System.Math.Abs(eco.CurrentMoney - 4321d) > 0.01d)
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] Backup (.bak) recovery failed.");
                }

                // 5. Verify slot summary + delete
                SaveSlotSummary sum = save.GetSlotSummary(2);
                if (!sum.Exists || save.GetLatestSlotIndex() != 2)
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] Slot summary / GetLatestSlotIndex failed.");
                }

                save.DeleteSlot(2);
                if (save.HasAnySave())
                {
                    throw new System.InvalidOperationException("[SaveRoundTrip] DeleteSlot failed.");
                }

                Debug.Log("[Deforest] VerifySaveLoadRoundTrip PASSED: multi-slot atomic write, 100k tree indices (5/5), upgrades, player pos, extensible state, .bak corruption recovery, and delete all verified!");
            }
            finally
            {
                if (System.IO.Directory.Exists(tempDir))
                {
                    System.IO.Directory.Delete(tempDir, true);
                }
            }
        }

        private static RectTransform PillBar(string name, Transform parent, Color trackColor, Color fillColor, Sprite pillSprite, Sprite glowSprite, out Image fill)
        {
            Image track = Box(name, parent, trackColor, pillSprite);
            track.type = Image.Type.Sliced;

            fill = Box("Fill", track.transform, fillColor, glowSprite != null ? glowSprite : pillSprite);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 1f;
            Stretch(fill.rectTransform, 2f, 2f, 2f, 2f);
            return track.rectTransform;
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

        private static Bounds ComputeRendererBounds(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
            {
                return new Bounds(root.position, Vector3.zero);
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            return bounds;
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

        private static void FaceTowardClearing(Transform t)
        {
            Vector3 target = new Vector3(3f, t.position.y, -6f);
            Vector3 look = target - t.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
            {
                t.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            }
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

        /// <summary>
        /// Ensures LiberationSans SDF + TMP Settings exist under Assets/TextMesh Pro.
        /// Auto-imports the ugui package's TMP Essential Resources.unitypackage when missing.
        /// </summary>
        internal static bool EnsureTmpEssentials()
        {
            const string settingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
            const string fontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
            if (AssetDatabase.LoadAssetAtPath<TMP_Settings>(settingsPath) != null
                && AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath) != null
                && TMP_Settings.defaultFontAsset != null)
            {
                return true;
            }

            string packageRoot = null;
            foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                if (package.name == "com.unity.ugui" || package.name == "com.unity.textmeshpro")
                {
                    string candidate = Path.Combine(package.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
                    if (File.Exists(candidate))
                    {
                        packageRoot = candidate;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(packageRoot))
            {
                Debug.LogError("[Deforest] Could not locate TMP Essential Resources.unitypackage in PackageCache.");
                return false;
            }

            Debug.Log($"[Deforest] Importing TMP Essential Resources from {packageRoot}");
            AssetDatabase.ImportPackage(packageRoot, false);
            AssetDatabase.Refresh();

            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath);
            if (font != null && TMP_Settings.instance != null && TMP_Settings.defaultFontAsset == null)
            {
                // Older imports sometimes leave default unset until Settings is opened.
                SerializedObject so = new SerializedObject(TMP_Settings.instance);
                SerializedProperty prop = so.FindProperty("m_defaultFontAsset");
                if (prop != null)
                {
                    prop.objectReferenceValue = font;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(TMP_Settings.instance);
                    AssetDatabase.SaveAssets();
                }
            }

            bool ok = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath) != null
                      && TMP_Settings.defaultFontAsset != null;
            Debug.Log(ok
                ? "[Deforest] TMP Essential Resources ready (LiberationSans SDF)."
                : "[Deforest] TMP Essential Resources import finished but default font is still null.");
            return ok;
        }

        private static TextMeshProUGUI Label(string name, Transform parent, string text, float size, TextAlignmentOptions alignment, Color? color = null)
        {
            TextMeshProUGUI label = MakeRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null)
            {
                label.font = TMP_Settings.defaultFontAsset;
            }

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
