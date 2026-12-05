using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.UI.Map;
using DeforestTheForest.UI.Vehicle;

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

            ApplyTopLeftCluster(canvasRoot);
            CompactEquippedChip(canvasRoot);
            NudgeStaminaAboveHotbar(canvasRoot);
            SlimForestProgress(canvasRoot);

            DressNamed(canvasRoot, "HudStatusCluster", hud: true);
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

            CompactPromptChip(canvasRoot);
            HideControlsHint(canvasRoot);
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

        /// <summary>
        /// One top-left framed cluster: minimap on top, compact balance / LV / XP / timber strip under it.
        /// Existing scenes pick this up at runtime without a VerticalSlice rebuild.
        /// </summary>
        private static void ApplyTopLeftCluster(Transform root)
        {
            Transform gameplay = FindDeep(root, "GameplayRoot");
            if (gameplay == null) gameplay = root;

            Transform cash = FindDeep(gameplay, "CashCard");
            if (cash == null) return;

            RectTransform clusterRt;
            Transform existingCluster = gameplay.Find("HudStatusCluster");
            if (existingCluster is RectTransform existing)
            {
                clusterRt = existing;
            }
            else
            {
                RectTransform built = GarageUiKit.Panel(gameplay, "HudStatusCluster", GarageUiKit.PanelFill, 16f, false, false);
                clusterRt = built;
                clusterRt.SetAsFirstSibling();
            }

            clusterRt.anchorMin = new Vector2(0f, 1f);
            clusterRt.anchorMax = new Vector2(0f, 1f);
            clusterRt.pivot = new Vector2(0f, 1f);
            clusterRt.anchoredPosition = MinimapHudUI.ClusterAnchoredPosition;
            clusterRt.sizeDelta = MinimapHudUI.ClusterFrameSize;

            RectTransform cashRt = cash as RectTransform;
            if (cashRt != null)
            {
                cashRt.SetParent(clusterRt, false);
                cashRt.anchorMin = new Vector2(0f, 0f);
                cashRt.anchorMax = new Vector2(1f, 0f);
                cashRt.pivot = new Vector2(0.5f, 0f);
                cashRt.anchoredPosition = new Vector2(0f, 6f);
                cashRt.sizeDelta = new Vector2(-12f, MinimapHudUI.StatusStripHeight);
                CompactCashCardChildren(cashRt);
            }

            // If minimap already built, tuck it into the cluster; otherwise MinimapHudUI parents there on build.
            Transform mini = FindDeep(gameplay, "MinimapHud");
            if (mini == null) mini = FindDeep(clusterRt, "MinimapHud");
            if (mini is RectTransform miniRt)
            {
                miniRt.SetParent(clusterRt, false);
                PlaceMinimapInCluster(miniRt);
            }
        }

        public static void PlaceMinimapInCluster(RectTransform miniRt)
        {
            if (miniRt == null) return;
            miniRt.anchorMin = new Vector2(0f, 1f);
            miniRt.anchorMax = new Vector2(1f, 1f);
            miniRt.pivot = new Vector2(0.5f, 1f);
            miniRt.anchoredPosition = new Vector2(0f, -6f);
            miniRt.sizeDelta = new Vector2(-12f, MinimapHudUI.MapPaneHeight);
        }

        private static void CompactCashCardChildren(RectTransform cash)
        {
            SetChildBox(cash, "Accent", new Vector2(10f, -8f), new Vector2(40f, 3f));
            SetChildBox(cash, "CashIcon", new Vector2(10f, -18f), new Vector2(22f, 22f));
            SetChildBox(cash, "CashLabel", new Vector2(38f, -14f), new Vector2(100f, 14f));
            StyleNamed(cash, "CashLabel", 10f, caption: true);

            Transform money = FindDeep(cash, "MoneyText");
            if (money is RectTransform moneyRt)
            {
                moneyRt.anchorMin = moneyRt.anchorMax = moneyRt.pivot = new Vector2(0f, 1f);
                moneyRt.anchoredPosition = new Vector2(36f, -28f);
                moneyRt.sizeDelta = new Vector2(196f, 30f);
                TMP_Text moneyLabel = money.GetComponent<TMP_Text>();
                if (moneyLabel != null)
                {
                    UiTheme.StyleNumber(moneyLabel, 26f, UiTheme.AccentGold);
                }
            }

            Transform levelBadge = FindDeep(cash, "LevelBadge");
            if (levelBadge is RectTransform levelRt)
            {
                levelRt.anchorMin = levelRt.anchorMax = levelRt.pivot = new Vector2(0f, 1f);
                levelRt.anchoredPosition = new Vector2(10f, -62f);
                levelRt.sizeDelta = new Vector2(72f, 22f);
            }

            Transform levelText = FindDeep(cash, "LevelText");
            TMP_Text levelLabel = levelText != null ? levelText.GetComponent<TMP_Text>() : null;
            if (levelLabel != null)
            {
                levelLabel.fontSize = 13f;
            }

            Transform xpBar = FindDeep(cash, "XpBar");
            if (xpBar is RectTransform xpRt)
            {
                xpRt.anchorMin = xpRt.anchorMax = xpRt.pivot = new Vector2(0f, 1f);
                xpRt.anchoredPosition = new Vector2(90f, -66f);
                xpRt.sizeDelta = new Vector2(140f, 10f);
            }

            SetChildBox(cash, "FelledChip", new Vector2(10f, 8f), new Vector2(100f, 24f), bottomLeft: true);
            SetChildBox(cash, "LogsChip", new Vector2(116f, 8f), new Vector2(90f, 24f), bottomLeft: true);

            Transform holding = FindDeep(cash, "HoldingPill");
            if (holding is RectTransform holdRt)
            {
                holdRt.anchorMin = holdRt.anchorMax = holdRt.pivot = new Vector2(1f, 0f);
                holdRt.anchoredPosition = new Vector2(-8f, 8f);
                holdRt.sizeDelta = new Vector2(88f, 24f);
            }
        }

        private static void CompactEquippedChip(Transform root)
        {
            Transform tool = FindDeep(root, "ToolCard");
            if (tool is not RectTransform toolRt) return;

            toolRt.anchorMin = toolRt.anchorMax = toolRt.pivot = new Vector2(1f, 0f);
            toolRt.anchoredPosition = new Vector2(-20f, 22f);
            toolRt.sizeDelta = new Vector2(228f, 64f);

            SetChildBox(tool, "ToolIconBg", new Vector2(10f, 0f), new Vector2(44f, 44f), midLeft: true);
            Transform icon = FindDeep(tool, "ToolIcon");
            if (icon is RectTransform iconRt)
            {
                iconRt.anchorMin = iconRt.anchorMax = iconRt.pivot = new Vector2(0.5f, 0.5f);
                iconRt.anchoredPosition = Vector2.zero;
                iconRt.sizeDelta = new Vector2(26f, 26f);
            }

            SetChildBox(tool, "ToolCaption", new Vector2(64f, -8f), new Vector2(150f, 14f));
            StyleNamed(tool, "ToolCaption", 10f, caption: true);
            TMP_Text caption = FindDeep(tool, "ToolCaption")?.GetComponent<TMP_Text>();
            if (caption != null)
            {
                caption.text = "AUSRÜSTUNG";
            }

            SetChildBox(tool, "ActiveToolText", new Vector2(64f, -24f), new Vector2(152f, 24f));
            TMP_Text name = FindDeep(tool, "ActiveToolText")?.GetComponent<TMP_Text>();
            if (name != null)
            {
                name.fontSize = 18f;
            }

            Transform keys = FindDeep(tool, "ToolKeys");
            if (keys != null)
            {
                keys.gameObject.SetActive(false);
            }
        }

        private static void NudgeStaminaAboveHotbar(Transform root)
        {
            Transform stamina = FindDeep(root, "StaminaCard");
            if (stamina is not RectTransform rt) return;

            // Hotbar sits at y≈18 height ~96 → top ~114; keep stamina clear above it.
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 128f);
            rt.sizeDelta = new Vector2(400f, 48f);

            SetChildBox(stamina, "BoltIcon", new Vector2(12f, -8f), new Vector2(14f, 14f));
            SetChildBox(stamina, "StaminaLabel", new Vector2(30f, -8f), new Vector2(120f, 14f));
            StyleNamed(stamina, "StaminaLabel", 10f, caption: true);
            SetChildBox(stamina, "StaminaValue", new Vector2(-12f, -7f), new Vector2(64f, 16f), topRight: true);

            Transform bar = FindDeep(stamina, "StaminaBar");
            if (bar is RectTransform barRt)
            {
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(0f, 0f);
                barRt.pivot = new Vector2(0f, 0f);
                barRt.anchoredPosition = new Vector2(12f, 10f);
                barRt.sizeDelta = new Vector2(376f, 10f);
            }
        }

        private static void SlimForestProgress(Transform root)
        {
            Transform progress = FindDeep(root, "ForestProgress");
            if (progress is not RectTransform rt) return;

            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -16f);
            rt.sizeDelta = new Vector2(480f, 52f);

            Transform bar = FindDeep(progress, "ProgressBar");
            if (bar is RectTransform barRt)
            {
                barRt.anchoredPosition = new Vector2(16f, 10f);
                barRt.sizeDelta = new Vector2(448f, 12f);
            }
        }

        /// <summary>Shrinks scene-stamped PromptContainer into a modern keychip without a slice rebuild.</summary>
        private static void CompactPromptChip(Transform root)
        {
            Transform prompt = FindDeep(root, "PromptContainer");
            if (prompt == null) return;

            RectTransform card = prompt as RectTransform;
            if (card != null && card.sizeDelta.x > 360f)
            {
                card.sizeDelta = new Vector2(300f, 32f);
            }

            Transform interact = FindDeep(prompt, "InteractPromptText");
            TMP_Text interactLabel = interact != null ? interact.GetComponent<TMP_Text>() : null;
            if (interactLabel != null)
            {
                interactLabel.fontSize = 15f;
                interactLabel.fontStyle = FontStyles.Bold;
                RectTransform ir = interact as RectTransform;
                if (ir != null)
                {
                    ir.sizeDelta = new Vector2(284f, 22f);
                    ir.anchoredPosition = new Vector2(0f, -5f);
                }
            }

            Transform tool = FindDeep(prompt, "ToolActionPromptText");
            TMP_Text toolLabel = tool != null ? tool.GetComponent<TMP_Text>() : null;
            if (toolLabel != null)
            {
                toolLabel.fontSize = 13f;
                RectTransform tr = tool as RectTransform;
                if (tr != null)
                {
                    tr.sizeDelta = new Vector2(284f, 18f);
                    tr.anchoredPosition = new Vector2(0f, -26f);
                }
            }
        }

        /// <summary>Persistent bottom ControlsHint is clutter — hide on existing scenes.</summary>
        private static void HideControlsHint(Transform root)
        {
            Transform hint = FindDeep(root, "ControlsHint");
            if (hint != null && hint.gameObject.activeSelf)
            {
                hint.gameObject.SetActive(false);
            }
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

        private static void SetChildBox(
            Transform parent,
            string childName,
            Vector2 anchoredPos,
            Vector2 size,
            bool bottomLeft = false,
            bool topRight = false,
            bool midLeft = false)
        {
            Transform child = FindDeep(parent, childName);
            if (child is not RectTransform rt) return;

            if (midLeft)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
            }
            else if (bottomLeft)
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0f);
            }
            else if (topRight)
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            }
            else
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            }

            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
        }

        private static void StyleNamed(Transform parent, string childName, float fontSize, bool caption = false)
        {
            Transform child = FindDeep(parent, childName);
            TMP_Text label = child != null ? child.GetComponent<TMP_Text>() : null;
            if (label == null) return;
            if (caption) UiTheme.StyleCaption(label, fontSize);
            else label.fontSize = fontSize;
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
