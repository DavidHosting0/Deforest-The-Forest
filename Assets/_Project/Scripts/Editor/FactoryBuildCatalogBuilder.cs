using System.IO;
using UnityEditor;
using UnityEngine;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Creates <see cref="FactoryBuildCatalogSO"/> + machine entries (motion + preview sprites).
    /// Reference PNGs are temporary card thumbs until Tripo thumbs (machine-only, no logs) land.
    /// </summary>
    public static class FactoryBuildCatalogBuilder
    {
        private const string DataFolder = "Assets/_Project/Data/Factory";
        private const string CatalogPath = DataFolder + "/FactoryBuildCatalog.asset";
        private const string EntrinderPath = DataFolder + "/BuildEntry_Entrinder.asset";
        private const string StammzerteilerPath = DataFolder + "/BuildEntry_Stammzerteiler.asset";
        private const string EntrinderPreview = "Assets/_Project/Art/Models/Machines/Entrinder/Entrinder_preview.png";
        private const string StammzerteilerPreview =
            "Assets/_Project/Art/Models/Machines/LogSplitter/LogSplitter_thumbnail.png";

        [MenuItem("Deforest The Forest/Factory/Build Catalog Assets")]
        public static void Build()
        {
            EnsureFolder(DataFolder);

            FactoryBuildCatalogEntrySO entrinder = UpsertEntry(
                EntrinderPath,
                catalogId: "entrinder",
                displayDe: "Entrindungsmaschine",
                displayEn: "Debarker",
                descriptionDe: "Entrindet ganze Stämme oder Stammstücke. Nebenprodukt: Rinde.",
                cost: 450d,
                powerKw: 18f,
                footprint: new Vector3(6f, 2.28f, 2.69f),
                meta: "18 kW",
                motion: FactoryMachineMotionSpec.EntrinderDefault(),
                previewPath: EntrinderPreview);

            FactoryBuildCatalogEntrySO zerteiler = UpsertEntry(
                StammzerteilerPath,
                catalogId: "stammzerteiler",
                displayDe: "Stammzerteiler",
                displayEn: "Log Bucker",
                descriptionDe: "Ablängen ganzer Stämme zu Stammstücken. Zustand (roh/entrindet) erbt.",
                cost: 800d,
                powerKw: 22f,
                footprint: new Vector3(6f, 3f, 3f),
                meta: "22 kW",
                motion: FactoryMachineMotionSpec.StammzerteilerDefault(),
                previewPath: StammzerteilerPreview);

            FactoryBuildCatalogSO catalog =
                AssetDatabase.LoadAssetAtPath<FactoryBuildCatalogSO>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<FactoryBuildCatalogSO>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            catalog.SetEntries(new[] { entrinder, zerteiler });
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                "[FactoryBuildCatalogBuilder] Wrote " + CatalogPath +
                " with Entrinder + Stammzerteiler (both Tripo).");
        }

        private static FactoryBuildCatalogEntrySO UpsertEntry(
            string assetPath,
            string catalogId,
            string displayDe,
            string displayEn,
            string descriptionDe,
            double cost,
            float powerKw,
            Vector3 footprint,
            string meta,
            FactoryMachineMotionSpec motion,
            string previewPath)
        {
            FactoryBuildCatalogEntrySO entry =
                AssetDatabase.LoadAssetAtPath<FactoryBuildCatalogEntrySO>(assetPath);
            if (entry == null)
            {
                entry = ScriptableObject.CreateInstance<FactoryBuildCatalogEntrySO>();
                AssetDatabase.CreateAsset(entry, assetPath);
            }

            entry.catalogId = catalogId;
            entry.displayNameDe = displayDe;
            entry.displayNameEn = displayEn;
            entry.descriptionDe = descriptionDe;
            entry.category = FactoryBuildCategory.Production;
            entry.productionSubgroupDe = "Holzverarbeitung";
            entry.basePurchaseCost = cost;
            entry.powerKw = powerKw;
            entry.footprintMeters = footprint;
            entry.unlockStage = 1;
            entry.metaLineDe = meta;
            entry.isMachine = true;
            entry.motion = motion;
            // Temporary card art: reference PNGs may still show demo logs; Tripo thumbs replace them.
            entry.previewSprite = AssetDatabase.LoadAssetAtPath<Sprite>(previewPath);
            EditorUtility.SetDirty(entry);
            return entry;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }

            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
