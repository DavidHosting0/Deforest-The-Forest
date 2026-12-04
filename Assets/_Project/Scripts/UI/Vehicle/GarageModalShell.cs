using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>Number formatting shared by the garage terminals (exact values, game culture is invariant).</summary>
    public static class GarageFormat
    {
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        public static string Liters(float liters)
        {
            return Mathf.Round(liters).ToString("N0", Culture) + " L";
        }

        public static string Price(float pricePerLiter)
        {
            return "$" + pricePerLiter.ToString("0.00", Culture);
        }

        public static string Money(double amount)
        {
            string sign = amount < 0d ? "-" : string.Empty;
            return sign + "$" + Math.Abs(amount).ToString("N2", Culture);
        }

        public static string Percent(float fill01)
        {
            return Mathf.RoundToInt(Mathf.Clamp01(fill01) * 100f) + " %";
        }
    }

    /// <summary>
    /// Reusable full-screen modal in the Garage UI kit style: dark backdrop, window with header (emblem, title,
    /// subtitle, money badge, close button) and an empty body for the caller. Tracks whether any garage modal is open
    /// so world interactions and the "place pending garage" hotkey can stay out of the way.
    /// </summary>
    public sealed class GarageModalShell
    {
        private static int _openCount;
        private static Canvas _sharedCanvas;

        private GameObject _root;
        private TMP_Text _title;
        private TMP_Text _subtitle;
        private TMP_Text _balance;
        private FirstPersonController _player;
        private bool _isOpen;

        public static bool AnyOpen => _openCount > 0;

        public RectTransform Body { get; private set; }
        public Button CloseButton { get; private set; }
        public bool IsOpen => _isOpen;

        internal static void Track(bool open)
        {
            _openCount = Mathf.Max(0, _openCount + (open ? 1 : -1));
        }

        public static GarageModalShell Build(Transform owner, string name, string title, string subtitle, GarageIcon icon, float marginX = 90f, float marginY = 50f)
        {
            GarageModalShell shell = new GarageModalShell();
            Canvas canvas = ResolveCanvas(owner);

            Image backdrop = GarageUiKit.NewImage(name, canvas.transform, null, GarageUiKit.Backdrop, true);
            GarageUiKit.Stretch(backdrop.rectTransform);
            shell._root = backdrop.gameObject;

            RectTransform window = GarageUiKit.NewRect("Window", backdrop.transform);
            GarageUiKit.Stretch(window, marginX, marginX, marginY, marginY);
            GarageUiKit.AddVertical(window.gameObject, 18f, 0, 0, 0, 0, TextAnchor.UpperCenter, true, false);

            shell.BuildHeader(window, title, subtitle, icon);

            RectTransform body = GarageUiKit.NewRect("Body", window);
            GarageUiKit.SetLayout(body.gameObject, -1f, -1f, 300f, -1f, 1f, 1f);
            shell.Body = body;

            shell._root.SetActive(false);
            return shell;
        }

        private static Canvas ResolveCanvas(Transform owner)
        {
            if (_sharedCanvas != null)
            {
                return _sharedCanvas;
            }

            GameObject canvasGo = new GameObject("GarageTerminalCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (owner != null)
            {
                canvasGo.transform.SetParent(owner, false);
            }

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 42;
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            _sharedCanvas = canvas;
            return canvas;
        }

        private void BuildHeader(Transform window, string title, string subtitle, GarageIcon icon)
        {
            RectTransform header = GarageUiKit.Panel(window, "Header", GarageUiKit.PanelFill, 24f, false, true);
            GarageUiKit.AddHorizontal(header.gameObject, 20f, 30, 26, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(header.gameObject, -1f, -1f, 104f, 104f, 1f);

            Image emblem = GarageUiKit.NewRounded("Emblem", header, GarageUiKit.WoodDark, 18f);
            GarageUiKit.SetLayout(emblem.gameObject, 68f, 68f, 68f, 68f);
            GarageUiKit.AddRim(emblem.transform, GarageUiKit.Wood, 18f);
            Image emblemIcon = GarageUiKit.NewIcon(emblem.transform, "Icon", icon, GarageUiKit.Gold, 40f);
            GarageUiKit.SetLayout(emblemIcon.gameObject).ignoreLayout = true;
            RectTransform eirt = emblemIcon.rectTransform;
            eirt.anchorMin = eirt.anchorMax = new Vector2(0.5f, 0.5f);
            eirt.sizeDelta = new Vector2(42f, 42f);
            eirt.anchoredPosition = Vector2.zero;

            RectTransform titleCol = GarageUiKit.NewRect("TitleCol", header);
            GarageUiKit.AddVertical(titleCol.gameObject, 0f, 0, 0, 0, 0, TextAnchor.MiddleLeft);
            GarageUiKit.SetLayout(titleCol.gameObject, 300f, -1f, -1f, -1f, 1f);
            _title = GarageUiKit.NewText(titleCol, "Title", title, 44f, FontStyles.Bold, GarageUiKit.TextPrimary);
            GarageUiKit.SetLayout(_title.gameObject, -1f, -1f, 54f, 54f, 1f);
            _subtitle = GarageUiKit.NewText(titleCol, "Subtitle", subtitle, 21f, FontStyles.Normal, GarageUiKit.TextSecondary);
            GarageUiKit.SetLayout(_subtitle.gameObject, -1f, -1f, 26f, 26f, 1f);

            Image badge = GarageUiKit.NewRounded("MoneyBadge", header, GarageUiKit.WellFill, 22f);
            GarageUiKit.AddRim(badge.transform, new Color(0.98f, 0.79f, 0.32f, 0.45f), 22f);
            GarageUiKit.AddHorizontal(badge.gameObject, 16f, 18, 30, 0, 0, TextAnchor.MiddleCenter);
            GarageUiKit.SetLayout(badge.gameObject, 300f, -1f, 68f, 68f);
            GarageUiKit.NewCoin(badge.transform, 44f);
            _balance = GarageUiKit.NewText(badge.transform, "Balance", "0", 38f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.MidlineRight);
            GarageUiKit.SetLayout(_balance.gameObject, 150f, -1f, 68f, 68f, 1f);

            Image close = GarageUiKit.NewRounded("CloseBtn", header, Color.white, 18f, true);
            CloseButton = GarageUiKit.NewButton(header, "CloseBtn", close);
            GarageUiKit.StyleButton(CloseButton, new Color(0.075f, 0.118f, 0.096f, 1f), new Color(0.34f, 0.16f, 0.14f, 1f), GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            GarageUiKit.SetLayout(close.gameObject, 68f, 68f, 68f, 68f);
            Image closeIcon = GarageUiKit.NewIcon(close.transform, "Icon", GarageIcon.Cross, GarageUiKit.TextPrimary, 28f);
            GarageUiKit.SetLayout(closeIcon.gameObject).ignoreLayout = true;
            RectTransform cirt = closeIcon.rectTransform;
            cirt.anchorMin = cirt.anchorMax = new Vector2(0.5f, 0.5f);
            cirt.sizeDelta = new Vector2(28f, 28f);
            cirt.anchoredPosition = Vector2.zero;
        }

        public void SetTitle(string title, string subtitle)
        {
            if (_title != null) _title.text = title;
            if (_subtitle != null) _subtitle.text = subtitle;
        }

        public void SetBalance(double money)
        {
            if (_balance != null)
            {
                _balance.text = NumberFormatter.FormatCurrency(money);
            }
        }

        public void SetOpen(bool open)
        {
            if (_isOpen == open)
            {
                return;
            }

            _isOpen = open;
            Track(open);
            if (_root != null)
            {
                _root.SetActive(open);
                if (open)
                {
                    _root.transform.SetAsLastSibling();
                }
            }

            if (_player == null)
            {
                _player = UnityEngine.Object.FindFirstObjectByType<FirstPersonController>();
            }

            if (_player != null)
            {
                _player.SetInputLocked(open);
            }
        }
    }
}
