using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.UI.Vehicle;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Shared visual theme for every in-game GUI. The vehicle / Garage UI
    /// (<see cref="GarageUiKit"/>) is the design source of truth — palette, rounded
    /// panels, gold primary actions, wood accents, teal captions.
    /// Prefer <see cref="GarageUiKit"/> builders for new runtime panels; use these
    /// helpers to restyle scene-built HUD / shop / title chrome.
    /// </summary>
    public static class UiTheme
    {
        // ------------------------------------------------------------------ surfaces (Garage kit)

        public static readonly Color Backdrop = new Color(0.008f, 0.022f, 0.016f, 0.80f);
        public static readonly Color PanelFill = new Color(0.050f, 0.086f, 0.070f, 0.985f);
        public static readonly Color PanelGlass = PanelFill;
        public static readonly Color PanelElevated = new Color(0.080f, 0.132f, 0.106f, 1f);
        public static readonly Color PanelModal = PanelFill;
        public static readonly Color PanelOverlay = Backdrop;
        public static readonly Color PanelRim = new Color(0.62f, 0.88f, 0.72f, 0.22f);
        public static readonly Color WellFill = new Color(0.024f, 0.046f, 0.037f, 0.96f);
        public static readonly Color TrackDark = new Color(0.10f, 0.15f, 0.125f, 1f);
        public static readonly Color RowFill = new Color(0.080f, 0.132f, 0.106f, 1f);
        public static readonly Color RowHover = new Color(0.112f, 0.184f, 0.148f, 1f);
        public static readonly Color RowPressed = new Color(0.064f, 0.108f, 0.086f, 1f);
        public static readonly Color RowSelected = new Color(0.150f, 0.268f, 0.190f, 1f);
        public static readonly Color RowDisabled = new Color(0.060f, 0.088f, 0.074f, 0.80f);

        // ------------------------------------------------------------------ borders / accents

        public static readonly Color BorderSubtle = PanelRim;
        public static readonly Color BorderStrong = new Color(0.72f, 0.92f, 0.78f, 0.32f);
        public static readonly Color BorderGold = new Color(0.98f, 0.80f, 0.34f, 0.52f);
        public static readonly Color DividerGold = new Color(0.86f, 0.64f, 0.24f, 0.95f);

        public static readonly Color TextPrimary = new Color(0.96f, 0.97f, 0.94f, 1f);
        public static readonly Color TextSecondary = new Color(0.70f, 0.80f, 0.74f, 1f);
        public static readonly Color TextMuted = new Color(0.52f, 0.62f, 0.56f, 0.88f);
        public static readonly Color TextOnAccent = new Color(0.11f, 0.09f, 0.04f, 1f);

        public static readonly Color AccentGold = new Color(0.98f, 0.79f, 0.32f, 1f);
        public static readonly Color AccentGoldSoft = new Color(0.98f, 0.79f, 0.32f, 0.18f);
        public static readonly Color AccentGoldHover = new Color(1f, 0.86f, 0.46f, 1f);
        public static readonly Color AccentGoldPressed = new Color(0.84f, 0.64f, 0.22f, 1f);
        public static readonly Color AccentEmerald = new Color(0.32f, 0.87f, 0.54f, 1f);
        public static readonly Color AccentEmeraldDeep = new Color(0.14f, 0.44f, 0.28f, 1f);
        /// <summary>Neon emerald rim for inventory grid / Schnellzugriff / hotbar live selection.</summary>
        public static readonly Color InventorySelectionRim = AccentEmerald;
        /// <summary>Soft emerald fill behind a selected inventory cell (not gold — gold stays garage buy CTAs).</summary>
        public static readonly Color InventorySelectionFill = new Color(0.12f, 0.32f, 0.22f, 1f);
        public static readonly Color InventorySelectionHover = new Color(0.16f, 0.40f, 0.28f, 1f);
        public static readonly Color AccentTeal = new Color(0.24f, 0.78f, 0.80f, 1f);
        public static readonly Color AccentAmber = new Color(0.96f, 0.60f, 0.24f, 1f);
        public static readonly Color AccentDanger = new Color(0.90f, 0.34f, 0.32f, 1f);
        public static readonly Color Wood = new Color(0.50f, 0.34f, 0.18f, 1f);
        public static readonly Color WoodDark = new Color(0.17f, 0.115f, 0.062f, 1f);
        public static readonly Color ButtonSecondary = new Color(0.075f, 0.118f, 0.096f, 1f);
        public static readonly Color ButtonDisabled = new Color(0.16f, 0.21f, 0.18f, 0.9f);

        public static ColorBlock PrimaryButtonColors()
        {
            return new ColorBlock
            {
                normalColor = AccentGold,
                highlightedColor = AccentGoldHover,
                pressedColor = AccentGoldPressed,
                selectedColor = AccentGold,
                disabledColor = ButtonDisabled,
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
        }

        public static ColorBlock SecondaryButtonColors()
        {
            return new ColorBlock
            {
                normalColor = ButtonSecondary,
                highlightedColor = RowHover,
                pressedColor = RowPressed,
                selectedColor = ButtonSecondary,
                disabledColor = RowDisabled,
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
        }

        public static ColorBlock EmeraldButtonColors()
        {
            return new ColorBlock
            {
                normalColor = AccentEmerald,
                highlightedColor = new Color(0.46f, 0.94f, 0.64f, 1f),
                pressedColor = new Color(0.22f, 0.68f, 0.40f, 1f),
                selectedColor = AccentEmerald,
                disabledColor = ButtonDisabled,
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
        }

        public static ColorBlock DangerButtonColors()
        {
            return new ColorBlock
            {
                normalColor = new Color(0.58f, 0.18f, 0.18f, 0.92f),
                highlightedColor = AccentDanger,
                pressedColor = new Color(0.42f, 0.12f, 0.12f, 0.96f),
                selectedColor = new Color(0.58f, 0.18f, 0.18f, 0.92f),
                disabledColor = ButtonDisabled,
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
        }

        public static Image AttachBorder(Transform parent, Sprite borderSprite, Color borderColor)
        {
            if (parent == null)
            {
                return null;
            }

            if (borderSprite == null)
            {
                borderSprite = GarageUiKit.BorderSprite;
            }

            Transform existing = parent.Find("RimBorder");
            Image img = existing != null ? existing.GetComponent<Image>() : null;
            if (img == null)
            {
                GameObject go = new GameObject("RimBorder", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                RectTransform rect = (RectTransform)go.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                img = go.GetComponent<Image>();
            }

            img.sprite = borderSprite;
            img.type = Image.Type.Sliced;
            img.color = borderColor;
            img.raycastTarget = false;
            return img;
        }

        public static Image AttachSoftShadow(Transform parent, Sprite shadowSprite, float spread = 14f, float yOffset = -4f)
        {
            if (parent == null || shadowSprite == null)
            {
                return null;
            }

            Transform existing = parent.Find("SoftShadow");
            Image img = existing != null ? existing.GetComponent<Image>() : null;
            if (img == null)
            {
                GameObject go = new GameObject("SoftShadow", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                go.transform.SetAsFirstSibling();
                img = go.GetComponent<Image>();
            }

            RectTransform rect = img.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-spread, -spread + yOffset);
            rect.offsetMax = new Vector2(spread, spread + yOffset);
            img.sprite = shadowSprite;
            img.type = Image.Type.Sliced;
            img.color = new Color(0f, 0f, 0f, 0.58f);
            img.raycastTarget = false;
            return img;
        }

        public static void StyleButton(Button button, bool primary, Sprite roundedSprite = null, Sprite borderSprite = null)
        {
            if (button == null)
            {
                return;
            }

            Image img = button.GetComponent<Image>();
            if (img != null)
            {
                Sprite sprite = roundedSprite != null ? roundedSprite : GarageUiKit.RoundedSprite;
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }

            button.transition = Selectable.Transition.ColorTint;
            button.colors = primary ? PrimaryButtonColors() : SecondaryButtonColors();

            AttachBorder(button.transform, borderSprite, primary ? new Color(1f, 0.94f, 0.72f, 0.55f) : PanelRim);

            TMP_Text label = button.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.color = primary ? TextOnAccent : TextPrimary;
                label.fontStyle = primary ? FontStyles.Bold : FontStyles.Normal;
            }

            if (button.GetComponent<UiButtonJuice>() == null)
            {
                button.gameObject.AddComponent<UiButtonJuice>();
            }
        }

        public static void StyleCaption(TMP_Text label, float fontSize = 13f)
        {
            if (label == null) return;
            label.fontSize = fontSize;
            label.color = AccentTeal;
            label.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
            label.characterSpacing = 1.6f;
        }

        public static void StyleNumber(TMP_Text label, float fontSize, Color color)
        {
            if (label == null) return;
            label.fontSize = fontSize;
            label.color = color;
            label.fontStyle = FontStyles.Bold;
            label.characterSpacing = 0.4f;
        }

        /// <summary>Applies Garage-style fill + rim to an existing Image panel (HUD cards, etc.).</summary>
        public static void DressHudCard(Image panel, bool stripe = false, bool bolts = false)
        {
            if (panel == null) return;
            panel.sprite = GarageUiKit.RoundedSprite;
            panel.type = Image.Type.Sliced;
            panel.color = PanelFill;
            panel.pixelsPerUnitMultiplier = 1.35f;
            EnsureRim(panel.transform, PanelRim, 16f);
            if (stripe) GarageUiKit.AddStripe(panel.transform, 18f, 8f, 7f);
            if (bolts) GarageUiKit.AddBolts(panel.transform, 12f, 4f);
        }

        /// <summary>Applies Garage modal chrome (stripe + bolts) to a large panel.</summary>
        public static void DressModalPanel(Image panel)
        {
            if (panel == null) return;
            panel.sprite = GarageUiKit.RoundedSprite;
            panel.type = Image.Type.Sliced;
            panel.color = PanelFill;
            panel.pixelsPerUnitMultiplier = 1.1f;
            EnsureRim(panel.transform, PanelRim, 24f);
            if (panel.transform.Find("Stripe") == null)
            {
                GarageUiKit.AddStripe(panel.transform, 22f, 9f, 8f);
            }

            if (panel.transform.Find("Bolt0") == null)
            {
                GarageUiKit.AddBolts(panel.transform, 14f, 5f);
            }
        }

        public static void DressOverlay(Image overlay)
        {
            if (overlay == null) return;
            overlay.sprite = null;
            overlay.color = Backdrop;
        }

        public static void DressRow(Image row, bool selected = false)
        {
            if (row == null) return;
            row.sprite = GarageUiKit.RoundedSprite;
            row.type = Image.Type.Sliced;
            row.color = selected ? RowSelected : RowFill;
            row.pixelsPerUnitMultiplier = 1.6f;
        }

        public static Image EnsureRim(Transform parent, Color color, float radius)
        {
            if (parent == null) return null;
            Transform existing = parent.Find("Rim");
            if (existing == null) existing = parent.Find("RimBorder");
            if (existing != null)
            {
                Image rim = existing.GetComponent<Image>();
                if (rim != null)
                {
                    rim.sprite = GarageUiKit.BorderSprite;
                    rim.type = Image.Type.Sliced;
                    rim.color = color;
                    rim.pixelsPerUnitMultiplier = 24f / Mathf.Max(2f, radius);
                    rim.raycastTarget = false;
                    return rim;
                }
            }

            return GarageUiKit.AddRim(parent, color, radius);
        }
    }
}
