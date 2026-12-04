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
    /// Upgrades tab of the Garage UI: thumbnail strip of owned vehicles, four upgrade rows (icon, name, level pips,
    /// price chip) and a live stat summary. The selected row feeds the shared <see cref="GarageDetailView"/>
    /// (current vs. next value, cost, money left after buying, install button).
    /// </summary>
    public sealed class VehicleUpgradePanelUI : MonoBehaviour
    {
        private readonly List<GameObject> _spawnedSlotRows = new List<GameObject>(4);
        private readonly List<GameObject> _spawnedSummary = new List<GameObject>(4);
        private readonly List<FleetVehicle> _stripVehicles = new List<FleetVehicle>(16);
        private readonly List<GarageSelectorStrip.Item> _stripItems = new List<GarageSelectorStrip.Item>(16);

        private GarageSelectorStrip _strip;
        private RectTransform _rowsContent;
        private RectTransform _summaryRow;
        private ScrollRect _rowsScroll;
        private GarageDetailView _detail;

        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private FleetVehicle _selected;
        private int _selectedSlot;
        private bool _built;

        public FleetVehicle SelectedVehicle => _selected;

        public event Action<FleetVehicle> OnSelectedVehicleChanged;
        public event Action<FleetVehicle, int> OnUpgradePurchased;

        /// <summary>Builds the tab layout under <paramref name="parent"/> and binds the shared detail panel.</summary>
        public void EnsureBuiltUnder(Transform parent, GarageDetailView detail)
        {
            _detail = detail;
            if (_built)
            {
                return;
            }

            _built = true;
            RectTransform root = GarageUiKit.NewRect("UpgradeTabContent", parent);
            GarageUiKit.Stretch(root);
            GarageUiKit.AddVertical(root.gameObject, 14f, 0, 0, 0, 0, TextAnchor.UpperCenter);

            _strip = GarageSelectorStrip.Build(root, "VehicleSelectorRow");
            _strip.SetEmptyHint("Noch keine Fahrzeuge im Fuhrpark. Kaufe zuerst ein Fahrzeug im Tab \"Fahrzeuge\".");
            GarageUiKit.NewDivider(root);

            _rowsScroll = GarageUiKit.NewVerticalList(root, "UpgradeRows", out _rowsContent);

            _summaryRow = GarageUiKit.NewRect("StatSummary", root);
            GarageUiKit.AddHorizontal(_summaryRow.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(_summaryRow.gameObject, -1f, -1f, 86f, 86f, 1f, 0f);
        }

        public void Refresh(VehicleFleetManager fleet, EconomyManager economy, FleetVehicle selected)
        {
            _fleet = fleet != null ? fleet : VehicleFleetManager.Instance;
            _economy = economy != null ? economy : FindFirstObjectByType<EconomyManager>();
            _selected = selected;

            if (_selected == null || !_selected.IsAlive)
            {
                _selected = FindFirstAliveVehicle();
            }

            if (_strip == null)
            {
                return;
            }

            RebuildStrip();
            RebuildRows();
            RebuildSummary();
            RefreshDetail();
        }

        private void RebuildStrip()
        {
            _stripVehicles.Clear();
            _stripItems.Clear();
            int selectedIndex = -1;

            if (_fleet != null)
            {
                IReadOnlyList<FleetVehicle> vehicles = _fleet.Vehicles;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    FleetVehicle fv = vehicles[i];
                    if (fv == null || !fv.IsAlive) continue;

                    if (ReferenceEquals(fv, _selected)) selectedIndex = _stripVehicles.Count;
                    _stripVehicles.Add(fv);
                    _stripItems.Add(new GarageSelectorStrip.Item
                    {
                        Thumb = GarageUiKit.ThumbFor(fv.Definition),
                        Label = fv.Definition != null ? fv.Definition.GetDisplayName(german: true) : fv.GameObject.name,
                        Badge = fv.Upgrades != null ? TotalLevels(fv.Upgrades) + "/" + TotalMaxLevels(fv.Upgrades) : string.Empty,
                        Locked = false
                    });
                }
            }

            _strip.Rebuild(_stripItems, selectedIndex, OnStripSelected);
        }

        private void OnStripSelected(int index)
        {
            if (index < 0 || index >= _stripVehicles.Count) return;
            _selected = _stripVehicles[index];
            _selectedSlot = 0;
            OnSelectedVehicleChanged?.Invoke(_selected);
            Refresh(_fleet, _economy, _selected);
        }

        private bool HasVehicle => _selected != null && _selected.IsAlive && _selected.Upgrades != null && _selected.Definition != null;

        private void RebuildRows()
        {
            GarageUiKit.ClearChildren(_spawnedSlotRows);
            if (_rowsContent == null || !HasVehicle)
            {
                return;
            }

            VehicleDefinitionSO def = _selected.Definition;
            VehicleUpgradeComponent upgrades = _selected.Upgrades;
            _selectedSlot = Mathf.Clamp(_selectedSlot, 0, VehicleDefinitionSO.UpgradeSlotCount - 1);

            for (int slot = 0; slot < VehicleDefinitionSO.UpgradeSlotCount; slot++)
            {
                if (!def.TryGetUpgradeSlot(slot, out VehicleUpgradeSlotDef slotDef))
                {
                    continue;
                }

                _spawnedSlotRows.Add(BuildSlotRow(upgrades, slot, slotDef));
            }
        }

        private GameObject BuildSlotRow(VehicleUpgradeComponent upgrades, int slotIndex, VehicleUpgradeSlotDef slotDef)
        {
            bool selected = slotIndex == _selectedSlot;
            Button row = GarageUiKit.NewRow(_rowsContent, "UpgradeSlot_" + slotIndex, 78f, selected);

            int level = upgrades.GetLevel(slotIndex);
            int maxLevel = upgrades.GetMaxLevel(slotIndex);
            bool maxed = upgrades.IsMaxed(slotIndex);

            Image iconBg = GarageUiKit.NewRounded("IconBg", row.transform, new Color(0.024f, 0.046f, 0.037f, 1f), 14f);
            GarageUiKit.SetLayout(iconBg.gameObject, 54f, 54f, 54f, 54f);
            Image icon = GarageUiKit.NewIcon(iconBg.transform, "Icon", GarageUiKit.IconForStat(slotDef.primaryStat), selected ? GarageUiKit.Gold : GarageUiKit.TextSecondary, 30f);
            GarageUiKit.SetLayout(icon.gameObject).ignoreLayout = true;
            RectTransform irt = icon.rectTransform;
            irt.anchorMin = new Vector2(0.5f, 0.5f);
            irt.anchorMax = new Vector2(0.5f, 0.5f);
            irt.sizeDelta = new Vector2(32f, 32f);
            irt.anchoredPosition = Vector2.zero;

            RectTransform info = GarageUiKit.NewRect("Info", row.transform);
            GarageUiKit.AddVertical(info.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(info.gameObject, 120f, -1f, -1f, -1f, 1f);

            string title = !string.IsNullOrEmpty(slotDef.displayNameDe) ? slotDef.displayNameDe : slotDef.slotId;
            TMP_Text name = GarageUiKit.NewText(info, "Name", title, 25f, FontStyles.Bold, selected ? GarageUiKit.Gold : GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(name.gameObject, -1f, -1f, 30f, 30f, 1f);
            string delta = maxed ? "Maximalstufe erreicht" : upgrades.DescribeNextLevel(slotIndex);
            TMP_Text deltaText = GarageUiKit.NewText(info, "Delta", delta, 17f, FontStyles.Normal, maxed ? GarageUiKit.Emerald : GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(deltaText.gameObject, -1f, -1f, 22f, 22f, 1f);

            RectTransform pips = GarageUiKit.Pips(row.transform, "Pips", level, maxLevel, 16f);
            GarageUiKit.SetLayout(pips.gameObject, -1f, -1f, 24f, 24f);

            bool canBuy = upgrades.CanPurchase(slotIndex, _economy, out _);
            string chipText = maxed ? "MAX" : NumberFormatter.FormatCurrency(upgrades.GetNextCost(slotIndex));
            RectTransform chip = GarageUiKit.PriceChip(row.transform, "PriceChip", chipText, canBuy && !maxed, 44f, 23f);
            GarageUiKit.SetLayout(chip.gameObject, 132f, -1f, 44f, 44f);

            int captured = slotIndex;
            row.onClick.AddListener(() =>
            {
                _selectedSlot = captured;
                RebuildRows();
                RefreshDetail();
            });
            return row.gameObject;
        }

        private void RebuildSummary()
        {
            GarageUiKit.ClearChildren(_spawnedSummary);
            if (_summaryRow == null || !HasVehicle)
            {
                return;
            }

            VehicleUpgradeComponent up = _selected.Upgrades;
            VehicleDefinitionSO def = _selected.Definition;
            string fuelUnit = def.UsesLitersPerHour ? "L/h" : "L/100km";
            AddSummaryCell("Höchsttempo", $"{up.MaxSpeedKmh:0.#} km/h", GarageIcon.Gauge);
            AddSummaryCell("Tank", $"{up.FuelTankLiters:0} L", GarageIcon.Drop);
            AddSummaryCell("Kapazität", up.CargoCapacity.ToString(), GarageIcon.Box);
            AddSummaryCell("Verbrauch", $"{def.baseFuelConsumption * up.FuelConsumptionMultiplier:0.#} {fuelUnit}", GarageIcon.Bolt);
        }

        private void AddSummaryCell(string label, string value, GarageIcon icon)
        {
            Image cell = GarageUiKit.NewRounded("Stat_" + label, _summaryRow, new Color(0.024f, 0.046f, 0.037f, 0.96f), 14f);
            GarageUiKit.AddHorizontal(cell.gameObject, 12f, 16, 12, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(cell.gameObject, -1f, -1f, 86f, 86f, 1f);
            GarageUiKit.NewIcon(cell.transform, "Icon", icon, GarageUiKit.Gold, 30f);

            RectTransform col = GarageUiKit.NewRect("Col", cell.transform);
            GarageUiKit.AddVertical(col.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(col.gameObject, -1f, -1f, -1f, -1f, 1f);
            TMP_Text l = GarageUiKit.NewText(col, "Label", label, 15f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
            l.characterSpacing = 1.4f;
            GarageUiKit.SetLayout(l.gameObject, -1f, -1f, 20f, 20f, 1f);
            TMP_Text v = GarageUiKit.NewText(col, "Value", value, 24f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(v.gameObject, -1f, -1f, 30f, 30f, 1f);
            _spawnedSummary.Add(cell.gameObject);
        }

        private void RefreshDetail()
        {
            if (_detail == null)
            {
                return;
            }

            if (!HasVehicle)
            {
                _detail.ShowEmpty("Noch keine Fahrzeuge im Fuhrpark.\nKaufe zuerst ein Fahrzeug im Tab \"Fahrzeuge\".");
                return;
            }

            VehicleDefinitionSO def = _selected.Definition;
            VehicleUpgradeComponent upgrades = _selected.Upgrades;
            int slot = Mathf.Clamp(_selectedSlot, 0, VehicleDefinitionSO.UpgradeSlotCount - 1);
            if (!def.TryGetUpgradeSlot(slot, out VehicleUpgradeSlotDef slotDef))
            {
                _detail.ShowEmpty("Kein Upgrade ausgewählt.");
                return;
            }

            int level = upgrades.GetLevel(slot);
            int maxLevel = upgrades.GetMaxLevel(slot);
            bool maxed = upgrades.IsMaxed(slot);
            string title = !string.IsNullOrEmpty(slotDef.displayNameDe) ? slotDef.displayNameDe : slotDef.slotId;

            int[] levels = upgrades.CaptureLevels();
            float current = upgrades.GetDisplayValue(slotDef.primaryStat, levels, out string unit);
            string nextText = "MAX";
            if (!maxed)
            {
                levels[slot] = level + 1;
                float next = upgrades.GetDisplayValue(slotDef.primaryStat, levels, out _);
                nextText = FormatValue(next, unit);
            }

            double cost = upgrades.GetNextCost(slot);
            bool canBuy = upgrades.CanPurchase(slot, _economy, out string reason);
            double money = _economy != null ? _economy.CurrentMoney : 0d;

            _detail.Show(def.GetDisplayName(german: true), title, DescribeStat(slotDef.primaryStat), GarageUiKit.Icon(GarageUiKit.IconForStat(slotDef.primaryStat)), GarageUiKit.Gold);
            _detail.SetRows(
                new GarageDetailRow("Stufe", $"{level} / {maxLevel}"),
                new GarageDetailRow("Jetzt", FormatValue(current, unit)),
                new GarageDetailRow("Nächste", nextText, maxed ? GarageUiKit.TextMuted : GarageUiKit.Emerald),
                new GarageDetailRow("Kosten", maxed ? "—" : NumberFormatter.FormatCurrency(cost), maxed || canBuy ? GarageUiKit.Gold : GarageUiKit.Danger));

            if (maxed)
            {
                _detail.SetAction("Maximalstufe", false, null);
                _detail.SetFooter("Dieses Upgrade ist voll ausgebaut.", GarageUiKit.Emerald);
            }
            else
            {
                _detail.SetAction($"Stufe {level + 1} installieren", canBuy, () => PurchaseSlot(slot));
                if (canBuy)
                {
                    _detail.SetFooter("Danach bleiben " + NumberFormatter.FormatCurrency(money - cost), GarageUiKit.TextSecondary);
                }
                else
                {
                    _detail.SetFooter(!string.IsNullOrEmpty(reason) && money < cost
                        ? "Dir fehlen " + NumberFormatter.FormatCurrency(cost - money)
                        : reason, GarageUiKit.Danger);
                }
            }
        }

        private void PurchaseSlot(int slot)
        {
            if (_selected != null && _selected.Upgrades != null && _selected.Upgrades.TryPurchase(slot, _economy))
            {
                OnUpgradePurchased?.Invoke(_selected, slot);
                Refresh(_fleet, _economy, _selected);
            }
        }

        private FleetVehicle FindFirstAliveVehicle()
        {
            if (_fleet == null) return null;
            IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].IsAlive)
                {
                    return all[i];
                }
            }

            return null;
        }

        private static int TotalLevels(VehicleUpgradeComponent up)
        {
            int total = 0;
            for (int i = 0; i < VehicleDefinitionSO.UpgradeSlotCount; i++) total += up.GetLevel(i);
            return total;
        }

        private static int TotalMaxLevels(VehicleUpgradeComponent up)
        {
            int total = 0;
            for (int i = 0; i < VehicleDefinitionSO.UpgradeSlotCount; i++) total += up.GetMaxLevel(i);
            return total;
        }

        private static string FormatValue(float value, string unit)
        {
            string number = Mathf.Abs(value - Mathf.Round(value)) < 0.05f ? Mathf.RoundToInt(value).ToString() : value.ToString("0.0");
            return string.IsNullOrEmpty(unit) ? number : number + " " + unit;
        }

        private static string DescribeStat(VehicleUpgradeStat stat)
        {
            switch (stat)
            {
                case VehicleUpgradeStat.MoveSpeedMult: return "Mehr Motorleistung: höhere Höchstgeschwindigkeit und kräftigere Beschleunigung.";
                case VehicleUpgradeStat.FuelTankMult: return "Größerer Dieseltank für längere Einsätze ohne Tankstopp.";
                case VehicleUpgradeStat.FuelConsumptionMult: return "Sparsamerer Antrieb senkt den Dieselverbrauch.";
                case VehicleUpgradeStat.CargoCapacityAdd: return "Mehr Ladekapazität pro Fahrt.";
                case VehicleUpgradeStat.OffroadTractionAdd: return "Bessere Traktion in Matsch, Sumpf und Hanglagen.";
                case VehicleUpgradeStat.WinchPullCapacityAdd: return "Stärkere Seilwinde zieht mehr Stämme pro Zug.";
                case VehicleUpgradeStat.WinchRangeMult: return "Längeres Windenseil vergrößert die Reichweite.";
                case VehicleUpgradeStat.CraneRangeMult: return "Längerer Kranausleger und größere Reichweite.";
                case VehicleUpgradeStat.FellTimeMult: return "Schnellerer Fäll- und Arbeitszyklus.";
                case VehicleUpgradeStat.AutoDelimbLevel: return "Automatisches Entasten in höherer Stufe.";
                case VehicleUpgradeStat.ChipSpeedMult: return "Schnelleres Häckseln pro Arbeitsgang.";
                case VehicleUpgradeStat.HopperRadiusMult: return "Größerer Einzugsradius am Trichter.";
                case VehicleUpgradeStat.SuspensionStabilityAdd: return "Stabileres Fahrwerk, weniger Tempoverlust mit Ladung.";
                case VehicleUpgradeStat.SawProcessSpeedMult: return "Schnelleres Sägen und Verarbeiten der Stämme.";
                case VehicleUpgradeStat.IntakeSpeedMult: return "Schnellere Aufnahme am Einzug.";
                case VehicleUpgradeStat.OutputSpeedMult: return "Schnellere Abgabe am Auslass.";
                case VehicleUpgradeStat.RotorLiftAdd: return "Stärkere Rotoren tragen mehr Stämme gleichzeitig.";
                case VehicleUpgradeStat.WinchPrecisionMult: return "Präzisere Winde mit weniger Pendeln der Last.";
                case VehicleUpgradeStat.TankerCargoMult: return "Größerer Tankaufbau für mehr Diesel an Bord.";
                case VehicleUpgradeStat.PumpRateMult: return "Stärkere Pumpe befüllt Fahrzeuge schneller.";
                case VehicleUpgradeStat.ExtraContainerSlot: return "Schaltet einen zusätzlichen Container-Stellplatz frei.";
                default: return "Werkstatt-Upgrade für dieses Fahrzeug.";
            }
        }
    }
}
