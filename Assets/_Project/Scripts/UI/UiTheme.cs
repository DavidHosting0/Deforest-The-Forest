using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Shared visual theme for all UI screens (Start Menu, HUD, Camp Upgrades, Save Slots,
    /// and future Camp Shop / Vehicle menus). Centralizes palette, button states, card chrome,
    /// and animated hover feedback.
    /// </summary>
    public static class UiTheme
    {
        // Deep forest glass surfaces
        public static readonly Color PanelGlass = new Color(0.047f, 0.078f, 0.065f, 0.88f);
        public static readonly Color PanelElevated = new Color(0.082f, 0.128f, 0.106f, 0.94f);
        public static readonly Color PanelModal = new Color(0.038f, 0.064f, 0.054f, 0.96f);
        public static readonly Color PanelOverlay = new Color(0.012f, 0.024f, 0.018f, 0.62f);
        public static readonly Color TrackDark = new Color(0.016f, 0.030f, 0.024f, 0.76f);

        // Luminous rim borders
        public static readonly Color BorderSubtle = new Color(0.62f, 0.88f, 0.72f, 0.18f);
        public static readonly Color BorderStrong = new Color(0.72f, 0.92f, 0.78f, 0.32f);
        public static readonly Color BorderGold = new Color(0.98f, 0.80f, 0.34f, 0.52f);

        // Typography hierarchy
        public static readonly Color TextPrimary = new Color(0.96f, 0.97f, 0.94f, 1f);
        public static readonly Color TextSecondary = new Color(0.70f, 0.80f, 0.74f, 1f);
        public static readonly Color TextMuted = new Color(0.52f, 0.62f, 0.56f, 0.88f);
        public static readonly Color TextOnAccent = new Color(0.11f, 0.09f, 0.04f, 1f);

        // Accent palette
        public static readonly Color AccentGold = new Color(0.98f, 0.79f, 0.32f, 1f);
        public static readonly Color AccentGoldSoft = new Color(0.98f, 0.79f, 0.32f, 0.18f);
        public static readonly Color AccentEmerald = new Color(0.32f, 0.87f, 0.54f, 1f);
        public static readonly Color AccentEmeraldDeep = new Color(0.14f, 0.44f, 0.28f, 1f);
        public static readonly Color AccentTeal = new Color(0.24f, 0.78f, 0.80f, 1f);
        public static readonly Color AccentAmber = new Color(0.96f, 0.60f, 0.24f, 1f);
        public static readonly Color AccentDanger = new Color(0.90f, 0.34f, 0.32f, 1f);
        public static readonly Color ButtonSecondary = new Color(0.11f, 0.16f, 0.135f, 0.94f);
        public static readonly Color ButtonDisabled = new Color(0.13f, 0.17f, 0.15f, 0.65f);

        public static ColorBlock PrimaryButtonColors()
        {
            return new ColorBlock
            {
                normalColor = AccentGold,
                highlightedColor = new Color(1f, 0.86f, 0.46f, 1f),
                pressedColor = new Color(0.84f, 0.64f, 0.22f, 1f),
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
                highlightedColor = new Color(0.16f, 0.23f, 0.19f, 0.98f),
                pressedColor = new Color(0.08f, 0.12f, 0.10f, 0.98f),
                selectedColor = ButtonSecondary,
                disabledColor = ButtonDisabled,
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
            if (parent == null || borderSprite == null)
            {
                return null;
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
                if (roundedSprite != null)
                {
                    img.sprite = roundedSprite;
                    img.type = Image.Type.Sliced;
                }

                img.color = Color.white;
            }

            button.transition = Selectable.Transition.ColorTint;
            button.colors = primary ? PrimaryButtonColors() : SecondaryButtonColors();

            if (borderSprite != null)
            {
                AttachBorder(button.transform, borderSprite, primary ? new Color(1f, 0.94f, 0.72f, 0.55f) : BorderSubtle);
            }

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
            label.color = TextSecondary;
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
    }

    /// <summary>
    /// Subtle, tactile hover and press scale easing for themed UI buttons.
    /// </summary>
    public class UiButtonJuice : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] private float hoverScale = 1.035f;
        [SerializeField] private float pressScale = 0.97f;
        [SerializeField] private float lerpSpeed = 16f;

        private Button _button;
        private bool _hovered;
        private bool _pressed;
        private Vector3 _baseScale = Vector3.one;

        private void Awake()
        {
            _button = GetComponent<Button>();
            _baseScale = transform.localScale;
        }

        private void OnDisable()
        {
            _hovered = false;
            _pressed = false;
            transform.localScale = _baseScale;
        }

        private void Update()
        {
            bool active = _button == null || _button.interactable;
            float targetMult = !active ? 1f : (_pressed ? pressScale : (_hovered ? hoverScale : 1f));
            Vector3 target = _baseScale * targetMult;
            transform.localScale = Vector3.Lerp(transform.localScale, target, Time.unscaledDeltaTime * lerpSpeed);
        }

        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) { _hovered = false; _pressed = false; }
        public void OnPointerDown(PointerEventData eventData) => _pressed = true;
        public void OnPointerUp(PointerEventData eventData) => _pressed = false;
    }
}
