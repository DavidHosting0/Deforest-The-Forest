using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// Fahrzeuge tab of the Garage UI: thumbnail strip with the whole catalog (locked vehicles greyed), stat rows with bars
    /// for the selected vehicle, and purchase details (price, owned count, money left) in the shared detail panel.
    /// </summary>
    public sealed class VehicleCatalogPanelUI : MonoBehaviour
    {
        private static readonly VehicleTier[] TierOrder = { VehicleTier.Tier1, VehicleTier.Tier2, VehicleTier.Tier3, VehicleTier.Special };

        private readonly List<VehicleDefinitionSO> _sorted = new List<VehicleDefinitionSO>(24);
        private readonly List<GarageSelectorStrip.Item> _items = new List<GarageSelectorStrip.Item>(24);
        private readonly List<GameObject> _statRows = new List<GameObject>(6);

        private GarageSelectorStrip _strip;
        private RectTransform _statContent;
        private GarageDetailView _detail;
        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private VehicleDefinitionSO _selected;
        private bool _built;

        public VehicleDefinitionSO SelectedDefinition => _selected;

        public event Action<VehicleDefinitionSO> OnBuyRequested;

        public void EnsureBuiltUnder(Transform parent, GarageDetailView detail)
        {
            _detail = detail;
            if (_built)
            {
                return;
            }

            _built = true;
            RectTransform root = GarageUiKit.NewRect("CatalogTabContent", parent);
            GarageUiKit.Stretch(root);
            GarageUiKit.AddVertical(root.gameObject, 14f, 0, 0, 0, 0, TextAnchor.UpperCenter);

            _strip = GarageSelectorStrip.Build(root, "CatalogSelectorRow");
            _strip.SetEmptyHint("Der Katalog ist leer.");
            GarageUiKit.NewDivider(root);

            GarageUiKit.NewVerticalList(root, "CatalogStats", out _statContent);
        }

        public void Refresh(VehicleFleetManager fleet, EconomyManager economy)
        {
            _fleet = fleet != null ? fleet : VehicleFleetManager.Instance;
            _economy = economy != null ? economy : FindFirstObjectByType<EconomyManager>();
            if (_strip == null)
            {
                return;
            }

            SortCatalog();
            if (_selected == null || !_sorted.Contains(_selected))
            {
                _selected = FirstAffordableOrFirst();
            }

            RebuildStrip();
            RebuildStats();
            RefreshDetail();
        }

        private void SortCatalog()
        {
            _sorted.Clear();
            if (_fleet == null || _fleet.Catalog == null)
            {
                return;
            }

            IReadOnlyList<VehicleDefinitionSO> catalog = _fleet.Catalog;
            for (int t = 0; t < TierOrder.Length; t++)
            {
                for (int i = 0; i < catalog.Count; i++)
                {
                    if (catalog[i] != null && catalog[i].tier == TierOrder[t])
                    {
                        _sorted.Add(catalog[i]);
                    }
                }
            }
        }

        private VehicleDefinitionSO FirstAffordableOrFirst()
        {
            for (int i = 0; i < _sorted.Count; i++)
            {
                if (_fleet.IsUnlocked(_sorted[i]))
                {
                    return _sorted[i];
                }
            }

            return _sorted.Count > 0 ? _sorted[0] : null;
        }

        private void RebuildStrip()
        {
            _items.Clear();
            int selectedIndex = -1;
            for (int i = 0; i < _sorted.Count; i++)
            {
                VehicleDefinitionSO def = _sorted[i];
                if (ReferenceEquals(def, _selected)) selectedIndex = i;
                int owned = _fleet.GetOwnedCount(def.vehicleId);
                _items.Add(new GarageSelectorStrip.Item
                {
                    Thumb = GarageUiKit.ThumbFor(def),
                    Label = def.GetDisplayName(german: true),
                    Badge = owned > 0 ? "Besitz " + owned : string.Empty,
                    Locked = !_fleet.IsUnlocked(def)
                });
            }

            _strip.Rebuild(_items, selectedIndex, index =>
            {
                if (index < 0 || index >= _sorted.Count) return;
                _selected = _sorted[index];
                _strip.SetSelected(index);
                RebuildStats();
                RefreshDetail();
            });
        }

        private void RebuildStats()
        {
            GarageUiKit.ClearChildren(_statRows);
            if (_statContent == null || _selected == null)
            {
                return;
            }

            VehicleDefinitionSO def = _selected;
            float maxSpeed = 1f, maxTank = 1f, maxCargo = 1f, maxSeats = 1f, maxBurnHour = 1f, maxBurnKm = 1f;
            for (int i = 0; i < _sorted.Count; i++)
            {
                VehicleDefinitionSO d = _sorted[i];
                maxSpeed = Mathf.Max(maxSpeed, d.maxSpeedKmh);
                maxTank = Mathf.Max(maxTank, d.driveTankCapacityLiters);
                maxCargo = Mathf.Max(maxCargo, d.baseCargoCapacity);
                maxSeats = Mathf.Max(maxSeats, d.seatCount);
                if (d.UsesLitersPerHour) maxBurnHour = Mathf.Max(maxBurnHour, d.baseFuelConsumption);
                else maxBurnKm = Mathf.Max(maxBurnKm, d.baseFuelConsumption);
            }

            string fuelUnit = def.UsesLitersPerHour ? "L/h" : "L/100km";
            float burnMax = def.UsesLitersPerHour ? maxBurnHour : maxBurnKm;

            AddStatRow(GarageIcon.Gauge, "Höchsttempo", $"{def.maxSpeedKmh:0} km/h", def.maxSpeedKmh / maxSpeed, GarageUiKit.Gold);
            AddStatRow(GarageIcon.Drop, "Tank", $"{def.driveTankCapacityLiters:0} L", def.driveTankCapacityLiters / maxTank, GarageUiKit.Teal);
            AddStatRow(GarageIcon.Box, "Kapazität", def.baseCargoCapacity.ToString(), def.baseCargoCapacity / maxCargo, GarageUiKit.Emerald);
            AddStatRow(GarageIcon.Bolt, "Verbrauch", $"{def.baseFuelConsumption:0.#} {fuelUnit}", def.baseFuelConsumption / burnMax, GarageUiKit.Wood);
            AddStatRow(GarageIcon.Person, "Sitze", def.seatCount.ToString(), def.seatCount / maxSeats, GarageUiKit.Gold);
        }

        private void AddStatRow(GarageIcon icon, string label, string value, float fill, Color barColor)
        {
            Image row = GarageUiKit.NewRounded("Stat_" + label, _statContent, GarageUiKit.RowFill, 16f);
            GarageUiKit.AddHorizontal(row.gameObject, 18f, 16, 24, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 78f, 78f, 1f);

            Image iconBg = GarageUiKit.NewRounded("IconBg", row.transform, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(iconBg.gameObject, 54f, 54f, 54f, 54f);
            Image glyph = GarageUiKit.NewIcon(iconBg.transform, "Icon", icon, GarageUiKit.Gold, 32f);
            GarageUiKit.SetLayout(glyph.gameObject).ignoreLayout = true;
            RectTransform grt = glyph.rectTransform;
            grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
            grt.sizeDelta = new Vector2(32f, 32f);
            grt.anchoredPosition = Vector2.zero;

            TMP_Text l = GarageUiKit.NewText(row.transform, "Label", label, 20f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextSecondary);
            l.characterSpacing = 1.6f;
            GarageUiKit.SetLayout(l.gameObject, 190f, 190f, 54f, 54f);

            GarageUiKit.NewBar(row.transform, "Bar", fill, barColor, 16f);

            TMP_Text v = GarageUiKit.NewText(row.transform, "Value", value, 27f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(v.gameObject, 190f, 190f, 54f, 54f);
            _statRows.Add(row.gameObject);
        }

        private void RefreshDetail()
        {
            if (_detail == null)
            {
                return;
            }

            if (_selected == null || _fleet == null)
            {
                _detail.ShowEmpty("Der Fahrzeugkatalog ist leer.");
                return;
            }

            VehicleDefinitionSO def = _selected;
            string lockReason = _fleet.GetLockReason(def);
            bool unlocked = string.IsNullOrEmpty(lockReason);
            double cost = _fleet.GetNextPurchaseCost(def);
            double money = _economy != null ? _economy.CurrentMoney : 0d;
            bool canBuy = unlocked && _fleet.CanAfford(def);
            int owned = _fleet.GetOwnedCount(def.vehicleId);

            string description = !string.IsNullOrEmpty(def.description)
                ? def.description
                : "Robustes Arbeitsfahrzeug für den Forstbetrieb.";
            _detail.Show(GarageUiKit.TierLabel(def.tier), def.GetDisplayName(german: true), description, GarageUiKit.ThumbFor(def), Color.white);
            _detail.SetRows(
                new GarageDetailRow("Preis", NumberFormatter.FormatCurrency(cost), !unlocked || canBuy ? GarageUiKit.Gold : GarageUiKit.Danger),
                new GarageDetailRow("Besitz", owned > 0 ? owned + " im Fuhrpark" : "noch keins"),
                new GarageDetailRow("Status", unlocked ? "Verfügbar" : "Gesperrt", unlocked ? GarageUiKit.Emerald : GarageUiKit.Danger),
                new GarageDetailRow("Guthaben", NumberFormatter.FormatCurrency(money)));

            if (!unlocked)
            {
                _detail.SetAction("Gesperrt", false, null);
                _detail.SetFooter(lockReason, GarageUiKit.Danger);
            }
            else if (!canBuy)
            {
                _detail.SetAction("Kaufen", false, null);
                _detail.SetFooter("Dir fehlen " + NumberFormatter.FormatCurrency(cost - money), GarageUiKit.Danger);
            }
            else if (DevCheats.VehicleBypassActive)
            {
                _detail.SetAction("Kaufen", true, () => OnBuyRequested?.Invoke(def));
                _detail.SetFooter("Dev-Cheat: kostenlos, Stämme/Level/Geld ignoriert", GarageUiKit.Emerald);
            }
            else
            {
                _detail.SetAction("Kaufen", true, () => OnBuyRequested?.Invoke(def));
                _detail.SetFooter("Danach bleiben " + NumberFormatter.FormatCurrency(money - cost), GarageUiKit.TextSecondary);
            }
        }
    }
}
