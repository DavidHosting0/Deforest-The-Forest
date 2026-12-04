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
    /// Tab 3 of the Garage UI (Umlackieren / Paint): lists owned vehicles, renders the 5 vehicle liveries
    /// with crisp primary+accent color swatches, triggers live preview on the parked vehicle via
    /// <see cref="VehicleLiveryController.PreviewLivery"/>, unlocks &amp; applies via
    /// <see cref="VehicleLiveryController.TryUnlockAndApply"/>, and cleanly reverts previews on close.
    /// </summary>
    public sealed class VehiclePaintPanelUI : MonoBehaviour
    {
        [Header("Optional Pre-Wired Containers")]
        [SerializeField] private Transform vehicleSelectorContainer;
        [SerializeField] private Transform swatchesContainer;
        [SerializeField] private TMP_Text selectedVehicleHeader;
        [SerializeField] private TMP_Text previewLabelText;
        [SerializeField] private Button applyActionButton;
        [SerializeField] private TMP_Text applyActionText;
        [SerializeField] private TMP_Text emptyHintText;

        private readonly List<GameObject> _spawnedSelectorItems = new List<GameObject>(12);
        private readonly List<GameObject> _spawnedSwatches = new List<GameObject>(6);

        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private FleetVehicle _selected;
        private VehicleLiveryController _previewingController;
        private int _previewIndex;

        public FleetVehicle SelectedVehicle => _selected;

        public event Action<FleetVehicle> OnSelectedVehicleChanged;
        public event Action<FleetVehicle, int> OnLiveryApplied;

        public void EnsureBuiltUnder(Transform parent)
        {
            if (swatchesContainer != null)
            {
                return;
            }

            GameObject root = new GameObject("PaintTabContent", typeof(RectTransform), typeof(VerticalLayoutGroup));
            root.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)root.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = root.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Owned vehicle selector strip
            GameObject selectorRow = new GameObject("PaintVehicleSelector", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            selectorRow.transform.SetParent(root.transform, false);
            HorizontalLayoutGroup shlg = selectorRow.GetComponent<HorizontalLayoutGroup>();
            shlg.spacing = 8f;
            shlg.childForceExpandWidth = false;
            shlg.childForceExpandHeight = true;
            selectorRow.GetComponent<LayoutElement>().preferredHeight = 40f;
            vehicleSelectorContainer = selectorRow.transform;

            selectedVehicleHeader = CreateText(root.transform, "PaintHeader", 18f, FontStyles.Bold, UiTheme.AccentGold);

            emptyHintText = CreateText(root.transform, "PaintEmpty", 15f, FontStyles.Normal, UiTheme.TextSecondary);
            emptyHintText.text = "Kein Fahrzeug zum Umlackieren vorhanden.";
            emptyHintText.gameObject.SetActive(false);

            // 5 Swatch cards row
            GameObject swatchRow = new GameObject("SwatchRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            swatchRow.transform.SetParent(root.transform, false);
            HorizontalLayoutGroup swHlg = swatchRow.GetComponent<HorizontalLayoutGroup>();
            swHlg.spacing = 10f;
            swHlg.childForceExpandWidth = true;
            swHlg.childForceExpandHeight = true;
            swatchRow.GetComponent<LayoutElement>().preferredHeight = 148f;
            swatchesContainer = swatchRow.transform;

            // Preview info + confirm button footer
            GameObject footer = new GameObject("PaintFooter", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            footer.transform.SetParent(root.transform, false);
            HorizontalLayoutGroup fhlg = footer.GetComponent<HorizontalLayoutGroup>();
            fhlg.spacing = 12f;
            fhlg.childAlignment = TextAnchor.MiddleLeft;
            fhlg.childForceExpandWidth = false;
            fhlg.childForceExpandHeight = false;
            footer.GetComponent<LayoutElement>().preferredHeight = 52f;

            previewLabelText = CreateText(footer.transform, "PreviewLabel", 15f, FontStyles.Normal, UiTheme.TextPrimary);
            LayoutElement plLe = previewLabelText.gameObject.AddComponent<LayoutElement>();
            plLe.flexibleWidth = 1f;

            applyActionButton = CreateButton(footer.transform, "ApplyPaintButton", "Lackierung anwenden", true, 220f, 44f, out applyActionText);
            applyActionButton.onClick.AddListener(HandleApplyClicked);
        }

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

            if (_selected != null && _selected.Livery != null)
            {
                _previewIndex = _selected.Livery.LiveryIndex;
            }
            else
            {
                _previewIndex = 0;
            }

            RebuildVehicleSelector();
            RebuildSwatches();
            RefreshApplyButton();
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

        private void RebuildVehicleSelector()
        {
            ClearList(_spawnedSelectorItems);
            if (vehicleSelectorContainer == null || _fleet == null) return;

            IReadOnlyList<FleetVehicle> vehicles = _fleet.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                FleetVehicle fv = vehicles[i];
                if (fv == null || !fv.IsAlive) continue;

                bool isSelected = ReferenceEquals(fv, _selected);
                string label = fv.Definition != null ? fv.Definition.GetDisplayName(german: true) : fv.GameObject.name;

                Button btn = CreateButton(vehicleSelectorContainer, "PaintVeh_" + i, label, isSelected, 150f, 36f, out _);
                FleetVehicle captured = fv;
                btn.onClick.AddListener(() =>
                {
                    CancelPreview();
                    _selected = captured;
                    OnSelectedVehicleChanged?.Invoke(_selected);
                    Refresh(_fleet, _economy, _selected);
                });
                _spawnedSelectorItems.Add(btn.gameObject);
            }
        }

        private void RebuildSwatches()
        {
            ClearList(_spawnedSwatches);
            if (swatchesContainer == null) return;

            bool hasVehicle = _selected != null && _selected.IsAlive && _selected.Livery != null && _selected.Definition != null;
            if (emptyHintText != null) emptyHintText.gameObject.SetActive(!hasVehicle);
            if (applyActionButton != null) applyActionButton.gameObject.SetActive(hasVehicle);
            if (previewLabelText != null) previewLabelText.gameObject.SetActive(hasVehicle);

            if (selectedVehicleHeader != null)
            {
                selectedVehicleHeader.text = hasVehicle
                    ? $"{_selected.Definition.GetDisplayName(german: true)}  —  Lackierkabine"
                    : "Lackierkabine";
            }

            if (!hasVehicle) return;

            VehicleLiveryController livery = _selected.Livery;
            VehicleLiveryDef[] defs = _selected.Definition.liveries;
            int count = defs != null && defs.Length > 0 ? defs.Length : VehicleDefinitionSO.LiveryCount;

            for (int i = 0; i < count; i++)
            {
                VehicleLiveryDef def = (defs != null && i < defs.Length) ? defs[i] : default;
                GameObject card = BuildSwatchCard(livery, i, def);
                _spawnedSwatches.Add(card);
            }
        }

        private GameObject BuildSwatchCard(VehicleLiveryController livery, int index, VehicleLiveryDef def)
        {
            bool unlocked = livery.IsUnlocked(index);
            bool equipped = livery.LiveryIndex == index;
            bool selected = _previewIndex == index;

            GameObject card = new GameObject("Swatch_" + index, typeof(RectTransform), typeof(Image), typeof(Button), typeof(VerticalLayoutGroup));
            card.transform.SetParent(swatchesContainer, false);

            Image cardBg = card.GetComponent<Image>();
            cardBg.color = selected ? new Color(0.14f, 0.22f, 0.18f, 0.98f) : UiTheme.PanelElevated;

            VerticalLayoutGroup vlg = card.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Split swatch bar (Primary + Accent)
            GameObject chip = new GameObject("SwatchChip", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            chip.transform.SetParent(card.transform, false);
            chip.GetComponent<LayoutElement>().preferredHeight = 56f;
            HorizontalLayoutGroup chipHlg = chip.GetComponent<HorizontalLayoutGroup>();
            chipHlg.spacing = 2f;
            chipHlg.childForceExpandWidth = true;
            chipHlg.childForceExpandHeight = true;

            Color primary = def.swatchPrimary.a > 0.01f ? def.swatchPrimary : new Color(0.32f, 0.45f, 0.36f, 1f);
            Color accent = def.swatchAccent.a > 0.01f ? def.swatchAccent : UiTheme.AccentGold;

            GameObject leftHalf = new GameObject("Primary", typeof(RectTransform), typeof(Image));
            leftHalf.transform.SetParent(chip.transform, false);
            leftHalf.GetComponent<Image>().color = primary;
            leftHalf.GetComponent<Image>().raycastTarget = false;

            GameObject rightHalf = new GameObject("Accent", typeof(RectTransform), typeof(Image));
            rightHalf.transform.SetParent(chip.transform, false);
            rightHalf.GetComponent<Image>().color = accent;
            rightHalf.GetComponent<Image>().raycastTarget = false;

            string title = !string.IsNullOrEmpty(def.displayNameDe) ? def.displayNameDe : $"Lack #{index + 1}";
            TMP_Text nameTxt = CreateText(card.transform, "Name", 13f, FontStyles.Bold, UiTheme.TextPrimary);
            nameTxt.alignment = TextAlignmentOptions.Center;
            nameTxt.text = title;

            string status = equipped
                ? "AKTIV"
                : (unlocked ? "Freigeschaltet" : NumberFormatter.FormatCurrency(livery.GetUnlockCost(index)));
            Color statusCol = equipped ? UiTheme.AccentEmerald : (unlocked ? UiTheme.TextSecondary : UiTheme.AccentGold);
            TMP_Text statusTxt = CreateText(card.transform, "Status", 12f, FontStyles.Bold, statusCol);
            statusTxt.alignment = TextAlignmentOptions.Center;
            statusTxt.text = status;

            int captured = index;
            Button btn = card.GetComponent<Button>();
            btn.onClick.AddListener(() => SelectPreviewIndex(captured));

            return card;
        }

        private void SelectPreviewIndex(int index)
        {
            if (_selected == null || _selected.Livery == null) return;
            _previewIndex = index;
            _previewingController = _selected.Livery;
            _previewingController.PreviewLivery(index);

            RebuildSwatches();
            RefreshApplyButton();
        }

        private void RefreshApplyButton()
        {
            if (_selected == null || _selected.Livery == null || applyActionButton == null || applyActionText == null)
            {
                return;
            }

            VehicleLiveryController livery = _selected.Livery;
            VehicleLiveryDef[] defs = _selected.Definition != null ? _selected.Definition.liveries : null;
            string name = (defs != null && _previewIndex >= 0 && _previewIndex < defs.Length && !string.IsNullOrEmpty(defs[_previewIndex].displayNameDe))
                ? defs[_previewIndex].displayNameDe
                : $"Lack #{_previewIndex + 1}";

            bool unlocked = livery.IsUnlocked(_previewIndex);
            bool equipped = livery.LiveryIndex == _previewIndex;
            double cost = livery.GetUnlockCost(_previewIndex);
            bool canAfford = unlocked || (_economy != null && _economy.CanAfford(cost));

            if (previewLabelText != null)
            {
                previewLabelText.text = equipped
                    ? $"Vorschau: {name} (aktuell lackiert)"
                    : (unlocked ? $"Vorschau: {name} (kostenlos wechseln)" : $"Vorschau: {name} ({NumberFormatter.FormatCurrency(cost)})");
            }

            if (equipped)
            {
                applyActionText.text = "Bereits aktiv";
                applyActionButton.interactable = false;
            }
            else if (unlocked)
            {
                applyActionText.text = "Lackierung anwenden";
                applyActionButton.interactable = true;
            }
            else
            {
                applyActionText.text = $"Kaufen ({NumberFormatter.FormatCurrency(cost)})";
                applyActionButton.interactable = canAfford;
            }
        }

        private void HandleApplyClicked()
        {
            if (_selected == null || _selected.Livery == null) return;

            VehicleLiveryController livery = _selected.Livery;
            bool ok = livery.IsUnlocked(_previewIndex)
                ? livery.ApplyLivery(_previewIndex)
                : livery.TryUnlockAndApply(_previewIndex, _economy);

            if (ok)
            {
                _previewingController = null;
                OnLiveryApplied?.Invoke(_selected, _previewIndex);
                RebuildSwatches();
                RefreshApplyButton();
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

        private static TMP_Text CreateText(Transform parent, string name, float size, FontStyles style, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI txt = go.AddComponent<TextMeshProUGUI>();
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = TextAlignmentOptions.Left;
            txt.raycastTarget = false;
            return txt;
        }

        private static Button CreateButton(Transform parent, string name, string label, bool primary, float width, float height, out TMP_Text labelOut)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.preferredHeight = height;

            Button btn = go.GetComponent<Button>();
            TMP_Text txt = CreateText(go.transform, "Label", 14f, FontStyles.Bold, primary ? UiTheme.TextOnAccent : UiTheme.TextPrimary);
            txt.alignment = TextAlignmentOptions.Center;
            txt.text = label;
            RectTransform trt = txt.rectTransform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(6f, 2f);
            trt.offsetMax = new Vector2(-6f, -2f);

            UiTheme.StyleButton(btn, primary);
            labelOut = txt;
            return btn;
        }

        private static void ClearList(List<GameObject> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null) Destroy(items[i]);
            }

            items.Clear();
        }
    }
}
