using DeforestTheForest.Core;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>Workshop terminal: opens the shared vehicle panel (buy, sell, repair, upgrade, repaint, manage) at this garage.</summary>
    public sealed class GarageWorkshopConsole : MonoBehaviour, IInteractable
    {
        private PlaceableGarage _garage;

        public PlaceableGarage Garage
        {
            get
            {
                if (_garage == null)
                {
                    _garage = GetComponentInParent<PlaceableGarage>();
                }

                return _garage;
            }
        }

        public string InteractionPrompt => "[E] Open  ·  Fahrzeug-Werkstatt";

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null && Garage != null && GarageManager.Instance != null;
        }

        public void Interact(GameObject interactor)
        {
            if (CanInteract(interactor))
            {
                GarageManager.Instance.OpenVehiclePanel(Garage);
            }
        }
    }
}
