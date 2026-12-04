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
    /// Paint tab of the Garage UI (Lackierung): owned-vehicle thumbnail strip, the 5 vehicle liveries as swatch cards
    /// (primary + accent colour), live preview on the parked vehicle via
    /// <see cref="VehicleLiveryController.PreviewLivery"/>, unlock and apply via
    /// <see cref="VehicleLiveryController.TryUnlockAndApply"/>, and a clean revert of previews when the tab or menu closes.
    /// </summary>
    public sealed class VehiclePaintPanelUI : MonoBehaviour
    {
        private readonly List<GameObject> _spawnedSwatches = new List<GameObject>(6);
        private readonly List<FleetVehicle> _stripVehicles = new List<FleetVehicle>(16);
        private readonly List<GarageSelectorStrip.Item> _stripItems = new List<GarageSelectorStrip.Item>(16);

        private GarageSelectorStrip _strip;
        private RectTransform _swatchRow;
        private GarageDetailView _detail;

        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private FleetVehicle _selected;
        private VehicleLiveryController _previewingController;
        private int _previewIndex;
        private bool _built;

        public FleetVehicle SelectedVehicle => _selected;

        public event Action<FleetVehicle> OnSelectedVehicleChanged;
        public event Action<FleetVehicle, int> OnLiveryApplied;

        public void EnsureBuiltUnder(Transform parent, GarageDetailView detail)
        {
            _detail = detail;
            if (_built)
            {
                return;
            }

            _built = true;
            RectTransform root = GarageUiKit.NewRect("PaintTabContent", parent);
            GarageUiKit.Stretch(root);
            GarageUiKit.AddVertical(root.gameObject, 14f, 0, 0, 0, 0, TextAnchor.UpperCenter);

            _strip = GarageSelectorStrip.Build(root, "PaintVehicleSelector");
            _strip.SetEmptyHint("Kein Fahrzeug zum Umlackieren vorhanden.");
            GarageUiKit.NewDivider(root);

            _swatchRow = GarageUiKit.NewRect("SwatchRow", root);
            GarageUiKit.AddHorizontal(_swatchRow.gameObject, 14f, 0, 0, 4, 4, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(_swatchRow.gameObject, -1f, -1f, 240f, 300f, 1f, 0f);
        }

        /// <summary>Full refresh: reverts any running preview and reloads the equipped livery as the preview index.</summary>
        public void Refresh(VehicleFleetManager fleet, EconomyManager economy, FleetVehicle selected)
        {
            CancelPreview();

            _fleet = fleet != null ? fleet : VehicleFleetManager.Instance;
            _economy = economy != null ? economy : FindFirstObjectByType<EconomyManager>();
            _selected = selected;

            if (_selected == null || !_selected.IsAlive)
            {
                _selected = FindFirstAliveVehicle();
            }

            _previewIndex = _selected != null && _selected.Livery != null ? _selected.Livery.LiveryIndex : 0;
            RebuildAll();
        }

        /// <summary>Refreshes prices and states (for example after the money changed) without ending a running preview.</summary>
        public void SoftRefresh()
        {
            if (_strip == null || !isActiveAndEnabled)
            {
                return;
            }

            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            RebuildSwatches();
            RefreshDetail();
        }

        /// <summary>Reverts any live uncommitted livery preview on the parked vehicle.</summary>
        public void CancelPreview()
        {
            if (_previewingController != null)
            {
                _previewingController.EndPreview();
                _previewingController = null;
            }
        }

        private void OnDisable()
        {
            CancelPreview();
        }

        private bool HasVehicle => _selected != null && _selected.IsAlive && _selected.Livery != null && _selected.Definition != null;

        private void RebuildAll()
        {
            if (_strip == null)
            {
                return;
            }

            RebuildStrip();
            RebuildSwatches();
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
                        Badge = string.Empty,
                        Locked = false
                    });
                }
            }

            _strip.Rebuild(_stripItems, selectedIndex, OnStripSelected);
        }

        private void OnStripSelected(int index)
        {
            if (index < 0 || index >= _stripVehicles.Count) return;
            CancelPreview();
            _selected = _stripVehicles[index];
            OnSelectedVehicleChanged?.Invoke(_selected);
            Refresh(_fleet, _economy, _selected);
        }

        private void RebuildSwatches()
        {
            GarageUiKit.ClearChildren(_spawnedSwatches);
            if (_swatchRow == null || !HasVehicle)
            {
                return;
            }

            VehicleLiveryController livery = _selected.Livery;
            VehicleLiveryDef[] defs = _selected.Definition.liveries;
            int count = defs != null && defs.Length > 0 ? defs.Length : VehicleDefinitionSO.LiveryCount;

            for (int i = 0; i < count; i++)
            {
                VehicleLiveryDef def = (defs != null && i < defs.Length) ? defs[i] : default;
                _spawnedSwatches.Add(BuildSwatchCard(livery, i, def));
            }
        }

        private GameObject BuildSwatchCard(VehicleLiveryController livery, int index, VehicleLiveryDef def)
        {
            bool unlocked = livery.IsUnlocked(index);
            bool equipped = livery.LiveryIndex == index;
            bool selected = _previewIndex == index;

            Image bg = GarageUiKit.NewRounded("Swatch_" + index, _swatchRow, Color.white, 20f, true);
            Button btn = GarageUiKit.NewButton(_swatchRow, "Swatch_" + index, bg);
            GarageUiKit.AddVertical(bg.gameObject, 10f, 14, 14, 14, 14, TextAnchor.UpperCenter);
            GarageUiKit.SetLayout(bg.gameObject, 120f, -1f, 220f, -1f, 1f, 1f);
            Image rim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Gold, 20f);
            rim.name = "SelRim";
            GarageUiKit.SetRowSelected(btn, selected);

            Color primary = def.swatchPrimary.a > 0.01f ? def.swatchPrimary : new Color(0.32f, 0.45f, 0.36f, 1f);
            Color accent = def.swatchAccent.a > 0.01f ? def.swatchAccent : GarageUiKit.Gold;

            RectTransform chip = GarageUiKit.NewRect("SwatchChip", bg.transform);
            GarageUiKit.AddHorizontal(chip.gameObject, 4f, 0, 0, 0, 0, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(chip.gameObject, -1f, -1f, 90f, -1f, 1f, 1f);
            Image left = GarageUiKit.NewRounded("Primary", chip, primary, 14f);
            GarageUiKit.SetLayout(left.gameObject, -1f, -1f, -1f, -1f, 2f, 1f);
            Image right = GarageUiKit.NewRounded("Accent", chip, accent, 14f);
            GarageUiKit.SetLayout(right.gameObject, -1f, -1f, -1f, -1f, 1f, 1f);

            if (!unlocked)
            {
                Image lockBg = GarageUiKit.NewRounded("LockBadge", chip, new Color(0.02f, 0.04f, 0.03f, 0.78f), 18f);
                GarageUiKit.SetLayout(lockBg.gameObject).ignoreLayout = true;
                RectTransform lrt = lockBg.rectTransform;
                lrt.anchorMin = new Vector2(1f, 1f);
                lrt.anchorMax = new Vector2(1f, 1f);
                lrt.pivot = new Vector2(1f, 1f);
                lrt.sizeDelta = new Vector2(38f, 38f);
                lrt.anchoredPosition = new Vector2(-8f, -8f);
                Image lockIcon = GarageUiKit.NewIcon(lockBg.transform, "Lock", GarageIcon.Lock, GarageUiKit.Gold, 22f);
                GarageUiKit.SetLayout(lockIcon.gameObject).ignoreLayout = true;
                RectTransform irt = lockIcon.rectTransform;
                irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
                irt.sizeDelta = new Vector2(22f, 22f);
                irt.anchoredPosition = Vector2.zero;
            }

            string title = !string.IsNullOrEmpty(def.displayNameDe) ? def.displayNameDe : $"Lack #{index + 1}";
            TMP_Text nameTxt = GarageUiKit.NewText(bg.transform, "Name", title, 23f, FontStyles.Bold, selected ? GarageUiKit.Gold : GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(nameTxt.gameObject, -1f, -1f, 30f, 30f, 1f);

            string status = equipped
                ? "AKTIV"
                : (unlocked ? "Freigeschaltet" : NumberFormatter.FormatCurrency(livery.GetUnlockCost(index)));
            Color statusCol = equipped ? GarageUiKit.Emerald : (unlocked ? GarageUiKit.TextSecondary : GarageUiKit.Gold);
            TMP_Text statusTxt = GarageUiKit.NewText(bg.transform, "Status", status, 19f, FontStyles.Bold, statusCol, TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(statusTxt.gameObject, -1f, -1f, 26f, 26f, 1f);

            int captured = index;
            btn.onClick.AddListener(() => SelectPreviewIndex(captured));
            return bg.gameObject;
        }

        private void SelectPreviewIndex(int index)
        {
            if (!HasVehicle) return;
            _previewIndex = index;
            _previewingController = _selected.Livery;
            _previewingController.PreviewLivery(index);

            RebuildSwatches();
            RefreshDetail();
        }

        private void RefreshDetail()
        {
            if (_detail == null)
            {
                return;
            }

            if (!HasVehicle)
            {
                _detail.ShowEmpty("Kein Fahrzeug zum Umlackieren vorhanden.\nKaufe zuerst ein Fahrzeug im Tab \"Fahrzeuge\".");
                return;
            }

            VehicleLiveryController livery = _selected.Livery;
            VehicleLiveryDef[] defs = _selected.Definition.liveries;
            string liveryName = (defs != null && _previewIndex >= 0 && _previewIndex < defs.Length && !string.IsNullOrEmpty(defs[_previewIndex].displayNameDe))
                ? defs[_previewIndex].displayNameDe
                : $"Lack #{_previewIndex + 1}";

            bool unlocked = livery.IsUnlocked(_previewIndex);
            bool equipped = livery.LiveryIndex == _previewIndex;
            double cost = livery.GetUnlockCost(_previewIndex);
            double money = _economy != null ? _economy.CurrentMoney : 0d;
            bool canAfford = unlocked || (_economy != null && _economy.CanAfford(cost));

            _detail.Show(_selected.Definition.GetDisplayName(german: true), liveryName,
                "Die Vorschau wird live am Fahrzeug in der Werkstatt gezeigt. Erst \"Lackieren\" macht sie dauerhaft.",
                GarageUiKit.ThumbFor(_selected.Definition), Color.white);

            string state = equipped ? "Aktiv" : (unlocked ? "Freigeschaltet" : "Gesperrt");
            Color stateColor = equipped ? GarageUiKit.Emerald : (unlocked ? GarageUiKit.TextPrimary : GarageUiKit.Gold);
            _detail.SetRows(
                new GarageDetailRow("Lackierung", $"{_previewIndex + 1} / {Mathf.Max(1, defs != null ? defs.Length : VehicleDefinitionSO.LiveryCount)}"),
                new GarageDetailRow("Status", state, stateColor),
                new GarageDetailRow("Preis", unlocked ? "kostenlos" : NumberFormatter.FormatCurrency(cost), unlocked || canAfford ? GarageUiKit.Gold : GarageUiKit.Danger),
                new GarageDetailRow("Guthaben", NumberFormatter.FormatCurrency(money)));

            if (equipped)
            {
                _detail.SetAction("Bereits aktiv", false, null);
                _detail.SetFooter("Diese Lackierung trägt das Fahrzeug bereits.", GarageUiKit.Emerald);
            }
            else if (unlocked)
            {
                _detail.SetAction("Lackieren", true, HandleApplyClicked);
                _detail.SetFooter("Wechsel ist kostenlos.", GarageUiKit.TextSecondary);
            }
            else
            {
                _detail.SetAction("Kaufen · " + NumberFormatter.FormatCurrency(cost), canAfford, HandleApplyClicked);
                _detail.SetFooter(canAfford
                    ? "Danach bleiben " + NumberFormatter.FormatCurrency(money - cost)
                    : "Dir fehlen " + NumberFormatter.FormatCurrency(cost - money),
                    canAfford ? GarageUiKit.TextSecondary : GarageUiKit.Danger);
            }
        }

        private void HandleApplyClicked()
        {
            if (!HasVehicle) return;

            VehicleLiveryController livery = _selected.Livery;
            bool ok = livery.IsUnlocked(_previewIndex)
                ? livery.ApplyLivery(_previewIndex)
                : livery.TryUnlockAndApply(_previewIndex, _economy);

            if (ok)
            {
                _previewingController = null;
                OnLiveryApplied?.Invoke(_selected, _previewIndex);
                RebuildSwatches();
                RefreshDetail();
            }
        }

        private FleetVehicle FindFirstAliveVehicle()
        {
            if (_fleet == null) return null;
            IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].IsAlive) return all[i];
            }

            return null;
        }
    }
}
