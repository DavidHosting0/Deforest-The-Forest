using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.UI.Vehicle;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Builds / migrates the compact cyan-keychip <see cref="InteractionPromptUI"/> at runtime so
    /// existing VerticalSlice scenes pick up the restyle without an editor rebuild.
    /// </summary>
    public static class InteractionPromptRuntimeBuilder
    {
        private static readonly Color Panel = new Color(0.04f, 0.06f, 0.055f, 0.92f);
        private static readonly Color Border = new Color(0.55f, 0.72f, 0.78f, 0.38f);
        private static readonly Color Divider = new Color(0.45f, 0.70f, 0.74f, 0.22f);
        private static readonly Color KeyTile = new Color(0.22f, 0.86f, 0.92f, 1f);
        private static readonly Color KeyEdge = new Color(0.55f, 0.95f, 1f, 0.85f);
        private static readonly Color KeyGlyph = new Color(0.06f, 0.10f, 0.12f, 1f);
        private static readonly Color Track = new Color(0.02f, 0.05f, 0.04f, 0.82f);
        private static readonly Vector2 Anchor = new Vector2(0f, -218f);

        public static InteractionPromptUI Ensure(Transform hudRoot, GameObject legacyPromptContainer)
        {
            if (hudRoot == null)
            {
                return null;
            }

            InteractionPromptUI existing = hudRoot.GetComponentInChildren<InteractionPromptUI>(true);
            if (existing != null)
            {
                PositionCard(existing.GetComponent<RectTransform>());
                HideLegacyTexts(legacyPromptContainer, existing.gameObject);
                return existing;
            }

            Transform parent = FindGameplayParent(hudRoot, legacyPromptContainer);
            if (legacyPromptContainer != null)
            {
                // Reuse the stamped PromptContainer shell so scene hierarchy stays stable.
                return RebuildInto(legacyPromptContainer, parent);
            }

            return BuildFresh(parent);
        }

        private static Transform FindGameplayParent(Transform hudRoot, GameObject legacy)
        {
            if (legacy != null && legacy.transform.parent != null)
            {
                return legacy.transform.parent;
            }

            Transform gameplay = hudRoot.Find("GameplayRoot") ?? hudRoot.Find("GameplayGroup");
            return gameplay != null ? gameplay : hudRoot;
        }

        private static InteractionPromptUI RebuildInto(GameObject shell, Transform parent)
        {
            for (int i = shell.transform.childCount - 1; i >= 0; i--)
            {
                Object.Destroy(shell.transform.GetChild(i).gameObject);
            }

            foreach (Behaviour b in shell.GetComponents<Behaviour>())
            {
                if (b is RectTransform || b is CanvasRenderer || b is Image)
                {
                    continue;
                }

                Object.Destroy(b);
            }

            shell.transform.SetParent(parent, false);
            return WireCard(shell);
        }

        private static InteractionPromptUI BuildFresh(Transform parent)
        {
            GameObject go = new GameObject("PromptContainer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            return WireCard(go);
        }

        private static InteractionPromptUI WireCard(GameObject cardGo)
        {
            Image cardImg = cardGo.GetComponent<Image>();
            cardImg.sprite = GarageUiKit.RoundedSprite;
            cardImg.type = Image.Type.Sliced;
            cardImg.color = Panel;
            cardImg.pixelsPerUnitMultiplier = 2.8f;
            cardImg.raycastTarget = false;

            RectTransform cardRt = cardGo.GetComponent<RectTransform>();
            PositionCard(cardRt);

            CanvasGroup group = cardGo.GetComponent<CanvasGroup>();
            if (group == null)
            {
                group = cardGo.AddComponent<CanvasGroup>();
            }

            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            HorizontalLayoutGroup row = cardGo.GetComponent<HorizontalLayoutGroup>();
            if (row == null)
            {
                row = cardGo.AddComponent<HorizontalLayoutGroup>();
            }

            row.padding = new RectOffset(8, 14, 6, 6);
            row.spacing = 10f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;

            ContentSizeFitter fitter = cardGo.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = cardGo.AddComponent<ContentSizeFitter>();
            }

            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Image rim = UiTheme.AttachBorder(cardGo.transform, GarageUiKit.BorderSprite, Border);
            if (rim != null)
            {
                rim.pixelsPerUnitMultiplier = 2.8f;
                LayoutElement rimLayout = rim.GetComponent<LayoutElement>() ?? rim.gameObject.AddComponent<LayoutElement>();
                rimLayout.ignoreLayout = true;
            }

            InteractionPromptUI.Slot[] slots = new InteractionPromptUI.Slot[InteractionPromptModel.MaxActions];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = BuildSlot(i, cardGo.transform);
            }

            GameObject progressGo = new GameObject("ProgressBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            progressGo.transform.SetParent(cardGo.transform, false);
            Image track = progressGo.GetComponent<Image>();
            track.sprite = GarageUiKit.RoundedSprite;
            track.type = Image.Type.Sliced;
            track.color = Track;
            track.raycastTarget = false;
            LayoutElement progressLayout = progressGo.AddComponent<LayoutElement>();
            progressLayout.ignoreLayout = true;
            RectTransform progressRt = progressGo.GetComponent<RectTransform>();
            progressRt.anchorMin = new Vector2(0f, 0f);
            progressRt.anchorMax = new Vector2(1f, 0f);
            progressRt.pivot = new Vector2(0.5f, 0f);
            progressRt.offsetMin = new Vector2(12f, 3f);
            progressRt.offsetMax = new Vector2(-12f, 7f);

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillGo.transform.SetParent(progressGo.transform, false);
            Image fill = fillGo.GetComponent<Image>();
            fill.sprite = GarageUiKit.RoundedSprite;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.color = KeyTile;
            fill.raycastTarget = false;
            RectTransform fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            progressGo.SetActive(false);

            InteractionPromptUI ui = cardGo.GetComponent<InteractionPromptUI>() ?? cardGo.AddComponent<InteractionPromptUI>();
            Assign(ui, group, cardRt, slots, progressGo, fill);
            cardGo.SetActive(true);
            return ui;
        }

        private static void Assign(
            InteractionPromptUI ui,
            CanvasGroup group,
            RectTransform card,
            InteractionPromptUI.Slot[] slots,
            GameObject progressRoot,
            Image progressFill)
        {
            // Reflection-free assign via serialized fields would need editor; set via public path by copying into private through a small helper.
            var soType = typeof(InteractionPromptUI);
            SetField(ui, "group", group);
            SetField(ui, "card", card);
            SetField(ui, "slots", slots);
            SetField(ui, "progressRoot", progressRoot);
            SetField(ui, "progressFill", progressFill);
        }

        private static void SetField(object target, string name, object value)
        {
            System.Reflection.FieldInfo field = target.GetType().GetField(
                name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field != null)
            {
                field.SetValue(target, value);
            }
        }

        private static InteractionPromptUI.Slot BuildSlot(int index, Transform card)
        {
            GameObject rootGo = new GameObject("Action" + index, typeof(RectTransform));
            rootGo.transform.SetParent(card, false);
            HorizontalLayoutGroup rootRow = rootGo.AddComponent<HorizontalLayoutGroup>();
            rootRow.spacing = 8f;
            rootRow.childAlignment = TextAnchor.MiddleLeft;
            rootRow.childControlWidth = true;
            rootRow.childControlHeight = true;
            rootRow.childForceExpandWidth = false;
            rootRow.childForceExpandHeight = false;

            Image divider = MakeImage("Divider", rootGo.transform, Divider);
            LayoutElement dividerLayout = divider.gameObject.AddComponent<LayoutElement>();
            dividerLayout.minWidth = 2f;
            dividerLayout.preferredWidth = 2f;
            dividerLayout.minHeight = 24f;
            dividerLayout.preferredHeight = 24f;
            divider.transform.SetSiblingIndex(0);

            Image tile = MakeImage("KeyTile", rootGo.transform, KeyTile);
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

            Image edge = UiTheme.AttachBorder(tile.transform, GarageUiKit.BorderSprite, KeyEdge);
            if (edge != null)
            {
                edge.pixelsPerUnitMultiplier = 3.6f;
                LayoutElement edgeLayout = edge.GetComponent<LayoutElement>() ?? edge.gameObject.AddComponent<LayoutElement>();
                edgeLayout.ignoreLayout = true;
            }

            TMP_Text keyText = MakeLabel("KeyText", tile.transform, "E", 16f, KeyGlyph, FontStyles.Bold);
            keyText.alignment = TextAlignmentOptions.Center;

            GameObject textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(rootGo.transform, false);
            VerticalLayoutGroup column = textGo.AddComponent<VerticalLayoutGroup>();
            column.spacing = -2f;
            column.childAlignment = TextAnchor.MiddleLeft;
            column.childControlWidth = true;
            column.childControlHeight = true;
            column.childForceExpandWidth = false;
            column.childForceExpandHeight = false;
            LayoutElement columnLayout = textGo.AddComponent<LayoutElement>();
            columnLayout.minHeight = 28f;

            TMP_Text primary = MakeLabel("Primary", textGo.transform, "LABEL", 18f, new Color(0.97f, 0.98f, 0.96f, 1f), FontStyles.Bold | FontStyles.UpperCase);
            primary.characterSpacing = 6f;
            TMP_Text secondary = MakeLabel("Secondary", textGo.transform, "ACTION", 11f, new Color(0.62f, 0.78f, 0.74f, 1f), FontStyles.Bold | FontStyles.UpperCase);
            secondary.characterSpacing = 4f;

            rootGo.SetActive(false);
            return new InteractionPromptUI.Slot
            {
                root = rootGo,
                divider = divider.gameObject,
                keyTile = tile,
                keyEdge = edge,
                keyText = keyText,
                primaryText = primary,
                secondaryText = secondary
            };
        }

        private static Image MakeImage(string name, Transform parent, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = GarageUiKit.RoundedSprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static TMP_Text MakeLabel(string name, Transform parent, string text, float size, Color color, FontStyles style)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.fontStyle = style;
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            label.enableAutoSizing = false;
            if (TMP_Settings.defaultFontAsset != null)
            {
                label.font = TMP_Settings.defaultFontAsset;
            }

            return label;
        }

        private static void PositionCard(RectTransform card)
        {
            if (card == null)
            {
                return;
            }

            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = Anchor;
            if (card.sizeDelta.x < 40f || card.sizeDelta.y < 20f)
            {
                card.sizeDelta = new Vector2(220f, 40f);
            }
        }

        private static void HideLegacyTexts(GameObject legacy, GameObject kept)
        {
            if (legacy == null || legacy == kept)
            {
                return;
            }

            // Separate legacy shell (should be rare after RebuildInto).
            TMP_Text[] labels = legacy.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i].gameObject.SetActive(false);
            }

            Image img = legacy.GetComponent<Image>();
            if (img != null)
            {
                img.enabled = false;
            }
        }
    }
}
