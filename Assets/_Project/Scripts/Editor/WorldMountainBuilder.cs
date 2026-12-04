#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using DeforestTheForest.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Builds the stylized flat-shaded low-poly alpine perimeter mountain range, plateau rim cliffs, and rocky outcrops
    /// from the Tripo+Blender FBX models in <c>Assets/_Project/Art/Models/Environment/Mountains/</c> and saves
    /// <c>Assets/_Project/Prefabs/Environment/World/WorldMountainsAndCliffs.prefab</c>.
    /// </summary>
    public static class WorldMountainBuilder
    {
        public const string ModelsRoot = "Assets/_Project/Art/Models/Environment/Mountains";
        public const string MaterialFolder = "Assets/_Project/Materials/Environment/Mountains";
        public const string WorldPrefabFolder = "Assets/_Project/Prefabs/Environment/World";
        public const string PrefabPath = WorldPrefabFolder + "/WorldMountainsAndCliffs.prefab";

        private static readonly string[] MountainModelNames =
        {
            "TripoAlpineRange",
            "AlpineMountainPeak",
            "AlpineMountainTwin",
            "AlpineMountainRidge",
            "CliffWallAngular",
            "CliffOutcropCrag",
            "TripoCliffWall"
        };

        [MenuItem("Tools/Deforest/World/Build Mountains + Cliffs Prefab")]
        public static void BuildAllMenu()
        {
            BuildAll();
        }

        public static GameObject BuildAll()
        {
            WorldBiomeMap.Configure(WorldBiomeConfigSO.Active.map);
            EnsureFolder("Assets/_Project/Materials", "Environment");
            EnsureFolder("Assets/_Project/Materials/Environment", "Mountains");
            EnsureFolder("Assets/_Project/Prefabs/Environment", "World");

            EnsureFbxImportSettings();

            Material matRock = EnsureFlatMaterial("Mat_MountainRock", new Color(0.36f, 0.40f, 0.46f, 1f), null);
            Material matRockDark = EnsureFlatMaterial("Mat_MountainRockDark", new Color(0.24f, 0.28f, 0.34f, 1f), null);
            Material matGrass = EnsureFlatMaterial("Mat_MountainGrass", new Color(0.27f, 0.49f, 0.19f, 1f), null);
            Material matSnow = EnsureFlatMaterial("Mat_MountainSnow", new Color(0.94f, 0.96f, 0.99f, 1f), null);

            Texture2D tripoAlpineTex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                ModelsRoot + "/TripoAlpineRange/Textures/TripoAlpineRange_basecolor.png");
            Texture2D tripoCliffTex = AssetDatabase.LoadAssetAtPath<Texture2D>(
                ModelsRoot + "/TripoCliffWall/Textures/TripoCliffWall_basecolor.png");

            Material matTripoAlpine = EnsureFlatMaterial("Mat_TripoAlpineRange", Color.white, tripoAlpineTex);
            Material matTripoCliff = EnsureFlatMaterial("Mat_TripoCliffWall", Color.white, tripoCliffTex);

            Dictionary<string, GameObject> sourceModels = LoadSourceModels();

            GameObject root = new GameObject("WorldMountainsAndCliffs");
            try
            {
                GameObject perimeterGo = new GameObject("PerimeterAlpineRing");
                perimeterGo.transform.SetParent(root.transform, false);
                BuildPerimeterRing(perimeterGo.transform, sourceModels, matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);

                GameObject plateauCliffsGo = new GameObject("PlateauRimCliffs");
                plateauCliffsGo.transform.SetParent(root.transform, false);
                BuildPlateauCliffs(plateauCliffsGo.transform, sourceModels, matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);

                GameObject outcropsGo = new GameObject("StonyRockyOutcrops");
                outcropsGo.transform.SetParent(root.transform, false);
                BuildStonyOutcrops(outcropsGo.transform, sourceModels, matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[WorldMountainBuilder] Built mountains & cliffs prefab: " + PrefabPath);
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void EnsureFbxImportSettings()
        {
            bool changed = false;
            for (int i = 0; i < MountainModelNames.Length; i++)
            {
                string fbxPath = $"{ModelsRoot}/{MountainModelNames[i]}/{MountainModelNames[i]}.fbx";
                ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null)
                {
                    continue;
                }

                bool dirty = false;
                if (importer.importNormals != ModelImporterNormals.Import)
                {
                    importer.importNormals = ModelImporterNormals.Import;
                    dirty = true;
                }

                if (importer.meshCompression != ModelImporterMeshCompression.Off)
                {
                    importer.meshCompression = ModelImporterMeshCompression.Off;
                    dirty = true;
                }

                if (importer.importCameras)
                {
                    importer.importCameras = false;
                    dirty = true;
                }

                if (importer.importLights)
                {
                    importer.importLights = false;
                    dirty = true;
                }

                if (dirty)
                {
                    importer.SaveAndReimport();
                    changed = true;
                }
            }

            if (changed)
            {
                AssetDatabase.Refresh();
            }
        }

        private static Dictionary<string, GameObject> LoadSourceModels()
        {
            var dict = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            for (int i = 0; i < MountainModelNames.Length; i++)
            {
                string name = MountainModelNames[i];
                string path = $"{ModelsRoot}/{name}/{name}.fbx";
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null)
                {
                    Debug.LogError("[WorldMountainBuilder] Missing FBX asset: " + path);
                    continue;
                }

                dict[name] = go;
            }

            return dict;
        }

        private static void BuildPerimeterRing(
            Transform parent,
            Dictionary<string, GameObject> models,
            Material matRock,
            Material matRockDark,
            Material matGrass,
            Material matSnow,
            Material matTripoAlpine,
            Material matTripoCliff)
        {
            string[] innerCycle = { "TripoAlpineRange", "AlpineMountainPeak", "AlpineMountainRidge", "AlpineMountainTwin" };
            string[] outerCycle = { "AlpineMountainPeak", "TripoAlpineRange", "AlpineMountainTwin", "AlpineMountainRidge" };

            Vector2 timberIn = new Vector2(650f, 440f);
            Vector2 timberOut = new Vector2(-650f, -530f);

            // Inner perimeter ring hugs the 1400x1400m Terrain square smoothly (squircle factor covers diagonal corners too)
            const int innerCount = 40;
            for (int i = 0; i < innerCount; i++)
            {
                float frac = i / (float)innerCount;
                float angle = frac * Mathf.PI * 2f + (Hash01(i, 17) - 0.5f) * 0.035f;
                float ca = Mathf.Abs(Mathf.Cos(angle));
                float sa = Mathf.Abs(Mathf.Sin(angle));
                float squircle = 1f / Mathf.Pow(Mathf.Pow(ca, 3.2f) + Mathf.Pow(sa, 3.2f), 1f / 3.2f);
                float radius = Mathf.Lerp(645f, 705f, Hash01(i, 31)) * squircle;
                float wx = Mathf.Cos(angle) * radius;
                float wz = Mathf.Sin(angle) * radius;
                Vector2 pos2 = new Vector2(wx, wz);

                // Leave dramatic gorge opening where Timber River enters/exits
                if (Vector2.Distance(pos2, timberIn) < 75f || Vector2.Distance(pos2, timberOut) < 75f)
                {
                    continue;
                }

                string modelKey = innerCycle[i % innerCycle.Length];
                if (!models.TryGetValue(modelKey, out GameObject src))
                {
                    continue;
                }

                float groundY = WorldBiomeMap.SampleHeightMeters(
                    Mathf.Clamp(wx, -695f, 695f),
                    Mathf.Clamp(wz, -695f, 695f));

                float sx = Mathf.Lerp(0.95f, 1.38f, Hash01(i, 43));
                float sz = Mathf.Lerp(0.95f, 1.38f, Hash01(i, 59));
                float sy = Mathf.Lerp(1.05f, 1.55f, Hash01(i, 71));
                if (modelKey == "TripoAlpineRange")
                {
                    sx *= 1.08f;
                    sz *= 1.08f;
                    sy *= 1.12f;
                }

                float yaw = -angle * Mathf.Rad2Deg + 90f + (Hash01(i, 89) - 0.5f) * 40f;
                SpawnMountainPiece(
                    parent,
                    $"InnerPeak_{i:00}_{modelKey}",
                    src,
                    new Vector3(wx, groundY - 12f, wz),
                    yaw,
                    new Vector3(sx, sy, sz),
                    addCollider: false,
                    modelKey,
                    matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);
            }

            // Outer towering alpine backdrop ring at squircle r = 795..880m (covers diagonal corners cleanly)
            const int outerCount = 30;
            for (int i = 0; i < outerCount; i++)
            {
                float frac = (i + 0.5f) / outerCount;
                float angle = frac * Mathf.PI * 2f + (Hash01(i, 107) - 0.5f) * 0.045f;
                float ca = Mathf.Abs(Mathf.Cos(angle));
                float sa = Mathf.Abs(Mathf.Sin(angle));
                float squircle = 1f / Mathf.Pow(Mathf.Pow(ca, 3.2f) + Mathf.Pow(sa, 3.2f), 1f / 3.2f);
                float radius = Mathf.Lerp(795f, 880f, Hash01(i, 127)) * squircle;
                float wx = Mathf.Cos(angle) * radius;
                float wz = Mathf.Sin(angle) * radius;

                string modelKey = outerCycle[i % outerCycle.Length];
                if (!models.TryGetValue(modelKey, out GameObject src))
                {
                    continue;
                }

                float sx = Mathf.Lerp(1.35f, 1.85f, Hash01(i, 149));
                float sz = Mathf.Lerp(1.35f, 1.85f, Hash01(i, 163));
                float sy = Mathf.Lerp(1.45f, 2.05f, Hash01(i, 179));

                float yaw = -angle * Mathf.Rad2Deg + 90f + (Hash01(i, 193) - 0.5f) * 50f;
                SpawnMountainPiece(
                    parent,
                    $"OuterPeak_{i:00}_{modelKey}",
                    src,
                    new Vector3(wx, -18f, wz),
                    yaw,
                    new Vector3(sx, sy, sz),
                    addCollider: false,
                    modelKey,
                    matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);
            }
        }

        private static void BuildPlateauCliffs(
            Transform parent,
            Dictionary<string, GameObject> models,
            Material matRock,
            Material matRockDark,
            Material matGrass,
            Material matSnow,
            Material matTripoAlpine,
            Material matTripoCliff)
        {
            IReadOnlyList<PlateauInfo> plateaus = WorldBiomeMap.Plateaus;
            string[] cliffCycle = { "CliffWallAngular", "TripoCliffWall", "CliffOutcropCrag" };

            for (int pIdx = 0; pIdx < plateaus.Count; pIdx++)
            {
                PlateauInfo pl = plateaus[pIdx];
                const int segments = 16;
                for (int s = 0; s < segments; s++)
                {
                    float ang = (s / (float)segments) * Mathf.PI * 2f;
                    Vector2 radial = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));

                    // Keep drivable ramp corridor + generous side shoulders completely clear
                    if (Vector2.Angle(radial, pl.RampDir) < 42f)
                    {
                        continue;
                    }

                    float rimRadius = pl.Radius + 7.5f + (Hash01(pIdx * 31 + s, 211) - 0.5f) * 3.5f;
                    Vector2 pos = pl.Center + radial * rimRadius;

                    if (WorldBiomeMap.SampleRiverSignedDist(pos.x, pos.y) < 12f)
                    {
                        continue;
                    }

                    string modelKey = cliffCycle[(s + pIdx) % cliffCycle.Length];
                    if (!models.TryGetValue(modelKey, out GameObject src))
                    {
                        continue;
                    }

                    float footY = WorldBiomeMap.SampleHeightMeters(pos.x, pos.y);
                    float dropHeight = Mathf.Max(10f, pl.TopY - footY + 3.5f);

                    Vector3 scale;
                    if (modelKey == "TripoCliffWall")
                    {
                        // TripoCliffWall is ~54m wide x 60m tall x 54m deep; scale to crisp plateau cliff wall
                        float hScale = Mathf.Clamp(dropHeight / 58f, 0.28f, 0.56f);
                        scale = new Vector3(0.55f, hScale, 0.52f);
                    }
                    else if (modelKey == "CliffWallAngular")
                    {
                        // CliffWallAngular is ~42m wide x 26m tall x 32m deep
                        float hScale = Mathf.Clamp(dropHeight / 25f, 0.65f, 1.25f);
                        scale = new Vector3(0.88f, hScale, 0.85f);
                    }
                    else
                    {
                        // CliffOutcropCrag is ~26m wide x 20m tall x 24m deep
                        float hScale = Mathf.Clamp(dropHeight / 20f, 0.7f, 1.25f);
                        scale = new Vector3(0.95f, hScale, 0.95f);
                    }

                    // Face outward from plateau center with subtle jitter
                    float yaw = Mathf.Atan2(radial.x, radial.y) * Mathf.Rad2Deg + (Hash01(pIdx * 31 + s, 229) - 0.5f) * 18f;
                    float baseY = footY - 3.5f;

                    SpawnMountainPiece(
                        parent,
                        $"PlateauCliff_{pl.Id}_{s:00}_{modelKey}",
                        src,
                        new Vector3(pos.x, baseY, pos.y),
                        yaw,
                        scale,
                        addCollider: true,
                        modelKey,
                        matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);
                }
            }
        }

        private static void BuildStonyOutcrops(
            Transform parent,
            Dictionary<string, GameObject> models,
            Material matRock,
            Material matRockDark,
            Material matGrass,
            Material matSnow,
            Material matTripoAlpine,
            Material matTripoCliff)
        {
            IReadOnlyList<PlateauInfo> plateaus = WorldBiomeMap.Plateaus;
            int placed = 0;

            for (int attempt = 0; attempt < 260 && placed < 26; attempt++)
            {
                float wx = Mathf.Lerp(175f, 595f, Hash01(attempt, 307));
                float wz = Mathf.Lerp(-355f, 100f, Hash01(attempt, 313));

                if (WorldBiomeMap.SamplePrimaryBiome(wx, wz) != BiomeType.StonyRocky)
                {
                    continue;
                }

                if (Vector2.Distance(new Vector2(wx, wz), WorldBiomeMap.ClearingCenter) < 95f)
                {
                    continue;
                }

                if (WorldBiomeMap.InStarterHouseArea(wx, wz, 24f) || WorldBiomeMap.ForestRoadDistance(wx, wz) < 18f)
                {
                    continue;
                }

                if (WorldBiomeMap.SampleRiverSignedDist(wx, wz) < 15f)
                {
                    continue;
                }

                if (WorldBiomeMap.DistanceToNearestCrossing(wx, wz, out _) < 35f)
                {
                    continue;
                }

                bool nearPlateau = false;
                for (int p = 0; p < plateaus.Count; p++)
                {
                    if (Vector2.Distance(new Vector2(wx, wz), plateaus[p].Center) < plateaus[p].Radius + 40f)
                    {
                        nearPlateau = true;
                        break;
                    }
                }

                if (nearPlateau)
                {
                    continue;
                }

                string modelKey = (placed % 4 == 0) ? "TripoCliffWall" : (placed % 3 == 0 ? "CliffWallAngular" : "CliffOutcropCrag");
                if (!models.TryGetValue(modelKey, out GameObject src))
                {
                    continue;
                }

                float groundY = WorldBiomeMap.SampleHeightMeters(wx, wz);
                float yaw = Hash01(attempt, 331) * 360f;
                Vector3 scale;
                if (modelKey == "TripoCliffWall")
                {
                    float s = Mathf.Lerp(0.32f, 0.46f, Hash01(attempt, 347));
                    scale = new Vector3(s, s * 0.72f, s);
                }
                else if (modelKey == "CliffWallAngular")
                {
                    float s = Mathf.Lerp(0.55f, 0.85f, Hash01(attempt, 353));
                    scale = new Vector3(s, s * 0.85f, s);
                }
                else
                {
                    float s = Mathf.Lerp(0.55f, 1.05f, Hash01(attempt, 367));
                    scale = new Vector3(s, s * Mathf.Lerp(0.8f, 1.2f, Hash01(attempt, 373)), s);
                }

                SpawnMountainPiece(
                    parent,
                    $"StonyCrag_{placed:00}_{modelKey}",
                    src,
                    new Vector3(wx, groundY - 2.5f, wz),
                    yaw,
                    scale,
                    addCollider: true,
                    modelKey,
                    matRock, matRockDark, matGrass, matSnow, matTripoAlpine, matTripoCliff);
                placed++;
            }
        }

        private static void SpawnMountainPiece(
            Transform parent,
            string instanceName,
            GameObject sourceFbx,
            Vector3 worldPos,
            float yawDeg,
            Vector3 scale,
            bool addCollider,
            string modelKey,
            Material matRock,
            Material matRockDark,
            Material matGrass,
            Material matSnow,
            Material matTripoAlpine,
            Material matTripoCliff)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(sourceFbx);
            if (go == null)
            {
                go = Object.Instantiate(sourceFbx);
            }

            go.name = instanceName;
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = scale;
            go.isStatic = true;

            MeshRenderer[] renderers = go.GetComponentsInChildren<MeshRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer mr = renderers[r];
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                mr.gameObject.isStatic = true;

                if (modelKey == "TripoAlpineRange")
                {
                    mr.sharedMaterials = new[] { matTripoAlpine };
                }
                else if (modelKey == "TripoCliffWall")
                {
                    mr.sharedMaterials = new[] { matTripoCliff };
                }
                else
                {
                    Material[] existing = mr.sharedMaterials;
                    Material[] mapped = new Material[Mathf.Max(1, existing.Length)];
                    for (int m = 0; m < mapped.Length; m++)
                    {
                        string srcName = existing != null && m < existing.Length && existing[m] != null
                            ? existing[m].name
                            : string.Empty;
                        mapped[m] = MapBlenderSlotMaterial(srcName, matRock, matRockDark, matGrass, matSnow);
                    }

                    mr.sharedMaterials = mapped;
                }

                if (addCollider)
                {
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null && mr.GetComponent<MeshCollider>() == null)
                    {
                        MeshCollider mc = mr.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                        mc.convex = false;
                    }
                }
            }

            // Ensure base of mesh sits cleanly at worldPos.y even if FBX root offset differs
            Bounds totalBounds = default;
            bool hasBounds = false;
            for (int r = 0; r < renderers.Length; r++)
            {
                if (!hasBounds)
                {
                    totalBounds = renderers[r].bounds;
                    hasBounds = true;
                }
                else
                {
                    totalBounds.Encapsulate(renderers[r].bounds);
                }
            }

            if (hasBounds)
            {
                float dy = worldPos.y - totalBounds.min.y;
                go.transform.position += new Vector3(0f, dy, 0f);
            }
        }

        private static Material MapBlenderSlotMaterial(
            string srcName,
            Material matRock,
            Material matRockDark,
            Material matGrass,
            Material matSnow)
        {
            if (srcName.IndexOf("Snow", StringComparison.OrdinalIgnoreCase) >= 0) return matSnow;
            if (srcName.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0) return matGrass;
            if (srcName.IndexOf("Dark", StringComparison.OrdinalIgnoreCase) >= 0) return matRockDark;
            return matRock;
        }

        private static Material EnsureFlatMaterial(string name, Color color, Texture2D texture)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = GraphicsSettings.currentRenderPipeline != null
                ? Shader.Find("Universal Render Pipeline/Lit")
                : Shader.Find("Standard");

            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.name = name;
            mat.mainTexture = texture;
            mat.color = color;

            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", texture);
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Smoothness", 0.04f);
                mat.SetFloat("_Metallic", 0f);
                if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 0f);
                if (mat.HasProperty("_EnvironmentReflections")) mat.SetFloat("_EnvironmentReflections", 0f);
            }
            else
            {
                mat.SetFloat("_Glossiness", 0.04f);
                mat.SetFloat("_Metallic", 0f);
                if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 0f);
                if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static float Hash01(int i, int salt)
        {
            unchecked
            {
                uint h = (uint)(i * 374761393 + salt * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
#endif
