using DeforestTheForest.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace DeforestTheForest.EditorTools
{
    public static partial class VerticalSliceBuilder
    {
        // Compact dark badge + cyan keychip (Madajo Handelsterminal / KAUFBAR language).
        private static readonly Color PromptPanel = new Color(0.04f, 0.06f, 0.055f, 0.92f);
        private static readonly Color PromptBorder = new Color(0.55f, 0.72f, 0.78f, 0.38f);
        private static readonly Color PromptGlow = new Color(0.18f, 0.72f, 0.82f, 0.14f);
        private static readonly Color PromptDivider = new Color(0.45f, 0.70f, 0.74f, 0.22f);
        private static readonly Color PromptTrack = new Color(0.02f, 0.05f, 0.04f, 0.82f);
        private static readonly Color PromptFill = new Color(0.22f, 0.86f, 0.92f, 1f);
        private static readonly Color KeyTile = new Color(0.22f, 0.86f, 0.92f, 1f);
        private static readonly Color KeyEdge = new Color(0.55f, 0.95f, 1f, 0.85f);
        private static readonly Color KeyGlyph = new Color(0.06f, 0.10f, 0.12f, 1f);

        private const int PromptSlotCount = InteractionPromptModel.MaxActions;
        /// <summary>Lower third, just above bottom hotbar — not mid-crosshair.</summary>
        private static readonly Vector2 PromptAnchor = new Vector2(0f, -218f);

        /// <summary>
        /// The single interaction badge used by every interactable, tool hint and factory pick-up hint.
        /// </summary>
        private static InteractionPromptUI BuildInteractionPrompt(Transform parent, Sprite rounded, Sprite border, Sprite pill, Sprite shadow, Sprite glowBar)
        {
            TMP_FontAsset font = InteractionPromptFont.Ensure();

            Image card = Box("PromptContainer", parent, PromptPanel, rounded);
            card.type = Image.Type.Sliced;
            card.pixelsPerUnitMultiplier = 2.8f;
            Place(card.rectTransform, Mid, Mid, PromptAnchor, new Vector2(220f, 40f));

            CanvasGroup group = card.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            HorizontalLayoutGroup row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(8, 14, 6, 6);
            row.spacing = 10f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
            ContentSizeFitter fitter = card.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Image glow = DecoratePromptLayer("Glow", card.transform, shadow, PromptGlow, 14f, -1f);
            glow.transform.SetAsFirstSibling();
            Image dropShadow = DecoratePromptLayer("DropShadow", card.transform, shadow, new Color(0f, 0f, 0f, 0.50f), 8f, -4f);
            dropShadow.transform.SetAsFirstSibling();

            Image rim = UiTheme.AttachBorder(card.transform, border, PromptBorder);
            rim.pixelsPerUnitMultiplier = 2.8f;
            rim.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            InteractionPromptUI.Slot[] slots = new InteractionPromptUI.Slot[PromptSlotCount];
            for (int i = 0; i < PromptSlotCount; i++)
            {
                slots[i] = BuildPromptSlot(i, card.transform, font, rounded, border, pill);
            }

            RectTransform progressTrack = PillBar("ProgressBar", card.transform, PromptTrack, PromptFill, pill, glowBar, out Image progressFill);
            progressTrack.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            progressTrack.anchorMin = new Vector2(0f, 0f);
            progressTrack.anchorMax = new Vector2(1f, 0f);
            progressTrack.pivot = new Vector2(0.5f, 0f);
            progressTrack.offsetMin = new Vector2(12f, 3f);
            progressTrack.offsetMax = new Vector2(-12f, 7f);
            progressTrack.gameObject.SetActive(false);

            InteractionPromptUI ui = card.gameObject.AddComponent<InteractionPromptUI>();
            SerializedObject so = new SerializedObject(ui);
            Set(so, "group", group);
            Set(so, "card", card.rectTransform);
            Set(so, "progressRoot", progressTrack.gameObject);
            Set(so, "progressFill", progressFill);
            SerializedProperty slotsProp = so.FindProperty("slots");
            slotsProp.arraySize = slots.Length;
            for (int i = 0; i < slots.Length; i++)
            {
                SerializedProperty element = slotsProp.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("root").objectReferenceValue = slots[i].root;
                element.FindPropertyRelative("divider").objectReferenceValue = slots[i].divider;
                element.FindPropertyRelative("keyTile").objectReferenceValue = slots[i].keyTile;
                element.FindPropertyRelative("keyEdge").objectReferenceValue = slots[i].keyEdge;
                element.FindPropertyRelative("keyText").objectReferenceValue = slots[i].keyText;
                element.FindPropertyRelative("primaryText").objectReferenceValue = slots[i].primaryText;
                element.FindPropertyRelative("secondaryText").objectReferenceValue = slots[i].secondaryText;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(ui);
            return ui;
        }

        private static Image DecoratePromptLayer(string name, Transform card, Sprite sprite, Color color, float spread, float yOffset)
        {
            Image img = Box(name, card, color, sprite);
            img.type = Image.Type.Sliced;
            img.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            RectTransform rect = img.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-spread, -spread + yOffset);
            rect.offsetMax = new Vector2(spread, spread + yOffset);
            return img;
        }

        private static InteractionPromptUI.Slot BuildPromptSlot(int index, Transform card, TMP_FontAsset font, Sprite rounded, Sprite border, Sprite pill)
        {
            RectTransform root = MakeRect("Action" + index, card);
            HorizontalLayoutGroup rootRow = root.gameObject.AddComponent<HorizontalLayoutGroup>();
            rootRow.spacing = 8f;
            rootRow.childAlignment = TextAnchor.MiddleLeft;
            rootRow.childControlWidth = true;
            rootRow.childControlHeight = true;
            rootRow.childForceExpandWidth = false;
            rootRow.childForceExpandHeight = false;

            Image divider = Box("Divider", root, PromptDivider, pill);
            LayoutElement dividerLayout = divider.gameObject.AddComponent<LayoutElement>();
            dividerLayout.minWidth = 2f;
            dividerLayout.preferredWidth = 2f;
            dividerLayout.minHeight = 24f;
            dividerLayout.preferredHeight = 24f;
            divider.rectTransform.SetSiblingIndex(0);

            Image tile = Box("KeyTile", root, KeyTile, rounded);
            tile.type = Image.Type.Sliced;
            tile.pixelsPerUnitMultiplier = 3.6f;
            HorizontalLayoutGroup tileRow = tile.gameObject.AddComponent<HorizontalLayoutGroup>();
            tileRow.padding = new RectOffset(7, 7, 0, 1);
            tileRow.childAlignment = TextAnchor.MiddleCenter;
            tileRow.childControlWidth = true;
            tileRow.childControlHeight = true;
            tileRow.childForceExpandWidth = false;
            tileRow.childForceExpandHeight = false;
            LayoutElement tileLayout = tile.gameObject.AddComponent<LayoutElement>();
            tileLayout.minWidth = 28f;
            tileLayout.minHeight = 28f;
            tileLayout.preferredHeight = 28f;

            Image edge = UiTheme.AttachBorder(tile.transform, border, KeyEdge);
            edge.pixelsPerUnitMultiplier = 3.6f;
            edge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            TextMeshProUGUI keyText = PromptLabel("KeyText", tile.transform, font, "E", 16f, KeyGlyph, 0f);
            keyText.alignment = TextAlignmentOptions.Center;
            keyText.fontStyle = FontStyles.Bold;

            RectTransform textColumn = MakeRect("Text", root);
            VerticalLayoutGroup column = textColumn.gameObject.AddComponent<VerticalLayoutGroup>();
            column.spacing = -2f;
            column.childAlignment = TextAnchor.MiddleLeft;
            column.childControlWidth = true;
            column.childControlHeight = true;
            column.childForceExpandWidth = false;
            column.childForceExpandHeight = false;
            LayoutElement columnLayout = textColumn.gameObject.AddComponent<LayoutElement>();
            columnLayout.minHeight = 28f;

            TextMeshProUGUI primary = PromptLabel("Primary", textColumn, font, "LABEL", 18f, new Color(0.97f, 0.98f, 0.96f, 1f), 6f);
            primary.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            TextMeshProUGUI secondary = PromptLabel("Secondary", textColumn, font, "ACTION", 11f, new Color(0.62f, 0.78f, 0.74f, 1f), 4f);
            secondary.fontStyle = FontStyles.Bold | FontStyles.UpperCase;

            root.gameObject.SetActive(false);
            return new InteractionPromptUI.Slot
            {
                root = root.gameObject,
                divider = divider.gameObject,
                keyTile = tile,
                keyEdge = edge,
                keyText = keyText,
                primaryText = primary,
                secondaryText = secondary
            };
        }

        private static TextMeshProUGUI PromptLabel(string name, Transform parent, TMP_FontAsset font, string text, float size, Color color, float tracking)
        {
            TextMeshProUGUI label = Label(name, parent, text, size, TextAlignmentOptions.Left, color);
            if (font != null)
            {
                label.font = font;
            }

            label.fontStyle = FontStyles.Bold | (name == "KeyText" ? FontStyles.Normal : FontStyles.UpperCase);
            label.characterSpacing = tracking;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.enableAutoSizing = false;
            return label;
        }
    }
}
