using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Subtle hover/press scale easing for themed UI buttons.
    /// Own file so scene/prefab MonoScript refs stay valid (was previously nested in UiTheme.cs).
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
