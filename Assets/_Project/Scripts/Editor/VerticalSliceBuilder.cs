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
        private static ToolDefinition _axe, _spud;
        private static readonly List<UpgradeDefinition> Upgrades = new List<UpgradeDefinition>();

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
            GameObject spudModel = GetPrefab("Tools/VM_DebarkingSpud", BuildSpudModel);
            SetRefIfNull(_axe, "viewModelPrefab", axeModel);
            SetRefIfNull(_spud, "viewModelPrefab", spudModel);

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
            GameObject cedarTree = SavePrefab("TreesAndLogs/ChopTree_JungleCedar", () => BuildTree("ChopTree_JungleCedar", _cedar, cedarVisual, 6.6f));
            GameObject mahoganyTree = SavePrefab("TreesAndLogs/ChopTree_Mahogany", () => BuildTree("ChopTree_Mahogany", _mahogany, mahoganyVisual, 8.8f));
            GameObject rowPrefab = GetPrefab("UI/UpgradeRowUI", BuildUpgradeRow);
            GameObject popupPrefab = GetPrefab("UI/WorldSpaceFeedbackText", BuildFeedbackText);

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
                BuildScene(cedarTree, mahoganyTree, rowPrefab.GetComponent<UpgradeRowUI>(), popupPrefab.GetComponent<WorldSpaceFeedbackText>());
                EditorSceneManager.SaveScene(workScene, ScenePath);
                _created++;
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
                Root + "/Data/Machines", Root + "/Data/Vehicles", Root + "/Data/Recipes",
                Root + "/Data/Terrain", Root + "/Materials", Root + "/Prefabs", Root + "/Prefabs/Tools", Root + "/Prefabs/TreesAndLogs", Root + "/Prefabs/UI", Root + "/Prefabs/Environment", Root + "/Prefabs/Environment/Meshes",
                Root + "/Scenes"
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

            _axe = GetAsset<ToolDefinition>("Data/Tools/ToolDef_StarterAxe", so =>
            {
                Set(so, "toolId", "starter_axe");
                Set(so, "displayName", "Starter Axe");
                Set(so, "category", (int)ToolCategory.Axe);
                Set(so, "toolTier", 1);
                Set(so, "basePower", 15f);
                Set(so, "baseSwingCooldown", 0.6f);
                Set(so, "hitDelaySeconds", 0.14f);
                Set(so, "hitRange", 3.2f);
                Set(so, "hitSphereRadius", 0.15f);
                Set(so, "staminaCost", 6f);
                Set(so, "cameraImpulseStrength", 0.08f);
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
                GetAsset<VehicleDefinition>("Data/Vehicles/" + file, so =>
                {
                    Set(so, "vehicleId", seed.VehicleId);
                    Set(so, "displayName", seed.DisplayName);
                    Set(so, "description", seed.Description);
                    Set(so, "basePurchaseCost", seed.BasePurchaseCost);
                    Set(so, "costGrowthFactor", ProgressionFormulas.VehicleMachineBayGrowthFactor);
                    Set(so, "workDurationSeconds", seed.WorkDurationSeconds);
                    Set(so, "unloadDurationSeconds", seed.UnloadDurationSeconds);
                    Set(so, "cargoCapacity", seed.CargoCapacity);
                    Set(so, "moveSpeed", seed.MoveSpeed);
                });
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

        private static GameObject BuildAxeModel()
        {
            GameObject root = new GameObject("VM_StarterAxe");
            Prim(PrimitiveType.Cube, "Handle", root.transform, Vector3.zero, new Vector3(0.06f, 0.6f, 0.06f), _mHandle, false);
            Prim(PrimitiveType.Cube, "Head", root.transform, new Vector3(0.09f, 0.26f, 0f), new Vector3(0.22f, 0.14f, 0.04f), _mMetal, false);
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
            Image background = Box("UpgradeRowUI", null, new Color(0.12f, 0.16f, 0.12f, 1f));
            background.gameObject.AddComponent<LayoutElement>().preferredHeight = 92f;
            Transform row = background.transform;

            TextMeshProUGUI title = Label("TitleText", row, "Upgrade", 28f, TextAlignmentOptions.Left);
            Place(title.rectTransform, TopLeft, TopLeft, new Vector2(20f, -10f), new Vector2(480f, 34f));
            TextMeshProUGUI description = Label("DescriptionText", row, "Description", 18f, TextAlignmentOptions.TopLeft, new Color(0.8f, 0.8f, 0.8f));
            Place(description.rectTransform, TopLeft, TopLeft, new Vector2(20f, -46f), new Vector2(520f, 40f));
            TextMeshProUGUI level = Label("LevelText", row, "Lv. 0", 22f, TextAlignmentOptions.Right);
            Place(level.rectTransform, TopRight, TopRight, new Vector2(-200f, -12f), new Vector2(160f, 30f));

            Button buy = MakeButton("BuyButton", row, "$0", 26f, out TextMeshProUGUI cost);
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

        private static void BuildScene(GameObject cedarTree, GameObject mahoganyTree, UpgradeRowUI rowPrefab, WorldSpaceFeedbackText popupPrefab)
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
            });
            Apply(audioListener, so => Set(so, "audioChannel", _channel));
            Apply(popups, so =>
            {
                Set(so, "economyManager", economy);
                Set(so, "feedbackPrefab", popupPrefab);
            });

            BuildSellZone(economy, upgrades);

            GameObject player = BuildPlayer(upgrades, out FirstPersonController controller, out PlayerInteractionController interaction,
                out PlayerCarryController carry, out ToolController tools);

            BuildHud(rowPrefab, economy, upgrades, controller, interaction, carry, tools);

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

        private static void BuildSellZone(EconomyManager economy, UpgradeManager upgrades)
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
        }

        private static GameObject BuildPlayer(UpgradeManager upgrades, out FirstPersonController controller, out PlayerInteractionController interaction,
            out PlayerCarryController carry, out ToolController tools)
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
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 600f;
            cameraObject.AddComponent<AudioListener>();

            Transform holdAnchor = Child("HoldAnchor", shake, new Vector3(0.3f, -0.5f, 1.7f));
            holdAnchor.localRotation = Quaternion.Euler(80f, 0f, 0f);
            Transform rigTransform = Child("ToolRig", shake, new Vector3(0.32f, -0.28f, 0.55f));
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
                Set(so, "interactRange", 3.5f);
                Set(so, "interactionLayerMask", interactMask);
            });
            Apply(toolController, so =>
            {
                SetArray(so, "unlockedTools", _axe, _spud);
                Set(so, "cameraTransform", cameraObject.transform);
                Set(so, "toolHitMask", toolMask);
                Set(so, "toolRig", rig);
                Set(so, "playerController", fpc);
                Set(so, "carryController", carryController);
                Set(so, "upgradeManager", upgrades);
                Set(so, "audioChannel", _channel);
            });

            SetLayer(player, _layerPlayer);
            return player;
        }

        private static void BuildHud(UpgradeRowUI rowPrefab, EconomyManager economy, UpgradeManager upgrades, FirstPersonController controller,
            PlayerInteractionController interaction, PlayerCarryController carry, ToolController tools)
        {
            GameObject canvasObject = new GameObject("HUDCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Transform canvas = canvasObject.transform;

            Image crosshair = Box("Crosshair", canvas, new Color(1f, 1f, 1f, 0.85f));
            Place(crosshair.rectTransform, Mid, Mid, Vector2.zero, new Vector2(6f, 6f));

            TextMeshProUGUI money = Label("MoneyText", canvas, "$0", 56f, TextAlignmentOptions.Left);
            money.fontStyle = FontStyles.Bold;
            Place(money.rectTransform, TopLeft, TopLeft, new Vector2(30f, -24f), new Vector2(500f, 70f));

            TextMeshProUGUI toolName = Label("ActiveToolText", canvas, "Tool", 32f, TextAlignmentOptions.Right);
            Place(toolName.rectTransform, BottomRight, BottomRight, new Vector2(-30f, 30f), new Vector2(500f, 50f));

            TextMeshProUGUI toast = Label("SaleToastText", canvas, string.Empty, 40f, TextAlignmentOptions.Center, new Color(0.4f, 1f, 0.45f));
            Place(toast.rectTransform, TopMid, TopMid, new Vector2(0f, -30f), new Vector2(800f, 60f));

            TextMeshProUGUI hint = Label("ControlsHint", canvas, "WASD move  |  Shift sprint  |  1/2 tools  |  LMB use  |  E pick up/drop  |  RMB toss  |  Tab upgrades", 20f,
                TextAlignmentOptions.Center, new Color(1f, 1f, 1f, 0.7f));
            Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(1400f, 30f));

            RectTransform prompts = MakeRect("PromptContainer", canvas);
            Place(prompts, Mid, TopMid, new Vector2(0f, -40f), new Vector2(800f, 90f));
            TextMeshProUGUI interactPrompt = Label("InteractPromptText", prompts, string.Empty, 28f, TextAlignmentOptions.Center);
            Place(interactPrompt.rectTransform, TopMid, TopMid, Vector2.zero, new Vector2(800f, 40f));
            TextMeshProUGUI toolPrompt = Label("ToolActionPromptText", prompts, string.Empty, 28f, TextAlignmentOptions.Center, new Color(1f, 0.85f, 0.25f));
            Place(toolPrompt.rectTransform, TopMid, TopMid, new Vector2(0f, -44f), new Vector2(800f, 40f));

            RectTransform debarkBar = Bar("DebarkProgressBar", canvas, new Color(0f, 0f, 0f, 0.6f), new Color(0.95f, 0.75f, 0.3f), out Image debarkFill);
            Place(debarkBar, Mid, Mid, new Vector2(0f, -170f), new Vector2(360f, 30f));
            TextMeshProUGUI debarkText = Label("DebarkProgressText", debarkBar, "Debarking 0%", 20f, TextAlignmentOptions.Center);
            Stretch(debarkText.rectTransform, 0f, 0f, 0f, 0f);

            RectTransform staminaBar = Bar("StaminaBar", canvas, new Color(0f, 0f, 0f, 0.6f), new Color(0.3f, 0.8f, 0.4f), out Image staminaFill);
            Place(staminaBar, BottomLeft, BottomLeft, new Vector2(30f, 30f), new Vector2(320f, 18f));

            Image panel = Box("UpgradeMenuPanel", canvas, new Color(0.05f, 0.08f, 0.06f, 0.94f), UiSprite());
            panel.type = Image.Type.Sliced;
            panel.raycastTarget = true;
            Place(panel.rectTransform, Mid, Mid, Vector2.zero, new Vector2(920f, 660f));
            TextMeshProUGUI panelTitle = Label("Title", panel.transform, "Upgrades", 40f, TextAlignmentOptions.Left);
            Place(panelTitle.rectTransform, TopLeft, TopLeft, new Vector2(24f, -18f), new Vector2(400f, 50f));
            TextMeshProUGUI balance = Label("BalanceText", panel.transform, "$0", 32f, TextAlignmentOptions.Right, new Color(0.4f, 1f, 0.45f));
            Place(balance.rectTransform, TopRight, TopRight, new Vector2(-100f, -24f), new Vector2(300f, 40f));
            Button close = MakeButton("CloseButton", panel.transform, "X", 28f, out TextMeshProUGUI _);
            Place((RectTransform)close.transform, TopRight, TopRight, new Vector2(-20f, -20f), new Vector2(60f, 50f));

            RectTransform rows = MakeRect("RowsContainer", panel.transform);
            Stretch(rows, 24f, 24f, 24f, 100f);
            VerticalLayoutGroup layout = rows.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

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
                Set(so, "crosshairImage", crosshair);
                Set(so, "promptContainer", prompts.gameObject);
                Set(so, "interactPromptText", interactPrompt);
                Set(so, "toolActionPromptText", toolPrompt);
                Set(so, "debarkProgressContainer", debarkBar.gameObject);
                Set(so, "debarkProgressFill", debarkFill);
                Set(so, "debarkProgressText", debarkText);
                Set(so, "staminaFillImage", staminaFill);
                Set(so, "saleToastText", toast);
            });

            UpgradeMenuUI menu = canvasObject.AddComponent<UpgradeMenuUI>();
            Apply(menu, so =>
            {
                Set(so, "upgradeManager", upgrades);
                Set(so, "economyManager", economy);
                Set(so, "playerController", controller);
                Set(so, "menuRoot", panel.gameObject);
                Set(so, "rowsContainer", rows);
                Set(so, "rowPrefab", rowPrefab);
                Set(so, "balanceText", balance);
                Set(so, "closeButton", close);
            });

            panel.gameObject.SetActive(false);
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
