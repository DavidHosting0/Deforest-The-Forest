using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>Baumodus segment chips (Kap. 13.4).</summary>
    public enum FactoryBuildCategory
    {
        Recent = 0,
        Service = 1,
        Logistics = 2,
        Production = 3,
        Power = 4,
        Water = 5,
        Parts = 6
    }

    public static class FactoryBuildCategoryLabels
    {
        public static string DisplayDe(FactoryBuildCategory category)
        {
            switch (category)
            {
                case FactoryBuildCategory.Recent: return "ZULETZT";
                case FactoryBuildCategory.Service: return "SERVICE";
                case FactoryBuildCategory.Logistics: return "LOGISTIK";
                case FactoryBuildCategory.Production: return "PRODUKTION";
                case FactoryBuildCategory.Power: return "STROM";
                case FactoryBuildCategory.Water: return "WASSER";
                case FactoryBuildCategory.Parts: return "BAUTEILE";
                default: return category.ToString().ToUpperInvariant();
            }
        }
    }

    /// <summary>
    /// One buildable industry machine/belt for Baumodus (Taste B). Data-driven so Carlo can
    /// add machines as new assets (preview, name, category, motion) without UI code changes.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Deforest The Forest/Factory/Build Catalog Entry",
        fileName = "BuildEntry_")]
    public sealed class FactoryBuildCatalogEntrySO : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Stable id — must match IndustryCatalog / ProcessingMachine / VisualFactory (e.g. entrinder).")]
        public string catalogId = "entrinder";
        public string displayNameDe = "Entrindungsmaschine";
        public string displayNameEn = "Debarker";
        [TextArea(2, 5)] public string descriptionDe =
            "Entrindet ganze Stämme oder Stammstücke. Nebenprodukt: Rinde.";
        public FactoryBuildCategory category = FactoryBuildCategory.Production;
        [Tooltip("Optional sub-label under PRODUKTION (Holz / Nebenprodukt).")]
        public string productionSubgroupDe = "Holzverarbeitung";

        [Header("Economy & Stats")]
        public double basePurchaseCost = 450d;
        public float powerKw = 18f;
        public Vector3 footprintMeters = new Vector3(4f, 3f, 2f);
        [Min(1)] public int unlockStage = 1;
        public string unlockHintDe = string.Empty;
        public string metaLineDe = "18 kW";

        [Header("Placement")]
        [Tooltip("True = machine, false = belt / logistics piece.")]
        public bool isMachine = true;
        [Tooltip("Optional override prefab; null → FactoryMachineVisualFactory / IndustryConfig.")]
        public GameObject placePrefab;

        [Header("UI")]
        [Tooltip("Card/detail thumb. Reference PNGs may still show demo logs — Tripo thumbs (machine-only) replace them.")]
        public Sprite previewSprite;
        [Tooltip("Optional animated preview prefab for the detail column (spins via motion). Machine mesh only — no logs.")]
        public GameObject previewPrefab;

        [Header("Motion (optional)")]
        [Tooltip("Named rollers / parts that spin while running or in detail preview.")]
        public FactoryMachineMotionSpec motion;

        public string GetDisplayName(bool german = true) =>
            german
                ? (string.IsNullOrEmpty(displayNameDe) ? catalogId : displayNameDe)
                : (string.IsNullOrEmpty(displayNameEn) ? displayNameDe : displayNameEn);

        public string FormatPrice() => "$" + basePurchaseCost.ToString("N0");

        public string FormatMetaLine()
        {
            if (!string.IsNullOrEmpty(metaLineDe))
            {
                return metaLineDe;
            }

            if (powerKw > 0.01f)
            {
                return powerKw.ToString("0") + " kW";
            }

            return string.Empty;
        }

        public string FormatFootprint() =>
            footprintMeters.x.ToString("0") + "×" + footprintMeters.z.ToString("0") + "×" +
            footprintMeters.y.ToString("0") + " m";
    }

    /// <summary>
    /// Master list of Baumodus cards. Add new machines by creating Entry SOs and dropping them here.
    /// </summary>
    [CreateAssetMenu(
        menuName = "Deforest The Forest/Factory/Build Catalog",
        fileName = "FactoryBuildCatalog")]
    public sealed class FactoryBuildCatalogSO : ScriptableObject
    {
        [SerializeField] private FactoryBuildCatalogEntrySO[] entries = Array.Empty<FactoryBuildCatalogEntrySO>();

        public IReadOnlyList<FactoryBuildCatalogEntrySO> Entries => entries;

        public FactoryBuildCatalogEntrySO Find(string catalogId)
        {
            if (string.IsNullOrEmpty(catalogId) || entries == null)
            {
                return null;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                FactoryBuildCatalogEntrySO e = entries[i];
                if (e != null && string.Equals(e.catalogId, catalogId, StringComparison.OrdinalIgnoreCase))
                {
                    return e;
                }
            }

            return null;
        }

        public void CollectByCategory(FactoryBuildCategory category, List<FactoryBuildCatalogEntrySO> into)
        {
            into.Clear();
            if (entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                FactoryBuildCatalogEntrySO e = entries[i];
                if (e == null)
                {
                    continue;
                }

                if (e.category == category)
                {
                    into.Add(e);
                }
            }
        }

        public void SetEntries(FactoryBuildCatalogEntrySO[] next)
        {
            entries = next ?? Array.Empty<FactoryBuildCatalogEntrySO>();
        }
    }
}
