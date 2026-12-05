using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.Rendering;

namespace DeforestTheForest.EditorTools
{
    internal static class JungleEnvironmentBuilder
    {
        public const string TerrainObjectName = "JungleTerrain";
        public const string SceneStamp = "JungleBuild_v23_BlenderOpenWorld6144";
        private const string MeshFolder = VerticalSliceBuilder.Root + "/Prefabs/Environment/Meshes";

        private const string ArtRoot = VerticalSliceBuilder.Root + "/Art";
        private const string ModelFolder = ArtRoot + "/Models/Kenney/";
        private const string QuaterniusFolder = ArtRoot + "/Models/Quaternius/";
        private const string LowPolyFolder = ArtRoot + "/Trees/LowPoly/";
        private const string GroundLowPolyFolder = ArtRoot + "/Environment/Ground/";
        private const string ShopsLowPolyFolder = ArtRoot + "/Environment/Shops/";
        private const string QuaterniusTextureFolder = ArtRoot + "/Textures/Quaternius/";
        private const string GroundTextureFolder = ArtRoot + "/Textures/Ground/";
        private const string CookiePath = ArtRoot + "/Textures/Lighting/Cookie_ForestDapple.png";
        private const string TerrainDataPath = VerticalSliceBuilder.Root + "/Data/Terrain/JungleTerrainData.asset";
        private const string SkyboxPath = VerticalSliceBuilder.Root + "/Materials/Mat_RainforestSky.mat";

        private const float TerrainSize = BlenderOpenWorldTerrainBuilder.MapSize;
        private const float TerrainHeight = BlenderOpenWorldTerrainBuilder.HeightRange;
        private const float BaseOffset = BlenderOpenWorldTerrainBuilder.BaseOffset;
        private const int HeightmapResolution = BlenderOpenWorldTerrainBuilder.HeightResolution;
        private const int AlphamapResolution = BlenderOpenWorldTerrainBuilder.AlphamapResolution;

        private const float ClearingFlatRadius = 28f;
        private const float ClearingBlendRadius = 78f;
        private static readonly Vector2 ClearingCenter = new Vector2(3f, -6f);

        // Starter house hub (Tripo "Trade & Supply"): prefab origin = footprint centre, yaw 0 (open front faces -Z).
        public static readonly Vector3 StarterHouseXz = new Vector3(-6f, 0f, 4f);
        public const float StarterHouseFloorPad = 1.0f;
        private const float HouseLocalMinX = -12.4f;
        private const float HouseLocalMaxX = 7.4f;
        private const float HouseLocalMinZ = -10f;
        private const float HouseLocalMaxZ = 10.5f;

        private static readonly Vector2[] ForestRoad =
        {
            new Vector2(-4.5f, -3f), new Vector2(-8f, -12f), new Vector2(-16f, -26f), new Vector2(-28f, -44f),
            new Vector2(-44f, -66f), new Vector2(-70f, -100f), new Vector2(-100f, -140f)
        };

        // Legacy ring kept for undergrowth clearance only; tool/upgrade shops now live inside the starter house.
        public static readonly Vector3 ShopToolXz = new Vector3(-16f, 0f, -4f);
        public static readonly Vector3 ShopCampXz = new Vector3(-10f, 0f, 8f);
        public static readonly Vector3 ShopIndustryXz = new Vector3(6f, 0f, 14f);
        public static readonly Vector3 ShopGarageXz = new Vector3(18f, 0f, -6f);
        public static readonly Vector3 ShopSellWagonXz = new Vector3(10f, 0f, 4f);
        public static readonly Vector3 ShopSellBoothXz = new Vector3(14f, 0f, 7f);
        public static readonly Vector3 UpgradeAxeXz = new Vector3(-14f, 0f, -14f);
        public static readonly Vector3 UpgradeSpudXz = new Vector3(-11f, 0f, -14f);
        public static readonly Vector3 UpgradeTimberXz = new Vector3(-8f, 0f, -14f);

        private const int UndergrowthTarget = 7800;
        private const float UndergrowthRadius = 210f;

        private static Material _leafDeep, _leafMid, _leafBright, _leafDark;
        private static Material _bark, _barkDark, _woodInner, _dirt, _shroomRed, _shroomTan, _rock;
        private static Terrain _terrain;

        private struct TreeSpec
        {
            public string Model;
            public Material Leaf;
            public float MinHeight;
            public float MaxHeight;
            public float Gap;
            /// <summary>Relative pick weight for seedable scatter (higher = more common).</summary>
            public float Weight;
            public bool Deciduous;
        }

        private struct PropSpec
        {
            public string Model;
            public Material Leaf;
            public float MinHeight;
            public float MaxHeight;
            public float Weight;
            public bool Solid;
            public bool Upright;
        }

        public static void Prepare()
        {
            _leafDeep = EnvMaterial("Mat_LeafDeep", new Color(0.06f, 0.30f, 0.10f));
            _leafMid = EnvMaterial("Mat_LeafMid", new Color(0.13f, 0.40f, 0.12f));
            _leafBright = EnvMaterial("Mat_LeafBright", new Color(0.22f, 0.46f, 0.10f));
            _leafDark = EnvMaterial("Mat_LeafDark", new Color(0.04f, 0.20f, 0.08f));
            _bark = EnvMaterial("Mat_TrunkBark", new Color(0.26f, 0.18f, 0.11f));
            _barkDark = EnvMaterial("Mat_TrunkBarkDark", new Color(0.18f, 0.12f, 0.08f));
            _woodInner = EnvMaterial("Mat_WoodInner", new Color(0.62f, 0.47f, 0.30f));
            _dirt = EnvMaterial("Mat_PropDirt", new Color(0.24f, 0.17f, 0.10f));
            _shroomRed = EnvMaterial("Mat_ShroomRed", new Color(0.62f, 0.14f, 0.12f));
            _shroomTan = EnvMaterial("Mat_ShroomTan", new Color(0.70f, 0.52f, 0.36f));
            _rock = EnvMaterial("Mat_PropRock", new Color(0.30f, 0.31f, 0.30f));

            ConfigureTexture(GroundTextureFolder + "Ground037_1K-JPG_NormalGL.jpg", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "Moss002_1K-JPG_NormalGL.jpg", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "Ground071_1K-JPG_NormalGL.jpg", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "Rock030_1K-JPG_NormalGL.jpg", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_Grass_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_GrassDark_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_Dirt_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_Path_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_Rock_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_SwampPeat_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_Riverbed_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(GroundTextureFolder + "LP_CharredAsh_N.png", TextureImporterType.NormalMap);
            ConfigureTexture(ArtRoot + "/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg", TextureImporterType.NormalMap);
            ConfigureTexture(CookiePath, TextureImporterType.Cookie);
            PaintTrunks();
            PrepareForestFloorTextures();
            PrepareLowPolyGroundTextures();
            PrepareGroundCover();
            PrepareCanopyTextures();
        }

        public static Material TrunkBark => _bark;

        public static void RebuildEnvironmentPrefabs()
        {
            TreeSpec[] trees = BuildTreeSpecs();
            for (int i = 0; i < trees.Length; i++)
            {
                TreeSpec spec = trees[i];
                string name = "BgTree_" + spec.Model;
                VerticalSliceBuilder.SavePrefab("Environment/" + name, () => BuildWrapper(name, spec.Model, spec.Leaf, ColliderKind.TrunkCapsule));
            }

            PropSpec[] props = BuildPropSpecs();
            for (int i = 0; i < props.Length; i++)
            {
                PropSpec spec = props[i];
                ColliderKind kind = spec.Solid ? ColliderKind.Box : ColliderKind.None;
                string name = "Prop_" + spec.Model;
                VerticalSliceBuilder.SavePrefab("Environment/" + name, () => BuildWrapper(name, spec.Model, spec.Leaf, kind));
            }

            VerticalSliceBuilder.SavePrefab("Environment/ChopVisual_tree_default", () => BuildWrapper("ChopVisual_tree_default", "Tree_LowPoly_Evergreen_Med", null, ColliderKind.None));
            VerticalSliceBuilder.SavePrefab("Environment/ChopVisual_tree_oak", () => BuildWrapper("ChopVisual_tree_oak", "Tree_LowPoly_Evergreen_Dark", null, ColliderKind.None));
            // Felled-tree stump: Kenney stump_round with bark/cut materials (not Stump_LowPoly —
            // that mesh kept Blender Outline / LP_Outline_Black slots that read as black blocks).
            // RemapRenderers must assign Mat_TrunkBark + Mat_WoodInner (correct 32-char GUIDs) —
            // a truncated WoodInner GUID paints the hexagonal cut face magenta/pink.
            VerticalSliceBuilder.SavePrefab("Environment/Stump_stump_round", () => BuildWrapper("Stump_stump_round", "stump_round", _leafMid, ColliderKind.None));
            VerticalSliceBuilder.SavePrefab("Environment/Prop_Stump_LowPoly", () => BuildWrapper("Prop_Stump_LowPoly", "Stump_LowPoly", null, ColliderKind.Box));
            VerticalSliceBuilder.SavePrefab("Environment/Prop_Rock_LowPoly", () => BuildWrapper("Prop_Rock_LowPoly", "Rock_LowPoly", null, ColliderKind.Box));
            VerticalSliceBuilder.SavePrefab("Environment/Ground_LowPoly_Clearing", BuildGroundLowPolyClearing);
            VerticalSliceBuilder.SavePrefab("Environment/Shop_Tool_LowPoly", () => BuildShopLowPoly("Shop_Tool_LowPoly"));
            VerticalSliceBuilder.SavePrefab("Environment/Shop_Camp_LowPoly", () => BuildShopLowPoly("Shop_Camp_LowPoly"));
            VerticalSliceBuilder.SavePrefab("Environment/Shop_Industry_LowPoly", () => BuildShopLowPoly("Shop_Industry_LowPoly"));
            VerticalSliceBuilder.SavePrefab("Environment/Shop_Garage_LowPoly", () => BuildShopLowPoly("Shop_Garage_LowPoly"));
            VerticalSliceBuilder.SavePrefab("Environment/Shop_SellBooth_LowPoly", () => BuildShopLowPoly("Shop_SellBooth_LowPoly"));

            // Per-variant chop visuals (unit-height) used by VerticalSliceBuilder chop prefabs.
            TreeSpec[] chopSpecs = BuildTreeSpecs();
            for (int i = 0; i < chopSpecs.Length; i++)
            {
                string model = chopSpecs[i].Model;
                string chopVisual = "ChopVisual_" + model;
                VerticalSliceBuilder.SavePrefab("Environment/" + chopVisual, () => BuildWrapper(chopVisual, model, null, ColliderKind.None));
            }
        }

        public static GameObject LoadEnvironmentPrefab(string prefabName)
        {
            string path = $"{VerticalSliceBuilder.Root}/Prefabs/Environment/{prefabName}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogError($"[Deforest] Missing environment prefab {path}. Run Build Vertical Slice again.");
            }

            return prefab;
        }

        public static void RefreshTerrainAsset()
        {
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (data == null)
            {
                data = new TerrainData();
                AssetDatabase.CreateAsset(data, TerrainDataPath);
            }

            WriteTerrainContents(data);
        }

        public static float GroundY(float x, float z)
        {
            if (_terrain == null)
            {
                return 0f;
            }

            return _terrain.SampleHeight(new Vector3(x, 0f, z)) + _terrain.transform.position.y;
        }

        public static void BuildTerrain()
        {
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (data == null)
            {
                RefreshTerrainAsset();
                data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            }

            GameObject terrainObject = Terrain.CreateTerrainGameObject(data);
            terrainObject.name = TerrainObjectName;
            terrainObject.transform.position = new Vector3(-TerrainSize * 0.5f, -BaseOffset, -TerrainSize * 0.5f);

            _terrain = terrainObject.GetComponent<Terrain>();
            _terrain.drawInstanced = true;
            _terrain.heightmapPixelError = 5f;
            _terrain.basemapDistance = 420f;
            _terrain.treeDistance = 900f;
            _terrain.treeBillboardDistance = 420f;
            _terrain.treeCrossFadeLength = 0f;
            _terrain.treeMaximumFullLODCount = 4500;
            _terrain.detailObjectDistance = 120f;
            _terrain.detailObjectDensity = 1f;
            DisableTerrainTreeColliders(terrainObject.GetComponent<TerrainCollider>());
        }

        // Tree prototypes carry trunk capsules for ForestZoneStreamer; the terrain must not turn all 100k into physics bodies.
        private static void DisableTerrainTreeColliders(TerrainCollider collider)
        {
            if (collider == null)
            {
                return;
            }

            SerializedObject so = new SerializedObject(collider);
            SerializedProperty flag = so.FindProperty("m_EnableTreeColliders");
            if (flag != null)
            {
                flag.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        public static bool TerrainTreeCollidersEnabled(TerrainCollider collider)
        {
            SerializedProperty flag = collider != null ? new SerializedObject(collider).FindProperty("m_EnableTreeColliders") : null;
            return flag != null && flag.boolValue;
        }

        public static void TunePlacedTerrain()
        {
            Terrain terrain = Object.FindFirstObjectByType<Terrain>();
            if (terrain == null)
            {
                return;
            }

            terrain.drawInstanced = true;
            terrain.heightmapPixelError = 5f;
            terrain.basemapDistance = 420f;
            terrain.treeDistance = 900f;
            terrain.treeBillboardDistance = 420f;
            terrain.treeCrossFadeLength = 0f;
            terrain.treeMaximumFullLODCount = 4500;
            terrain.detailObjectDistance = 120f;
            terrain.detailObjectDensity = 1f;
            DisableTerrainTreeColliders(terrain.GetComponent<TerrainCollider>());
            EditorUtility.SetDirty(terrain);
        }

        public static Terrain ActiveTerrain => _terrain;

        public static void ApplyAtmosphere(Light sun)
        {
            sun.color = new Color(1f, 0.92f, 0.76f);
            sun.intensity = 1.15f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.82f;
            sun.transform.rotation = Quaternion.Euler(58f, -28f, 0f);

            Texture2D cookie = AssetDatabase.LoadAssetAtPath<Texture2D>(CookiePath);
            if (cookie != null)
            {
                sun.cookie = cookie;
                sun.cookieSize2D = new Vector2(80f, 80f);
            }

            RenderSettings.sun = sun;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.58f, 0.72f, 0.84f);
            RenderSettings.fogStartDistance = 780f;
            RenderSettings.fogEndDistance = 2650f;
            RenderSettings.fogDensity = 0.004f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.52f, 0.44f);
            RenderSettings.ambientEquatorColor = new Color(0.20f, 0.28f, 0.18f);
            RenderSettings.ambientGroundColor = new Color(0.05f, 0.07f, 0.04f);

            Material sky = GetSkyboxMaterial();
            if (sky != null)
            {
                RenderSettings.skybox = sky;
            }

            DynamicGI.UpdateEnvironment();
        }

