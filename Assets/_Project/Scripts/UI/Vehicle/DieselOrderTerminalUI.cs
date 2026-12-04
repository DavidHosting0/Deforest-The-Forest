using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// Laptop terminal of one placed garage: shows the tank stock, the price per litre, a quantity picker (presets and
    /// slider), the automatic total, a confirm-and-pay button and the order history. The two tabs order either ground
    /// diesel for the truck pumps or heli fuel for the roof pad; both stocks are separate.
    /// </summary>
    public sealed class DieselOrderTerminalUI : MonoBehaviour
    {
        private const float QuantityStep = 50f;
        private const int HistoryLimit = 60;

        private GarageModalShell _shell;
        private PlaceableGarage _garage;
        private GarageManager _manager;
        private EconomyManager _economy;
        private GarageFuelKind _kind = GarageFuelKind.GroundDiesel;
        private GarageDieselSilo _watchedTank;
        private float _liters;
        private bool _dirty;
        private bool _suppressSlider;
        private string _feedback = string.Empty;
        private bool _feedbackError;

        private Button _tabDiesel;
        private Button _tabHeli;
        private TMP_Text _stockValue;
        private TMP_Text _stockLabel;
        private RectTransform _barHolder;
        private TMP_Text _priceValue;
        private TMP_Text _quantityValue;
        private TMP_Text _formula;
        private TMP_Text _totalValue;
        private TMP_Text _status;
        private TMP_Text _historyTitle;
        private TMP_Text _confirmLabel;
        private Button _confirm;
        private Slider _slider;
        private RectTransform _presetRow;
        private RectTransform _historyContent;
        private readonly List<Button> _presetButtons = new List<Button>(6);
        private readonly List<float> _presetValues = new List<float>(6);
        private readonly List<GameObject> _historyRows = new List<GameObject>(64);

        public bool IsOpen => _shell != null && _shell.IsOpen;
        public PlaceableGarage CurrentGarage => _garage;
        public GarageFuelKind SelectedKind => _kind;
        public float SelectedLiters => _liters;

        private void OnDestroy()
        {
            Unsubscribe();
            if (_shell != null && _shell.IsOpen)
            {
                _shell.SetOpen(false);
            }
        }

        public void Open(PlaceableGarage garage, GarageManager manager)
        {
            if (garage == null || manager == null)
            {
                return;
            }

            Unsubscribe();
            _garage = garage;
            _manager = manager;
            _economy = manager.Economy != null ? manager.Economy : FindFirstObjectByType<EconomyManager>();
            EnsureBuilt();

            _kind = GarageFuelKind.GroundDiesel;
            _liters = 0f;
            _feedback = string.Empty;
            _shell.SetTitle("Diesel-Terminal", garage.DisplayName + "  -  Tankstellen-Bestellung");
            Subscribe();
            RebuildPresets();
            RefreshAll();
            _shell.SetOpen(true);
        }

        public void Close()
        {
            Unsubscribe();
            if (_shell != null)
            {
                _shell.SetOpen(false);
            }
        }

        public void SelectKind(GarageFuelKind kind)
        {
            _kind = kind;
            _liters = 0f;
            _feedback = string.Empty;
            WatchTank();
            RefreshAll();
        }

        public void SetLiters(float liters)
        {
            _liters = ClampLiters(liters);
            RefreshOrder();
        }

        private void Update()
        {
            if (_shell == null || !_shell.IsOpen)
            {
                return;
            }

            if (_garage == null)
            {
                Close();
                return;
            }

            if (GameInput.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        private void LateUpdate()
        {
            if (!_dirty)
            {
                return;
            }

            _dirty = false;
            if (_shell != null && _shell.IsOpen)
            {
                RefreshAll();
            }
        }

        private void Subscribe()
        {
            if (_economy != null) _economy.OnMoneyChanged += HandleMoneyChanged;
            if (_garage != null) _garage.Changed += HandleGarageChanged;
            if (_manager != null) _manager.Changed += HandleManagerChanged;
            WatchTank();
        }

        private void Unsubscribe()
        {
            if (_economy != null) _economy.OnMoneyChanged -= HandleMoneyChanged;
            if (_garage != null) _garage.Changed -= HandleGarageChanged;
            if (_manager != null) _manager.Changed -= HandleManagerChanged;
            if (_watchedTank != null)
            {
                _watchedTank.OnStockChanged -= HandleTankChanged;
                _watchedTank = null;
            }
        }

        private void WatchTank()
        {
            if (_watchedTank != null)
            {
                _watchedTank.OnStockChanged -= HandleTankChanged;
            }

            _watchedTank = _manager != null ? _manager.GetTank(_garage, _kind) : null;
            if (_watchedTank != null)
            {
                _watchedTank.OnStockChanged += HandleTankChanged;
            }
        }

        private void HandleMoneyChanged(double balance, double delta) => _dirty = true;
        private void HandleGarageChanged(PlaceableGarage garage) => _dirty = true;
        private void HandleManagerChanged() => _dirty = true;
        private void HandleTankChanged(GarageDieselSilo tank) => _dirty = true;

        // ------------------------------------------------------------------ build

        private void EnsureBuilt()
        {
            if (_shell != null)
            {
                return;
            }

            _shell = GarageModalShell.Build(transform, "DieselTerminalModal", "Diesel-Terminal", string.Empty, GarageIcon.Drop, 150f, 70f);
            _shell.CloseButton.onClick.AddListener(Close);

            RectTransform row = GarageUiKit.NewRect("BodyRow", _shell.Body);
            GarageUiKit.Stretch(row);
            GarageUiKit.AddHorizontal(row.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);

            BuildOrderPanel(row);
            BuildHistoryPanel(row);
        }

        private void BuildOrderPanel(Transform parent)
        {
            RectTransform panel = GarageUiKit.Panel(parent, "OrderPanel", GarageUiKit.PanelFill, 26f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 14f, 32, 32, 40, 28, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 640f, 760f, -1f, -1f, 0f, 1f);

            RectTransform tabs = GarageUiKit.NewRect("KindTabs", panel);
            GarageUiKit.AddHorizontal(tabs.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleLeft, false, false);
            GarageUiKit.SetLayout(tabs.gameObject, -1f, -1f, 54f, 54f, 1f, 0f);
            _tabDiesel = GarageUiKit.NewTab(tabs, "TabDiesel", "Diesel (Silo)");
            _tabDiesel.onClick.AddListener(() => SelectKind(GarageFuelKind.GroundDiesel));
            _tabHeli = GarageUiKit.NewTab(tabs, "TabHeli", "Heli-Treibstoff");
            _tabHeli.onClick.AddListener(() => SelectKind(GarageFuelKind.HeliFuel));

            Image stock = GarageUiKit.NewRounded("StockCard", panel, GarageUiKit.WellFill, 18f);
            GarageUiKit.AddVertical(stock.gameObject, 8f, 22, 22, 16, 16, TextAnchor.UpperLeft, true, false);
            GarageUiKit.SetLayout(stock.gameObject, -1f, -1f, 118f, 118f, 1f);
            _stockLabel = GarageUiKit.NewText(stock.transform, "Label", "Bestand", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
            _stockLabel.characterSpacing = 1.8f;
            GarageUiKit.SetLayout(_stockLabel.gameObject, -1f, -1f, 22f, 22f, 1f);
            _stockValue = GarageUiKit.NewText(stock.transform, "Value", "0 / 0 L", 38f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(_stockValue.gameObject, -1f, -1f, 46f, 46f, 1f);
            _barHolder = GarageUiKit.NewRect("BarHolder", stock.transform);
            GarageUiKit.AddVertical(_barHolder.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleCenter, true, false);
            GarageUiKit.SetLayout(_barHolder.gameObject, -1f, -1f, 16f, 16f, 1f);

            Image price = GarageUiKit.NewRounded("PriceRow", panel, GarageUiKit.WellFill, 14f);
            GarageUiKit.AddHorizontal(price.gameObject, 8f, 22, 22, 0, 0, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(price.gameObject, -1f, -1f, 54f, 54f, 1f);
            TMP_Text priceLabel = GarageUiKit.NewText(price.transform, "Label", "Preis pro Liter", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
            priceLabel.characterSpacing = 1.8f;
            GarageUiKit.SetLayout(priceLabel.gameObject, 200f, 200f, 54f, 54f);
            _priceValue = GarageUiKit.NewText(price.transform, "Value", "$1.80", 26f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(_priceValue.gameObject, -1f, -1f, 54f, 54f, 1f);

            TMP_Text qLabel = GarageUiKit.NewText(panel, "QuantityLabel", "Menge", 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
            qLabel.characterSpacing = 1.8f;
            GarageUiKit.SetLayout(qLabel.gameObject, -1f, -1f, 22f, 22f, 1f);
            _quantityValue = GarageUiKit.NewText(panel, "QuantityValue", "0 L", 46f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineLeft);
            GarageUiKit.SetLayout(_quantityValue.gameObject, -1f, -1f, 56f, 56f, 1f);

            _slider = BuildSlider(panel);
            _slider.onValueChanged.AddListener(HandleSlider);

            _presetRow = GarageUiKit.NewRect("Presets", panel);
            GarageUiKit.AddHorizontal(_presetRow.gameObject, 10f, 0, 0, 0, 0, TextAnchor.MiddleLeft, true, true);
            GarageUiKit.SetLayout(_presetRow.gameObject, -1f, -1f, 52f, 52f, 1f);

            Image total = GarageUiKit.NewRounded("TotalCard", panel, GarageUiKit.WellFill, 18f);
            GarageUiKit.AddRim(total.transform, new Color(0.98f, 0.79f, 0.32f, 0.40f), 18f);
            GarageUiKit.AddVertical(total.gameObject, 2f, 22, 22, 12, 12, TextAnchor.MiddleLeft, true, false);
            GarageUiKit.SetLayout(total.gameObject, -1f, -1f, 104f, 104f, 1f);
            _formula = GarageUiKit.NewText(total.transform, "Formula", string.Empty, 18f, FontStyles.Normal, GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(_formula.gameObject, -1f, -1f, 26f, 26f, 1f);
            _totalValue = GarageUiKit.NewText(total.transform, "Total", "$0.00", 44f, FontStyles.Bold, GarageUiKit.Gold);
            GarageUiKit.SetLayout(_totalValue.gameObject, -1f, -1f, 54f, 54f, 1f);

            _confirm = GarageUiKit.NewActionButton(panel, "ConfirmButton", "Bestellen & bezahlen", 84f, 30f, out _confirmLabel);
            GarageUiKit.SetLayout(_confirm.gameObject, -1f, -1f, 84f, 84f, 1f);
            _confirm.onClick.AddListener(ConfirmOrder);

            _status = GarageUiKit.NewText(panel, "Status", string.Empty, 20f, FontStyles.Bold, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            _status.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(_status.gameObject, -1f, -1f, 30f, 56f, 1f);
        }

        private void BuildHistoryPanel(Transform parent)
        {
            RectTransform panel = GarageUiKit.Panel(parent, "HistoryPanel", GarageUiKit.PanelFill, 26f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 12f, 30, 30, 40, 28, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, 520f, -1f, -1f, -1f, 1f, 1f);

            _historyTitle = GarageUiKit.NewText(panel, "Title", "Bestellverlauf", 30f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(_historyTitle.gameObject, -1f, -1f, 40f, 40f, 1f);
            BuildHistoryHeaderRow(panel);
            GarageUiKit.NewDivider(panel);
            GarageUiKit.NewVerticalList(panel, "HistoryList", out _historyContent);
        }

        private static void BuildHistoryHeaderRow(Transform parent)
        {
            RectTransform head = GarageUiKit.NewRect("ColumnHeader", parent);
            GarageUiKit.AddHorizontal(head.gameObject, 10f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(head.gameObject, -1f, -1f, 26f, 26f, 1f);
            HistoryCell(head, "Nr.", 56f, TextAlignmentOptions.MidlineLeft, true);
            HistoryCell(head, "Zeit", 130f, TextAlignmentOptions.MidlineLeft, true);
            HistoryCell(head, "Art", 90f, TextAlignmentOptions.MidlineLeft, true);
            HistoryCell(head, "Menge", 110f, TextAlignmentOptions.MidlineRight, true);
            HistoryCell(head, "Preis/L", 90f, TextAlignmentOptions.MidlineRight, true);
            HistoryCell(head, "Gesamt", -1f, TextAlignmentOptions.MidlineRight, true);
        }

        private static TMP_Text HistoryCell(Transform row, string text, float width, TextAlignmentOptions align, bool header, Color? color = null)
        {
            TMP_Text t = GarageUiKit.NewText(row, "Cell", text, header ? 14f : 20f, header ? FontStyles.Bold | FontStyles.UpperCase : FontStyles.Bold, color ?? (header ? GarageUiKit.TextMuted : GarageUiKit.TextPrimary), align);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            if (width > 0f)
            {
                GarageUiKit.SetLayout(t.gameObject, width, width, 26f, 52f);
            }
            else
            {
                GarageUiKit.SetLayout(t.gameObject, 90f, -1f, 26f, 52f, 1f);
            }

            return t;
        }

        private static Slider BuildSlider(Transform parent)
        {
            RectTransform root = GarageUiKit.NewRect("QuantitySlider", parent);
            GarageUiKit.SetLayout(root.gameObject, -1f, -1f, 44f, 44f, 1f);

            Image track = GarageUiKit.NewRounded("Track", root, new Color(0.10f, 0.15f, 0.125f, 1f), 9f);
            RectTransform trt = track.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(1f, 0.5f);
            trt.sizeDelta = new Vector2(0f, 18f);
            trt.anchoredPosition = Vector2.zero;

            RectTransform fillArea = GarageUiKit.NewRect("FillArea", root);
            fillArea.anchorMin = new Vector2(0f, 0.5f);
            fillArea.anchorMax = new Vector2(1f, 0.5f);
            fillArea.sizeDelta = new Vector2(-28f, 18f);
            fillArea.anchoredPosition = Vector2.zero;
            Image fill = GarageUiKit.NewRounded("Fill", fillArea, GarageUiKit.Gold, 9f);
            fill.rectTransform.sizeDelta = Vector2.zero;

            RectTransform handleArea = GarageUiKit.NewRect("HandleSlideArea", root);
            GarageUiKit.Stretch(handleArea, 14f, 14f, 0f, 0f);
            Image handle = GarageUiKit.NewRounded("Handle", handleArea, Color.white, 14f, true);
            GarageUiKit.AddRim(handle.transform, new Color(1f, 0.94f, 0.72f, 0.7f), 14f);
            handle.rectTransform.sizeDelta = new Vector2(30f, 40f);

            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.wholeNumbers = true;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            return slider;
        }

        private void RebuildPresets()
        {
            for (int i = 0; i < _presetButtons.Count; i++)
            {
                if (_presetButtons[i] != null) Destroy(_presetButtons[i].gameObject);
            }

            _presetButtons.Clear();
            _presetValues.Clear();

            IReadOnlyList<float> presets = _manager != null ? _manager.OrderPresetLiters : null;
            if (presets != null)
            {
                for (int i = 0; i < presets.Count; i++)
                {
                    AddPreset(presets[i], Mathf.Round(presets[i]).ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            AddPreset(-1f, "Voll");
        }

        private void AddPreset(float liters, string label)
        {
            Image bg = GarageUiKit.NewRounded("Preset", _presetRow, Color.white, 14f, true);
            Button button = GarageUiKit.NewButton(_presetRow, "Preset", bg);
            GarageUiKit.AddRim(bg.transform, GarageUiKit.PanelRim, 14f);
            GarageUiKit.StyleButton(button, new Color(0.080f, 0.132f, 0.106f, 1f), GarageUiKit.RowHover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.AddHorizontal(bg.gameObject, 0f, 6, 6, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(bg.gameObject, 60f, -1f, 52f, 52f, 1f);
            TMP_Text text = GarageUiKit.NewText(bg.transform, "Label", label, 21f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.SetLayout(text.gameObject, -1f, -1f, 52f, 52f, 1f);
            float captured = liters;
            button.onClick.AddListener(() => ApplyPreset(captured));
            _presetButtons.Add(button);
            _presetValues.Add(liters);
        }

        // ------------------------------------------------------------------ behaviour

        private float FreeLiters()
        {
            GarageDieselSilo tank = _manager != null ? _manager.GetTank(_garage, _kind) : null;
            return tank != null ? Mathf.Floor(tank.FreeCapacityLiters) : 0f;
        }

        private float ClampLiters(float liters)
        {
            return Mathf.Clamp(Mathf.Floor(liters), 0f, FreeLiters());
        }

        private void ApplyPreset(float liters)
        {
            _feedback = string.Empty;
            SetLiters(liters < 0f ? FreeLiters() : liters);
        }

        private void HandleSlider(float value)
        {
            if (_suppressSlider)
            {
                return;
            }

            float free = FreeLiters();
            float liters = value >= free - 0.5f ? free : Mathf.Round(value / QuantityStep) * QuantityStep;
            _liters = Mathf.Clamp(liters, 0f, free);
            _feedback = string.Empty;
            RefreshOrder();
        }

        private void ConfirmOrder()
        {
            if (_manager == null || _garage == null)
            {
                return;
            }

            if (_manager.TryOrderFuel(_garage, _kind, _liters, out GarageOrderRecord record, out string fail))
            {
                _feedbackError = false;
                _feedback = $"Geliefert: {GarageFormat.Liters(record.liters)} fuer {GarageFormat.Money(record.total)}";
                _liters = 0f;
            }
            else
            {
                _feedbackError = true;
                _feedback = string.IsNullOrEmpty(fail) ? "Bestellung fehlgeschlagen." : fail;
            }

            RefreshAll();
        }

        private void RefreshAll()
        {
            if (_garage == null || _manager == null)
            {
                return;
            }

            _shell.SetBalance(_economy != null ? _economy.CurrentMoney : 0d);
            GarageUiKit.StyleTab(_tabDiesel, _kind == GarageFuelKind.GroundDiesel);
            GarageUiKit.StyleTab(_tabHeli, _kind == GarageFuelKind.HeliFuel);

            GarageDieselSilo tank = _manager.GetTank(_garage, _kind);
            float stock = tank != null ? tank.StockLiters : 0f;
            float capacity = tank != null ? tank.CapacityLiters : 0f;
            float fill = tank != null ? tank.Fill01 : 0f;
            _stockLabel.text = _kind == GarageFuelKind.HeliFuel ? "Heli-Tank (Dachlandeplatz)" : "Diesel-Silo (LKW-Zapfsaeulen)";
            _stockValue.text = GarageFormat.Liters(stock) + "  /  " + GarageFormat.Liters(capacity);
            _stockValue.color = tank != null && tank.IsEmpty ? GarageUiKit.Danger : GarageUiKit.TextPrimary;

            for (int i = _barHolder.childCount - 1; i >= 0; i--)
            {
                Destroy(_barHolder.GetChild(i).gameObject);
            }

            Color barColor = fill < 0.15f ? GarageUiKit.Danger : fill < 0.4f ? GarageUiKit.Gold : GarageUiKit.Emerald;
            GarageUiKit.NewBar(_barHolder, "StockBar", fill, barColor, 16f);

            _priceValue.text = GarageFormat.Price(_manager.GetPricePerLiter(_kind)) + " / L";
            _liters = ClampLiters(_liters);
            RefreshOrder();
            RebuildHistory();
        }

        private void RefreshOrder()
        {
            float free = FreeLiters();
            _suppressSlider = true;
            _slider.minValue = 0f;
            _slider.maxValue = Mathf.Max(1f, free);
            _slider.interactable = free >= 1f;
            _slider.SetValueWithoutNotify(_liters);
            _suppressSlider = false;

            float price = _manager.GetPricePerLiter(_kind);
            double total = _manager.QuoteOrder(_kind, _liters);
            _quantityValue.text = GarageFormat.Liters(_liters);
            _formula.text = GarageFormat.Liters(_liters) + "  x  " + GarageFormat.Price(price);
            _totalValue.text = GarageFormat.Money(total);

            for (int i = 0; i < _presetButtons.Count; i++)
            {
                float value = _presetValues[i];
                _presetButtons[i].interactable = free >= 1f && (value < 0f || value <= free + 0.01f);
            }

            bool tankFull = free < 1f;
            bool affordable = _economy != null && _economy.CanAfford(total);
            bool canOrder = !tankFull && _liters >= 1f && affordable;
            GarageUiKit.SetActionLabelInteractable(_confirm, _confirmLabel, canOrder);
            _confirmLabel.text = "Bestellen & bezahlen";

            if (!string.IsNullOrEmpty(_feedback))
            {
                _status.color = _feedbackError ? GarageUiKit.Danger : GarageUiKit.Emerald;
                _status.text = _feedback;
            }
            else if (tankFull)
            {
                _status.color = GarageUiKit.TextSecondary;
                _status.text = "Der Tank ist voll.";
            }
            else if (_liters >= 1f && !affordable)
            {
                _status.color = GarageUiKit.Danger;
                _status.text = "Nicht genug Geld fuer diese Menge.";
            }
            else if (_liters >= 1f)
            {
                GarageDieselSilo tank = _manager.GetTank(_garage, _kind);
                float after = (tank != null ? tank.StockLiters : 0f) + _liters;
                _status.color = GarageUiKit.TextSecondary;
                _status.text = "Danach im Tank: " + GarageFormat.Liters(after);
            }
            else
            {
                _status.text = string.Empty;
            }
        }

        private void RebuildHistory()
        {
            GarageUiKit.ClearChildren(_historyRows);
            _historyTitle.text = "Bestellverlauf  -  " + _garage.DisplayName;

            IReadOnlyList<GarageOrderRecord> orders = _garage.Orders;
            if (orders == null || orders.Count == 0)
            {
                TMP_Text empty = GarageUiKit.NewText(_historyContent, "EmptyHint", "Noch keine Bestellungen.\nWaehle eine Menge und bezahle am Laptop.", 22f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
                empty.textWrappingMode = TextWrappingModes.Normal;
                GarageUiKit.SetLayout(empty.gameObject, -1f, -1f, 140f, 140f, 1f);
                _historyRows.Add(empty.gameObject);
                return;
            }

            int shown = 0;
            for (int i = orders.Count - 1; i >= 0 && shown < HistoryLimit; i--, shown++)
            {
                _historyRows.Add(BuildHistoryRow(orders[i]));
            }
        }

        private GameObject BuildHistoryRow(GarageOrderRecord order)
        {
            Image row = GarageUiKit.NewRounded("Order_" + order.number, _historyContent, GarageUiKit.RowFill, 14f);
            GarageUiKit.AddHorizontal(row.gameObject, 10f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, 58f, 58f, 1f);

            bool heli = order.Kind == GarageFuelKind.HeliFuel;
            HistoryCell(row.transform, "#" + order.number, 56f, TextAlignmentOptions.MidlineLeft, false, GarageUiKit.TextSecondary);
            HistoryCell(row.transform, order.LocalTime.ToString("dd.MM. HH:mm"), 130f, TextAlignmentOptions.MidlineLeft, false, GarageUiKit.TextSecondary);
            HistoryCell(row.transform, heli ? "Heli" : "Diesel", 90f, TextAlignmentOptions.MidlineLeft, false, heli ? GarageUiKit.Teal : GarageUiKit.TextPrimary);
            HistoryCell(row.transform, GarageFormat.Liters(order.liters), 110f, TextAlignmentOptions.MidlineRight, false);
            HistoryCell(row.transform, GarageFormat.Price(order.pricePerLiter), 90f, TextAlignmentOptions.MidlineRight, false, GarageUiKit.TextSecondary);
            HistoryCell(row.transform, GarageFormat.Money(order.total), -1f, TextAlignmentOptions.MidlineRight, false, GarageUiKit.Gold);
            return row.gameObject;
        }
    }
}
