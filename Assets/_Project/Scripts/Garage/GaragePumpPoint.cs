using DeforestTheForest.Core;
using DeforestTheForest.Vehicles;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Interactable fuel pump (truck lanes and roof heli pump). The pump only refuels from its garage tank; fuel is bought at
    /// the laptop. [E] toggles auto-fill of the vehicle standing on the pad (the pad also serves a driven vehicle while [R] is held).
    /// </summary>
    public sealed class GaragePumpPoint : MonoBehaviour, IInteractable
    {
        [SerializeField] private FuelStationPad pad;
        [SerializeField] private GarageDieselSilo silo;
        [SerializeField] private string label = "Diesel";

        public FuelStationPad Pad => pad;
        public GarageDieselSilo Silo => silo;
        public string Label => label;
        public bool IsAircraftPump => pad != null && pad.Filter == FuelPadFilter.AircraftOnly;

        public string InteractionPrompt
        {
            get
            {
                if (silo == null || pad == null)
                {
                    return "Pumpe  ·  nicht angeschlossen";
                }

                string stock = $"{label}: {Mathf.FloorToInt(silo.StockLiters):N0} L";
                if (silo.IsEmpty)
                {
                    return $"{label}  ·  Tank leer";
                }

                return pad.AutoFill
                    ? $"[E] Auto-Tanken AUS  ·  {stock}"
                    : $"[E] Auto-Tanken AN  ·  {stock}";
            }
        }

        public void Configure(FuelStationPad stationPad, GarageDieselSilo source, string displayLabel)
        {
            pad = stationPad;
            silo = source;
            label = displayLabel;
        }

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null && pad != null && silo != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            if (silo.IsEmpty)
            {
                GarageToast.Show(silo.EmptyMessage, new Color(1f, 0.55f, 0.4f));
                return;
            }

            pad.AutoFill = !pad.AutoFill;
            GarageToast.Show(
                pad.AutoFill ? "Auto-Tanken an: Fahrzeug auf dem Pad wird betankt." : "Auto-Tanken aus.",
                new Color(0.55f, 0.9f, 1f));
        }
    }
}