        public static void ScatterUndergrowth()
        {
            if (_terrain == null)
            {
                return;
            }

            PropSpec[] props = BuildPropSpecs();
            GameObject[] wrappers = new GameObject[props.Length];
            float totalWeight = 0f;
            for (int i = 0; i < props.Length; i++)
            {
                PropSpec spec = props[i];
                wrappers[i] = LoadEnvironmentPrefab("Prop_" + spec.Model);
                totalWeight += spec.Weight;
            }

            GameObject root = new GameObject("Undergrowth");
            const float cellSize = 16f;
            const float clutterCullMeters = 75f;
            const float propCullMeters = 125f;
            var cells = new Dictionary<long, (GameObject cellGo, GameObject clutterGo, GameObject propsGo)>();
            System.Random random = new System.Random(4711);
            int placed = 0;
            int attempts = 0;
            float half = TerrainSize * 0.5f;

            while (placed < UndergrowthTarget && attempts < UndergrowthTarget * 12)
            {
                attempts++;
                float x = Mathf.Lerp(-UndergrowthRadius, UndergrowthRadius, (float)random.NextDouble()) + ClearingCenter.x;
                float z = Mathf.Lerp(-UndergrowthRadius, UndergrowthRadius, (float)random.NextDouble()) + ClearingCenter.y;
                if (Mathf.Abs(x) > half - 2f || Mathf.Abs(z) > half - 2f)
                {
                    continue;
                }

                float distance = Vector2.Distance(new Vector2(x, z), ClearingCenter);
                if (distance > UndergrowthRadius || distance < 10f)
                {
                    continue;
                }

                // Keep clean pads around spawn and spaced shop ring.
                if (InStarterHouseArea(x, z, 5f) || ForestRoadDistance(x, z) < 3.2f ||
                    Vector2.Distance(new Vector2(x, z), new Vector2(ShopIndustryXz.x, ShopIndustryXz.z)) < 7f ||
                    Vector2.Distance(new Vector2(x, z), new Vector2(ShopGarageXz.x, ShopGarageXz.z)) < 7f ||
                    Vector2.Distance(new Vector2(x, z), new Vector2(ShopSellWagonXz.x, ShopSellWagonXz.z)) < 7f ||
                    Vector2.Distance(new Vector2(x, z), new Vector2(ShopSellBoothXz.x, ShopSellBoothXz.z)) < 5f ||
                    Vector2.Distance(new Vector2(x, z), new Vector2(UpgradeAxeXz.x, UpgradeAxeXz.z)) < 5f)
                {
                    continue;
                }

                float density = Mathf.Lerp(0.55f, 1f, Noise(x, z, 1f / 18f, 2, 5f));
                float nearClearing = Mathf.InverseLerp(10f, ClearingFlatRadius + 8f, distance);
                if ((float)random.NextDouble() > density * Mathf.Lerp(0.62f, 1f, nearClearing))
                {
                    continue;
                }

                int index = PickWeighted(props, totalWeight, (float)random.NextDouble());
                PropSpec spec = props[index];
                if (spec.Solid && distance < ClearingFlatRadius * 0.72f)
                {
                    continue;
                }

                float slope = _terrain.terrainData.GetSteepness((x + half) / TerrainSize, (z + half) / TerrainSize);
                if (slope > 48f || (spec.Solid && slope > 30f))
                {
                    continue;
                }

                float height = Mathf.Lerp(spec.MinHeight, spec.MaxHeight, (float)random.NextDouble());
                float wide = Mathf.Lerp(0.85f, 1.25f, (float)random.NextDouble());
                float yaw = (float)random.NextDouble() * 360f;
                float tilt = spec.Upright ? 0f : Mathf.Lerp(-6f, 6f, (float)random.NextDouble());

                if (wrappers[index] == null)
                {
                    continue;
                }

                int cx = Mathf.FloorToInt(x / cellSize);
                int cz = Mathf.FloorToInt(z / cellSize);
                long cellKey = ((long)cx << 32) ^ (uint)cz;
                if (!cells.TryGetValue(cellKey, out var bucket))
                {
                    GameObject cellGo = new GameObject($"UGCell_{cx}_{cz}");
                    cellGo.transform.SetParent(root.transform, false);
                    GameObjectUtility.SetStaticEditorFlags(cellGo, StaticEditorFlags.BatchingStatic);

                    GameObject clutterGo = new GameObject("Clutter");
                    clutterGo.transform.SetParent(cellGo.transform, false);
                    GameObjectUtility.SetStaticEditorFlags(clutterGo, StaticEditorFlags.BatchingStatic);

                    GameObject propsGo = new GameObject("Props");
                    propsGo.transform.SetParent(cellGo.transform, false);
                    GameObjectUtility.SetStaticEditorFlags(propsGo, StaticEditorFlags.BatchingStatic);

                    bucket = (cellGo, clutterGo, propsGo);
                    cells[cellKey] = bucket;
                }

                bool isBushOrSolid = spec.Solid || spec.Model.StartsWith("plant_bush", StringComparison.Ordinal);
                Transform parentBucket = isBushOrSolid ? bucket.propsGo.transform : bucket.clutterGo.transform;

                GameObject instance = Object.Instantiate(wrappers[index], parentBucket);
                instance.name = spec.Model;
                instance.transform.position = new Vector3(x, GroundY(x, z) - 0.03f, z);
                instance.transform.rotation = Quaternion.Euler(tilt, yaw, tilt * 0.5f);
                instance.transform.localScale = new Vector3(height * wide, height, height * wide);
                if (!spec.Solid)
                {
                    foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }

                MarkStatic(instance);
                placed++;
            }

            foreach (var bucket in cells.Values)
            {
                ConfigureUndergrowthLodBucket(bucket.clutterGo, clutterCullMeters);
                ConfigureUndergrowthLodBucket(bucket.propsGo, propCullMeters);
            }

            GameObjectUtility.SetStaticEditorFlags(root, StaticEditorFlags.BatchingStatic);
        }

        private static void ConfigureUndergrowthLodBucket(GameObject bucket, float cullDistanceMeters)
        {
            if (bucket == null)
            {
                return;
            }

            if (bucket.transform.childCount == 0)
            {
                Object.DestroyImmediate(bucket);
                return;
            }

            Renderer[] renderers = bucket.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            LODGroup group = bucket.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.None;
            group.SetLODs(new[] { new LOD(0.1f, renderers) });
            group.RecalculateBounds();
            float relative = Mathf.Clamp(group.size / (cullDistanceMeters * 1.1547f), 0.005f, 0.9f);
            group.SetLODs(new[] { new LOD(relative, renderers) });
        }

        private enum ColliderKind
        {
            None,
            TrunkCapsule,
            Box
        }

        private static PropSpec[] BuildPropSpecs()
        {
            return new[]
            {
                new PropSpec { Model = "plant_bushDetailed", Leaf = _leafMid, MinHeight = 0.9f, MaxHeight = 1.7f, Weight = 3.5f },
                new PropSpec { Model = "plant_bushLarge", Leaf = _leafDeep, MinHeight = 1.0f, MaxHeight = 2.0f, Weight = 2.4f },
                new PropSpec { Model = "plant_bush", Leaf = _leafMid, MinHeight = 0.7f, MaxHeight = 1.3f, Weight = 3.2f },
                new PropSpec { Model = "plant_flatTall", Leaf = _leafBright, MinHeight = 0.8f, MaxHeight = 1.6f, Weight = 6f },
                new PropSpec { Model = "plant_flatShort", Leaf = _leafMid, MinHeight = 0.5f, MaxHeight = 1.1f, Weight = 7f },
                new PropSpec { Model = "grass_large", Leaf = _leafBright, MinHeight = 0.5f, MaxHeight = 1.0f, Weight = 11f },
                new PropSpec { Model = "grass_leafsLarge", Leaf = _leafDeep, MinHeight = 0.4f, MaxHeight = 0.8f, Weight = 10f },
                new PropSpec { Model = "mushroom_redGroup", Leaf = _leafMid, MinHeight = 0.2f, MaxHeight = 0.4f, Weight = 2.2f, Upright = true },
                new PropSpec { Model = "mushroom_tanGroup", Leaf = _leafMid, MinHeight = 0.2f, MaxHeight = 0.4f, Weight = 2.2f, Upright = true },
                new PropSpec { Model = "rock_largeA", Leaf = _leafDark, MinHeight = 0.5f, MaxHeight = 0.9f, Weight = 2.0f, Solid = true, Upright = true },
                new PropSpec { Model = "rock_largeB", Leaf = _leafDark, MinHeight = 0.5f, MaxHeight = 0.9f, Weight = 2.0f, Solid = true, Upright = true },
                new PropSpec { Model = "rock_tallA", Leaf = _leafDark, MinHeight = 1.2f, MaxHeight = 2.2f, Weight = 0.7f, Solid = true, Upright = true },
                new PropSpec { Model = "log_large", Leaf = _leafMid, MinHeight = 0.4f, MaxHeight = 0.6f, Weight = 1.1f, Solid = true, Upright = true },
                new PropSpec { Model = "stump_oldTall", Leaf = _leafMid, MinHeight = 0.6f, MaxHeight = 1.0f, Weight = 0.7f, Solid = true, Upright = true },
                new PropSpec { Model = "stump_round", Leaf = _leafMid, MinHeight = 0.4f, MaxHeight = 0.7f, Weight = 0.9f, Solid = true, Upright = true }
            };
        }

        private static TreeSpec[] BuildTreeSpecs()
        {
            // Low-poly Blender pack: mostly medium evergreen, accents + sparse deciduous.
            return new[]
            {
                new TreeSpec { Model = "Tree_LowPoly_Evergreen_Tall", MinHeight = 14f, MaxHeight = 18f, Gap = 10f, Weight = 0.9f },
                new TreeSpec { Model = "Tree_LowPoly_Evergreen_Med", MinHeight = 10f, MaxHeight = 14f, Gap = 7.5f, Weight = 3.4f },
                new TreeSpec { Model = "Tree_LowPoly_Evergreen", MinHeight = 10f, MaxHeight = 13.5f, Gap = 7.5f, Weight = 2.8f },
                new TreeSpec { Model = "Tree_LowPoly_Evergreen_Short", MinHeight = 6f, MaxHeight = 9f, Gap = 5f, Weight = 1.6f },
                new TreeSpec { Model = "Tree_LowPoly_Evergreen_Dark", MinHeight = 10f, MaxHeight = 14f, Gap = 8f, Weight = 1.1f },
                new TreeSpec { Model = "Tree_LowPoly_Evergreen_YellowTint", MinHeight = 9.5f, MaxHeight = 13f, Gap = 8f, Weight = 0.9f },
                new TreeSpec { Model = "Tree_LowPoly_Deciduous_Orange", MinHeight = 8f, MaxHeight = 12f, Gap = 7f, Weight = 0.55f, Deciduous = true },
                new TreeSpec { Model = "Tree_LowPoly_Deciduous_Yellow", MinHeight = 8f, MaxHeight = 11.5f, Gap = 7f, Weight = 0.55f, Deciduous = true },
                new TreeSpec { Model = "Tree_LowPoly_Deciduous_Ochre", MinHeight = 7.5f, MaxHeight = 11f, Gap = 7f, Weight = 0.45f, Deciduous = true }
            };
        }

        /// <summary>Chop-tree prefab stem names matching <see cref="BuildTreeSpecs"/> order (for ForestZoneStreamer).</summary>
        public static string[] LowPolyChopPrefabNames()
        {
            TreeSpec[] specs = BuildTreeSpecs();
            string[] names = new string[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                names[i] = "ChopTree_" + specs[i].Model;
            }

            return names;
        }

        private static int PickWeighted(PropSpec[] props, float totalWeight, float roll)
        {
            float target = roll * totalWeight;
            float accumulated = 0f;
            for (int i = 0; i < props.Length; i++)
            {
                accumulated += props[i].Weight;
                if (target <= accumulated)
                {
                    return i;
                }
            }

            return props.Length - 1;
        }

        private static void WriteTerrainContents(TerrainData data)
        {
            // Prefer the Blender 6144 m open-world heightmap over the procedural 1400 m valley bake.
            BlenderOpenWorldTerrainBuilder.ApplyHeightmap(data, showProgress: true);

            ScatterTrees(data);

            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }

