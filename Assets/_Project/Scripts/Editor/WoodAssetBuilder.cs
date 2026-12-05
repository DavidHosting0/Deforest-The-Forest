using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Builds the Wood &amp; Tree Economy prefabs from the Stream A/B models:
    /// <c>Art/Models/Environment/Wood/&lt;LogTrunk|LogPiece&gt;_&lt;Species&gt;/&lt;Asset&gt;.fbx</c> ->
    /// materials (<c>Mat_*_Bark/_Debarked/_CutEnds</c>), LODGroup, colliders, Rigidbody, <see cref="LogTrunk"/> / <see cref="LogPiece"/>,
    /// prefab under <c>Prefabs/Environment/Wood/</c>, and links everything onto the <c>TreeDef_*</c> assets.
    ///
    /// Menu:  DeforestTheForest/Wood/...
    /// Batch: -executeMethod DeforestTheForest.EditorTools.WoodAssetBuilder.BuildWoodPrefabsBatch -buildWoodPrefabs [-woodNoLink]
    ///        -executeMethod DeforestTheForest.EditorTools.WoodAssetBuilder.ValidateWoodMathBatch
    /// Stream E can call <see cref="WirePrefabRoot"/> and <see cref="EnsureMaterials"/> directly for custom prefab layouts.
    /// </summary>
    public static class WoodAssetBuilder
    {
        public const string ModelRoot = "Assets/_Project/Art/Models/Environment/Wood";
        public const string MaterialRoot = "Assets/_Project/Materials/Environment/Wood";
        public const string PrefabRoot = "Assets/_Project/Prefabs/Environment/Wood";
        public const string TreeDataRoot = "Assets/_Project/Data/Trees";
        private const string AudioChannelPath = "Assets/_Project/Data/Audio/AudioEventChannel.asset";

        private const float TrunkLodDistance = 45f;
        private const float PieceLodDistance = 35f;
        private const float CullDistance = 160f;
        private const float AssumedFovDegrees = 60f;

        public struct WoodMaterials
        {
            public Material Bark;
            public Material Debarked;
            public Material CutEnds;
        }

        [Serializable]
        private class ColliderFile
        {
            public ColliderEntry[] colliders = Array.Empty<ColliderEntry>();
            public float[] axis_offset;
        }

        [Serializable]
        private class ColliderEntry
        {
            public string type = "capsule";
            public float[] center;
            public float[] size;
            public float radius;
            public float height;
        }

        public sealed class BuildReport
        {
            public readonly StringBuilder Log = new StringBuilder();
            public int PrefabsBuilt;
            public int PrefabsSkipped;
            public int TreeDefinitionsLinked;
            public int Errors;

            public void Info(string line) => Log.AppendLine(line);

            public void Error(string line)
            {
                Errors++;
                Log.AppendLine("ERROR: " + line);
            }
        }

        [MenuItem("DeforestTheForest/Wood/Build All Wood Materials & Prefabs")]
        public static void BuildAllMenu()
        {
            BuildReport report = BuildAll(true);
            Debug.Log("[WoodAssetBuilder]\n" + report.Log);
        }

        [MenuItem("DeforestTheForest/Wood/Apply Species Data To TreeDefinitions")]
        public static void ApplySpeciesDataMenu()
        {
            BuildReport report = new BuildReport();
            ApplySpeciesDataToTreeDefinitions(report);
            AssetDatabase.SaveAssets();
            Debug.Log("[WoodAssetBuilder]\n" + report.Log);
        }

        [MenuItem("DeforestTheForest/Wood/Validate Species Math")]
        public static void ValidateMathMenu()
        {
            WoodSpeciesCatalog.ValidateAllSpeciesMath();
            BuildReport report = new BuildReport();
            VerifyTreeDefinitions(report);
            Debug.Log("[WoodAssetBuilder] TreeDefinition check\n" + report.Log);
        }

        public static void BuildWoodPrefabsBatch()
        {
            BuildReport report = new BuildReport();
            int exitCode = 0;
            try
            {
                bool link = !HasArg("-woodNoLink");
                report = BuildAll(link);
                exitCode = report.Errors == 0 ? 0 : 6;
            }
            catch (Exception ex)
            {
                report.Info("EXCEPTION: " + ex);
                exitCode = 1;
            }

            WriteBatchReport("wood-build.txt", report.Log.ToString());
            EditorApplication.Exit(exitCode);
        }

        public static void ValidateWoodMathBatch()
        {
            BuildReport report = new BuildReport();
            bool ok = WoodSpeciesCatalog.ValidateAllSpeciesMath(out string math);
            report.Info(math);
            ok &= VerifyTreeDefinitions(report);
            WriteBatchReport("wood-math.txt", report.Log.ToString());
            EditorApplication.Exit(ok ? 0 : 6);
        }

        public static BuildReport BuildAll(bool linkTreeDefinitions)
        {
            BuildReport report = new BuildReport();
            if (!WoodSpeciesCatalog.ValidateAllSpeciesMath(out string math))
            {
                report.Error("Species math validation failed:\n" + math);
                return report;
            }

            EnsureFolder(MaterialRoot);
            EnsureFolder(PrefabRoot);

            IReadOnlyList<WoodSpeciesSpec> all = WoodSpeciesCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                BuildSpecies(all[i], linkTreeDefinitions, report);
            }

            if (linkTreeDefinitions)
            {
                ApplySpeciesDataToTreeDefinitions(report);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            report.Info("Wood build: " + report.PrefabsBuilt + " prefabs built, " + report.PrefabsSkipped
                        + " skipped (model missing), " + report.TreeDefinitionsLinked + " TreeDefinitions linked, " + report.Errors + " errors.");
            return report;
        }

        public static string AssetName(bool trunk, WoodSpeciesSpec spec)
        {
            return (trunk ? "LogTrunk_" : "LogPiece_") + WoodSpeciesCatalog.AssetSuffix(spec.Id);
        }

        private static void BuildSpecies(WoodSpeciesSpec spec, bool link, BuildReport report)
        {
            TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(TreeDataRoot + "/TreeDef_" + WoodSpeciesCatalog.AssetSuffix(spec.Id) + ".asset");
            GameObject piecePrefab = BuildPrefab(spec, false, def, null, report);
            GameObject trunkPrefab = BuildPrefab(spec, true, def, piecePrefab, report);

            if (!link || def == null)
            {
                return;
            }

            WoodMaterials pieceMaterials = LoadMaterials(AssetName(false, spec));
            WoodMaterials trunkMaterials = LoadMaterials(AssetName(true, spec));
            SerializedObject so = new SerializedObject(def);
            List<string> linked = new List<string>();

            if (piecePrefab != null && SetObject(so, "logPiecePrefab", piecePrefab)) linked.Add("logPiecePrefab");
            if (pieceMaterials.Bark != null && SetObject(so, "barkMaterial", pieceMaterials.Bark)) linked.Add("barkMaterial");
            if (pieceMaterials.Debarked != null && SetObject(so, "debarkedWoodMaterial", pieceMaterials.Debarked)) linked.Add("debarkedWoodMaterial");
            if (trunkPrefab != null && SetObject(so, "wholeTrunkPrefab", trunkPrefab)) linked.Add("wholeTrunkPrefab");
            Material cutEnds = pieceMaterials.CutEnds != null ? pieceMaterials.CutEnds : trunkMaterials.CutEnds;
            if (cutEnds != null && SetObject(so, "cutEndsMaterial", cutEnds)) linked.Add("cutEndsMaterial");

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(def);
            if (linked.Count > 0)
            {
                report.TreeDefinitionsLinked++;
                report.Info("Linked " + def.name + ": " + string.Join(", ", linked));
            }
        }

        private static GameObject BuildPrefab(WoodSpeciesSpec spec, bool trunk, TreeDefinition def, GameObject piecePrefab, BuildReport report)
        {
            string assetName = AssetName(trunk, spec);
            string folder = ModelRoot + "/" + assetName;
            string modelPath = folder + "/" + assetName + ".fbx";
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                report.PrefabsSkipped++;
                report.Info("SKIP " + assetName + ": model not found at " + modelPath);
                return null;
            }

            WoodMaterials materials = EnsureMaterials(spec, assetName, folder);

            GameObject root = new GameObject(assetName);
            try
            {
                GameObject mesh = (GameObject)PrefabUtility.InstantiatePrefab(model);
                mesh.name = "Mesh";
                mesh.transform.SetParent(root.transform, false);

                GameObject lod1Mesh = null;
                string lod1Path = folder + "/Variants/" + assetName + "_LOD1.fbx";
                GameObject lod1Model = AssetDatabase.LoadAssetAtPath<GameObject>(lod1Path);
                if (lod1Model == null)
                {
                    lod1Model = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + assetName + "_LOD1.fbx");
                }

                if (lod1Model != null)
                {
                    lod1Mesh = (GameObject)PrefabUtility.InstantiatePrefab(lod1Model);
                    lod1Mesh.name = "Mesh_LOD1";
                    lod1Mesh.transform.SetParent(root.transform, false);
                }

                WirePrefabRoot(root, mesh, lod1Mesh, spec, trunk, materials, folder, def, piecePrefab);

                string prefabPath = PrefabRoot + "/" + assetName + ".prefab";
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                report.PrefabsBuilt++;
                report.Info("BUILT " + prefabPath);
                return saved;
            }
            catch (Exception ex)
            {
                report.Error(assetName + ": " + ex.Message);
                return null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Wires an already assembled prefab root: renderer materials (slot 0 Bark, slot 1 CutEnds), LODGroup,
        /// colliders (from <c>*_collider.json</c> or analytic cylinder), Rigidbody, layer and the LogTrunk / LogPiece component.
        /// </summary>
        public static void WirePrefabRoot(
            GameObject root,
            GameObject lod0Mesh,
            GameObject lod1Mesh,
            WoodSpeciesSpec spec,
            bool trunk,
            WoodMaterials materials,
            string modelFolder,
            TreeDefinition def,
            GameObject piecePrefab)
        {
            Renderer[] lod0 = lod0Mesh.GetComponentsInChildren<Renderer>(true);
            Renderer[] lod1 = lod1Mesh != null ? lod1Mesh.GetComponentsInChildren<Renderer>(true) : Array.Empty<Renderer>();
            AssignMaterials(lod0, materials);
            AssignMaterials(lod1, materials);

            float length = trunk ? spec.TrunkLengthMeters : spec.PieceLengthMeters;
            WireLodGroup(root, lod0, lod1, length, trunk ? TrunkLodDistance : PieceLodDistance);

            ColliderFile file = LoadColliderFile(modelFolder, root.name);
            Vector3 axisOffset = file != null && file.axis_offset != null && file.axis_offset.Length >= 3
                ? new Vector3(file.axis_offset[0], file.axis_offset[1], file.axis_offset[2])
                : Vector3.zero;
            Collider[] colliders = BuildColliders(root, file, spec, trunk, axisOffset);

            Rigidbody body = root.AddComponent<Rigidbody>();
            int weight = trunk ? spec.TotalWeightKg : spec.PieceWeightKg;
            body.mass = Mathf.Clamp(weight, WoodEconomyConstants.MinRigidbodyMassKg, WoodEconomyConstants.MaxRigidbodyMassKg);
            body.angularDamping = trunk ? WoodEconomyConstants.TrunkAngularDamping : 1.4f;
            body.linearDamping = trunk ? WoodEconomyConstants.TrunkLinearDamping : 0.25f;
            body.sleepThreshold = WoodEconomyConstants.TrunkSleepVelocityThreshold;
            body.collisionDetectionMode = trunk ? CollisionDetectionMode.Discrete : CollisionDetectionMode.Continuous;

            int layer = LayerMask.NameToLayer("Log");
            SetLayerRecursive(root, layer >= 0 ? layer : 0);

            AudioEventChannel channel = AssetDatabase.LoadAssetAtPath<AudioEventChannel>(AudioChannelPath);
            if (trunk)
            {
                LogTrunk component = root.AddComponent<LogTrunk>();
                SerializedObject so = new SerializedObject(component);
                SetObject(so, "definition", def);
                SetEnum(so, "fallbackSpecies", (int)spec.Id);
                SetObject(so, "logPiecePrefab", piecePrefab);
                SetObject(so, "trunkRigidbody", body);
                SetObject(so, "visualRoot", lod0Mesh.transform);
                SetObject(so, "audioChannel", channel);
                SetVector3(so, "axisLocalOffset", axisOffset);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                LogPiece component = root.AddComponent<LogPiece>();
                SerializedObject so = new SerializedObject(component);
                SetObject(so, "treeDefinition", def);
                SetObject(so, "logRigidbody", body);
                SetObjectArray(so, "logColliders", colliders);
                SetObject(so, "logRenderer", lod0.Length > 0 ? lod0[0] : null);
                SetInt(so, "barkMaterialIndex", 0);
                SetObject(so, "audioChannel", channel);
                SetFloat(so, "carryWeight", Mathf.Clamp(spec.PieceWeightKg / 50f, 1f, 8f));
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        /// <summary>
        /// Creates or updates <c>Mat_&lt;Asset&gt;_Bark/_Debarked/_CutEnds</c> (Standard shader, URP fallback, GPU instancing).
        /// Uses catalog flat colors only — Tripo photoreal basecolors stretch badly on cylinders and fight the Kenney look.
        /// </summary>
        public static WoodMaterials EnsureMaterials(WoodSpeciesSpec spec, string assetName, string modelFolder)
        {
            EnsureFolder(MaterialRoot);
            // Keep modelFolder referenced so call sites / future LP albedo generators stay wired.
            _ = modelFolder;

            bool premium = spec.Id == WoodSpeciesId.GoldenMaple || spec.Id == WoodSpeciesId.Ironwood;
            WoodMaterials result = new WoodMaterials
            {
                Bark = EnsureMaterial(assetName + "_Bark", null, spec.BarkColor, WoodEconomyConstants.BarkGlossiness),
                Debarked = EnsureMaterial(assetName + "_Debarked", null, spec.DebarkedColor,
                    premium ? WoodEconomyConstants.PremiumDebarkedGlossiness : WoodEconomyConstants.BarkGlossiness),
                CutEnds = EnsureMaterial(assetName + "_CutEnds", null, spec.SapwoodColor, WoodEconomyConstants.BarkGlossiness)
            };
            return result;
        }

        private static WoodMaterials LoadMaterials(string assetName)
        {
            return new WoodMaterials
            {
                Bark = AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/Mat_" + assetName + "_Bark.mat"),
                Debarked = AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/Mat_" + assetName + "_Debarked.mat"),
                CutEnds = AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + "/Mat_" + assetName + "_CutEnds.mat")
            };
        }

        private static Material EnsureMaterial(string suffixedName, Texture2D texture, Color flatColor, float glossiness)
        {
            string path = MaterialRoot + "/Mat_" + suffixedName + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Standard");
                if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                material = new Material(shader) { name = "Mat_" + suffixedName };
                AssetDatabase.CreateAsset(material, path);
            }

            // Always flat tint. Optional texture is only for future authored LP albedos (never white-tint over photoreal).
            if (material.HasProperty("_Color")) material.SetColor("_Color", flatColor);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", flatColor);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_BumpMap")) material.SetTexture("_BumpMap", null);
            if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", glossiness);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", glossiness);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            if (material.HasProperty("_GlossyReflections")) material.SetFloat("_GlossyReflections", 0f);
            if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
            material.DisableKeyword("_NORMALMAP");
            material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Texture2D ConfigureTexture(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                bool changed = importer.anisoLevel != 4 || importer.textureCompression != TextureImporterCompression.CompressedHQ || importer.maxTextureSize < 1024;
                if (changed)
                {
                    importer.anisoLevel = 4;
                    importer.textureCompression = TextureImporterCompression.CompressedHQ;
                    importer.maxTextureSize = Mathf.Max(1024, importer.maxTextureSize);
                    importer.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void AssignMaterials(Renderer[] renderers, WoodMaterials materials)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                int slots = Mathf.Max(1, r.sharedMaterials.Length);
                Material[] mats = new Material[slots];
                for (int s = 0; s < slots; s++)
                {
                    mats[s] = s == 1 ? materials.CutEnds : materials.Bark;
                }

                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }
        }

        private static void WireLodGroup(GameObject root, Renderer[] lod0, Renderer[] lod1, float objectSize, float lodDistance)
        {
            LODGroup group = root.AddComponent<LODGroup>();
            float lod0Transition = ScreenHeightAtDistance(objectSize, lodDistance);
            float cullTransition = ScreenHeightAtDistance(objectSize, CullDistance);
            LOD[] lods;
            if (lod1.Length > 0)
            {
                lods = new[]
                {
                    new LOD(lod0Transition, lod0),
                    new LOD(cullTransition, lod1)
                };
            }
            else
            {
                lods = new[] { new LOD(cullTransition, lod0) };
            }

            group.SetLODs(lods);
            group.RecalculateBounds();
        }

        private static float ScreenHeightAtDistance(float objectSize, float distance)
        {
            float tan = Mathf.Tan(AssumedFovDegrees * 0.5f * Mathf.Deg2Rad);
            return Mathf.Clamp(objectSize / (2f * distance * tan), 0.001f, 0.99f);
        }

        private static Collider[] BuildColliders(GameObject root, ColliderFile file, WoodSpeciesSpec spec, bool trunk, Vector3 axisOffset)
        {
            // Colliders live on a child so LogPiece.ApplyVariation (root CapsuleCollider / "Visual" child) never rescales them.
            GameObject holder = new GameObject("Collider");
            holder.transform.SetParent(root.transform, false);
            List<Collider> result = new List<Collider>();
            float length = trunk ? spec.TrunkLengthMeters : spec.PieceLengthMeters;
            float diameter = spec.TrunkDiameterMeters;

            if (file != null && file.colliders != null && file.colliders.Length > 0)
            {
                for (int i = 0; i < file.colliders.Length; i++)
                {
                    ColliderEntry e = file.colliders[i];
                    Vector3 center = e.center != null && e.center.Length >= 3 ? new Vector3(e.center[0], e.center[1], e.center[2]) : axisOffset;
                    if (string.Equals(e.type, "box", StringComparison.OrdinalIgnoreCase) && e.size != null && e.size.Length >= 3)
                    {
                        BoxCollider box = holder.AddComponent<BoxCollider>();
                        box.center = center;
                        box.size = new Vector3(e.size[0], e.size[1], e.size[2]);
                        result.Add(box);
                    }
                    else
                    {
                        CapsuleCollider capsule = holder.AddComponent<CapsuleCollider>();
                        capsule.direction = 2;
                        capsule.center = center;
                        capsule.radius = e.radius > 0f ? e.radius : diameter * 0.5f;
                        capsule.height = e.height > 0f ? e.height : length;
                        result.Add(capsule);
                    }
                }
            }
            else
            {
                CapsuleCollider capsule = holder.AddComponent<CapsuleCollider>();
                capsule.direction = 2;
                capsule.center = axisOffset;
                capsule.radius = diameter * 0.5f;
                capsule.height = Mathf.Max(length, diameter);
                result.Add(capsule);
            }

            return result.ToArray();
        }

        private static ColliderFile LoadColliderFile(string modelFolder, string assetName)
        {
            string path = modelFolder + "/" + assetName + "_collider.json";
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<ColliderFile>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Writes the catalog values onto the TreeDef_* assets: legacy fields always, extended fields
        /// (rarity, trunk/piece dimensions, density, whole-trunk value, planks, chips, accent colours) as soon as
        /// <c>TreeDefinition</c> declares them (Stream E).
        /// </summary>
        public static void ApplySpeciesDataToTreeDefinitions(BuildReport report)
        {
            IReadOnlyList<WoodSpeciesSpec> all = WoodSpeciesCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                WoodSpeciesSpec s = all[i];
                string path = TreeDataRoot + "/TreeDef_" + WoodSpeciesCatalog.AssetSuffix(s.Id) + ".asset";
                TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(path);
                if (def == null)
                {
                    report.Error("Missing " + path);
                    continue;
                }

                SerializedObject so = new SerializedObject(def);
                SetInt(so, "requiredToolTier", s.RequiredToolTier);
                SetFloat(so, "maxHealth", s.MaxHealth);
                SetFloat(so, "buckingHealthPerCut", s.BuckHealthPerCut);
                SetInt(so, "logSegmentCount", s.PieceCount);
                SetFloat(so, "logLength", s.PieceLengthMeters);
                SetFloat(so, "referenceHeight", s.TreeHeightMeters);
                SetInt(so, "minLogSegments", WoodEconomyConstants.MinLogSegments);
                SetInt(so, "maxLogSegments", WoodEconomyConstants.MaxLogSegments);
                SetDouble(so, "baseLogValue", s.PieceSaleValue);
                SetFloat(so, "debarkedValueMultiplier", s.DebarkedValueMultiplier);

                SetEnum(so, "rarity", (int)s.Rarity);
                SetFloat(so, "trunkLengthMeters", s.TrunkLengthMeters);
                SetFloat(so, "trunkDiameterMeters", s.TrunkDiameterMeters);
                SetFloat(so, "woodDensityKgPerM3", s.DensityKgPerM3);
                SetFloat(so, "pieceLengthMeters", s.PieceLengthMeters);
                SetDouble(so, "wholeTrunkSaleValue", s.WholeTrunkSaleValue);
                SetInt(so, "planksPerPiece", s.PlanksPerPiece);
                SetDouble(so, "plankUnitSaleValue", s.PlankUnitSaleValue);
                SetInt(so, "chipsPerPiece", s.ChipsPerPiece);
                SetColor(so, "barkAccentColor", s.BarkAccentColor);
                SetColor(so, "heartwoodAccentColor", s.HeartwoodColor);

                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(def);
                report.Info("Applied catalog data to " + def.name);
            }
        }

        public static bool VerifyTreeDefinitions(BuildReport report)
        {
            bool ok = true;
            IReadOnlyList<WoodSpeciesSpec> all = WoodSpeciesCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                string suffix = WoodSpeciesCatalog.AssetSuffix(all[i].Id);
                TreeDefinition def = AssetDatabase.LoadAssetAtPath<TreeDefinition>(TreeDataRoot + "/TreeDef_" + suffix + ".asset");
                StringBuilder errors = new StringBuilder();
                if (!WoodSpeciesCatalog.ValidateTreeDefinition(def, errors))
                {
                    ok = false;
                    report.Error(errors.ToString().TrimEnd());
                }
                else
                {
                    report.Info("OK   TreeDef_" + suffix);
                }
            }

            return ok;
        }

        private static bool SetObject(SerializedObject so, string name, UnityEngine.Object value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null || p.propertyType != SerializedPropertyType.ObjectReference)
            {
                return false;
            }

            p.objectReferenceValue = value;
            return true;
        }

        private static void SetObjectArray(SerializedObject so, string name, UnityEngine.Object[] values)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null || !p.isArray)
            {
                return;
            }

            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }

        private static void SetInt(SerializedObject so, string name, int value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Integer) p.intValue = value;
        }

        private static void SetEnum(SerializedObject so, string name, int value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Enum) p.enumValueIndex = value;
        }

        private static void SetFloat(SerializedObject so, string name, float value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.floatValue = value;
        }

        private static void SetDouble(SerializedObject so, string name, double value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.doubleValue = value;
        }

        private static void SetColor(SerializedObject so, string name, Color value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Color) p.colorValue = value;
        }

        private static void SetVector3(SerializedObject so, string name, Vector3 value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null && p.propertyType == SerializedPropertyType.Vector3) p.vector3Value = value;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            for (int i = 0; i < go.transform.childCount; i++)
            {
                SetLayerRecursive(go.transform.GetChild(i).gameObject, layer);
            }
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath))
            {
                return;
            }

            string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetPath));
        }

        private static bool HasArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteBatchReport(string fileName, string content)
        {
            try
            {
                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string dir = Path.Combine(projectRoot, "Logs");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, fileName), content);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[WoodAssetBuilder] Could not write report: " + ex.Message);
            }

            Debug.Log("[WoodAssetBuilder]\n" + content);
        }
    }
}
