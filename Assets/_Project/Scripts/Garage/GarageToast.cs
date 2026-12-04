using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>Tiny self-contained screen overlay: a short-lived toast (bottom centre) and a persistent hint line used by garage placement.</summary>
    public sealed class GarageToast : MonoBehaviour
    {
        private static GarageToast _instance;

        private TextMeshProUGUI _toastText;
        private TextMeshProUGUI _hintText;
        private CanvasGroup _toastGroup;
        private float _toastTimer;
        private bool _built;

        public static GarageToast Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<GarageToast>();
                }

                if (_instance == null)
                {
                    GameObject go = new GameObject("GarageToast");
                    _instance = go.AddComponent<GarageToast>();
                }

                _instance.EnsureBuilt();
                return _instance;
            }
        }

        public static string LastMessage { get; private set; } = string.Empty;

        public static void Show(string message, Color color, float seconds = 3.2f)
        {
            LastMessage = message ?? string.Empty;
            if (!Application.isPlaying)
            {
                return;
            }

            GarageToast toast = Instance;
            toast._toastText.text = message;
            toast._toastText.color = color;
            toast._toastGroup.alpha = 1f;
            toast._toastTimer = seconds;
        }

        public static void SetHint(string message, Color color)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            GarageToast toast = Instance;
            toast._hintText.text = message;
            toast._hintText.color = color;
            toast._hintText.gameObject.SetActive(true);
        }

        public static void ClearHint()
        {
            if (_instance != null && _instance._hintText != null)
            {
                _instance._hintText.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                _toastGroup.alpha = Mathf.Clamp01(_toastTimer / 0.6f);
            }
        }

        private void EnsureBuilt()
        {
            if (_built)
            {
                return;
            }

            _built = true;
            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            _hintText = CreateText("Hint", new Vector2(0.5f, 0.14f), 30f);
            _hintText.gameObject.SetActive(false);
            _toastText = CreateText("Toast", new Vector2(0.5f, 0.24f), 34f);
            _toastGroup = _toastText.gameObject.AddComponent<CanvasGroup>();
            _toastGroup.alpha = 0f;
            _toastGroup.blocksRaycasts = false;
            _toastGroup.interactable = false;
        }

        private TextMeshProUGUI CreateText(string objectName, Vector2 anchor, float size)
        {
            GameObject go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1500f, 80f);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            text.outlineWidth = 0.18f;
            text.outlineColor = new Color32(0, 0, 0, 220);
            return text;
        }
    }
}
