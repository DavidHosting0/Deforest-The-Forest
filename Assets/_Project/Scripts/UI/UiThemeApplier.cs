using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Restyles scene-built HUD / title / shop panels to the shared vehicle GUI theme
    /// without requiring a VerticalSlice rebuild. Idempotent — safe to call on Start.
    /// </summary>
    public static class UiThemeApplier
    {
        private static bool _applied;

        public static void ApplyToHudCanvas(Transform canvasRoot)
        {
            if (canvasRoot == null)
            {
                return;
            }

            DressNamed(canvasRoot, "CashCard", hud: true);
            DressNamed(canvasRoot, "ToolCard", hud: true);
            DressNamed(canvasRoot, "StaminaCard", hud: true);
            DressNamed(canvasRoot, "ForestProgress", hud: true);
            DressNamed(canvasRoot, "SaveIndicator", hud: true);
            DressNamed(canvasRoot, "PromptContainer", hud: true);
            DressNamed(canvasRoot, "SaleToast", hud: true);
            DressNamed(canvasRoot, "Notice", hud: true);

            DressNamed(canvasRoot, "UpgradeMenuOverlay", overlay: true);
            DressNamed(canvasRoot, "UpgradeMenuPanel", modal: true);
            DressNamed(canvasRoot, "CampShopPanel", modal: true);
            DressNamed(canvasRoot, "SlotModalOverlay", overlay: true);
            DressNamed(canvasRoot, "SlotModalCard", modal: true);
            DressNamed(canvasRoot, "IndustryShopPanel", modal: true);
            DressNamed(canvasRoot, "FactoryInventoryPanel", modal: true);

            RestyleCaptions(canvasRoot);
            RestyleGoldLabels(canvasRoot);
            _applied = true;
        }

        public static void EnsureApplied(Transform canvasRoot)
        {
            if (_applied && canvasRoot != null)
            {
                return;
            }

            ApplyToHudCanvas(canvasRoot);
        }

        private static void DressNamed(Transform root, string name, bool hud = false, bool modal = false, bool overlay = false)
        {
            Transform t = FindDeep(root, name);
            if (t == null) return;
            Image img = t.GetComponent<Image>();
            if (img == null) return;

            if (overlay) UiTheme.DressOverlay(img);
            else if (modal) UiTheme.DressModalPanel(img);
            else if (hud) UiTheme.DressHudCard(img);
        }

        private static void RestyleCaptions(Transform root)
        {
            string[] captions =
            {
                "ProgressCaption", "CashLabel", "ToolCaption", "StaminaLabel"
            };
            for (int i = 0; i < captions.Length; i++)
            {
                Transform t = FindDeep(root, captions[i]);
                TMP_Text label = t != null ? t.GetComponent<TMP_Text>() : null;
                if (label != null)
                {
                    UiTheme.StyleCaption(label, label.fontSize);
                }
            }
        }

        private static void RestyleGoldLabels(Transform root)
        {
            string[] golds = { "MoneyText", "ProgressText", "BalanceText", "Balance" };
            for (int i = 0; i < golds.Length; i++)
            {
                Transform t = FindDeep(root, golds[i]);
                TMP_Text label = t != null ? t.GetComponent<TMP_Text>() : null;
                if (label != null)
                {
                    label.color = UiTheme.AccentGold;
                    label.fontStyle = FontStyles.Bold;
                }
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }

            return null;
        }
    }
}
