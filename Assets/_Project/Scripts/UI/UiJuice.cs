using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DeforestTheForest.Core;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Lightweight Madajo dark-gold HUD juice: scale punches, flashes, and floating currency/XP pops.
    /// No particle assets required — uses TMP + Image under the given canvas parent.
    /// </summary>
    public static class UiJuice
    {
        public static readonly Color Gold = new Color(0.95f, 0.82f, 0.46f, 1f);
        public static readonly Color Cream = new Color(0.93f, 0.95f, 0.90f, 1f);
        public static readonly Color GainGreen = new Color(0.55f, 0.95f, 0.55f, 1f);
        public static readonly Color SpendAmber = new Color(1f, 0.72f, 0.35f, 1f);

        public static void PunchScale(Transform target, ref float punchEnergy, float amount = 1f)
        {
            if (target == null)
            {
                return;
            }

            punchEnergy = Mathf.Max(punchEnergy, Mathf.Clamp01(amount));
        }

        public static void TickPunch(Transform target, ref float punchEnergy, float decayPerSecond, float peakScale)
        {
            if (target == null || punchEnergy <= 0f)
            {
                return;
            }

            punchEnergy = Mathf.MoveTowards(punchEnergy, 0f, Time.deltaTime * decayPerSecond);
            float wave = Mathf.Sin(punchEnergy * Mathf.PI);
            float scale = 1f + wave * peakScale;
            target.localScale = new Vector3(scale, scale, 1f);
        }

        public static void TickColorFlash(Graphic graphic, Color baseColor, ref float flashEnergy, float decayPerSecond, Color flashColor)
        {
            if (graphic == null)
            {
                return;
            }

            if (flashEnergy > 0f)
            {
                flashEnergy = Mathf.MoveTowards(flashEnergy, 0f, Time.deltaTime * decayPerSecond);
                graphic.color = Color.Lerp(baseColor, flashColor, flashEnergy);
            }
            else
            {
                graphic.color = baseColor;
            }
        }

        public static void SpawnFloatingLabel(Transform parent, Vector2 anchoredPos, string text, Color color, float fontSize = 28f)
        {
            if (parent == null || string.IsNullOrEmpty(text))
            {
                return;
            }

            GameObject go = new GameObject("JuicePop", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = new Vector2(420f, 48f);

            TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.fontStyle = FontStyles.Bold;
            label.color = color;
            label.raycastTarget = false;

            JuicePopAnim anim = go.AddComponent<JuicePopAnim>();
            anim.lifetime = 0.85f;
            anim.floatSpeed = 70f;
        }

        public static void SpawnSparkBurst(Transform parent, Vector2 anchoredPos, Color color, int count = 8)
        {
            if (parent == null)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                GameObject go = new GameObject("JuiceSpark", typeof(RectTransform));
                go.transform.SetParent(parent, false);
                RectTransform rect = (RectTransform)go.transform;
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = anchoredPos;
                rect.sizeDelta = new Vector2(8f, 8f);

                Image image = go.AddComponent<Image>();
                image.color = color;
                image.raycastTarget = false;

                float angle = (Mathf.PI * 2f * i) / count + Random.Range(-0.2f, 0.2f);
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                JuiceSparkAnim spark = go.AddComponent<JuiceSparkAnim>();
                spark.velocity = dir * Random.Range(120f, 220f);
                spark.lifetime = Random.Range(0.35f, 0.55f);
            }
        }

        public static string FormatDeltaCurrency(double delta)
        {
            string formatted = NumberFormatter.FormatCurrency(System.Math.Abs(delta));
            return delta >= 0d ? $"+{formatted}" : $"-{formatted}";
        }
    }

    internal sealed class JuicePopAnim : MonoBehaviour
    {
        public float lifetime = 0.85f;
        public float floatSpeed = 70f;
        private float _elapsed;
        private TextMeshProUGUI _label;
        private Color _base;

        private void Awake()
        {
            _label = GetComponent<TextMeshProUGUI>();
            if (_label != null)
            {
                _base = _label.color;
            }
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            RectTransform rect = (RectTransform)transform;
            rect.anchoredPosition += Vector2.up * (floatSpeed * Time.deltaTime);
            float t = Mathf.Clamp01(_elapsed / lifetime);
            float scale = 1f + (1f - t) * 0.25f;
            rect.localScale = new Vector3(scale, scale, 1f);
            if (_label != null)
            {
                Color c = _base;
                c.a = 1f - t;
                _label.color = c;
            }

            if (_elapsed >= lifetime)
            {
                Destroy(gameObject);
            }
        }
    }

    internal sealed class JuiceSparkAnim : MonoBehaviour
    {
        public Vector2 velocity;
        public float lifetime = 0.45f;
        private float _elapsed;
        private Image _image;
        private Color _base;

        private void Awake()
        {
            _image = GetComponent<Image>();
            if (_image != null)
            {
                _base = _image.color;
            }
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            RectTransform rect = (RectTransform)transform;
            velocity = Vector2.Lerp(velocity, Vector2.zero, Time.deltaTime * 3.5f);
            rect.anchoredPosition += velocity * Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / lifetime);
            float size = Mathf.Lerp(8f, 2f, t);
            rect.sizeDelta = new Vector2(size, size);
            if (_image != null)
            {
                Color c = _base;
                c.a = 1f - t;
                _image.color = c;
            }

            if (_elapsed >= lifetime)
            {
                Destroy(gameObject);
            }
        }
    }
}
