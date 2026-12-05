using UnityEngine;
using DeforestTheForest.Core;

namespace DeForest.Factory
{
    /// <summary>
    /// World-space industry terminal. Shows unlock progress while locked; opens <see cref="FactoryShopUI"/> when unlocked.
    /// </summary>
    public class FactoryShopTerminal : MonoBehaviour, IInteractable
    {
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FactoryShopUI shopUi;
        [SerializeField] private string lockedPromptFormat = "[E] Locked  ·  Industry Shop  ·  {0}/{1} logs";
        [SerializeField] private string unlockedPrompt = "[E] Open  ·  Industry Shop";

        public string InteractionPrompt
        {
            get
            {
                if (factoryManager == null)
                {
                    return "[E] Industry Shop";
                }

                if (factoryManager.IsUnlocked)
                {
                    return unlockedPrompt;
                }

                return string.Format(
                    lockedPromptFormat,
                    factoryManager.CurrentLogProgress,
                    factoryManager.UnlockRequiredLogs);
            }
        }

        public bool CanInteract(GameObject interactor) => interactor != null && factoryManager != null;

        public void Interact(GameObject interactor)
        {
            if (factoryManager == null || shopUi == null)
            {
                return;
            }

            shopUi.Open();
        }

        public void SetReferences(FactoryManager manager, FactoryShopUI ui)
        {
            factoryManager = manager;
            shopUi = ui;
        }
    }
}