        private static float[,,] BuildSplatmap(TerrainData data)
        {
            float[,,] alpha = new float[AlphamapResolution, AlphamapResolution, 5];
            for (int zi = 0; zi < AlphamapResolution; zi++)
            {
                for (int xi = 0; xi < AlphamapResolution; xi++)
                {
                    float u = xi / (float)(AlphamapResolution - 1);
                    float v = zi / (float)(AlphamapResolution - 1);
                    float wx = -TerrainSize * 0.5f + u * TerrainSize;
                    float wz = -TerrainSize * 0.5f + v * TerrainSize;
                    float slope = data.GetSteepness(u, v);
                    float distance = Vector2.Distance(new Vector2(wx, wz), ClearingCenter);

                    float warpX = (Noise(wx, wz, 1f / 38f, 2, 13f) - 0.5f) * 14f;
                    float warpZ = (Noise(wx, wz, 1f / 38f, 2, 29f) - 0.5f) * 14f;
                    float sx = wx + warpX;
                    float sz = wz + warpZ;

                    float micro = Noise(wx, wz, 1f / 6.5f, 2, 143f);
                    float midNoise = Noise(sx, sz, 1f / 20f, 3, 71f);
                    float macroNoise = Noise(sx, sz, 1f / 54f, 3, 91f);
                    float rootNoise = Noise(sx, sz, 1f / 11f, 3, 211f);

                    float clearingInner = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius * 0.35f, ClearingFlatRadius * 0.95f, distance + warpX * 0.35f));
                    float clearingRing = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius * 0.55f, ClearingFlatRadius * 1.15f, distance))
                        * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius * 1.1f, ClearingFlatRadius + 24f, distance)));

                    float rock = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(21f, 36f, slope + (micro - 0.5f) * 6f));
                    float forestLoam = Mathf.Lerp(0.45f, 1.15f, macroNoise) * (1f - clearingInner * 0.35f) + clearingInner * 0.42f;
                    float moss = Mathf.SmoothStep(0.36f, 0.72f, midNoise * 0.75f + micro * 0.25f) * Mathf.Lerp(0.25f, 1.35f, 1f - clearingInner);
                    float meadow = clearingInner * Mathf.Lerp(0.55f, 1.05f, micro) + clearingRing * 0.85f + Mathf.SmoothStep(0.50f, 0.82f, Noise(sx, sz, 1f / 26f, 2, 317f)) * 0.55f;
                    float rootsMulch = Mathf.SmoothStep(0.46f, 0.78f, rootNoise * 0.72f + (1f - micro) * 0.28f) * Mathf.Lerp(0.35f, 1.15f, 1f - clearingInner * 0.6f) + clearingRing * 0.45f;

                    float w0 = Mathf.Max(0.05f, forestLoam);
                    float w1 = Mathf.Max(0f, moss);
                    float w2 = Mathf.Max(0f, meadow);
                    float w3 = Mathf.Max(0f, rootsMulch);
                    float w4 = rock * 3.8f;
                    float sum = w0 + w1 + w2 + w3 + w4;

                    float road = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.9f + micro * 0.8f, 3.6f + micro * 0.8f, ForestRoadDistance(wx, wz)));
                    float apron = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.85f, StarterHousePadWeight(wx, wz)));
                    float pathMix = Mathf.Clamp01(Mathf.Max(road * 0.92f, apron * 0.95f));
                    float keep = (1f - pathMix) / sum;

                    alpha[zi, xi, 0] = w0 * keep;
                    alpha[zi, xi, 1] = w1 * keep;
                    alpha[zi, xi, 2] = w2 * keep;
                    alpha[zi, xi, 3] = w3 * keep + pathMix;
                    alpha[zi, xi, 4] = w4 * keep;
                }
            }

            return alpha;
        }

        /// <summary>
        /// Dense low-poly forest for the 6144 m open world. Places trees heavily near Softwood Lowlands /
        /// starter clearing (where the player is), then a thinner canopy across the rest of the map.
        /// Does not depend on Tripo variants or WorldBiomeMap density (those under-filled the open world).
        /// </summary>
        public static int ScatterDenseOpenWorldForest(TerrainData data, float focusRadius = 900f)
        {
            if (data == null)
            {
                return 0;
            }

            TreeSpec[] specs = BuildTreeSpecs();
            TreePrototype[] prototypes = new TreePrototype[specs.Length];
            int missing = 0;
            for (int i = 0; i < specs.Length; i++)
            {
                string wrapperName = "BgTree_" + specs[i].Model;
                GameObject wrapper = LoadEnvironmentPrefab(wrapperName);
                if (wrapper == null)
                {
                    missing++;
                }

                prototypes[i] = new TreePrototype { prefab = wrapper, bendFactor = 0f };
            }

            if (missing == specs.Length)
            {
                Debug.LogError("[Deforest] No BgTree_* prefabs found — cannot scatter open-world forest.");
                return 0;
            }

            data.treePrototypes = prototypes;

            System.Random random = new System.Random(20261205);
            var instances = new List<TreeInstance>(80000);
            TreeSpacing spacing = new TreeSpacing(3.6f);

            // Dense ring around Softwood Lowlands / clearing — what the player actually sees.
            PlaceOpenWorldRing(data, instances, random, specs, spacing, ClearingCenter, focusRadius, step: 7.5f);
            PlaceOpenWorldRing(data, instances, random, specs, spacing, ClearingCenter, focusRadius * 0.55f, step: 5.5f);

            // Broader open-world canopy (thinner).
            PlaceOnGridWeighted(data, instances, random, specs, spacing, evergreenOnly: true, step: 18f);
            PlaceOnGridWeighted(data, instances, random, specs, spacing, evergreenOnly: false, step: 22f);

            data.SetTreeInstances(instances.ToArray(), true);
            ScatterGroundCover(data);
            Debug.Log($"[Deforest] Open-world forest: {instances.Count} terrain trees (focusRadius={focusRadius:0}m, missingPrefabs={missing}).");
            EditorUtility.SetDirty(data);
            return instances.Count;
        }

        private static void PlaceOpenWorldRing(
            TerrainData data,
            List<TreeInstance> instances,
            System.Random random,
            TreeSpec[] specs,
            TreeSpacing spacing,
            Vector2 center,
            float radius,
            float step)
        {
            float totalWeight = 0f;
            for (int i = 0; i < specs.Length; i++)
            {
                if (!specs[i].Deciduous)
                {
                    totalWeight += Mathf.Max(0.01f, specs[i].Weight);
                }
            }

            int cells = Mathf.Max(8, Mathf.FloorToInt((radius * 2f) / step));
            for (int cz = 0; cz < cells; cz++)
            {
                for (int cx = 0; cx < cells; cx++)
                {
                    if (instances.Count >= 90000)
                    {
                        return;
                    }

                    float wx = center.x - radius + (cx + 0.5f) * step;
                    float wz = center.y - radius + (cz + 0.5f) * step;
                    wx += ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                    wz += ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                    if (Vector2.Distance(new Vector2(wx, wz), center) > radius)
                    {
                        continue;
                    }

                    // Keep starter clearing open.
                    if (Vector2.Distance(new Vector2(wx, wz), ClearingCenter) < ClearingFlatRadius + 8f)
                    {
                        continue;
                    }

                    float worldY = data.GetHeight(
                        Mathf.RoundToInt(((wx + TerrainSize * 0.5f) / TerrainSize) * (data.heightmapResolution - 1)),
                        Mathf.RoundToInt(((wz + TerrainSize * 0.5f) / TerrainSize) * (data.heightmapResolution - 1))) - BaseOffset;
                    if (worldY < -2.5f)
                    {
                        continue;
                    }

                    int proto = PickTreeProto(specs, totalWeight, deciduousOnly: false, (float)random.NextDouble());
                    TryAddTree(data, instances, random, specs, spacing, proto, wx, wz);
                }
            }
        }

        private static void ScatterTrees(TerrainData data)
        {
            // Open-world extents: prefer dense low-poly canopy that does not depend on Tripo density sampling.
            if (TerrainSize >= 4000f)
            {
                ScatterDenseOpenWorldForest(data);
                return;
            }

            if (TreeForestScatter.TryScatter(data, TerrainSize, ClearingCenter, ClearingFlatRadius))
            {
                ScatterGroundCover(data);
                ScatterLowPolyDressing(data, new System.Random(1337));
                return;
            }

            TreeSpec[] specs = BuildTreeSpecs();
            TreePrototype[] prototypes = new TreePrototype[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                string wrapperName = "BgTree_" + specs[i].Model;
                GameObject wrapper = LoadEnvironmentPrefab(wrapperName);
                prototypes[i] = new TreePrototype { prefab = wrapper, bendFactor = 0f };
            }

            data.treePrototypes = prototypes;

            System.Random random = new System.Random(1337);
            List<TreeInstance> instances = new List<TreeInstance>(100000);
            TreeSpacing spacing = new TreeSpacing(4f);
            float evergreenWeight = 0f;
            float deciduousWeight = 0f;
            for (int i = 0; i < specs.Length; i++)
            {
                if (specs[i].Deciduous) deciduousWeight += Mathf.Max(0.01f, specs[i].Weight);
                else evergreenWeight += Mathf.Max(0.01f, specs[i].Weight);
            }

            // Dense evergreen canopy first, then understory fills, then sparse deciduous clusters.
            PlaceOnGridWeighted(data, instances, random, specs, spacing, evergreenOnly: true, step: 11f);
            PlaceOnGridWeighted(data, instances, random, specs, spacing, evergreenOnly: true, step: 7f);
            PlaceOnGridWeighted(data, instances, random, specs, spacing, evergreenOnly: false, step: 5.2f);
            PlaceDeciduousClusters(data, instances, random, specs, spacing, clusterCount: 48, treesPerCluster: 5);

            int guard = 0;
            while (instances.Count < 100000 && guard < 420000)
            {
                guard++;
                bool wantDeciduous = random.NextDouble() < 0.12;
                int proto = PickTreeProto(specs, wantDeciduous ? deciduousWeight : evergreenWeight, wantDeciduous, (float)random.NextDouble());
                float wx = Mathf.Lerp(-TerrainSize * 0.48f, TerrainSize * 0.48f, (float)random.NextDouble());
                float wz = Mathf.Lerp(-TerrainSize * 0.48f, TerrainSize * 0.48f, (float)random.NextDouble());
                TryAddTree(data, instances, random, specs, spacing, proto, wx, wz);
            }

            data.SetTreeInstances(instances.ToArray(), true);
            ScatterGroundCover(data);
            ScatterLowPolyDressing(data, random);
            Debug.Log($"[Deforest] Jungle terrain is {TerrainSize:0} m across with {instances.Count} background trees (low-poly pack).");
        }

        private static void PlaceOnGridWeighted(TerrainData data, List<TreeInstance> instances, System.Random random, TreeSpec[] specs, TreeSpacing spacing, bool evergreenOnly, float step)
        {
            float totalWeight = 0f;
            for (int i = 0; i < specs.Length; i++)
            {
                if (evergreenOnly && specs[i].Deciduous) continue;
                totalWeight += Mathf.Max(0.01f, specs[i].Weight);
            }

            int cells = Mathf.FloorToInt(TerrainSize / step);
            for (int cz = 0; cz < cells; cz++)
            {
                for (int cx = 0; cx < cells; cx++)
                {
                    if (instances.Count >= 100000)
                    {
                        return;
                    }

                    float wx = -TerrainSize * 0.5f + (cx + 0.5f) * step;
                    float wz = -TerrainSize * 0.5f + (cz + 0.5f) * step;
                    wx += ((float)random.NextDouble() - 0.5f) * step * 0.55f;
                    wz += ((float)random.NextDouble() - 0.5f) * step * 0.55f;
                    int proto = PickTreeProto(specs, totalWeight, deciduousOnly: !evergreenOnly && random.NextDouble() < 0.18, (float)random.NextDouble());
                    if (evergreenOnly && specs[proto].Deciduous)
                    {
                        proto = PickTreeProto(specs, totalWeight, deciduousOnly: false, (float)random.NextDouble());
                    }

                    TryAddTree(data, instances, random, specs, spacing, proto, wx, wz);
                }
            }
        }

        private static void PlaceDeciduousClusters(TerrainData data, List<TreeInstance> instances, System.Random random, TreeSpec[] specs, TreeSpacing spacing, int clusterCount, int treesPerCluster)
        {
            float deciduousWeight = 0f;
            for (int i = 0; i < specs.Length; i++)
            {
                if (specs[i].Deciduous) deciduousWeight += Mathf.Max(0.01f, specs[i].Weight);
            }

            if (deciduousWeight < 0.01f)
            {
                return;
            }

            for (int c = 0; c < clusterCount; c++)
            {
                float cx = Mathf.Lerp(-TerrainSize * 0.42f, TerrainSize * 0.42f, (float)random.NextDouble());
                float cz = Mathf.Lerp(-TerrainSize * 0.42f, TerrainSize * 0.42f, (float)random.NextDouble());
                if (Vector2.Distance(new Vector2(cx, cz), ClearingCenter) < ClearingFlatRadius + 18f)
                {
                    continue;
                }

                for (int t = 0; t < treesPerCluster; t++)
                {
                    if (instances.Count >= 100000)
                    {
                        return;
                    }

                    float wx = cx + ((float)random.NextDouble() - 0.5f) * 14f;
                    float wz = cz + ((float)random.NextDouble() - 0.5f) * 14f;
                    int proto = PickTreeProto(specs, deciduousWeight, deciduousOnly: true, (float)random.NextDouble());
                    TryAddTree(data, instances, random, specs, spacing, proto, wx, wz);
                }
            }
        }

        private static int PickTreeProto(TreeSpec[] specs, float totalWeight, bool deciduousOnly, float roll)
        {
            float target = roll * Mathf.Max(0.01f, totalWeight);
            float accumulated = 0f;
            int fallback = 0;
            for (int i = 0; i < specs.Length; i++)
            {
                if (deciduousOnly && !specs[i].Deciduous) continue;
                if (!deciduousOnly && specs[i].Deciduous) continue;
                fallback = i;
                accumulated += Mathf.Max(0.01f, specs[i].Weight);
                if (target <= accumulated)
                {
                    return i;
                }
            }

            return fallback;
        }

        private static void ScatterLowPolyDressing(TerrainData data, System.Random random)
        {
            // Detail-layer free dressing: bake a few stump/rock prototypes into treeInstances with tiny height as props.
            // Prefer dedicated prop scatter when tree slots are full — skip if already at cap.
            TreeInstance[] existing = data.treeInstances;
            if (existing != null && existing.Length >= 100000)
            {
                return;
            }
        }

        private static void TryAddTree(TerrainData data, List<TreeInstance> instances, System.Random random, TreeSpec[] specs, TreeSpacing spacing, int proto, float wx, float wz)
        {
            if (instances.Count >= 100000 || proto < 0 || proto >= specs.Length)
            {
                return;
            }

            float distance = Vector2.Distance(new Vector2(wx, wz), ClearingCenter);
            if (distance < ClearingFlatRadius + 6f || ForestRoadDistance(wx, wz) < 5f)
            {
                return;
            }

            float u = (wx + TerrainSize * 0.5f) / TerrainSize;
            float v = (wz + TerrainSize * 0.5f) / TerrainSize;
            if (u <= 0.012f || u >= 0.988f || v <= 0.012f || v >= 0.988f)
            {
                return;
            }

            if (data.GetSteepness(u, v) > 42f)
            {
                return;
            }

            if (!spacing.Fits(wx, wz, specs[proto].Gap))
            {
                return;
            }

            float height = Mathf.Lerp(specs[proto].MinHeight, specs[proto].MaxHeight, (float)random.NextDouble());
            float wide = height * Mathf.Lerp(0.92f, 1.06f, (float)random.NextDouble());
            instances.Add(new TreeInstance
            {
                position = new Vector3(u, 0f, v),
                prototypeIndex = proto,
                widthScale = wide,
                heightScale = height,
                rotation = (float)random.NextDouble() * Mathf.PI * 2f,
                color = Color.white,
                lightmapColor = Color.white
            });
            spacing.Add(wx, wz, specs[proto].Gap);
        }

        private static void PaintTrunks()
        {
            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Bark/Bark012_1K-JPG_Color.jpg");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg");
            if (albedo == null)
            {
                return;
            }

            Paint(_bark, albedo, normal, new Vector2(1.1f, 2.6f), 0.16f, new Color(0.72f, 0.64f, 0.52f));
            Paint(_barkDark, albedo, normal, new Vector2(1.3f, 3f), 0.1f, new Color(0.45f, 0.36f, 0.28f));
            Paint(_woodInner, albedo, null, new Vector2(1f, 1.6f), 0.22f, new Color(0.85f, 0.72f, 0.5f));
        }

        private static void Paint(Material material, Texture2D albedo, Texture2D normal, Vector2 scale, float smoothness, Color tint)
        {
            if (material == null)
            {
                return;
            }

            material.color = tint;
            material.mainTexture = albedo;
            material.mainTextureScale = scale;
            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.SetTextureScale("_BumpMap", scale);
                material.EnableKeyword("_NORMALMAP");
            }

            material.SetFloat("_Glossiness", smoothness);
            material.SetFloat("_Metallic", 0f);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
        }

        private static void PrepareGroundCover()
        {
            string colorPath = ArtRoot + "/Textures/Foliage/Foliage005_1K-JPG_Color.jpg";
            string opacityPath = ArtRoot + "/Textures/Foliage/Foliage005_1K-JPG_Opacity.jpg";
            string outputPath = ArtRoot + "/Textures/Foliage/Foliage005_ColorAlpha.png";
            TextureImporter colorImporter = AssetImporter.GetAtPath(colorPath) as TextureImporter;
            TextureImporter opacityImporter = AssetImporter.GetAtPath(opacityPath) as TextureImporter;
            if (colorImporter == null || opacityImporter == null)
            {
                return;
            }

            bool changed = false;
            if (!colorImporter.isReadable)
            {
                colorImporter.isReadable = true;
                changed = true;
            }

            if (!opacityImporter.isReadable)
            {
                opacityImporter.isReadable = true;
                changed = true;
            }

            if (changed)
            {
                colorImporter.SaveAndReimport();
                opacityImporter.SaveAndReimport();
            }

            Texture2D color = AssetDatabase.LoadAssetAtPath<Texture2D>(colorPath);
            Texture2D opacity = AssetDatabase.LoadAssetAtPath<Texture2D>(opacityPath);
            if (color == null || opacity == null)
            {
                return;
            }

            int width = color.width;
            int height = color.height;
            Color[] colors = color.GetPixels();
            Color[] mask = opacity.GetPixels();
            int count = Mathf.Min(colors.Length, mask.Length);
            for (int i = 0; i < count; i++)
            {
                colors[i].a = mask[i].grayscale;
            }

            Texture2D combined = new Texture2D(width, height, TextureFormat.RGBA32, false);
            combined.SetPixels(colors);
            combined.Apply();
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, outputPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? Application.dataPath);
            File.WriteAllBytes(absolute, combined.EncodeToPNG());
            Object.DestroyImmediate(combined);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);
            TextureImporter output = AssetImporter.GetAtPath(outputPath) as TextureImporter;
            if (output != null)
            {
                output.textureType = TextureImporterType.Default;
                output.alphaIsTransparency = true;
                output.mipmapEnabled = true;
                output.wrapMode = TextureWrapMode.Clamp;
                output.SaveAndReimport();
            }
        }

        private static void PrepareCanopyTextures()
        {
            ConfigureTexture(QuaterniusTextureFolder + "Bark_NormalTree_Normal.png", TextureImporterType.NormalMap);
            ConfigureTexture(QuaterniusTextureFolder + "Bark_TwistedTree_Normal.png", TextureImporterType.NormalMap);
            PackLeaf("Leaves_NormalTree");
            PackLeaf("Leaves_TwistedTree");
        }

        private static void PackLeaf(string leafName)
        {
            string colorPath = QuaterniusTextureFolder + leafName + ".png";
            string maskPath = QuaterniusTextureFolder + leafName + "_C.png";
            string outputPath = QuaterniusTextureFolder + leafName + "_A.png";
            TextureImporter colorImporter = AssetImporter.GetAtPath(colorPath) as TextureImporter;
            TextureImporter maskImporter = AssetImporter.GetAtPath(maskPath) as TextureImporter;
            if (colorImporter == null || maskImporter == null)
            {
                return;
            }

            bool changed = false;
            if (!colorImporter.isReadable || colorImporter.textureType != TextureImporterType.Default)
            {
                colorImporter.textureType = TextureImporterType.Default;
                colorImporter.isReadable = true;
                colorImporter.sRGBTexture = true;
                changed = true;
            }

            if (!maskImporter.isReadable)
            {
                maskImporter.isReadable = true;
                changed = true;
            }

            if (changed)
            {
                colorImporter.SaveAndReimport();
                maskImporter.SaveAndReimport();
            }

            Texture2D color = AssetDatabase.LoadAssetAtPath<Texture2D>(colorPath);
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
            if (color == null || mask == null)
            {
                return;
            }

            Color[] colors = color.GetPixels();
            Color[] masks = mask.GetPixels();
            int count = Mathf.Min(colors.Length, masks.Length);
            for (int i = 0; i < count; i++)
            {
                colors[i].a = masks[i].grayscale;
            }

            Texture2D combined = new Texture2D(color.width, color.height, TextureFormat.RGBA32, false);
            combined.SetPixels(colors);
            combined.Apply();
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, outputPath.Replace('/', Path.DirectorySeparatorChar));
            File.WriteAllBytes(absolute, combined.EncodeToPNG());
            Object.DestroyImmediate(combined);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);
            TextureImporter output = AssetImporter.GetAtPath(outputPath) as TextureImporter;
            if (output != null)
            {
                output.textureType = TextureImporterType.Default;
                output.alphaIsTransparency = true;
                output.mipmapEnabled = true;
                output.wrapMode = TextureWrapMode.Clamp;
                output.SaveAndReimport();
            }
        }

        private static void ApplyCanopyMaterials(GameObject visual, string model, bool windLeaves)
        {
            bool twisted = model.StartsWith("Twisted");
            string leafTexture = QuaterniusTextureFolder + (twisted ? "Leaves_TwistedTree_A.png" : "Leaves_NormalTree_A.png");
            string barkTexture = QuaterniusTextureFolder + (twisted ? "Bark_TwistedTree.png" : "Bark_NormalTree.png");
            string barkNormal = QuaterniusTextureFolder + (twisted ? "Bark_TwistedTree_Normal.png" : "Bark_NormalTree_Normal.png");
            Material leaves = CanopyLeafMaterial(twisted ? "Mat_TwistedLeaves" : "Mat_CanopyLeaves", leafTexture, windLeaves);
            Material bark = CanopyBarkMaterial(twisted ? "Mat_TwistedBark" : "Mat_CanopyBark", barkTexture, barkNormal);

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] slots = renderers[i].sharedMaterials;
                for (int s = 0; s < slots.Length; s++)
                {
                    string sourceName = slots[s] != null ? slots[s].name : string.Empty;
                    bool isLeaf = sourceName.IndexOf("Leaf", StringComparison.OrdinalIgnoreCase) >= 0
                        || sourceName.IndexOf("Leav", StringComparison.OrdinalIgnoreCase) >= 0
                        || sourceName.IndexOf("Foliage", StringComparison.OrdinalIgnoreCase) >= 0
                        || (slots.Length > 1 && s == slots.Length - 1 && sourceName.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) < 0);
                    slots[s] = isLeaf ? leaves : bark;
                }

                renderers[i].sharedMaterials = slots;
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
        }

        private static Material CanopyLeafMaterial(string name, string texturePath, bool wind)
        {
            string path = VerticalSliceBuilder.Root + "/Materials/" + name + (wind ? "_Wind" : "") + ".mat";
            Shader shader = Shader.Find("Deforest/FoliageWind");
            if (shader == null)
            {
                shader = Shader.Find("Transparent/Cutout/VertexLit");
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }

            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            material.color = new Color(0.95f, 1f, 0.9f, 1f);
            if (material.HasProperty("_Cutoff"))
            {
                material.SetFloat("_Cutoff", 0.45f);
            }

            if (material.HasProperty("_WindStrength"))
            {
                material.SetFloat("_WindStrength", 0.03f);
            }

            material.SetOverrideTag("RenderType", "TransparentCutout");
            material.SetInt("_Cull", 0);
            material.renderQueue = 2450;
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material CanopyBarkMaterial(string name, string texturePath, string normalPath)
        {
            string path = VerticalSliceBuilder.Root + "/Materials/" + name + ".mat";
            Shader shader = Shader.Find("Standard");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            material.mainTexture = albedo;
            material.color = Color.white;
            material.SetFloat("_Glossiness", 0.12f);
            material.SetFloat("_Metallic", 0f);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            if (normal != null && material.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }

            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = -1;
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void PrepareForestFloorTextures()
        {
            string dirtPath = GroundTextureFolder + "Ground071_1K-JPG_Color.jpg";
            string dirtNormPath = GroundTextureFolder + "Ground071_1K-JPG_NormalGL.jpg";
            string barkPath = ArtRoot + "/Textures/Bark/Bark012_1K-JPG_Color.jpg";
            string barkNormPath = ArtRoot + "/Textures/Bark/Bark012_1K-JPG_NormalGL.jpg";
            string outColorPath = GroundTextureFolder + "ForestRoots_Color.png";
            string outNormalPath = GroundTextureFolder + "ForestRoots_Normal.png";

            EnsureTextureReadable(dirtPath);
            EnsureTextureReadable(dirtNormPath);
            EnsureTextureReadable(barkPath);
            EnsureTextureReadable(barkNormPath);

            Texture2D dirt = AssetDatabase.LoadAssetAtPath<Texture2D>(dirtPath);
            Texture2D dirtNorm = AssetDatabase.LoadAssetAtPath<Texture2D>(dirtNormPath);
            Texture2D bark = AssetDatabase.LoadAssetAtPath<Texture2D>(barkPath);
            Texture2D barkNorm = AssetDatabase.LoadAssetAtPath<Texture2D>(barkNormPath);
            if (dirt != null && bark != null)
            {
                const int size = 512;
                Texture2D colTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Texture2D nrmTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color[] colPixels = new Color[size * size];
                Color[] nrmPixels = new Color[size * size];

                for (int y = 0; y < size; y++)
                {
                    float v = y / (float)size;
                    for (int x = 0; x < size; x++)
                    {
                        float u = x / (float)size;
                        Color d = dirt.GetPixelBilinear(u, v);
                        Color b = bark.GetPixelBilinear(u * 1.5f, v * 1.5f);
                        float rootBand = Mathf.Sin((u * 3f + Mathf.Sin(v * Mathf.PI * 2f) * 0.22f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                        float crossBand = Mathf.Sin((v * 2f + Mathf.Cos(u * Mathf.PI * 2f) * 0.28f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                        float rootMask = Mathf.SmoothStep(0.58f, 0.86f, Mathf.Max(rootBand, crossBand * 0.85f));
                        float litterSpeck = Mathf.PerlinNoise(u * 24f + 3f, v * 24f + 7f);

                        Color blended = Color.Lerp(d * 0.86f, b * 0.78f, rootMask * 0.72f);
                        if (litterSpeck > 0.72f && rootMask < 0.45f)
                        {
                            float t = Mathf.InverseLerp(0.72f, 0.92f, litterSpeck) * 0.48f;
                            blended = Color.Lerp(blended, new Color(0.36f, 0.22f, 0.10f, 1f), t);
                        }

                        blended.a = 1f;
                        colPixels[y * size + x] = blended;

                        Color dn = dirtNorm != null ? dirtNorm.GetPixelBilinear(u, v) : new Color(0.5f, 0.5f, 1f, 1f);
                        Color bn = barkNorm != null ? barkNorm.GetPixelBilinear(u * 1.5f, v * 1.5f) : dn;
                        nrmPixels[y * size + x] = Color.Lerp(dn, bn, rootMask * 0.75f);
                    }
                }

                colTex.SetPixels(colPixels);
                colTex.Apply();
                nrmTex.SetPixels(nrmPixels);
                nrmTex.Apply();

                WriteTexturePng(outColorPath, colTex, TextureImporterType.Default, TextureWrapMode.Repeat, false);
                WriteTexturePng(outNormalPath, nrmTex, TextureImporterType.NormalMap, TextureWrapMode.Repeat, false);
                Object.DestroyImmediate(colTex);
                Object.DestroyImmediate(nrmTex);
            }

            GenerateGrassAndFernBillboards();
            GenerateWoodEndRingTextures();
        }

        private static void GenerateGrassAndFernBillboards()
        {
            string grassPath = ArtRoot + "/Textures/Foliage/GrassTuft_ColorAlpha.png";
            string fernPath = ArtRoot + "/Textures/Foliage/FernCluster_ColorAlpha.png";

            const int size = 256;
            Texture2D grass = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] gp = new Color[size * size];
            for (int i = 0; i < gp.Length; i++) gp[i] = new Color(0.18f, 0.34f, 0.11f, 0f);

            System.Random rng = new System.Random(2026);
            for (int b = 0; b < 34; b++)
            {
                float baseX = Mathf.Lerp(0.12f, 0.88f, (float)rng.NextDouble());
                float height = Mathf.Lerp(0.42f, 0.92f, (float)rng.NextDouble());
                float lean = ((float)rng.NextDouble() - 0.5f) * 0.36f;
                float halfW = Mathf.Lerp(0.012f, 0.026f, (float)rng.NextDouble());
                Color baseCol = Color.Lerp(new Color(0.12f, 0.28f, 0.08f, 1f), new Color(0.20f, 0.42f, 0.12f, 1f), (float)rng.NextDouble());
                Color tipCol = Color.Lerp(new Color(0.32f, 0.58f, 0.18f, 1f), new Color(0.48f, 0.68f, 0.22f, 1f), (float)rng.NextDouble());

                int maxY = Mathf.Clamp(Mathf.RoundToInt(height * size), 2, size - 1);
                for (int y = 0; y <= maxY; y++)
                {
                    float t = y / (float)maxY;
                    float cx = (baseX + lean * t * t) * size;
                    float w = halfW * size * (1f - t * 0.86f);
                    Color bladeCol = Color.Lerp(baseCol, tipCol, t);
                    int x0 = Mathf.Clamp(Mathf.FloorToInt(cx - w - 1f), 0, size - 1);
                    int x1 = Mathf.Clamp(Mathf.CeilToInt(cx + w + 1f), 0, size - 1);
                    for (int x = x0; x <= x1; x++)
                    {
                        float dist = Mathf.Abs(x - cx) - w;
                        float a = Mathf.Clamp01(0.75f - dist * 0.8f);
                        if (a > gp[y * size + x].a)
                        {
                            gp[y * size + x] = new Color(bladeCol.r, bladeCol.g, bladeCol.b, a);
                        }
                    }
                }
            }

            grass.SetPixels(gp);
            grass.Apply();
            WriteTexturePng(grassPath, grass, TextureImporterType.Default, TextureWrapMode.Clamp, true);
            Object.DestroyImmediate(grass);

            Texture2D fern = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] fp = new Color[size * size];
            for (int i = 0; i < fp.Length; i++) fp[i] = new Color(0.14f, 0.30f, 0.10f, 0f);

            int fronds = 7;
            for (int f = 0; f < fronds; f++)
            {
                float angle = Mathf.Lerp(-52f, 52f, f / (float)(fronds - 1)) * Mathf.Deg2Rad;
                float length = Mathf.Lerp(0.62f, 0.90f, 1f - Mathf.Abs((f - 3f) / 3f) * 0.45f) * size;
                Vector2 dir = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                Vector2 perp = new Vector2(dir.y, -dir.x);
                Vector2 rootPos = new Vector2(size * 0.5f + Mathf.Sin(angle) * 14f, 4f);

                for (float s = 0f; s < length; s += 1.2f)
                {
                    float t = s / length;
                    Vector2 spine = rootPos + dir * s + new Vector2(0f, -t * t * 18f);
                    float pinnaLen = Mathf.Sin(t * Mathf.PI) * size * 0.14f;
                    float stemW = Mathf.Lerp(3.2f, 1.1f, t);
                    Color c = Color.Lerp(new Color(0.11f, 0.27f, 0.08f, 1f), new Color(0.32f, 0.56f, 0.16f, 1f), t);
                    StampDisk(fp, size, spine, stemW, c);

                    if (t > 0.12f && t < 0.95f && ((int)s % 7 == 0))
                    {
                        for (int side = -1; side <= 1; side += 2)
                        {
                            for (float p = 0f; p < pinnaLen; p += 1.5f)
                            {
                                float pt = p / Mathf.Max(1f, pinnaLen);
                                Vector2 pos = spine + (perp * side + dir * 0.35f).normalized * p;
                                float pw = Mathf.Sin(pt * Mathf.PI) * 4.2f * (1f - t * 0.35f) + 0.8f;
                                Color pc = Color.Lerp(c, new Color(0.38f, 0.64f, 0.20f, 1f), pt * 0.5f);
                                StampDisk(fp, size, pos, pw, pc);
                            }
                        }
                    }
                }
            }

            fern.SetPixels(fp);
            fern.Apply();
            WriteTexturePng(fernPath, fern, TextureImporterType.Default, TextureWrapMode.Clamp, true);
            Object.DestroyImmediate(fern);
        }

        private static void StampDisk(Color[] pixels, int size, Vector2 center, float radius, Color col)
        {
            int x0 = Mathf.Clamp(Mathf.FloorToInt(center.x - radius - 1f), 0, size - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(center.x + radius + 1f), 0, size - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(center.y - radius - 1f), 0, size - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(center.y + radius + 1f), 0, size - 1);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), center) - radius;
                    float a = Mathf.Clamp01(0.75f - d * 0.85f);
                    if (a > pixels[y * size + x].a)
                    {
                        pixels[y * size + x] = new Color(col.r, col.g, col.b, a);
                    }
                }
            }
        }

        private static void GenerateWoodEndRingTextures()
        {
            string colPath = ArtRoot + "/Textures/Bark/WoodEndRings_Color.png";
            string nrmPath = ArtRoot + "/Textures/Bark/WoodEndRings_Normal.png";
            const int size = 512;
            Texture2D colTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Texture2D nrmTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float[] heightMap = new float[size * size];
            Color[] colors = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float ny = (y / (float)(size - 1)) * 2f - 1f;
                    float angle = Mathf.Atan2(ny, nx);
                    float wobble = (Mathf.PerlinNoise(Mathf.Cos(angle) * 2.2f + 5f, Mathf.Sin(angle) * 2.2f + 5f) - 0.5f) * 0.10f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny) + wobble;

                    float ringWave = Mathf.Sin(r * 58f + Mathf.PerlinNoise(nx * 4f + 12f, ny * 4f + 12f) * 3.8f) * 0.5f + 0.5f;
                    float fineGrain = Mathf.PerlinNoise(nx * 22f + 30f, ny * 22f + 30f);
                    float heartwood = 1f - Mathf.SmoothStep(0.32f, 0.72f, r);
                    float barkRim = Mathf.SmoothStep(0.86f, 0.96f, r);

                    // Subtle radial drying cracks near the center.
                    float crackAngle = Mathf.Abs(Mathf.Sin(angle * 3.5f + 0.4f));
                    float crack = (1f - Mathf.SmoothStep(0.0f, 0.045f, crackAngle)) * (1f - Mathf.SmoothStep(0.08f, 0.65f, r));

                    Color lightWood = new Color(0.84f, 0.67f, 0.44f, 1f);
                    Color darkRing = new Color(0.56f, 0.38f, 0.21f, 1f);
                    Color heartCol = new Color(0.46f, 0.28f, 0.15f, 1f);
                    Color barkCol = new Color(0.24f, 0.16f, 0.10f, 1f);

                    Color c = Color.Lerp(darkRing, lightWood, Mathf.SmoothStep(0.25f, 0.8f, ringWave));
                    c = Color.Lerp(c, heartCol, heartwood * 0.45f);
                    c *= Mathf.Lerp(0.88f, 1.08f, fineGrain);
                    c = Color.Lerp(c, new Color(0.20f, 0.12f, 0.06f, 1f), crack * 0.75f);
                    c = Color.Lerp(c, barkCol, barkRim);
                    c.a = 1f;
                    colors[y * size + x] = c;
                    heightMap[y * size + x] = ringWave * 0.4f + fineGrain * 0.25f - crack * 0.85f + barkRim * 0.35f;
                }
            }

            Color[] normals = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float hL = heightMap[y * size + Mathf.Max(0, x - 1)];
                    float hR = heightMap[y * size + Mathf.Min(size - 1, x + 1)];
                    float hD = heightMap[Mathf.Max(0, y - 1) * size + x];
                    float hU = heightMap[Mathf.Min(size - 1, y + 1) * size + x];
                    Vector3 n = new Vector3((hL - hR) * 2.2f, (hD - hU) * 2.2f, 1f).normalized;
                    normals[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }

            colTex.SetPixels(colors);
            colTex.Apply();
            nrmTex.SetPixels(normals);
            nrmTex.Apply();
            WriteTexturePng(colPath, colTex, TextureImporterType.Default, TextureWrapMode.Clamp, false);
            WriteTexturePng(nrmPath, nrmTex, TextureImporterType.NormalMap, TextureWrapMode.Clamp, false);
            Object.DestroyImmediate(colTex);
            Object.DestroyImmediate(nrmTex);
        }

        private static void EnsureTextureReadable(string path)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null && !importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }

        private static void WriteTexturePng(string assetPath, Texture2D tex, TextureImporterType type, TextureWrapMode wrap, bool alphaTransparency)
        {
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? Application.dataPath);
            File.WriteAllBytes(absolute, tex.EncodeToPNG());
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = type;
                importer.alphaIsTransparency = alphaTransparency;
                importer.mipmapEnabled = true;
                importer.wrapMode = wrap;
                importer.SaveAndReimport();
            }
        }

        public static Mesh GetOrBuildLogMesh()
        {
            const string meshName = "LogPiece_Tapered";
            const int rings = 6;
            const int sides = 14;
            const float length = 2.0f;
            const float halfLen = length * 0.5f;
            const float baseRadius = 0.25f;
            const float topRadius = 0.20f;

            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> barkTris = new List<int>();
            List<int> capTris = new List<int>();

            // Submesh 0: organic tapered bark cylinder along local Y axis.
            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float y = Mathf.Lerp(-halfLen, halfLen, v);
                float ringRadius = Mathf.Lerp(baseRadius, topRadius, v);
                for (int s = 0; s <= sides; s++)
                {
                    float u = s / (float)sides;
                    float a = u * Mathf.PI * 2f;
                    float lump = 1f + Mathf.Sin(a * 3f + v * 4.5f) * 0.045f + Mathf.Cos(a * 5f - v * 3f) * 0.025f;
                    float rad = ringRadius * lump;
                    float x = Mathf.Cos(a) * rad;
                    float z = Mathf.Sin(a) * rad;
                    verts.Add(new Vector3(x, y, z));
                    norms.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)).normalized);
                    uvs.Add(new Vector2(u * 2f, v * 2.2f));
                }
            }

            int stride = sides + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int i0 = r * stride + s;
                    int i1 = i0 + 1;
                    int i2 = (r + 1) * stride + s;
                    int i3 = i2 + 1;
                    barkTris.Add(i0);
                    barkTris.Add(i2);
                    barkTris.Add(i1);
                    barkTris.Add(i1);
                    barkTris.Add(i2);
                    barkTris.Add(i3);
                }
            }

            // Submesh 1: bottom and top cut-ring end caps.
            AddEndCap(verts, norms, uvs, capTris, -halfLen, baseRadius, Vector3.down, true, sides, 0f);
            AddEndCap(verts, norms, uvs, capTris, halfLen, topRadius, Vector3.up, false, sides, 1f);

            Mesh mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(barkTris, 0);
            mesh.SetTriangles(capTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return SaveMeshAsset(mesh, meshName);
        }

        private static void AddEndCap(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
            float y, float radius, Vector3 normal, bool flipWinding, int sides, float vPhase)
        {
            int centerIndex = verts.Count;
            verts.Add(new Vector3(0f, y, 0f));
            norms.Add(normal);
            uvs.Add(new Vector2(0.5f, 0.5f));

            int ringStart = verts.Count;
            for (int s = 0; s <= sides; s++)
            {
                float u = s / (float)sides;
                float a = u * Mathf.PI * 2f;
                float lump = 1f + Mathf.Sin(a * 3f + vPhase * 4.5f) * 0.045f + Mathf.Cos(a * 5f - vPhase * 3f) * 0.025f;
                float rad = radius * lump;
                float cx = Mathf.Cos(a);
                float sz = Mathf.Sin(a);
                verts.Add(new Vector3(cx * rad, y, sz * rad));
                norms.Add(normal);
                uvs.Add(new Vector2(0.5f + cx * 0.46f, 0.5f + sz * 0.46f));
            }

            for (int s = 0; s < sides; s++)
            {
                int a = centerIndex;
                int b = ringStart + s;
                int c = ringStart + s + 1;
                if (flipWinding)
                {
                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(c);
                }
                else
                {
                    tris.Add(a);
                    tris.Add(c);
                    tris.Add(b);
                }
            }
        }

        public static Material GetLogCutEndMaterial()
        {
            string path = VerticalSliceBuilder.Root + "/Materials/Mat_LogCutEnd.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard")) { name = "Mat_LogCutEnd" };
                AssetDatabase.CreateAsset(mat, path);
            }

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Bark/WoodEndRings_Color.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Bark/WoodEndRings_Normal.png");
            mat.mainTexture = albedo;
            mat.color = Color.white;
            mat.SetFloat("_Glossiness", 0.14f);
            mat.SetFloat("_Metallic", 0f);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.EnableKeyword("_NORMALMAP");
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ScatterGroundCover(TerrainData data)
        {
            Texture2D jungleFrond = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Foliage/Foliage005_ColorAlpha.png");
            Texture2D grassTuft = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Foliage/GrassTuft_ColorAlpha.png");
            Texture2D fernCluster = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + "/Textures/Foliage/FernCluster_ColorAlpha.png");
            GameObject grassMeshLarge = AssetDatabase.LoadAssetAtPath<GameObject>(
                VerticalSliceBuilder.Root + "/Prefabs/Environment/Prop_grass_large.prefab");
            GameObject grassMeshLeafs = AssetDatabase.LoadAssetAtPath<GameObject>(
                VerticalSliceBuilder.Root + "/Prefabs/Environment/Prop_grass_leafsLarge.prefab");

            List<DetailPrototype> protos = new List<DetailPrototype>();
            // Prototype index contract used by the density pass below:
            // 0 frond billboard, 1 grass tuft, 2 fern, 3 mesh grass large, 4 mesh grass leafs.
            if (jungleFrond != null)
            {
                protos.Add(new DetailPrototype
                {
                    prototypeTexture = jungleFrond,
                    usePrototypeMesh = false,
                    renderMode = DetailRenderMode.GrassBillboard,
                    healthyColor = new Color(0.58f, 0.78f, 0.38f),
                    dryColor = new Color(0.32f, 0.46f, 0.20f),
                    minWidth = 0.85f,
                    maxWidth = 1.65f,
                    minHeight = 0.9f,
                    maxHeight = 1.9f,
                    noiseSpread = 0.4f
                });
            }

            if (grassTuft != null)
            {
                protos.Add(new DetailPrototype
                {
                    prototypeTexture = grassTuft,
                    usePrototypeMesh = false,
                    renderMode = DetailRenderMode.GrassBillboard,
                    healthyColor = new Color(0.76f, 0.90f, 0.56f),
                    dryColor = new Color(0.50f, 0.62f, 0.30f),
                    minWidth = 0.7f,
                    maxWidth = 1.35f,
                    minHeight = 0.45f,
                    maxHeight = 0.95f,
                    noiseSpread = 0.5f
                });
            }

            if (fernCluster != null)
            {
                protos.Add(new DetailPrototype
                {
                    prototypeTexture = fernCluster,
                    usePrototypeMesh = false,
                    renderMode = DetailRenderMode.GrassBillboard,
                    healthyColor = new Color(0.62f, 0.84f, 0.42f),
                    dryColor = new Color(0.34f, 0.52f, 0.22f),
                    minWidth = 0.75f,
                    maxWidth = 1.45f,
                    minHeight = 0.45f,
                    maxHeight = 0.95f,
                    noiseSpread = 0.48f
                });
            }

            if (grassMeshLarge != null)
            {
                protos.Add(new DetailPrototype
                {
                    prototype = grassMeshLarge,
                    usePrototypeMesh = true,
                    renderMode = DetailRenderMode.VertexLit,
                    healthyColor = new Color(0.70f, 0.86f, 0.48f),
                    dryColor = new Color(0.46f, 0.58f, 0.28f),
                    minWidth = 0.95f,
                    maxWidth = 1.55f,
                    minHeight = 0.7f,
                    maxHeight = 1.35f,
                    noiseSpread = 0.38f
                });
            }

            if (grassMeshLeafs != null)
            {
                protos.Add(new DetailPrototype
                {
                    prototype = grassMeshLeafs,
                    usePrototypeMesh = true,
                    renderMode = DetailRenderMode.VertexLit,
                    healthyColor = new Color(0.66f, 0.82f, 0.44f),
                    dryColor = new Color(0.40f, 0.54f, 0.26f),
                    minWidth = 0.8f,
                    maxWidth = 1.35f,
                    minHeight = 0.5f,
                    maxHeight = 1.05f,
                    noiseSpread = 0.45f
                });
            }

            if (protos.Count == 0)
            {
                return;
            }

            data.detailPrototypes = protos.ToArray();
            const int resolution = 512;
            data.SetDetailResolution(resolution, 16);
            float step = TerrainSize / resolution;

            for (int p = 0; p < protos.Count; p++)
            {
                int[,] layer = new int[resolution, resolution];
                for (int z = 0; z < resolution; z++)
                {
                    for (int x = 0; x < resolution; x++)
                    {
                        float wx = -TerrainSize * 0.5f + (x + 0.5f) * step;
                        float wz = -TerrainSize * 0.5f + (z + 0.5f) * step;
                        if (DeforestTheForest.World.WorldBiomeMap.TrySampleWaterSurface(wx, wz, out _)
                            || DeforestTheForest.World.WorldBiomeMap.SampleRiverSignedDist(wx, wz) < 2.2f
                            || DeforestTheForest.World.WorldBiomeMap.SampleRampMask(wx, wz) > 0.35f)
                        {
                            continue;
                        }

                        var biome = DeforestTheForest.World.WorldBiomeMap.SamplePrimaryBiome(wx, wz);
                        if (biome == DeforestTheForest.World.BiomeType.BurntForest
                            || biome == DeforestTheForest.World.BiomeType.StonyRocky
                            || biome == DeforestTheForest.World.BiomeType.ElevatedPlateau)
                        {
                            continue;
                        }

                        if (ForestRoadDistance(wx, wz) < 2.6f)
                        {
                            continue;
                        }

                        float distance = Vector2.Distance(new Vector2(wx, wz), ClearingCenter);
                        bool softwoodOrClearing =
                            biome == DeforestTheForest.World.BiomeType.SoftwoodLowlands
                            || biome == DeforestTheForest.World.BiomeType.StarterClearing
                            || biome == DeforestTheForest.World.BiomeType.HillyHardwood;
                        bool ancientOrSwamp =
                            biome == DeforestTheForest.World.BiomeType.AncientForest
                            || biome == DeforestTheForest.World.BiomeType.SwampMoor;

                        if (p == 0)
                        {
                            // Tall jungle fronds outside the clearing.
                            if (distance < ClearingFlatRadius * 0.7f) continue;
                            float cover = Noise(wx, wz, 1f / 18f, 2, 4f);
                            float thresh = softwoodOrClearing ? 0.24f : 0.32f;
                            if (cover < thresh) continue;
                            layer[z, x] = cover > 0.62f ? 6 : cover > 0.44f ? 3 : 2;
                        }
                        else if (p == 1)
                        {
                            // Dense soft grass tufts feathering into the clearing ring + lowlands.
                            if (Vector2.Distance(new Vector2(wx, wz), new Vector2(0f, -8f)) < 5.5f ||
                                Vector2.Distance(new Vector2(wx, wz), new Vector2(7f, -5f)) < 6.0f ||
                                InStarterHouseArea(wx, wz, 4f))
                            {
                                continue;
                            }

                            float cover = Noise(wx, wz, 1f / 12f, 2, 53f);
                            float clearingFade = Mathf.InverseLerp(5f, ClearingFlatRadius * 1.05f, distance);
                            float thresh = Mathf.Lerp(0.36f, softwoodOrClearing ? 0.12f : 0.22f, clearingFade);
                            if (cover < thresh) continue;
                            int dense = softwoodOrClearing ? 12 : 8;
                            layer[z, x] = cover > 0.58f ? dense : cover > 0.38f ? 6 : 3;
                        }
                        else if (p == 2)
                        {
                            // Low ferns in mossy canopy / swamp margins and clearing edge.
                            if (distance < ClearingFlatRadius * 0.42f) continue;
                            if (!ancientOrSwamp && distance > ClearingFlatRadius + 55f && !softwoodOrClearing)
                            {
                                continue;
                            }

                            float cover = Noise(wx, wz, 1f / 14f, 2, 109f);
                            float thresh = ancientOrSwamp ? 0.20f : softwoodOrClearing ? 0.26f : 0.34f;
                            if (cover < thresh) continue;
                            layer[z, x] = cover > 0.58f ? 7 : cover > 0.40f ? 4 : 2;
                        }
                        else if (p == 3 || p == 4)
                        {
                            // Kenney mesh grass near clearing ring + softwood pockets (near-field blades).
                            if (distance < ClearingFlatRadius * 0.28f || distance > ClearingFlatRadius + 130f)
                            {
                                continue;
                            }

                            if (InStarterHouseArea(wx, wz, 5f))
                            {
                                continue;
                            }

                            float cover = Noise(wx, wz, 1f / 9f, 2, p == 3 ? 211f : 307f);
                            float ring = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius * 0.3f, ClearingFlatRadius * 0.9f, distance))
                                         * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius + 24f, ClearingFlatRadius + 120f, distance)));
                            float thresh = Mathf.Lerp(0.42f, 0.16f, ring);
                            if (!softwoodOrClearing)
                            {
                                thresh += 0.08f;
                            }

                            if (cover < thresh) continue;
                            layer[z, x] = cover > 0.60f ? 5 : cover > 0.40f ? 3 : 2;
                        }
                    }
                }

                data.SetDetailLayer(0, 0, p, layer);
            }
        }

        /// <summary>
        /// Writes solid LP fallbacks only when tiled authored maps are missing.
        /// Never clobber Kenney-like Voronoi LP_* albedo / normals from tools/generate_lp_ground_textures.py.
        /// </summary>
        private static void PrepareLowPolyGroundTextures()
        {
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_Grass.png", new Color(0.35f, 0.62f, 0.28f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_GrassDark.png", new Color(0.22f, 0.48f, 0.20f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_Dirt.png", new Color(0.76f, 0.62f, 0.42f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_Path.png", new Color(0.82f, 0.70f, 0.48f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_Rock.png", new Color(0.41f, 0.45f, 0.50f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_SwampPeat.png", new Color(0.23f, 0.24f, 0.16f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_Riverbed.png", new Color(0.55f, 0.53f, 0.45f));
            WriteSolidFallbackIfMissing(GroundTextureFolder + "LP_CharredAsh.png", new Color(0.17f, 0.16f, 0.16f));
        }

        private static bool IsAuthoredTiledGroundTexture(string assetPath)
        {
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(absolute))
            {
                return false;
            }

            // Authored stylized maps are 256+; legacy solids were 8x8. Companion normals also count as authored.
            string normalSibling = Path.Combine(
                Path.GetDirectoryName(absolute) ?? ".",
                Path.GetFileNameWithoutExtension(absolute) + "_N.png");
            if (File.Exists(normalSibling))
            {
                return true;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(absolute);
                if (bytes.Length < 24 || bytes[0] != 0x89 || bytes[1] != 0x50)
                {
                    return bytes.Length > 512;
                }

                int width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
                int height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
                return width > 8 && height > 8;
            }
            catch
            {
                return false;
            }
        }

        private static void WriteSolidFallbackIfMissing(string assetPath, Color color)
        {
            if (IsAuthoredTiledGroundTexture(assetPath))
            {
                return;
            }

            WriteSolidColorTexture(assetPath, color);
        }

        private static void WriteSolidColorTexture(string assetPath, Color color)
        {
            string absolute = Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ".");
            Texture2D tex = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[64];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }

            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(absolute, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Point;
                importer.SaveAndReimport();
            }
        }

        private static GameObject BuildGroundLowPolyClearing()
        {
            string modelPath = GroundLowPolyFolder + "Ground_LowPoly_Clearing.fbx";
            EnsureModelReadable(modelPath);
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            GameObject root = new GameObject("Ground_LowPoly_Clearing");
            if (source == null)
            {
                Debug.LogError($"[Deforest] Missing ground FBX {modelPath}");
                return root;
            }

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(source, root.transform);
            visual.name = "Visual";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;
            ApplyGroundLowPolyMaterials(visual);

            // Visual only — Unity Terrain remains the walk/chop surface so trees stay grounded.
            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Object.DestroyImmediate(colliders[i]);
            }

            return root;
        }

        private static void ApplyGroundLowPolyMaterials(GameObject visual)
        {
            Material grass = MakeFlatUrp("Mat_LP_GroundGrass", new Color(0.35f, 0.62f, 0.28f));
            Material grassDark = MakeFlatUrp("Mat_LP_GroundGrassDark", new Color(0.22f, 0.48f, 0.20f));
            Material dirt = MakeFlatUrp("Mat_LP_GroundDirt", new Color(0.76f, 0.62f, 0.42f));
            Material path = MakeFlatUrp("Mat_LP_GroundPath", new Color(0.82f, 0.70f, 0.48f));
            Material rock = MakeFlatUrp("Mat_LP_GroundRock", new Color(0.52f, 0.54f, 0.55f));
            Material rockDark = MakeFlatUrp("Mat_LP_GroundRockDark", new Color(0.38f, 0.40f, 0.42f));

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    string n = shared[m] != null ? shared[m].name : string.Empty;
                    if (n.IndexOf("GrassDark", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = grassDark;
                    }
                    else if (n.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = grass;
                    }
                    else if (n.IndexOf("Path", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = path;
                    }
                    else if (n.IndexOf("Dirt", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = dirt;
                    }
                    else if (n.IndexOf("RockDark", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = rockDark;
                    }
                    else if (n.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = rock;
                    }
                }

                renderers[i].sharedMaterials = shared;
                renderers[i].shadowCastingMode = ShadowCastingMode.Off;
                renderers[i].receiveShadows = true;
            }
        }

        /// <summary>
        /// No-op: clearing overlay plate removed (z-fight / collision with Terrain). Prefab retained for art reuse.
        /// </summary>
        public static void PlaceLowPolyGround()
        {
            Debug.Log("[Deforest] Skipping Ground_LowPoly_Clearing — plate removed from VerticalSlice.");
        }

        /// <summary>
        /// Spawns a Blender shop prefab as the world root (no primitive placeholders).
        /// Returns null if the prefab is missing.
        /// </summary>
        public static GameObject SpawnShopBuilding(string prefabName, string objectName, Vector3 xz, bool faceClearing = true)
        {
            GameObject prefab = LoadEnvironmentPrefab(prefabName);
            if (prefab == null)
            {
                Debug.LogError($"[Deforest] Required shop prefab missing: {prefabName}");
                return null;
            }

            float x = xz.x;
            float z = xz.z;
            float y = GroundY(x, z);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = objectName;
            instance.transform.position = new Vector3(x, y, z);
            instance.transform.localScale = Vector3.one;
            if (faceClearing)
            {
                Vector3 look = new Vector3(ClearingCenter.x, y, ClearingCenter.y) - instance.transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > 0.01f)
                {
                    instance.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                }
            }

            return instance;
        }

        /// <summary>
        /// Instantiates a Blender shop mesh under <paramref name="parent"/> (visual only — no colliders).
        /// Returns the visual root, or null if the prefab is missing.
        /// </summary>
        public static GameObject AttachShopVisual(Transform parent, string prefabName, bool showGarageGate = true)
        {
            GameObject prefab = LoadEnvironmentPrefab(prefabName);
            if (prefab == null)
            {
                Debug.LogError($"[Deforest] Shop prefab {prefabName} missing.");
                return null;
            }

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            visual.name = "ShopVisual_" + prefabName;
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;

            if (prefabName.IndexOf("Garage", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetGarageGateVisible(visual, showGarageGate);
            }

            return visual;
        }

        public static GameObject FindGarageGate(GameObject garageVisual)
        {
            if (garageVisual == null)
            {
                return null;
            }

            Transform[] transforms = garageVisual.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name.IndexOf("Gar_Gate", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return transforms[i].gameObject;
                }
            }

            return null;
        }

        public static void SetGarageGateVisible(GameObject garageVisual, bool visible)
        {
            GameObject gate = FindGarageGate(garageVisual);
            if (gate != null)
            {
                gate.SetActive(visible);
            }
        }

        private static GameObject BuildShopLowPoly(string modelName)
        {
            string modelPath = ShopsLowPolyFolder + modelName + ".fbx";
            EnsureModelReadable(modelPath);
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            GameObject root = new GameObject(modelName);
            if (source == null)
            {
                Debug.LogError($"[Deforest] Missing shop FBX {modelPath}");
                return root;
            }

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(source, root.transform);
            visual.name = "Visual";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one;
            ApplyShopLowPolyMaterials(visual);

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Object.DestroyImmediate(colliders[i]);
            }

            return root;
        }

        private static void ApplyShopLowPolyMaterials(GameObject visual)
        {
            Material wood = MakeFlatUrp("Mat_LP_ShopWood", new Color(0.58f, 0.40f, 0.24f));
            Material woodDark = MakeFlatUrp("Mat_LP_ShopWoodDark", new Color(0.30f, 0.18f, 0.11f));
            Material woodLight = MakeFlatUrp("Mat_LP_ShopWoodLight", new Color(0.76f, 0.58f, 0.36f));
            Material roofRed = MakeFlatUrp("Mat_LP_RoofRed", new Color(0.78f, 0.22f, 0.14f));
            Material roofTeal = MakeFlatUrp("Mat_LP_RoofTeal", new Color(0.12f, 0.52f, 0.55f));
            Material roofOrange = MakeFlatUrp("Mat_LP_RoofOrange", new Color(0.92f, 0.48f, 0.12f));
            Material roofBlue = MakeFlatUrp("Mat_LP_RoofBlue", new Color(0.18f, 0.38f, 0.72f));
            Material roofYellow = MakeFlatUrp("Mat_LP_RoofYellow", new Color(0.95f, 0.78f, 0.15f));
            Material metal = MakeFlatUrp("Mat_LP_ShopMetal", new Color(0.32f, 0.33f, 0.36f));
            Material teal = MakeFlatUrp("Mat_LP_ShopTeal", new Color(0.15f, 0.58f, 0.58f));
            Material crate = MakeFlatUrp("Mat_LP_ShopCrate", new Color(0.65f, 0.46f, 0.26f));
            Material dirt = MakeFlatUrp("Mat_LP_ShopDirt", new Color(0.52f, 0.40f, 0.26f));
            Material glow = MakeEmissiveUrp("Mat_LP_ShopGlow", new Color(1f, 0.70f, 0.25f), new Color(1f, 0.55f, 0.15f), 2.2f);

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    string n = shared[m] != null ? shared[m].name : string.Empty;
                    if (n.IndexOf("RoofRed", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofRed;
                    else if (n.IndexOf("RoofTeal", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofTeal;
                    else if (n.IndexOf("RoofOrange", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofOrange;
                    else if (n.IndexOf("RoofBlue", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofBlue;
                    else if (n.IndexOf("RoofYellow", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = roofYellow;
                    else if (n.IndexOf("ShopGlow", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = glow;
                    else if (n.IndexOf("ShopTeal", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = teal;
                    else if (n.IndexOf("ShopMetal", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = metal;
                    else if (n.IndexOf("ShopCrate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Crate", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = crate;
                    else if (n.IndexOf("ShopDirt", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Dirt", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = dirt;
                    else if (n.IndexOf("WoodDark", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = woodDark;
                    else if (n.IndexOf("WoodLight", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = woodLight;
                    else if (n.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0) shared[m] = wood;
                }

                renderers[i].sharedMaterials = shared;
                renderers[i].shadowCastingMode = ShadowCastingMode.On;
                renderers[i].receiveShadows = true;
            }
        }

        private static Material MakeEmissiveUrp(string name, Color color, Color emission, float intensity)
        {
            Material mat = MakeFlatUrp(name, color);
            if (mat == null)
            {
                return null;
            }

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.SetColor("_EmissionColor", emission * intensity);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static TerrainLayer MakeLayer(string assetName, string diffusePath, string normalPath, float tileSize, float smoothness, float normalScale)
        {
            string path = $"{VerticalSliceBuilder.Root}/Data/Terrain/{assetName}.terrainlayer";
            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            bool created = layer == null;
            if (created)
            {
                layer = new TerrainLayer();
            }

            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(diffusePath);
            layer.normalMapTexture = string.IsNullOrEmpty(normalPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            layer.tileSize = new Vector2(tileSize, tileSize);
            layer.smoothness = smoothness;
            layer.metallic = 0f;
            layer.normalScale = normalScale;

            if (created)
            {
                AssetDatabase.CreateAsset(layer, path);
            }
            else
            {
                EditorUtility.SetDirty(layer);
            }

            return layer;
        }

        private static GameObject BuildWrapper(string wrapperName, string model, Material leaf, ColliderKind collider, bool windLeaves = false)
        {
            GameObject root = new GameObject(wrapperName);
            bool lowPoly = model.StartsWith("Tree_LowPoly") || model.StartsWith("Stump_LowPoly") || model.StartsWith("Rock_LowPoly");
            bool textured = !lowPoly && (model.StartsWith("CommonTree") || model.StartsWith("TwistedTree"));
            string modelPath = lowPoly
                ? LowPolyFolder + model + ".fbx"
                : (textured ? QuaterniusFolder : ModelFolder) + model + ".fbx";
            if (textured || lowPoly || collider == ColliderKind.TrunkCapsule)
            {
                EnsureModelReadable(modelPath);
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (source == null)
            {
                Debug.LogError($"[Deforest] Missing model {modelPath}");
                return root;
            }

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(source, root.transform);
            if (lowPoly)
            {
                // Blender inverted-hull Outline children break URP (solid black shards) and inflate
                // foot bounds when baked into BgTree meshes — strip them for a clean trunk sit.
                StripBrokenOutlineMeshes(visual);
            }

            Bounds grounded;
            if (lowPoly || textured)
            {
                grounded = UprightAndGroundTree(visual, wrapperName);
            }
            else
            {
                grounded = GroundVisual(visual);
            }

            if (lowPoly)
            {
                ApplyLowPolyMaterials(visual);
            }
            else if (textured)
            {
                ApplyCanopyMaterials(visual, model, windLeaves);
            }
            else
            {
                RemapRenderers(visual, leaf);
            }

            if (collider == ColliderKind.TrunkCapsule)
            {
                BakeOntoRoot(root, visual, wrapperName);
                CapsuleCollider capsule = root.AddComponent<CapsuleCollider>();
                capsule.direction = 1;
                capsule.radius = lowPoly ? 0.07f : (textured ? 0.055f : 0.035f);
                capsule.height = 1f;
                capsule.center = new Vector3(0f, 0.5f, 0f);
            }
            else if (collider == ColliderKind.Box)
            {
                BoxCollider box = root.AddComponent<BoxCollider>();
                box.center = grounded.center;
                box.size = grounded.size;
            }

            return root;
        }

        /// <summary>
        /// Removes Blender inverted-hull Outline meshes. URP Lit/Standard cannot silhouette them
        /// (they render as opaque black shards) and their expanded bounds float trunk pivots.
        /// </summary>
        public static int StripBrokenOutlineMeshes(GameObject root)
        {
            if (root == null)
            {
                return 0;
            }

            List<GameObject> doomed = new List<GameObject>();
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t == root.transform)
                {
                    continue;
                }

                if (t.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    doomed.Add(t.gameObject);
                }
            }

            for (int i = 0; i < doomed.Count; i++)
            {
                Object.DestroyImmediate(doomed[i]);
            }

            return doomed.Count;
        }

        private static void ApplyLowPolyMaterials(GameObject visual)
        {
            EnsureLowPolyMaterials();
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (IsOutlineObject(renderers[i].transform))
                {
                    renderers[i].enabled = false;
                    continue;
                }

                Material[] shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    Material source = shared[m];
                    string n = source != null ? source.name : string.Empty;
                    if (n.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // Leftover outline slot — drop to bark so a missed mesh never draws black.
                        shared[m] = _lpBark != null ? _lpBark : source;
                    }
                    else if (n.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = n.IndexOf("Dark", StringComparison.OrdinalIgnoreCase) >= 0 ? _lpBarkDark : _lpBark;
                    }
                    else if (n.IndexOf("Orange", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = _lpOrange;
                    }
                    else if (n.IndexOf("Yellow", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = n.IndexOf("Tint", StringComparison.OrdinalIgnoreCase) >= 0 ? _lpLeafTint : _lpYellow;
                    }
                    else if (n.IndexOf("Ochre", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = _lpOchre;
                    }
                    else if (n.IndexOf("Moss", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = _lpMoss;
                    }
                    else if (n.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = _lpRock;
                    }
                    else if (n.IndexOf("Dark", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = _lpLeafDark;
                    }
                    else if (n.IndexOf("Foliage", StringComparison.OrdinalIgnoreCase) >= 0
                             || n.IndexOf("Leaf", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shared[m] = n.IndexOf("Tint", StringComparison.OrdinalIgnoreCase) >= 0 ? _lpLeafTint : _lpLeaf;
                    }
                    else if (source != null && source.color.g > source.color.r && source.color.g > 0.3f)
                    {
                        shared[m] = _lpLeaf;
                    }
                    else if (source != null && source.color.r > 0.4f && source.color.g < 0.35f)
                    {
                        shared[m] = _lpOrange;
                    }
                }

                renderers[i].sharedMaterials = shared;
            }
        }

        private static Material _lpBark, _lpBarkDark, _lpLeaf, _lpLeafDark, _lpLeafTint, _lpOrange, _lpYellow, _lpOchre, _lpRock, _lpMoss, _lpOutline;

        private static void EnsureLowPolyMaterials()
        {
            if (_lpBark != null)
            {
                return;
            }

            _lpBark = MakeFlatUrp("Mat_LP_Bark", new Color(0.30f, 0.20f, 0.15f));
            _lpBarkDark = MakeFlatUrp("Mat_LP_BarkDark", new Color(0.22f, 0.14f, 0.10f));
            _lpLeaf = MakeFlatUrp("Mat_LP_Leaf", new Color(0.294f, 0.545f, 0.231f));
            _lpLeafDark = MakeFlatUrp("Mat_LP_LeafDark", new Color(0.14f, 0.36f, 0.13f));
            _lpLeafTint = MakeFlatUrp("Mat_LP_LeafTint", new Color(0.55f, 0.58f, 0.18f));
            _lpOrange = MakeFlatUrp("Mat_LP_AutumnOrange", new Color(0.85f, 0.42f, 0.12f));
            _lpYellow = MakeFlatUrp("Mat_LP_AutumnYellow", new Color(0.92f, 0.72f, 0.18f));
            _lpOchre = MakeFlatUrp("Mat_LP_AutumnOchre", new Color(0.70f, 0.48f, 0.18f));
            _lpRock = MakeFlatUrp("Mat_LP_Rock", new Color(0.55f, 0.55f, 0.52f));
            _lpMoss = MakeFlatUrp("Mat_LP_Moss", new Color(0.25f, 0.48f, 0.18f));
            _lpOutline = MakeFlatUrp("Mat_LP_Outline", new Color(0.02f, 0.015f, 0.012f));
            if (_lpOutline != null)
            {
                _lpOutline.SetFloat("_Cull", 1f); // front cull ≈ backface for inverted hull look when possible
            }
        }

        private static Material MakeFlatUrp(string name, Color color)
        {
            string path = VerticalSliceBuilder.Root + "/Materials/" + name + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.color = color;
                existing.enableInstancing = true;
                if (existing.HasProperty("_BaseColor"))
                {
                    existing.SetColor("_BaseColor", color);
                }

                if (existing.HasProperty("_Smoothness"))
                {
                    existing.SetFloat("_Smoothness", 0f);
                }

                EditorUtility.SetDirty(existing);
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                            ?? Shader.Find("Standard");
            Material mat = new Material(shader) { name = name, color = color, enableInstancing = true };
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }

            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", 0f);
            }

            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0f);
            }

            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Bounds UprightAndGroundTree(GameObject visual, string debugLabel)
        {
            // Step 1: measure raw trunk axis from base (0..12%) to mid-trunk (25..55%) and rotate upright.
            if (TryComputeTrunkAxis(visual, out Vector3 baseCenter, out Vector3 trunkDir))
            {
                float beforeDeg = Vector3.Angle(trunkDir, Vector3.up);
                if (beforeDeg > 0.5f && beforeDeg < 75f)
                {
                    Quaternion fix = Quaternion.FromToRotation(trunkDir, Vector3.up);
                    visual.transform.localRotation = fix * visual.transform.localRotation;
                }

                // Second pass refines residual tilt caused by asymmetric flares.
                if (TryComputeTrunkAxis(visual, out _, out Vector3 refinedDir))
                {
                    float residualDeg = Vector3.Angle(refinedDir, Vector3.up);
                    if (residualDeg > 0.4f && residualDeg < 45f)
                    {
                        Quaternion refine = Quaternion.FromToRotation(refinedDir, Vector3.up);
                        visual.transform.localRotation = refine * visual.transform.localRotation;
                    }
                }

                TryComputeTrunkAxis(visual, out _, out Vector3 afterDir);
                Debug.Log($"[Deforest] Upright {debugLabel}: lean {beforeDeg:0.0} deg -> {Vector3.Angle(afterDir, Vector3.up):0.0} deg");
            }

            // Step 2: normalize height to 1.0 meter (trunk/foliage only — not outline shell).
            Bounds bounds = MeasureMeshBounds(visual, excludeOutline: true);
            float factor = 1f / Mathf.Max(0.0001f, bounds.size.y);
            visual.transform.localScale = Vector3.Scale(visual.transform.localScale, new Vector3(factor, factor, factor));

            // Step 3: anchor the TRUNK BASE (bark/trunk meshes only — Outline + hanging foliage
            // inflate bounds downward and lift the visible trunk into the air).
            bounds = MeasureMeshBounds(visual, excludeOutline: true, trunkPreferred: true);
            if (bounds.size.sqrMagnitude < 0.000001f)
            {
                bounds = MeasureMeshBounds(visual, excludeOutline: true, trunkPreferred: false);
            }

            Vector3 anchorXZ = TryComputeTrunkAxis(visual, out Vector3 trunkBase, out _)
                ? trunkBase
                : bounds.center;
            visual.transform.position += new Vector3(-anchorXZ.x, -bounds.min.y - 0.02f, -anchorXZ.z);
            return MeasureMeshBounds(visual, excludeOutline: true, trunkPreferred: true);
        }

        private static bool TryComputeTrunkAxis(GameObject visual, out Vector3 baseCenter, out Vector3 trunkDir)
        {
            baseCenter = Vector3.zero;
            trunkDir = Vector3.up;

            Bounds total = MeasureMeshBounds(visual, excludeOutline: true);
            float height = total.size.y;
            if (height < 0.001f)
            {
                return false;
            }

            float minY = total.min.y;
            float baseMaxY = minY + height * 0.12f;
            float midMinY = minY + height * 0.24f;
            float midMaxY = minY + height * 0.54f;

            Vector3 baseSum = Vector3.zero;
            int baseCount = 0;
            Vector3 midSum = Vector3.zero;
            int midCount = 0;

            MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>();
            for (int i = 0; i < filters.Length; i++)
            {
                if (IsOutlineObject(filters[i].transform))
                {
                    continue;
                }

                Mesh mesh = filters[i].sharedMesh;
                if (mesh == null || !mesh.isReadable)
                {
                    continue;
                }

                Vector3[] verts = mesh.vertices;
                Transform t = filters[i].transform;
                // Submesh 0 on Quaternius trees is the trunk/branches; sample only trunk vertices when available.
                int[] sub0 = mesh.subMeshCount > 1 ? mesh.GetTriangles(0) : null;
                if (sub0 != null && sub0.Length > 0)
                {
                    for (int k = 0; k < sub0.Length; k += 3)
                    {
                        Vector3 wp = t.TransformPoint(verts[sub0[k]]);
                        if (wp.y <= baseMaxY)
                        {
                            baseSum += wp;
                            baseCount++;
                        }
                        else if (wp.y >= midMinY && wp.y <= midMaxY)
                        {
                            midSum += wp;
                            midCount++;
                        }
                    }
                }
                else
                {
                    for (int v = 0; v < verts.Length; v++)
                    {
                        Vector3 wp = t.TransformPoint(verts[v]);
                        if (wp.y <= baseMaxY)
                        {
                            baseSum += wp;
                            baseCount++;
                        }
                        else if (wp.y >= midMinY && wp.y <= midMaxY)
                        {
                            midSum += wp;
                            midCount++;
                        }
                    }
                }
            }

            if (baseCount == 0 || midCount == 0)
            {
                return false;
            }

            baseCenter = baseSum / baseCount;
            Vector3 midCenter = midSum / midCount;
            Vector3 delta = midCenter - baseCenter;
            if (delta.sqrMagnitude < 0.0001f || delta.y <= 0f)
            {
                return false;
            }

            trunkDir = delta.normalized;
            return true;
        }

        private static Bounds GroundVisual(GameObject visual)
        {
            Bounds bounds = MeasureMeshBounds(visual);
            float factor = 1f / Mathf.Max(0.0001f, bounds.size.y);
            visual.transform.localScale = Vector3.Scale(visual.transform.localScale, new Vector3(factor, factor, factor));

            bounds = MeasureMeshBounds(visual);
            visual.transform.position += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);

            bounds = MeasureMeshBounds(visual);
            if (Mathf.Abs(bounds.min.y) > 0.001f || Mathf.Abs(bounds.center.x) > 0.001f || Mathf.Abs(bounds.center.z) > 0.001f)
            {
                visual.transform.position += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
                bounds = MeasureMeshBounds(visual);
            }

            if (Mathf.Abs(bounds.min.y) > 0.01f)
            {
                Debug.LogWarning($"[Deforest] {visual.name} base is still at y={bounds.min.y:0.000} after grounding.");
            }

            return bounds;
        }

        private static bool IsOutlineObject(Transform t)
        {
            while (t != null)
            {
                if (t.name.IndexOf("Outline", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                t = t.parent;
            }

            return false;
        }

        private static bool LooksLikeTrunk(Transform t)
        {
            Transform walk = t;
            while (walk != null)
            {
                string n = walk.name;
                if (n.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Stem", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                walk = walk.parent;
            }

            MeshRenderer mr = t.GetComponent<MeshRenderer>();
            if (mr == null)
            {
                return false;
            }

            Material[] mats = mr.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                {
                    continue;
                }

                string mn = mats[i].name;
                if (mn.IndexOf("Bark", StringComparison.OrdinalIgnoreCase) >= 0
                    || mn.IndexOf("Trunk", StringComparison.OrdinalIgnoreCase) >= 0
                    || mn.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static Bounds MeasureMeshBounds(GameObject root, bool excludeOutline = true, bool trunkPreferred = false)
        {
            bool any = false;
            Bounds total = new Bounds(Vector3.zero, Vector3.one);
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>();
            for (int i = 0; i < filters.Length; i++)
            {
                if (excludeOutline && IsOutlineObject(filters[i].transform))
                {
                    continue;
                }

                if (trunkPreferred && !LooksLikeTrunk(filters[i].transform))
                {
                    continue;
                }

                Mesh mesh = filters[i].sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                Vector3 min = mesh.bounds.min;
                Vector3 max = mesh.bounds.max;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3(
                        (c & 1) == 0 ? min.x : max.x,
                        (c & 2) == 0 ? min.y : max.y,
                        (c & 4) == 0 ? min.z : max.z);
                    Vector3 world = filters[i].transform.TransformPoint(corner);
                    if (!any)
                    {
                        total = new Bounds(world, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        total.Encapsulate(world);
                    }
                }
            }

            return total;
        }

        private static void RemapRenderers(GameObject visual, Material leaf)
        {
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                for (int m = 0; m < materials.Length; m++)
                {
                    materials[m] = MapMaterial(materials[m] != null ? materials[m].name : string.Empty, leaf);
                }

                renderers[i].sharedMaterials = materials;
            }
        }

        private static void BakeOntoRoot(GameObject root, GameObject visual, string assetName)
        {
            MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>();
            List<CombineInstance> combines = new List<CombineInstance>();
            List<Material> materials = new List<Material>();
            for (int i = 0; i < filters.Length; i++)
            {
                if (IsOutlineObject(filters[i].transform))
                {
                    continue;
                }

                Mesh mesh = filters[i].sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                MeshRenderer sourceRenderer = filters[i].GetComponent<MeshRenderer>();
                Material[] shared = sourceRenderer != null ? sourceRenderer.sharedMaterials : System.Array.Empty<Material>();
                Matrix4x4 matrix = filters[i].transform.localToWorldMatrix;
                int subCount = Mathf.Max(1, mesh.subMeshCount);
                for (int s = 0; s < subCount; s++)
                {
                    Material mat = s < shared.Length && shared[s] != null ? shared[s] : _bark;
                    if (mat != null && mat.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    combines.Add(new CombineInstance
                    {
                        mesh = mesh,
                        subMeshIndex = Mathf.Min(s, mesh.subMeshCount - 1),
                        transform = matrix
                    });
                    materials.Add(mat);
                }
            }

            if (combines.Count == 0)
            {
                Debug.LogError($"[Deforest] {assetName} has no mesh to place on the prefab root.");
                return;
            }

            Mesh baked = new Mesh { name = assetName };
            baked.CombineMeshes(combines.ToArray(), false, true);
            Color[] white = new Color[baked.vertexCount];
            for (int c = 0; c < white.Length; c++)
            {
                white[c] = Color.white;
            }

            baked.colors = white;
            baked = SaveMeshAsset(baked, assetName);

            if (PrefabUtility.IsPartOfPrefabInstance(visual))
            {
                PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }

            Object.DestroyImmediate(visual);

            MeshFilter filter = root.AddComponent<MeshFilter>();
            filter.sharedMesh = baked;
            MeshRenderer renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.ToArray();
        }

        private static Mesh SaveMeshAsset(Mesh baked, string assetName)
        {
            if (!AssetDatabase.IsValidFolder(MeshFolder))
            {
                AssetDatabase.CreateFolder(VerticalSliceBuilder.Root + "/Prefabs/Environment", "Meshes");
            }

            string path = MeshFolder + "/" + assetName + ".asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(baked, path);
                return baked;
            }

            existing.Clear();
            existing.name = assetName;
            existing.indexFormat = baked.indexFormat;
            existing.vertices = baked.vertices;
            existing.normals = baked.normals;
            existing.tangents = baked.tangents;
            existing.uv = baked.uv;
            existing.colors = baked.colors;
            existing.subMeshCount = baked.subMeshCount;
            for (int s = 0; s < baked.subMeshCount; s++)
            {
                existing.SetTriangles(baked.GetTriangles(s), s);
            }

            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(baked);
            return existing;
        }

        private static void EnsureModelReadable(string modelPath)
        {
            ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[Deforest] Model importer not found: {modelPath}");
                return;
            }

            if (!importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }

        private static Material MapMaterial(string sourceName, Material leaf)
        {
            switch (sourceName)
            {
                case "leafsGreen":
                case "grass":
                    return leaf;
                case "leafsDark":
                    return _leafDark;
                case "woodBark":
                    return _bark;
                case "woodBarkDark":
                    return _barkDark;
                case "woodInner":
                    return _woodInner;
                case "dirt":
                    return _dirt;
                case "colorRed":
                    return _shroomRed;
                case "colorTan":
                    return _shroomTan;
                default:
                    return _rock;
            }
        }

        private static Material EnvMaterial(string name, Color color)
        {
            Material material = VerticalSliceBuilder.GetMaterial(name, color);
            if (!material.enableInstancing)
            {
                material.enableInstancing = true;
                EditorUtility.SetDirty(material);
            }

            return material;
        }

        private static Material GetSkyboxMaterial()
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Skybox/Procedural");
            if (shader == null)
            {
                Debug.LogWarning("[Deforest] Skybox/Procedural shader not found; the scene keeps the default sky.");
                return null;
            }

            Material sky = new Material(shader);
            sky.SetColor("_SkyTint", new Color(0.42f, 0.52f, 0.48f));
            sky.SetColor("_GroundColor", new Color(0.18f, 0.24f, 0.20f));
            sky.SetFloat("_Exposure", 0.85f);
            sky.SetFloat("_AtmosphereThickness", 1.3f);
            sky.SetFloat("_SunSize", 0.03f);
            AssetDatabase.CreateAsset(sky, SkyboxPath);
            return sky;
        }

        private static void ConfigureTexture(string path, TextureImporterType type)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[Deforest] Texture not found: {path}");
                return;
            }

            bool changed = false;
            if (importer.textureType != type)
            {
                importer.textureType = type;
                changed = true;
            }

            if (type == TextureImporterType.Cookie && importer.wrapMode != TextureWrapMode.Repeat)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }
        }

        private static void MarkStatic(GameObject go)
        {
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        }

        /// <summary>1 inside the raised house pad, feathering to 0 outside (short on the rail side so the rails stay above grade).</summary>
        private static float StarterHousePadWeight(float wx, float wz)
        {
            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.z;
            float dxWest = Mathf.Max(HouseLocalMinX - lx, 0f);
            float dxEast = Mathf.Max(lx - HouseLocalMaxX, 0f);
            float dz = Mathf.Max(Mathf.Max(HouseLocalMinZ - lz, 0f), Mathf.Max(lz - HouseLocalMaxZ, 0f));
            float tx = dxWest / 12f + dxEast / 5f;
            float tz = dz / 12f;
            float t = Mathf.Sqrt(tx * tx + tz * tz);
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
        }

        public static bool InStarterHouseArea(float wx, float wz, float margin)
        {
            float lx = wx - StarterHouseXz.x;
            float lz = wz - StarterHouseXz.z;
            return lx > HouseLocalMinX - margin && lx < HouseLocalMaxX + 6f + margin && lz > HouseLocalMinZ - margin && lz < HouseLocalMaxZ + margin;
        }

        public static float ForestRoadDistance(float wx, float wz)
        {
            Vector2 p = new Vector2(wx, wz);
            float best = float.MaxValue;
            for (int i = 0; i < ForestRoad.Length - 1; i++)
            {
                Vector2 a = ForestRoad[i];
                Vector2 ab = ForestRoad[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }

            return best;
        }

        private static float HeightMeters(float wx, float wz)
        {
            float broad = Noise(wx, wz, 1f / 320f, 4, 11f);
            float mid = Noise(wx, wz, 1f / 90f, 3, 19f);
            float ridge = 1f - Mathf.Abs(2f * Noise(wx, wz, 1f / 55f, 3, 37f) - 1f);
            float height = (broad - 0.5f) * 96f + (mid - 0.5f) * 18f + ridge * 10f;

            float distance = Vector2.Distance(new Vector2(wx, wz), ClearingCenter);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClearingFlatRadius, ClearingBlendRadius, distance));
            height *= blend;
            height = Mathf.Lerp(height, StarterHouseFloorPad, StarterHousePadWeight(wx, wz));

            float edge = Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz));
            float rim = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TerrainSize * 0.46f, TerrainSize * 0.5f - 6f, edge));
            height += rim * 42f;
            return height;
        }

        private static float Noise(float x, float z, float frequency, int octaves, float seed)
        {
            float sum = 0f;
            float amplitude = 1f;
            float norm = 0f;
            float f = frequency;
            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x * f + seed + 500f, z * f + seed + 500f) * amplitude;
                norm += amplitude;
                amplitude *= 0.5f;
                f *= 2f;
            }

            return sum / norm;
        }

        private sealed class TreeSpacing
        {
            private readonly float _cell;
            private readonly int _width;
            private readonly List<int>[] _cells;
            private readonly List<Vector2> _points = new List<Vector2>();
            private readonly List<float> _gaps = new List<float>();

            public TreeSpacing(float cell)
            {
                _cell = cell;
                _width = Mathf.CeilToInt(TerrainSize / cell) + 2;
                _cells = new List<int>[_width * _width];
            }

            public bool Fits(float x, float z, float gap)
            {
                int cx = Cell(x);
                int cz = Cell(z);
                for (int oz = -3; oz <= 3; oz++)
                {
                    for (int ox = -3; ox <= 3; ox++)
                    {
                        int ix = cx + ox;
                        int iz = cz + oz;
                        if (ix < 0 || iz < 0 || ix >= _width || iz >= _width)
                        {
                            continue;
                        }

                        List<int> bucket = _cells[iz * _width + ix];
                        if (bucket == null)
                        {
                            continue;
                        }

                        for (int i = 0; i < bucket.Count; i++)
                        {
                            int id = bucket[i];
                            float need = Mathf.Max(2.5f, Mathf.Min(gap, _gaps[id]));
                            if ((new Vector2(x, z) - _points[id]).sqrMagnitude < need * need)
                            {
                                return false;
                            }
                        }
                    }
                }

                return true;
            }

            public void Add(float x, float z, float gap)
            {
                int id = _points.Count;
                _points.Add(new Vector2(x, z));
                _gaps.Add(gap);
                int index = Cell(z) * _width + Cell(x);
                if (_cells[index] == null)
                {
                    _cells[index] = new List<int>(4);
                }

                _cells[index].Add(id);
            }

            private int Cell(float value)
            {
                int cell = Mathf.FloorToInt((value + TerrainSize * 0.5f) / _cell);
                return Mathf.Clamp(cell, 0, _width - 1);
            }
        }
    }
}
