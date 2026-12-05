using UnityEngine;
using DeforestTheForest.Core;

namespace DeForest.Factory
{
    /// <summary>
    /// World-space industry terminal. Opens <see cref="FactoryBuildModeUI"/> (Taste B) when unlocked;
    /// shows unlock progress while locked. Legacy <see cref="FactoryShopUI"/> is no longer the entry point.
    /// </summary>
    public class FactoryShopTerminal : MonoBehaviour, IInteractable
    {
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FactoryBuildModeUI buildModeUi;
        [SerializeField] private FactoryShopUI shopUi;
        [SerializeField] private string lockedPromptFormat = "[E] Gesperrt  ·  Hof bauen  ·  {0}/{1} Stämme";
        [SerializeField] private string unlockedPrompt = "[E] Hof bauen  ·  oder Taste B";

        public string InteractionPrompt
        {
            get
            {
                if (factoryManager == null)
                {
                    return "[E] Hof bauen";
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
            if (factoryManager == null)
            {
                return;
            }

            if (buildModeUi == null)
            {
                buildModeUi = FindAnyObjectByType<FactoryBuildModeUI>();
            }

            if (buildModeUi != null)
            {
                buildModeUi.Open();
                return;
            }

            // Migration fallback until VerticalSlice wires BuildMode.
            if (shopUi != null)
            {
                shopUi.Open();
            }
        }

        public void SetReferences(FactoryManager manager, FactoryShopUI ui)
        {
            factoryManager = manager;
            shopUi = ui;
            if (buildModeUi == null)
            {
                buildModeUi = FindAnyObjectByType<FactoryBuildModeUI>();
            }
        }

        public void SetReferences(FactoryManager manager, FactoryBuildModeUI buildMode, FactoryShopUI legacyShop = null)
        {
            factoryManager = manager;
            buildModeUi = buildMode;
            shopUi = legacyShop;
        }
    }
}
