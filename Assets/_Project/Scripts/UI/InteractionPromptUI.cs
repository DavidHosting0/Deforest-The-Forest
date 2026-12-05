using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Compact crosshair interaction badge: dark beveled panel, cyan keychip + short uppercase label
    /// per action, optional hold-progress bar. Built by <c>VerticalSliceBuilder</c> / runtime bootstrap;
    /// driven by <see cref="GameplayHudController"/> via <see cref="Present"/> and extended via
    /// <see cref="SetSupplement"/>.
    /// </summary>
    public class InteractionPromptUI : MonoBehaviour
    {
        [Serializable]
        public class Slot
        {
            public GameObject root;
            public GameObject divider;
            public Image keyTile;
            public Image keyEdge;
            public TMP_Text keyText;
            public TMP_Text primaryText;
            public TMP_Text secondaryText;
        }

        [SerializeField] private CanvasGroup group;
        [SerializeField] private RectTransform card;
        [SerializeField] private Slot[] slots;
        [SerializeField] private GameObject progressRoot;
        [SerializeField] private Image progressFill;

        [Header("Motion")]
        [SerializeField] private float fadeInSeconds = 0.12f;
        [SerializeField] private float fadeOutSeconds = 0.08f;
        [SerializeField] private float hiddenScale = 0.92f;

        [Header("Palette — cyan keychip (KAUFBAR / Handelsterminal language)")]
        [SerializeField] private Color keyTileColor = new Color(0.22f, 0.86f, 0.92f, 1f);
        [SerializeField] private Color keyEdgeColor = new Color(0.55f, 0.95f, 1f, 0.85f);
        [SerializeField] private Color keyTextColor = new Color(0.06f, 0.10f, 0.12f, 1f);
        [SerializeField] private Color blockedTileColor = new Color(0.20f, 0.24f, 0.22f, 1f);
        [SerializeField] private Color blockedEdgeColor = new Color(0.78f, 0.62f, 0.30f, 0.85f);
        [SerializeField] private Color blockedTextColor = new Color(0.98f, 0.79f, 0.32f, 1f);
        [SerializeField] private Color primaryColor = new Color(0.97f, 0.98f, 0.96f, 1f);
        [SerializeField] private Color infoPrimaryColor = new Color(0.78f, 0.86f, 0.80f, 1f);
        [SerializeField] private Color secondaryColor = new Color(0.62f, 0.78f, 0.74f, 1f);

        private readonly InteractionPromptModel _presented = new InteractionPromptModel();
        private readonly InteractionPromptModel _supplement = new InteractionPromptModel();
        private readonly InteractionPromptModel _composed = new InteractionPromptModel();
        private readonly InteractionPromptModel _applied = new InteractionPromptModel();
        private bool _hasPresented;
        private bool _hasSupplement;
        private bool _wantVisible;
        private bool _hasAppliedContent;
        private float _shown;

        public bool IsVisible => _shown > 0.001f;
        public float VisibleFraction => _shown;
        public InteractionPromptModel Applied => _applied;

        private void Awake()
        {
            ApplyVisual(0f);
        }

        /// <summary>Set this frame's main prompt; pass null or an empty model to request hiding.</summary>
        public void Present(InteractionPromptModel model)
        {
            _presented.Clear();
            _hasPresented = model != null && !model.IsEmpty;
            if (_hasPresented)
            {
                _presented.CopyFrom(model);
            }
        }

        /// <summary>Extra actions appended after the main prompt (Del/X pick-up). Pass null to clear.</summary>
        public void SetSupplement(InteractionPromptModel model)
        {
            _supplement.Clear();
            _hasSupplement = model != null && !model.IsEmpty;
            if (_hasSupplement)
            {
                _supplement.CopyFrom(model);
            }
        }

        /// <summary>Jump straight to the fully shown state (used by capture tooling).</summary>
        public void SnapVisible()
        {
            Compose();
            if (_wantVisible)
            {
                ApplyContent(_composed);
                _shown = 1f;
                ApplyVisual(1f);
            }
        }

        private void LateUpdate()
        {
            Compose();

            if (_wantVisible && (!_hasAppliedContent || !_applied.SameContentAs(_composed)))
            {
                ApplyContent(_composed);
            }

            float dt = Time.unscaledDeltaTime;
            float step = _wantVisible
                ? dt / Mathf.Max(0.01f, fadeInSeconds)
                : -dt / Mathf.Max(0.01f, fadeOutSeconds);
            float next = Mathf.Clamp01(_shown + step);
            if (!Mathf.Approximately(next, _shown) || next <= 0f)
            {
                _shown = next;
                ApplyVisual(_shown);
            }

            if (_wantVisible && progressRoot != null)
            {
                bool showBar = _composed.Progress >= 0f;
                if (progressRoot.activeSelf != showBar)
                {
                    progressRoot.SetActive(showBar);
                }

                if (showBar && progressFill != null)
                {
                    progressFill.fillAmount = Mathf.Clamp01(_composed.Progress);
                }
            }
        }

        private void Compose()
        {
            _composed.Clear();
            if (_hasPresented)
            {
                _composed.AddRange(_presented);
            }

            if (_hasSupplement)
            {
                _composed.AddRange(_supplement);
            }

            _wantVisible = !_composed.IsEmpty;
        }

        private void ApplyVisual(float t)
        {
            if (group != null)
            {
                float eased = 1f - (1f - t) * (1f - t);
                group.alpha = eased;
            }

            if (card != null)
            {
                float overshoot = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) * 0.018f;
                float scale = Mathf.Lerp(hiddenScale, 1f, 1f - (1f - t) * (1f - t)) + overshoot;
                card.localScale = new Vector3(scale, scale, 1f);
            }
        }

        private void ApplyContent(InteractionPromptModel model)
        {
            _applied.CopyFrom(model);
            _hasAppliedContent = true;

            int count = model.Actions.Count;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot slot = slots[i];
                bool active = i < count;
                slot.root.SetActive(active);
                if (!active)
                {
                    continue;
                }

                PromptAction action = model.Actions[i];
                slot.divider.SetActive(i > 0);

                bool hasKey = !string.IsNullOrEmpty(action.Key);
                slot.keyTile.gameObject.SetActive(hasKey);
                if (hasKey)
                {
                    bool blocked = action.Kind == PromptActionKind.Blocked;
                    slot.keyTile.color = blocked ? blockedTileColor : keyTileColor;
                    slot.keyEdge.color = blocked ? blockedEdgeColor : keyEdgeColor;
                    slot.keyText.color = blocked ? blockedTextColor : keyTextColor;
                    slot.keyText.text = action.Key;
                }

                slot.primaryText.text = action.Primary;
                slot.primaryText.color = action.Kind == PromptActionKind.Normal ? primaryColor : infoPrimaryColor;
                bool hasSecondary = !string.IsNullOrEmpty(action.Secondary);
                slot.secondaryText.gameObject.SetActive(hasSecondary);
                if (hasSecondary)
                {
                    slot.secondaryText.text = action.Secondary;
                    slot.secondaryText.color = secondaryColor;
                }
            }

            if (progressRoot != null)
            {
                progressRoot.SetActive(model.Progress >= 0f);
                if (progressFill != null)
                {
                    progressFill.fillAmount = Mathf.Clamp01(model.Progress);
                }
            }

            if (card != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(card);
            }
        }
    }
}
