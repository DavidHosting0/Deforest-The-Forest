using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.UI
{
    public class SalePopupSpawner : MonoBehaviour
    {
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private WorldSpaceFeedbackText feedbackPrefab;
        [SerializeField] private Color popupColor = new Color(0.4f, 1f, 0.45f, 1f);

        private void OnEnable()
        {
            if (economyManager != null)
            {
                economyManager.OnSaleFeedback += HandleSaleFeedback;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnSaleFeedback -= HandleSaleFeedback;
            }
        }

        private void HandleSaleFeedback(string itemName, double amount, Vector3 worldPos)
        {
            if (feedbackPrefab == null)
            {
                return;
            }

            WorldSpaceFeedbackText instance = Instantiate(feedbackPrefab, worldPos, Quaternion.identity);
            instance.Initialize($"+{NumberFormatter.FormatCurrency(amount)}\n{itemName}", popupColor);
        }
    }
}
