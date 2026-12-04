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
    /// Fuhrpark tab of the Garage UI: overview of all owned vehicles (tank level, upgrade levels, whether they stand on the
    /// service pad) with fleet totals. The selected vehicle shows its details in the shared detail panel.
    /// </summary>
    public sealed class VehicleFleetPanelUI : MonoBehaviour
    {
        private readonly List<GameObject> _rows = new List<GameObject>(16);
        private readonly List<GameObject> _summary = new List<GameObject>(4);

        private RectTransform _summaryRow;
        private RectTransform _listContent;
        private GarageDetailView _detail;
        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private FleetVehicle _selected;
        private Vector3 _servicePadPosition;
        private float _servicePadRadius;
        private bool _built;
        private FleetVehicle _sellArmed;

        public FleetVehicle SelectedVehicle => _selected;

        public event Action<FleetVehicle> OnSelectedVehicleChanged;
        public event Action<FleetVehicle> OnOpenUpgradesRequested;
        public event Action<FleetVehicle, double> OnVehicleRepaired;
        public event Action<FleetVehicle, double> OnVehicleSold;
        public event Action<string> OnActionFailed;

        public void EnsureBuiltUnder(Transform parent, GarageDetailView detail)
        {
            _detail = detail;
            if (_built)
            {
                return;
            }

            _built = true;
            RectTransform root = GarageUiKit.NewRect("FleetTabContent", parent);
            GarageUiKit.Stretch(root);
            GarageUiKit.AddVertical(root.gameObject, 14f, 0, 0, 0, 0, TextAnchor.UpperCenter);

            _summaryRow = GarageUiKit.NewRect("FleetSummary", root);
            GarageUiKit.AddHorizontal(_summaryRow.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(_summaryRow.gameObject, -1f, -1f, 86f, 86f, 1f, 0f);
            GarageUiKit.NewDivider(root);

            GarageUiKit.NewVerticalList(root, "FleetRows", out _listContent);
        }

        public void Refresh(VehicleFleetManager fleet, EconomyManager economy, FleetVehicle selected, Vector3 servicePadPosition, float servicePadRadius)
        {
            _fleet = fleet != null ? fleet : VehicleFleetManager.Instance;
            _economy = economy;
            _servicePadPosition = servicePadPosition;
            _servicePadRadius = servicePadRadius;
            if (!ReferenceEquals(_selected, selected))
            {
                _sellArmed = null;
            }

            _selected = selected;
            if (_listContent == null)
            {
                return;
            }

            if (_selected == null || !_selected.IsAlive)
            {
                _selected = FirstAlive();
            }

            RebuildSummary();
            RebuildRows();
            RefreshDetail();
        }

        private FleetVehicle FirstAlive()
        {
            if (_fleet == null) return null;
            IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].IsAlive) return all[i];
            }

            return null;
        }

        private bool OnServicePad(FleetVehicle fv)
        {
            return fv != null && fv.IsAlive && (fv.Position - _servicePadPosition).sqrMagnitude <= _servicePadRadius * _servicePadRadius;
        }

        private void RebuildSummary()
        {
            GarageUiKit.ClearChildren(_summary);
            int count = 0;
            int levels = 0;
            int maxLevels = 0;
            float fuelSum = 0f;
            int fuelCount = 0;
            float conditionSum = 0f;
            int damaged = 0;

            if (_fleet != null)
            {
                IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
                for (int i = 0; i < all.Count; i++)
                {
                    FleetVehicle fv = all[i];
                    if (fv == null || !fv.IsAlive) continue;
                    count++;
                    if (fv.Upgrades != null)
                    {
                        for (int s = 0; s < VehicleDefinitionSO.UpgradeSlotCount; s++)
                        {
                            levels += fv.Upgrades.GetLevel(s);
                            maxLevels += fv.Upgrades.GetMaxLevel(s);
                        }
                    }

                    if (fv.Fuel != null)
                    {
                        fuelSum += fv.Fuel.Fill01;
                        fuelCount++;
                    }

                    if (fv.Damage != null)
                    {
                        conditionSum += fv.Damage.Condition01;
                        if (fv.Damage.IsDamaged)
                        {
                            damaged++;
                        }
                    }
                    else
                    {
                        conditionSum += 1f;
                    }
                }
            }

            AddSummaryCell("Fahrzeuge", count.ToString(), GarageIcon.Box);
            AddSummaryCell("Upgrade-Stufen", maxLevels > 0 ? levels + " / " + maxLevels : "0", GarageIcon.Bolt);
            AddSummaryCell("Ø Tankstand", fuelCount > 0 ? Mathf.RoundToInt(fuelSum / fuelCount * 100f) + " %" : "—", GarageIcon.Drop);
            AddSummaryCell("Zustand", count > 0 ? Mathf.RoundToInt(conditionSum / count * 100f) + " %" + (damaged > 0 ? "  (" + damaged + " defekt)" : string.Empty) : "—", GarageIcon.Target);
        }

        private void AddSummaryCell(string label, string value, GarageIcon icon)
        {
            Image cell = GarageUiKit.NewRounded("Sum_" + label, _summaryRow, GarageUiKit.WellFill, 14f);
            GarageUiKit.AddHorizontal(cell.gameObject, 14f, 18, 12, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(cell.gameObject, -1f, -1f, 86f, 86f, 1f);
            GarageUiKit.NewIcon(cell.transform, "Icon", icon, GarageUiKit.Gold, 32f);

            RectTransform col = GarageUiKit.NewRect("Col", cell.transform);
            GarageUiKit.AddVertical(col.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(col.gameObject, -1f, -1f, -1f, -1f, 1f);
            TMP_Text l = GarageUiKit.NewText(col, "Label", label, 15f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
            l.characterSpacing = 1.4f;
            GarageUiKit.SetLayout(l.gameObject, -1f, -1f, 20f, 20f, 1f);
            TMP_Text v = GarageUiKit.NewText(col, "Value", value, 28f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(v.gameObject, -1f, -1f, 34f, 34f, 1f);
            _summary.Add(cell.gameObject);
        }

        private void RebuildRows()
        {
            GarageUiKit.ClearChildren(_rows);
            if (_fleet == null)
            {
                return;
            }

            IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
            bool any = false;
            for (int i = 0; i < all.Count; i++)
            {
                FleetVehicle fv = all[i];
                if (fv == null || !fv.IsAlive) continue;
                any = true;
                _rows.Add(BuildRow(fv, ReferenceEquals(fv, _selected)));
            }

            if (!any)
            {
                TMP_Text hint = GarageUiKit.NewText(_listContent, "EmptyHint", "Dein Fuhrpark ist noch leer.\nKaufe dein erstes Fahrzeug im Tab \"Fahrzeuge\".", 24f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
                hint.textWrappingMode = TextWrappingModes.Normal;
                GarageUiKit.SetLayout(hint.gameObject, -1f, -1f, 160f, 160f, 1f);
                _rows.Add(hint.gameObject);
            }
        }

        private GameObject BuildRow(FleetVehicle fv, bool selected)
        {
            Button row = GarageUiKit.NewRow(_listContent, "FleetRow_" + fv.InstanceId, 92f, selected);

            Image thumbBg = GarageUiKit.NewRounded("ThumbBg", row.transform, GarageUiKit.WellFill, 14f);
            GarageUiKit.SetLayout(thumbBg.gameObject, 112f, 112f, 68f, 68f);
            Image thumb = GarageUiKit.NewImage("Thumb", thumbBg.transform, GarageUiKit.ThumbFor(fv.Definition), Color.white, false);
            thumb.preserveAspect = true;
            GarageUiKit.Stretch(thumb.rectTransform, 6f, 6f, 4f, 4f);

            RectTransform info = GarageUiKit.NewRect("Info", row.transform);
            GarageUiKit.AddVertical(info.gameObject, 2f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(info.gameObject, 160f, -1f, -1f, -1f, 1f);

            string name = GarageUiKit.VehicleName(fv.Definition);
            TMP_Text nameText = GarageUiKit.NewText(info, "Name", name, 27f, FontStyles.Bold, selected ? GarageUiKit.Gold : GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(nameText.gameObject, -1f, -1f, 34f, 34f, 1f);
            TMP_Text sub = GarageUiKit.NewText(info, "Sub", GarageUiKit.TierLabel(fv.Definition != null ? fv.Definition.tier : VehicleTier.Tier1) + "  ·  Lack: " + LiveryName(fv), 17f, FontStyles.Normal, GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(sub.gameObject, -1f, -1f, 24f, 24f, 1f);

            float fill = fv.Fuel != null ? fv.Fuel.Fill01 : 0f;
            RectTransform fuelCol = GarageUiKit.NewRect("Fuel", row.transform);
            GarageUiKit.AddVertical(fuelCol.gameObject, 6f, 0, 0, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(fuelCol.gameObject, 190f, 190f, -1f, -1f);
            TMP_Text fuelText = GarageUiKit.NewText(fuelCol, "FuelText", "Tank " + Mathf.RoundToInt(fill * 100f) + " %", 17f, FontStyles.Bold, GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(fuelText.gameObject, -1f, -1f, 22f, 22f, 1f);
            Color fuelColor = fill < 0.2f ? GarageUiKit.Danger : (fill < 0.45f ? GarageUiKit.Gold : GarageUiKit.Emerald);
            GarageUiKit.NewBar(fuelCol, "FuelBar", fill, fuelColor, 14f);

            bool onPad = OnServicePad(fv);
            RectTransform chip = GarageUiKit.PriceChip(row.transform, "LocationChip", onPad ? "Service-Pad" : "Unterwegs", onPad, 44f, 20f);
            GarageUiKit.SetLayout(chip.gameObject, 190f, -1f, 44f, 44f);

            FleetVehicle captured = fv;
            row.onClick.AddListener(() =>
            {
                _selected = captured;
                OnSelectedVehicleChanged?.Invoke(captured);
                RebuildRows();
                RefreshDetail();
            });
            return row.gameObject;
        }

        private static string LiveryName(FleetVehicle fv)
        {
            if (fv.Livery == null || fv.Definition == null || fv.Definition.liveries == null) return "Standard";
            int index = fv.Livery.LiveryIndex;
            VehicleLiveryDef[] defs = fv.Definition.liveries;
            if (index < 0 || index >= defs.Length || string.IsNullOrEmpty(defs[index].displayNameDe)) return "Standard";
            return defs[index].displayNameDe;
        }

        private void RefreshDetail()
        {
            if (_detail == null)
            {
                return;
            }

            if (_selected == null || !_selected.IsAlive || _selected.Definition == null)
            {
                _detail.ShowEmpty("Dein Fuhrpark ist noch leer.\nKaufe dein erstes Fahrzeug im Tab \"Fahrzeuge\".");
                return;
            }

            VehicleDefinitionSO def = _selected.Definition;
            VehicleUpgradeComponent up = _selected.Upgrades;
            int levels = 0;
            int maxLevels = 0;
            if (up != null)
            {
                for (int s = 0; s < VehicleDefinitionSO.UpgradeSlotCount; s++)
                {
                    levels += up.GetLevel(s);
                    maxLevels += up.GetMaxLevel(s);
                }
            }

            string description = !string.IsNullOrEmpty(def.description) ? def.description : "Dein Fahrzeug im Forstbetrieb.";
            _detail.Show(GarageUiKit.TierLabel(def.tier), def.GetDisplayName(german: true), description, GarageUiKit.ThumbFor(def), Color.white);

            string fuelValue = _selected.Fuel != null
                ? $"{_selected.Fuel.CurrentFuelLiters:0} / {_selected.Fuel.MaxFuelLiters:0} L"
                : "—";
            bool onPad = OnServicePad(_selected);
            float condition = _selected.Damage != null ? _selected.Damage.Condition01 : 1f;
            Color conditionColor = condition >= 0.8f ? GarageUiKit.Emerald : condition >= 0.5f ? GarageUiKit.Gold : GarageUiKit.Danger;
            _detail.SetRows(
                new GarageDetailRow("Tank", fuelValue),
                new GarageDetailRow("Zustand", Mathf.RoundToInt(condition * 100f) + " %", conditionColor),
                new GarageDetailRow("Upgrades", maxLevels > 0 ? levels + " / " + maxLevels + " Stufen" : "—"),
                new GarageDetailRow("Lackierung", LiveryName(_selected)),
                new GarageDetailRow("Standort", onPad ? "Service-Pad" : "Unterwegs", onPad ? GarageUiKit.Emerald : GarageUiKit.TextPrimary));

            FleetVehicle target = _selected;
            bool needsRepair = _fleet != null && _fleet.NeedsRepair(target);
            double repairCost = _fleet != null ? _fleet.GetRepairCost(target) : 0d;
            bool canAffordRepair = _economy != null && _economy.CanAfford(repairCost);
            string repairLabel = needsRepair ? "Reparieren  " + NumberFormatter.FormatCurrency(repairCost) : "Kein Schaden";
            _detail.SetAction(repairLabel, needsRepair && canAffordRepair, () => RepairSelected(target));

            string sellBlock = _fleet != null ? _fleet.GetSellBlockReason(target) : "Kein Fuhrpark.";
            bool armed = ReferenceEquals(_sellArmed, target);
            double sellValue = _fleet != null ? _fleet.GetSellValue(target) : 0d;
            string sellLabel = armed ? "Sicher? " + NumberFormatter.FormatCurrency(sellValue) : "Verkaufen " + NumberFormatter.FormatCurrency(sellValue);
            _detail.SetExtraActions(
                new GarageExtraAction("Upgrades", up != null, () => OnOpenUpgradesRequested?.Invoke(target)),
                new GarageExtraAction(sellLabel, string.IsNullOrEmpty(sellBlock), () => SellSelected(target), true));

            string footer;
            Color footerColor = GarageUiKit.TextSecondary;
            if (!string.IsNullOrEmpty(sellBlock) && _fleet != null)
            {
                footer = sellBlock;
            }
            else if (needsRepair && !canAffordRepair)
            {
                footer = "Reparatur kostet " + NumberFormatter.FormatCurrency(repairCost) + " - zu wenig Geld.";
                footerColor = GarageUiKit.Danger;
            }
            else if (armed)
            {
                footer = "Erneut klicken, um den Verkauf zu bestaetigen.";
                footerColor = GarageUiKit.Gold;
            }
            else
            {
                footer = onPad ? "Steht bereit in der Werkstatt." : "Das Fahrzeug steht außerhalb der Werkstatt.";
            }

            _detail.SetFooter(footer, footerColor);
        }

        private void RepairSelected(FleetVehicle target)
        {
            if (_fleet == null || target == null)
            {
                return;
            }

            _sellArmed = null;
            if (_fleet.TryRepairVehicle(target, out double cost, out string fail))
            {
                OnVehicleRepaired?.Invoke(target, cost);
            }
            else
            {
                OnActionFailed?.Invoke(string.IsNullOrEmpty(fail) ? "Reparatur fehlgeschlagen." : fail);
            }

            RebuildSummary();
            RebuildRows();
            RefreshDetail();
        }

        private void SellSelected(FleetVehicle target)
        {
            if (_fleet == null || target == null)
            {
                return;
            }

            if (!ReferenceEquals(_sellArmed, target))
            {
                _sellArmed = target;
                RefreshDetail();
                return;
            }

            _sellArmed = null;
            if (_fleet.SellVehicle(target, out double payout, out string fail))
            {
                if (ReferenceEquals(_selected, target))
                {
                    _selected = FirstAlive();
                    OnSelectedVehicleChanged?.Invoke(_selected);
                }

                OnVehicleSold?.Invoke(target, payout);
            }
            else
            {
                OnActionFailed?.Invoke(string.IsNullOrEmpty(fail) ? "Verkauf fehlgeschlagen." : fail);
            }

            RebuildSummary();
            RebuildRows();
            RefreshDetail();
        }
    }
}
