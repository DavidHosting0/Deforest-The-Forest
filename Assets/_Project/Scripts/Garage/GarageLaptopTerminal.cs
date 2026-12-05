using DeforestTheForest.Core;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>Office laptop: [E] opens the diesel order terminal, [F] opens the office overview of this garage.</summary>
    public sealed class GarageLaptopTerminal : MonoBehaviour, ISecondaryInteractable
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

        public string InteractionPrompt => "[E] Diesel bestellen  |  [F] Buero-Uebersicht";

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null && Garage != null && GarageManager.Instance != null;
        }

        public void Interact(GameObject interactor)
        {
            if (CanInteract(interactor))
            {
                GarageManager.Instance.OpenDieselTerminal(Garage);
            }
        }

        public bool CanSecondaryInteract(GameObject interactor) => CanInteract(interactor);

        public void SecondaryInteract(GameObject interactor)
        {
            if (CanInteract(interactor))
            {
                GarageManager.Instance.OpenOfficePanel(Garage);
            }
        }
    }
}
