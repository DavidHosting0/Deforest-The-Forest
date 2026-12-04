using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// Office overview of one garage: shared fleet (condition, tank, location), machines, finances with operating costs
    /// (fuel and repairs only - there is no maintenance cost) and the fuel stocks of every placed garage.
    /// </summary>
    public sealed class GarageOfficePanelUI : MonoBehaviour
    {
        private const float ServiceRadius = 8.5f;

        private GarageModalShell _shell;
        private PlaceableGarage _garage;
        private GarageManager _manager;
        private EconomyManager _economy;
        private VehicleFleetManager _fleet;
        private bool _dirty;

        private RectTransform _fleetContent;
        private RectTransform _financeContent;
        private RectTransform _fuelContent;
        private TMP_Text _fleetTitle;
        private readonly List<GameObject> _fleetRows = new List<GameObject>(32);
        private readonly List<GameObject> _financeRows = new List<GameObject>(24);
        private readonly List<GameObject> _fuelRows = new List<GameObject>(24);

        public bool IsOpen => _shell != null && _shell.IsOpen;
        public PlaceableGarage CurrentGarage => _garage;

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
            _fleet = VehicleFleetManager.Instance;
            EnsureBuilt();

            _shell.SetTitle("Buero-Uebersicht", garage.DisplayName + "  -  Fuhrpark, Finanzen, Treibstoff");
            Subscribe();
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

        private void Update()
        {
            if (_shell == null || !_shell.IsOpen)
            {
                return;
            }

            if (_garage == null || GameInput.GetKeyDown(KeyCode.Escape))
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
            if (_manager != null) _manager.Changed += HandleChanged;
            if (_fleet != null) _fleet.OnFleetChanged += HandleChanged;
        }

        private void Unsubscribe()
        {
            if (_economy != null) _economy.OnMoneyChanged -= HandleMoneyChanged;
            if (_manager != null) _manager.Changed -= HandleChanged;
            if (_fleet != null) _fleet.OnFleetChanged -= HandleChanged;
        }

        private void HandleMoneyChanged(double balance, double delta) => _dirty = true;
        private void HandleChanged() => _dirty = true;

        private void EnsureBuilt()
        {
            if (_shell != null)
            {
                return;
            }

            _shell = GarageModalShell.Build(transform, "GarageOfficeModal", "Buero-Uebersicht", string.Empty, GarageIcon.Box, 110f, 60f);
            _shell.CloseButton.onClick.AddListener(Close);

            RectTransform row = GarageUiKit.NewRect("BodyRow", _shell.Body);
            GarageUiKit.Stretch(row);
            GarageUiKit.AddHorizontal(row.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, true);

            BuildColumn(row, "FleetPanel", "Fuhrpark & Maschinen", out _fleetContent, 560f, 1f, out _fleetTitle);
            BuildColumn(row, "FinancePanel", "Finanzen", out _financeContent, 470f, 0f, out _);
            BuildColumn(row, "FuelPanel", "Treibstoff-Bestaende", out _fuelContent, 470f, 0f, out _);
        }

        private static RectTransform BuildColumn(Transform parent, string name, string title, out RectTransform content, float width, float flex, out TMP_Text titleText)
        {
            RectTransform panel = GarageUiKit.Panel(parent, name, GarageUiKit.PanelFill, 26f, true, true);
            GarageUiKit.AddVertical(panel.gameObject, 12f, 28, 28, 40, 26, TextAnchor.UpperCenter, true, false);
            GarageUiKit.SetLayout(panel.gameObject, width * 0.8f, width, -1f, -1f, flex, 1f);
            titleText = GarageUiKit.NewText(panel, "Title", title, 30f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(titleText.gameObject, -1f, -1f, 40f, 40f, 1f);
            GarageUiKit.NewDivider(panel);
            GarageUiKit.NewVerticalList(panel, "List", out content);
            return panel;
        }

        private void RefreshAll()
        {
            if (_garage == null || _manager == null)
            {
                return;
            }

            _shell.SetBalance(_economy != null ? _economy.CurrentMoney : 0d);
            RebuildFleet();
            RebuildFinance();
            RebuildFuel();
        }

        // ------------------------------------------------------------------ fleet

        private void RebuildFleet()
        {
            GarageUiKit.ClearChildren(_fleetRows);
            int count = 0;
            int damaged = 0;
            if (_fleet != null)
            {
                IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
                for (int i = 0; i < all.Count; i++)
                {
                    FleetVehicle fv = all[i];
                    if (fv == null || !fv.IsAlive) continue;
                    count++;
                    if (fv.Damage != null && fv.Damage.IsDamaged) damaged++;
                }
            }

            FactoryManager factory = FindFirstObjectByType<FactoryManager>();
            int machineCount = factory != null ? factory.Machines.Count : 0;
            _fleetTitle.text = "Fuhrpark & Maschinen";

            AddSection(_fleetContent, _fleetRows, "Fahrzeuge (" + count + ")" + (damaged > 0 ? "  -  " + damaged + " defekt" : string.Empty));
            if (count == 0)
            {
                AddNote(_fleetContent, _fleetRows, "Noch kein Fahrzeug im Fuhrpark.");
            }
            else
            {
                IReadOnlyList<FleetVehicle> all = _fleet.Vehicles;
                for (int i = 0; i < all.Count; i++)
                {
                    FleetVehicle fv = all[i];
                    if (fv == null || !fv.IsAlive) continue;
                    _fleetRows.Add(BuildVehicleRow(fv));
                }
            }

            AddSection(_fleetContent, _fleetRows, "Maschinen (" + machineCount + ")");
            if (machineCount == 0)
            {
                AddNote(_fleetContent, _fleetRows, "Keine Fabrik-Maschinen platziert.");
            }
            else
            {
                IReadOnlyList<ProcessingMachine> machines = factory.Machines;
                int shown = 0;
                for (int i = 0; i < machines.Count && shown < 12; i++)
                {
                    ProcessingMachine machine = machines[i];
                    if (machine == null) continue;
                    shown++;
                    Image row = NewListRow(_fleetContent, "Machine_" + i, 46f);
                    TMP_Text name = GarageUiKit.NewText(row.transform, "Name", string.IsNullOrEmpty(machine.DisplayName) ? machine.name : machine.DisplayName, 21f, FontStyles.Bold, GarageUiKit.TextPrimary);
                    GarageUiKit.SetLayout(name.gameObject, 100f, -1f, 46f, 46f, 1f);
                    _fleetRows.Add(row.gameObject);
                }

                if (machines.Count > shown)
                {
                    AddNote(_fleetContent, _fleetRows, "... und " + (machines.Count - shown) + " weitere");
                }
            }
        }

        private GameObject BuildVehicleRow(FleetVehicle fv)
        {
            Image row = NewListRow(_fleetContent, "Vehicle_" + fv.InstanceId, 66f);
            TMP_Text name = GarageUiKit.NewText(row.transform, "Name", GarageUiKit.VehicleName(fv.Definition), 23f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(name.gameObject, 140f, -1f, 66f, 66f, 1f);

            float condition = fv.Damage != null ? fv.Damage.Condition01 : 1f;
            Color conditionColor = condition >= 0.8f ? GarageUiKit.Emerald : condition >= 0.5f ? GarageUiKit.Gold : GarageUiKit.Danger;
            TMP_Text cond = GarageUiKit.NewText(row.transform, "Condition", "Zustand " + GarageFormat.Percent(condition), 17f, FontStyles.Bold, conditionColor, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(cond.gameObject, 130f, 130f, 66f, 66f);

            float fill = fv.Fuel != null ? fv.Fuel.Fill01 : 0f;
            TMP_Text tank = GarageUiKit.NewText(row.transform, "Tank", "Tank " + GarageFormat.Percent(fill), 17f, FontStyles.Bold, fill < 0.2f ? GarageUiKit.Danger : GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(tank.gameObject, 100f, 100f, 66f, 66f);

            bool atGarage = _garage != null && (fv.Position - _garage.ServicePadPosition).sqrMagnitude <= ServiceRadius * ServiceRadius;
            TMP_Text where = GarageUiKit.NewText(row.transform, "Where", atGarage ? "Garage" : "Unterwegs", 17f, FontStyles.Bold, atGarage ? GarageUiKit.Emerald : GarageUiKit.TextMuted, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(where.gameObject, 90f, 90f, 66f, 66f);
            return row.gameObject;
        }

        // ------------------------------------------------------------------ finance

        private void RebuildFinance()
        {
            GarageUiKit.ClearChildren(_financeRows);
            GarageLedgerData ledger = _manager.Ledger;
            double money = _economy != null ? _economy.CurrentMoney : 0d;

            AddPair(_financeContent, _financeRows, "Kontostand", GarageFormat.Money(money), GarageUiKit.Gold, true);

            AddSection(_financeContent, _financeRows, "Betriebskosten");
            AddPair(_financeContent, _financeRows, "Diesel", GarageFormat.Money(ledger.dieselSpent));
            AddPair(_financeContent, _financeRows, "Heli-Treibstoff", GarageFormat.Money(ledger.heliFuelSpent));
            AddPair(_financeContent, _financeRows, "Reparaturen (" + ledger.repairsDone + ")", GarageFormat.Money(ledger.repairSpent));
            AddPair(_financeContent, _financeRows, "Summe Betrieb", GarageFormat.Money(ledger.OperatingCosts), GarageUiKit.Danger, true);

            AddSection(_financeContent, _financeRows, "Investitionen");
            AddPair(_financeContent, _financeRows, "Fahrzeuge gekauft", GarageFormat.Money(ledger.vehiclesBought));
            AddPair(_financeContent, _financeRows, "Upgrades", GarageFormat.Money(ledger.upgradeSpent));
            AddPair(_financeContent, _financeRows, "Lackierungen", GarageFormat.Money(ledger.paintSpent));
            AddPair(_financeContent, _financeRows, "Garagen", GarageFormat.Money(ledger.garagesBought));
            AddPair(_financeContent, _financeRows, "Summe Investitionen", GarageFormat.Money(ledger.Investments), GarageUiKit.TextPrimary, true);

            AddSection(_financeContent, _financeRows, "Erloese");
            AddPair(_financeContent, _financeRows, "Fahrzeugverkaeufe (" + ledger.vehiclesSold + ")", GarageFormat.Money(ledger.vehiclesSoldIncome), GarageUiKit.Emerald);

            double net = ledger.NetCashFlow;
            AddPair(_financeContent, _financeRows, "Netto", GarageFormat.Money(net), net >= 0d ? GarageUiKit.Emerald : GarageUiKit.Danger, true);

            AddSection(_financeContent, _financeRows, "Verbrauch");
            AddPair(_financeContent, _financeRows, "Getankt (alle Garagen)", GarageFormat.Liters(ledger.litersDispensed));
            AddPair(_financeContent, _financeRows, "Diesel bestellt", GarageFormat.Liters(ledger.dieselLitersOrdered));
            AddPair(_financeContent, _financeRows, "Heli-Fuel bestellt", GarageFormat.Liters(ledger.heliLitersOrdered));
        }

        // ------------------------------------------------------------------ fuel

        private void RebuildFuel()
        {
            GarageUiKit.ClearChildren(_fuelRows);
            AddPair(_fuelContent, _fuelRows, "Diesel pro Liter", GarageFormat.Price(_manager.GetPricePerLiter(GarageFuelKind.GroundDiesel)), GarageUiKit.Gold);
            AddPair(_fuelContent, _fuelRows, "Heli-Fuel pro Liter", GarageFormat.Price(_manager.GetPricePerLiter(GarageFuelKind.HeliFuel)), GarageUiKit.Gold);

            IReadOnlyList<PlaceableGarage> garages = PlaceableGarage.All;
            for (int i = 0; i < garages.Count; i++)
            {
                PlaceableGarage garage = garages[i];
                if (garage == null) continue;
                bool current = ReferenceEquals(garage, _garage);
                AddSection(_fuelContent, _fuelRows, garage.DisplayName + (current ? "  (dieses Buero)" : string.Empty));
                AddTankBar(garage.GroundSilo, "Diesel-Silo");
                AddTankBar(garage.HeliTank, "Heli-Tank");
            }
        }

        private void AddTankBar(GarageDieselSilo tank, string label)
        {
            if (tank == null)
            {
                return;
            }

            Image card = GarageUiKit.NewRounded("Tank_" + label, _fuelContent, GarageUiKit.WellFill, 14f);
            GarageUiKit.AddVertical(card.gameObject, 4f, 16, 16, 10, 10, TextAnchor.MiddleLeft, true, false);
            GarageUiKit.SetLayout(card.gameObject, -1f, -1f, 82f, 82f, 1f);
            TMP_Text text = GarageUiKit.NewText(card.transform, "Text", label + "   " + GarageFormat.Liters(tank.StockLiters) + " / " + GarageFormat.Liters(tank.CapacityLiters), 20f, FontStyles.Bold, tank.IsEmpty ? GarageUiKit.Danger : GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(text.gameObject, -1f, -1f, 28f, 28f, 1f);
            float fill = tank.Fill01;
            GarageUiKit.NewBar(card.transform, "Bar", fill, fill < 0.15f ? GarageUiKit.Danger : fill < 0.4f ? GarageUiKit.Gold : GarageUiKit.Emerald, 14f);
            _fuelRows.Add(card.gameObject);
        }

        // ------------------------------------------------------------------ row helpers

        private static Image NewListRow(Transform parent, string name, float height)
        {
            Image row = GarageUiKit.NewRounded(name, parent, GarageUiKit.RowFill, 14f);
            GarageUiKit.AddHorizontal(row.gameObject, 8f, 16, 16, 0, 0, TextAnchor.MiddleLeft, false, true);
            GarageUiKit.SetLayout(row.gameObject, -1f, -1f, height, height, 1f);
            return row;
        }

        private static void AddSection(Transform parent, List<GameObject> rows, string label)
        {
            TMP_Text text = GarageUiKit.NewText(parent, "Section", label, 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal);
            text.characterSpacing = 2f;
            GarageUiKit.SetLayout(text.gameObject, -1f, -1f, 34f, 34f, 1f);
            rows.Add(text.gameObject);
        }

        private static void AddNote(Transform parent, List<GameObject> rows, string message)
        {
            TMP_Text text = GarageUiKit.NewText(parent, "Note", message, 19f, FontStyles.Normal, GarageUiKit.TextSecondary);
            text.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.SetLayout(text.gameObject, -1f, -1f, 34f, 34f, 1f);
            rows.Add(text.gameObject);
        }

        private static void AddPair(Transform parent, List<GameObject> rows, string label, string value, Color? valueColor = null, bool strong = false)
        {
            Image row = NewListRow(parent, "Pair_" + label, strong ? 54f : 46f);
            if (strong)
            {
                row.color = GarageUiKit.WellFill;
            }

            TMP_Text l = GarageUiKit.NewText(row.transform, "Label", label, strong ? 21f : 19f, strong ? FontStyles.Bold : FontStyles.Normal, strong ? GarageUiKit.TextPrimary : GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(l.gameObject, 120f, -1f, 46f, 46f, 1f);
            TMP_Text v = GarageUiKit.NewText(row.transform, "Value", value, strong ? 24f : 21f, FontStyles.Bold, valueColor ?? GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(v.gameObject, 120f, -1f, 46f, 46f, 1f);
            rows.Add(row.gameObject);
        }
    }
}
