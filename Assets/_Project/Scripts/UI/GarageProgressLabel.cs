using TMPro;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.UI
{
    /// <summary>World-space garage unlock readout driven by <see cref="Garage"/>.</summary>
    public class GarageProgressLabel : MonoBehaviour, IGarageProgressLabel
    {
        [SerializeField] private TMP_Text label;

        public void SetProgress(int deposited, int required, bool unlocked)
        {
            if (label == null)
            {
                return;
            }

            if (unlocked)
            {
                label.text = "GARAGE OPEN";
                return;
            }

            label.text = $"LOGS {deposited}/{required}";
        }
    }
}
