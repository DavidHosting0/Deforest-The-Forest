using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.UI
{
    public class GameplayHudController : MonoBehaviour
    {
        [Header("Gameplay References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private ToolController toolController;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private PlayerInteractionController interactionController;
        [SerializeField] private PlayerCarryController carryController;

        [Header("Money HUD")]
        [SerializeField] private TMP_Text moneyText;

        [Header("Active Tool HUD")]
        [SerializeField] private TMP_Text activeToolNameText;
        [SerializeField] private Image activeToolIcon;

        [Header("Crosshair & Prompts")]
        [SerializeField] private Image crosshairImage;
        [SerializeField] private Color defaultCrosshairColor = Color.white;
        [SerializeField] private Color targetCrosshairColor = new Color(1f, 0.85f, 0.25f, 1f);
        [SerializeField] private GameObject promptContainer;
        [SerializeField] private TMP_Text interactPromptText;
        [SerializeField] private TMP_Text toolActionPromptText;

        [Header("Debark Progress Bar")]
        [SerializeField] private GameObject debarkProgressContainer;
        [SerializeField] private Image debarkProgressFill;
        [SerializeField] private TMP_Text debarkProgressText;

        [Header("Stamina Bar")]
        [SerializeField] private Image staminaFillImage;

        [Header("Sale Toast")]
        [SerializeField] private TMP_Text saleToastText;
        [SerializeField] private CanvasGroup saleToastGroup;
        [SerializeField] private float saleToastDuration = 2.5f;

        [Header("Progress")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private ForestZoneStreamer forestZones;
        [SerializeField] private TMP_Text levelText;
        [SerializeField] private Image xpFillImage;
        [SerializeField] private TMP_Text felledText;
        [SerializeField] private TMP_Text logsText;
        [SerializeField] private TMP_Text holdingText;
        [SerializeField] private TMP_Text noticeText;
        [SerializeField] private CanvasGroup noticeGroup;
        [SerializeField] private Image forestProgressFill;
        [SerializeField] private TMP_Text forestProgressText;

        private float _saleToastTimer;
        private float _moneyPunch;
        private float _noticeTimer;
        private int _level = 1;
        private double _xp;
        private double _xpRequired = 1d;

        private void OnEnable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged += HandleMoneyChanged;
                economyManager.OnSaleFeedback += HandleSaleFeedback;
            }

            if (toolController != null)
            {
                toolController.OnToolEquipped += HandleToolEquipped;
            }

            if (playerController != null)
            {
                playerController.OnStaminaChanged += HandleStaminaChanged;
            }

            if (gameManager != null)
            {
                gameManager.OnXpChanged += HandleXpChanged;
                gameManager.OnLevelChanged += HandleLevelChanged;
            }

            if (forestZones != null)
            {
                forestZones.OnProgressChanged += HandleForestProgress;
            }
        }

        private void OnDisable()
        {
            if (economyManager != null)
            {
                economyManager.OnMoneyChanged -= HandleMoneyChanged;
                economyManager.OnSaleFeedback -= HandleSaleFeedback;
            }

            if (toolController != null)
            {
                toolController.OnToolEquipped -= HandleToolEquipped;
            }

            if (playerController != null)
            {
                playerController.OnStaminaChanged -= HandleStaminaChanged;
            }

            if (gameManager != null)
            {
                gameManager.OnXpChanged -= HandleXpChanged;
                gameManager.OnLevelChanged -= HandleLevelChanged;
            }

            if (forestZones != null)
            {
                forestZones.OnProgressChanged -= HandleForestProgress;
            }
        }

        private TMP_Text _staminaValueText;
        private bool _hudRestyled;

        private void Start()
        {
            RestyleHud();
            if (economyManager != null)
            {
                HandleMoneyChanged(economyManager.CurrentMoney, 0d);
            }

            if (toolController != null && toolController.ActiveTool != null)
            {
                HandleToolEquipped(toolController.ActiveTool, toolController.ActiveToolIndex);
            }

            if (playerController != null)
            {
                HandleStaminaChanged(playerController.StaminaNormalized);
            }

            if (saleToastText != null)
            {
                SetToastVisible(false);
            }

            if (noticeText != null)
            {
                SetNoticeVisible(false);
            }

            RefreshProgressLabels();
            RefreshHolding();
        }

        private void Update()
        {
            UpdatePromptsAndDebarkBar();
            UpdateSaleToast();
            UpdateNotice();
            UpdateMoneyPunch();
            RefreshHolding();
        }

        private void HandleMoneyChanged(double newBalance, double delta)
        {
            if (moneyText != null)
            {
                moneyText.text = CurrencyFormatter.Format(newBalance);
            }

            if (delta > 0d)
            {
                _moneyPunch = 1f;
            }
        }

        private void HandleXpChanged(double xp, double required)
        {
            _xp = xp;
            _xpRequired = required > 0d ? required : 1d;
            RefreshProgressLabels();
        }

        private void HandleLevelChanged(int level)
        {
            _level = level;
            RefreshProgressLabels();
        }

        private void HandleForestProgress(int felled, int logs, string notice)
        {
            if (felledText != null)
            {
                felledText.text = felled.ToString();
            }

            if (logsText != null)
            {
                logsText.text = logs.ToString();
            }

            if (!string.IsNullOrEmpty(notice))
            {
                ShowNotice(notice);
            }
        }

        private void HandleToolEquipped(ToolDefinition tool, int slotIndex)
        {
            if (activeToolNameText != null)
            {
                activeToolNameText.text = tool != null ? tool.DisplayName : string.Empty;
            }

            if (activeToolIcon != null)
            {
                bool hasIcon = tool != null && tool.Icon != null;
                activeToolIcon.enabled = hasIcon;
                if (hasIcon)
                {
                    activeToolIcon.sprite = tool.Icon;
                }
            }
        }

        private void HandleStaminaChanged(float normalizedStamina)
        {
            if (staminaFillImage != null)
            {
                staminaFillImage.fillAmount = Mathf.Clamp01(normalizedStamina);
                float amount = Mathf.Clamp01(normalizedStamina);
                staminaFillImage.color = Color.Lerp(new Color(0.95f, 0.45f, 0.32f, 1f), new Color(0.49f, 0.93f, 0.62f, 1f), amount);
                if (_staminaValueText != null)
                {
                    _staminaValueText.text = Mathf.RoundToInt(amount * 100f) + "%";
                }
            }
        }

        private void HandleSaleFeedback(string itemName, double amount, Vector3 worldPos)
        {
            if (saleToastText == null)
            {
                return;
            }

            saleToastText.text = $"+{CurrencyFormatter.Format(amount)}  {itemName}";
            SetToastVisible(true);
            _saleToastTimer = saleToastDuration;
            _moneyPunch = 1f;
        }

        private void UpdatePromptsAndDebarkBar()
        {
            if (interactionController == null)
            {
                return;
            }

            bool isInputLocked = playerController != null && playerController.IsInputLocked;
            if (isInputLocked)
            {
                SetPromptsVisible(false, string.Empty, string.Empty);
                SetDebarkBarVisible(false, 0f);
                return;
            }

            bool isCarrying = carryController != null && carryController.IsCarrying;

            if (crosshairImage != null)
            {
                crosshairImage.color = (!isCarrying && interactionController.HasAnyTarget)
                    ? targetCrosshairColor
                    : defaultCrosshairColor;
            }

            if (isCarrying)
            {
                SetPromptsVisible(true, "Click to drop", "Right click to throw");
                SetDebarkBarVisible(false, 0f);
                return;
            }

            string interactLine = interactionController.CurrentInteractable != null
                ? interactionController.CurrentInteractable.InteractionPrompt
                : string.Empty;

            string toolLine = BuildToolActionPrompt();
            bool hasAnyPrompt = !string.IsNullOrEmpty(interactLine) || !string.IsNullOrEmpty(toolLine);
            SetPromptsVisible(hasAnyPrompt, interactLine, toolLine);

            IDebarkable debarkable = interactionController.CurrentDebarkable;
            if (debarkable != null && debarkable.CanBeDebarked)
            {
                SetDebarkBarVisible(true, debarkable.DebarkProgress);
            }
            else
            {
                SetDebarkBarVisible(false, 0f);
            }
        }

        private string BuildToolActionPrompt()
        {
            ToolDefinition activeTool = toolController != null ? toolController.ActiveTool : null;
            IChoppable choppable = interactionController.CurrentChoppable;
            IDebarkable debarkable = interactionController.CurrentDebarkable;

            if (activeTool == null)
            {
                return string.Empty;
            }

            bool isChopTool = activeTool.Category == ToolCategory.Axe || activeTool.Category == ToolCategory.Saw;

            if (isChopTool && choppable != null && choppable.CanBeChopped)
            {
                return choppable.GetChopPrompt(activeTool.ToolTier);
            }

            if (activeTool.Category == ToolCategory.Debarker && debarkable != null && debarkable.CanBeDebarked)
            {
                return debarkable.DebarkPrompt;
            }

            if (debarkable != null && debarkable.CanBeDebarked)
            {
                return "Switch to the debarker";
            }

            if (choppable != null && choppable.CanBeChopped)
            {
                return "Switch to the axe";
            }

            return string.Empty;
        }

        private void SetPromptsVisible(bool visible, string interactLine, string toolLine)
        {
            if (string.IsNullOrEmpty(interactLine) && !string.IsNullOrEmpty(toolLine))
            {
                interactLine = toolLine;
                toolLine = string.Empty;
            }

            if (promptContainer != null)
            {
                promptContainer.SetActive(visible);
                RectTransform card = promptContainer.GetComponent<RectTransform>();
                bool twoLines = !string.IsNullOrEmpty(interactLine) && !string.IsNullOrEmpty(toolLine);
                if (card != null)
                {
                    card.sizeDelta = new Vector2(twoLines ? 520f : 480f, twoLines ? 76f : 48f);
                }
            }

            if (interactPromptText != null)
            {
                interactPromptText.text = interactLine;
                interactPromptText.gameObject.SetActive(!string.IsNullOrEmpty(interactLine));
            }

            if (toolActionPromptText != null)
            {
                toolActionPromptText.text = toolLine;
                toolActionPromptText.gameObject.SetActive(!string.IsNullOrEmpty(toolLine));
            }
        }

        private void SetDebarkBarVisible(bool visible, float progress)
        {
            if (debarkProgressContainer != null)
            {
                debarkProgressContainer.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            if (debarkProgressFill != null)
            {
                debarkProgressFill.fillAmount = Mathf.Clamp01(progress);
            }

            if (debarkProgressText != null)
            {
                debarkProgressText.text = $"Stripping bark  ·  {Mathf.FloorToInt(progress * 100f)}%";
            }
        }

        private void UpdateSaleToast()
        {
            if (_saleToastTimer <= 0f || saleToastText == null)
            {
                return;
            }

            _saleToastTimer -= Time.deltaTime;
            if (saleToastGroup != null)
            {
                saleToastGroup.alpha = Mathf.Clamp01(_saleToastTimer / 0.4f);
            }

            if (_saleToastTimer <= 0f)
            {
                SetToastVisible(false);
            }
        }

        private void SetToastVisible(bool visible)
        {
            GameObject root = saleToastGroup != null ? saleToastGroup.gameObject : saleToastText.gameObject;
            root.SetActive(true);
            if (saleToastGroup != null)
            {
                saleToastGroup.alpha = visible ? 1f : 0f;
            }
            else
            {
                saleToastText.gameObject.SetActive(visible);
            }
        }

        private void ShowNotice(string message)
        {
            if (noticeText == null)
            {
                return;
            }

            noticeText.text = message;
            SetNoticeVisible(true);
            _noticeTimer = 3.2f;
        }

        private void SetNoticeVisible(bool visible)
        {
            GameObject root = noticeGroup != null ? noticeGroup.gameObject : noticeText.gameObject;
            root.SetActive(true);
            if (noticeGroup != null)
            {
                noticeGroup.alpha = visible ? 1f : 0f;
            }
            else
            {
                noticeText.gameObject.SetActive(visible);
            }
        }

        private void UpdateNotice()
        {
            if (_noticeTimer <= 0f || noticeText == null)
            {
                return;
            }

            _noticeTimer -= Time.deltaTime;
            if (noticeGroup != null)
            {
                noticeGroup.alpha = Mathf.Clamp01(_noticeTimer / 0.45f);
            }

            if (_noticeTimer <= 0f)
            {
                SetNoticeVisible(false);
            }
        }

        private void UpdateMoneyPunch()
        {
            if (moneyText == null || _moneyPunch <= 0f)
            {
                return;
            }

            _moneyPunch = Mathf.MoveTowards(_moneyPunch, 0f, Time.deltaTime * 2.4f);
            float scale = 1f + Mathf.Sin(_moneyPunch * Mathf.PI) * 0.08f;
            moneyText.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        private void RefreshHolding()
        {
            if (holdingText == null)
            {
                return;
            }

            bool holding = carryController != null && carryController.IsCarrying;
            holdingText.gameObject.SetActive(holding);
            if (holding)
            {
                holdingText.text = "Log in hand";
            }
        }

        private void RefreshProgressLabels()
        {
            if (levelText != null)
            {
                levelText.text = $"Level {_level}";
            }

            if (xpFillImage != null)
            {
                xpFillImage.fillAmount = Mathf.Clamp01((float)(_xp / _xpRequired));
            }

            if (felledText != null && forestZones != null)
            {
                felledText.text = forestZones.TreesFelled.ToString();
            }

            if (logsText != null && forestZones != null)
            {
                logsText.text = forestZones.LogsBuckled.ToString();
            }

            if (forestZones != null)
            {
                float goal = Mathf.Max(1, ForestZoneStreamer.ClearGoal);
                float amount = Mathf.Clamp01(forestZones.TreesFelled / goal);
                if (forestProgressFill != null)
                {
                    forestProgressFill.fillAmount = amount;
                }

                if (forestProgressText != null)
                {
                    forestProgressText.text = $"{forestZones.TreesFelled:N0} / {ForestZoneStreamer.ClearGoal:N0}";
                }
            }
        }

        private void RestyleHud()
        {
            if (_hudRestyled)
            {
                return;
            }

            _hudRestyled = true;
            Color ink = new Color(0.07f, 0.09f, 0.08f, 0.78f);
            Color paper = new Color(0.96f, 0.95f, 0.91f, 1f);
            Color quiet = new Color(0.78f, 0.84f, 0.76f, 1f);

            if (crosshairImage != null)
            {
                crosshairImage.rectTransform.sizeDelta = new Vector2(6f, 6f);
                crosshairImage.color = new Color(1f, 1f, 1f, 0.9f);
                Transform vertical = crosshairImage.transform.parent.Find("CrosshairY");
                if (vertical != null)
                {
                    vertical.gameObject.SetActive(false);
                }
            }

            if (staminaFillImage != null)
            {
                RectTransform bar = staminaFillImage.rectTransform.parent as RectTransform;
                RectTransform card = bar != null ? bar.parent as RectTransform : null;
                if (card != null)
                {
                    Anchor(card, new Vector2(0.5f, 0f), new Vector2(0f, 32f), new Vector2(520f, 78f));
                    Image cardImage = card.GetComponent<Image>();
                    if (cardImage != null)
                    {
                        cardImage.color = ink;
                    }
                }

                if (bar != null)
                {
                    Anchor(bar, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(476f, 22f));
                    Image track = bar.GetComponent<Image>();
                    if (track != null)
                    {
                        track.color = new Color(1f, 1f, 1f, 0.14f);
                    }
                }

                TMP_Text staminaLabel = card != null ? card.Find("StaminaLabel")?.GetComponent<TMP_Text>() : null;
                if (staminaLabel != null)
                {
                    staminaLabel.text = "Stamina";
                    staminaLabel.fontSize = 16f;
                    staminaLabel.fontStyle = FontStyles.Normal;
                    staminaLabel.color = quiet;
                    staminaLabel.characterSpacing = 0.6f;
                }

                if (card != null && _staminaValueText == null)
                {
                    GameObject valueObject = new GameObject("StaminaValue", typeof(RectTransform));
                    valueObject.transform.SetParent(card, false);
                    _staminaValueText = valueObject.AddComponent<TextMeshProUGUI>();
                    _staminaValueText.alignment = TextAlignmentOptions.Right;
                    _staminaValueText.fontSize = 16f;
                    _staminaValueText.color = paper;
                    _staminaValueText.raycastTarget = false;
                    _staminaValueText.text = "100%";
                    Anchor(_staminaValueText.rectTransform, new Vector2(1f, 1f), new Vector2(-18f, -14f), new Vector2(80f, 22f));
                }
            }

            if (promptContainer != null)
            {
                RectTransform prompt = promptContainer.GetComponent<RectTransform>();
                Anchor(prompt, new Vector2(0.5f, 0.5f), new Vector2(0f, -62f), new Vector2(440f, 52f));
                Image promptImage = promptContainer.GetComponent<Image>();
                if (promptImage != null)
                {
                    promptImage.color = new Color(0.06f, 0.08f, 0.07f, 0.62f);
                }
            }

            StylePrompt(interactPromptText, 22f, paper, FontStyles.Bold, new Vector2(0f, -8f));
            StylePrompt(toolActionPromptText, 16f, quiet, FontStyles.Normal, new Vector2(0f, -36f));

            TMP_Text hint = transform.Find("GameplayRoot/ControlsHint")?.GetComponent<TMP_Text>();
            if (hint != null)
            {
                hint.text = "WASD to walk    ·    Shift to sprint    ·    Click uses the tool";
                hint.fontSize = 15f;
                hint.color = new Color(0.96f, 0.95f, 0.91f, 0.42f);
                hint.characterSpacing = 0.4f;
            }

            Rename("GameplayRoot/ForestProgress/ProgressCaption", "Rainforest");
            Rename("GameplayRoot/CashCard/CashLabel", "Cash");
            Rename("GameplayRoot/CashCard/FelledLabel", "Felled");
            Rename("GameplayRoot/CashCard/LogsLabel", "Logs");

            if (forestProgressFill != null)
            {
                RectTransform progressBar = forestProgressFill.rectTransform.parent as RectTransform;
                if (progressBar != null)
                {
                    progressBar.sizeDelta = new Vector2(progressBar.sizeDelta.x, 16f);
                }
            }

            if (activeToolNameText != null)
            {
                activeToolNameText.fontSize = 22f;
                activeToolNameText.characterSpacing = 0.4f;
            }
        }

        private void StylePrompt(TMP_Text label, float size, Color color, FontStyles style, Vector2 anchored)
        {
            if (label == null)
            {
                return;
            }

            label.fontSize = size;
            label.color = color;
            label.fontStyle = style;
            label.characterSpacing = 0.3f;
            RectTransform rect = label.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = anchored;
            rect.sizeDelta = new Vector2(480f, 28f);
        }

        private void Rename(string path, string text)
        {
            TMP_Text label = transform.Find(path)?.GetComponent<TMP_Text>();
            if (label != null)
            {
                label.text = text;
                label.characterSpacing = 0.8f;
            }
        }

        private static void Anchor(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}
