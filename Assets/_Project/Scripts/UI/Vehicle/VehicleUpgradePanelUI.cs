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
    /// Tab 2 of the Garage UI: displays all owned vehicles (auto-selecting any vehicle parked on the Garage
    /// Service Pad) and renders the vehicle's 4 named <see cref="VehicleUpgradeSlotDef"/> slots with level pips,
    /// stat delta preview (<see cref="VehicleUpgradeComponent.DescribeNextLevel"/>), cost, and purchase action.
    /// </summary>
    public sealed class VehicleUpgradePanelUI : MonoBehaviour
    {
        [Header("Optional Pre-Wired Containers")]
        [SerializeField] private Transform vehicleSelectorContainer;
        [SerializeField] private Transform slotsContainer;
        [SerializeField] private TMP_Text selectedVehicleHeader;
        [SerializeField] private TMP_Text emptyHintText;

        private readonly List<GameObject> _spawnedSelectorItems = new List<GameObject>(12);
        private readonly List<GameObject> _spawnedSlotRows = new List<GameObject>(4);

        private VehicleFleetManager _fleet;
        private EconomyManager _economy;
        private FleetVehicle _selected;

        public FleetVehicle SelectedVehicle => _selected;

        public event Action<FleetVehicle> OnSelectedVehicleChanged;
        public event Action<FleetVehicle, int> OnUpgradePurchased;

        /// <summary>Builds default layout containers under <paramref name="parent"/> when no scene refs are wired.</summary>
        public void EnsureBuiltUnder(Transform parent)
        {
            if (slotsContainer != null)
            {
                return;
            }

            GameObject root = new GameObject("UpgradeTabContent", typeof(RectTransform), typeof(VerticalLayoutGroup));
            root.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)root.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = root.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Owned vehicle selector strip
            GameObject selectorRow = new GameObject("VehicleSelectorRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            selectorRow.transform.SetParent(root.transform, false);
            HorizontalLayoutGroup hlg = selectorRow.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            LayoutElement selLe = selectorRow.GetComponent<LayoutElement>();
            selLe.preferredHeight = 40f;
            vehicleSelectorContainer = selectorRow.transform;

            // Selected vehicle heading
            selectedVehicleHeader = CreateText(root.transform, "SelectedHeader", 18f, FontStyles.Bold, UiTheme.AccentGold);

            // Empty state notice
            emptyHintText = CreateText(root.transform, "EmptyHint", 15f, FontStyles.Normal, UiTheme.TextSecondary);
            emptyHintText.text = "Noch keine Fahrzeuge im Fuhrpark. Kaufe zuerst ein Fahrzeug im Tab \"Kaufen\".";
            emptyHintText.gameObject.SetActive(false);

            // 4 upgrade slot rows container
            GameObject slotsGo = new GameObject("UpgradeSlots", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            slotsGo.transform.SetParent(root.transform, false);
            VerticalLayoutGroup slotsVlg = slotsGo.GetComponent<VerticalLayoutGroup>();
            slotsVlg.spacing = 8f;
            slotsVlg.childForceExpandWidth = true;
            slotsVlg.childForceExpandHeight = false;
            LayoutElement slotsLe = slotsGo.GetComponent<LayoutElement>();
            slotsLe.flexibleHeight = 1f;
            slotsContainer = slotsGo.transform;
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

            RebuildVehicleSelector();
            RebuildSlotRows();
        }

        private void RebuildVehicleSelector()
        {
            ClearList(_spawnedSelectorItems);
            if (vehicleSelectorContainer == null || _fleet == null)
            {
                return;
            }

            IReadOnlyList<FleetVehicle> vehicles = _fleet.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                FleetVehicle fv = vehicles[i];
                if (fv == null || !fv.IsAlive) continue;

                bool isSelected = ReferenceEquals(fv, _selected);
                string label = fv.Definition != null ? fv.Definition.GetDisplayName(german: true) : fv.GameObject.name;

                Button btn = CreateButton(vehicleSelectorContainer, "VehBtn_" + i, label, isSelected, 150f, 36f);
                FleetVehicle captured = fv;
                btn.onClick.AddListener(() =>
                {
                    _selected = captured;
                    OnSelectedVehicleChanged?.Invoke(_selected);
                    Refresh(_fleet, _economy, _selected);
                });
                _spawnedSelectorItems.Add(btn.gameObject);
            }
        }

        private void RebuildSlotRows()
        {
            ClearList(_spawnedSlotRows);
            if (slotsContainer == null)
            {
                return;
            }

            bool hasVehicle = _selected != null && _selected.IsAlive && _selected.Upgrades != null && _selected.Definition != null;
            if (emptyHintText != null)
            {
                emptyHintText.gameObject.SetActive(!hasVehicle);
            }

            if (selectedVehicleHeader != null)
            {
                selectedVehicleHeader.text = hasVehicle
                    ? $"{_selected.Definition.GetDisplayName(german: true)}  —  4-Slot Werkstatt-Upgrades"
                    : "Werkstatt-Upgrades";
            }

            if (!hasVehicle)
            {
                return;
            }

            VehicleUpgradeComponent upgrades = _selected.Upgrades;
            VehicleDefinitionSO def = _selected.Definition;

            for (int slot = 0; slot < VehicleDefinitionSO.UpgradeSlotCount; slot++)
            {
                if (!def.TryGetUpgradeSlot(slot, out VehicleUpgradeSlotDef slotDef))
                {
                    continue;
                }

                GameObject row = BuildSlotRow(upgrades, slot, slotDef);
                _spawnedSlotRows.Add(row);
            }
        }

        private GameObject BuildSlotRow(VehicleUpgradeComponent upgrades, int slotIndex, VehicleUpgradeSlotDef slotDef)
        {
            GameObject card = new GameObject("UpgradeSlot_" + slotIndex, typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            card.transform.SetParent(slotsContainer, false);
            card.GetComponent<Image>().color = UiTheme.PanelElevated;

            LayoutElement cardLe = card.GetComponent<LayoutElement>();
            cardLe.preferredHeight = 76f;

            HorizontalLayoutGroup hlg = card.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(14, 14, 10, 10);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // Left column: Title + level pips + next-level preview
            GameObject info = new GameObject("Info", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            info.transform.SetParent(card.transform, false);
            LayoutElement infoLe = info.GetComponent<LayoutElement>();
            infoLe.flexibleWidth = 1f;
            VerticalLayoutGroup infoVlg = info.GetComponent<VerticalLayoutGroup>();
            infoVlg.spacing = 3f;
            infoVlg.childForceExpandWidth = true;
            infoVlg.childForceExpandHeight = false;

            int level = upgrades.GetLevel(slotIndex);
            int maxLevel = upgrades.GetMaxLevel(slotIndex);
            bool maxed = upgrades.IsMaxed(slotIndex);

            string title = !string.IsNullOrEmpty(slotDef.displayNameDe) ? slotDef.displayNameDe : slotDef.slotId;
            string pips = BuildLevelPips(level, maxLevel);
            CreateText(info.transform, "Title", 16f, FontStyles.Bold, UiTheme.TextPrimary).text = $"{title}   {pips}  ({level}/{maxLevel})";

            string delta = maxed ? "Maximalstufe erreicht" : upgrades.DescribeNextLevel(slotIndex);
            CreateText(info.transform, "Delta", 13f, FontStyles.Normal, maxed ? UiTheme.AccentEmerald : UiTheme.TextSecondary).text = delta;

            // Right column: Buy button
            bool canBuy = upgrades.CanPurchase(slotIndex, _economy, out string reason);
            double cost = upgrades.GetNextCost(slotIndex);
            string btnText = maxed ? "MAX" : NumberFormatter.FormatCurrency(cost);

            Button buyBtn = CreateButton(card.transform, "BuySlot_" + slotIndex, btnText, canBuy && !maxed, 148f, 44f);
            buyBtn.interactable = canBuy && !maxed;

            if (!canBuy && !maxed && !string.IsNullOrEmpty(reason))
            {
                CreateText(info.transform, "Reason", 11f, FontStyles.Normal, UiTheme.AccentAmber).text = reason;
            }

            int capturedSlot = slotIndex;
            buyBtn.onClick.AddListener(() =>
            {
                if (_selected != null && _selected.Upgrades != null && _selected.Upgrades.TryPurchase(capturedSlot, _economy))
                {
                    OnUpgradePurchased?.Invoke(_selected, capturedSlot);
                    Refresh(_fleet, _economy, _selected);
                }
            });

            return card;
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

        private static string BuildLevelPips(int level, int maxLevel)
        {
            char[] chars = new char[Mathf.Max(1, maxLevel)];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = i < level ? '■' : '□';
            }

            return new string(chars);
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

        private static Button CreateButton(Transform parent, string name, string label, bool primary, float width, float height)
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
            return btn;
        }

        private static void ClearList(List<GameObject> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                {
                    Destroy(items[i]);
                }
            }

            items.Clear();
        }
    }
}
