using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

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
        [SerializeField] private Color defaultCrosshairColor = new Color(1f, 1f, 1f, 0.88f);
        [SerializeField] private Color targetCrosshairColor = new Color(0.98f, 0.79f, 0.32f, 1f);
        [SerializeField] private GameObject promptContainer;
        [SerializeField] private TMP_Text interactPromptText;
        [SerializeField] private TMP_Text toolActionPromptText;

        [Header("Debark Progress Bar")]
        [SerializeField] private GameObject debarkProgressContainer;
        [SerializeField] private Image debarkProgressFill;
        [SerializeField] private TMP_Text debarkProgressText;

        [Header("Stamina Bar")]
        [SerializeField] private Image staminaFillImage;
        [SerializeField] private TMP_Text staminaValueText;

        [Header("Sale Toast")]
        [SerializeField] private TMP_Text saleToastText;
        [SerializeField] private CanvasGroup saleToastGroup;
        [SerializeField] private float saleToastDuration = 2.6f;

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

        [Header("Autosave Indicator")]
        [SerializeField] private CanvasGroup saveIndicatorGroup;
        [SerializeField] private TMP_Text saveIndicatorText;

        [Header("Juice")]
        [SerializeField] private RectTransform juiceParent;

        private float _saleToastTimer;
        private float _moneyPunch;
        private float _levelPunch;
        private float _noticeTimer;
        private float _saveIndicatorTimer;
        private bool _savingActive;
        private int _level = 1;
        private bool _initializedLevel;
        private double _xp;
        private double _xpRequired = 1d;
        private double _targetMoney;
        private double _displayedMoney;
        private float _displayedXpFill;
        private float _displayedForestFill;
        private float _displayedStamina = 1f;
        private float _targetStamina = 1f;
        private Vector2 _toastBasePos;
        private Vector2 _noticeBasePos;
        private bool _capturedPositions;

        private const int MapTexSize = 256;
        private GameObject _worldMapRoot;
        private RawImage _worldMapImage;
        private TMP_Text _worldMapStatsText;
        private Texture2D _worldMapTexture;
        private Color32[] _worldMapBasePixels;
        private Color32[] _worldMapCompositePixels;
        private float _worldMapRefreshTimer;
        private bool _worldMapOpen;

        public bool IsWorldMapOpen => _worldMapOpen;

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
                gameManager.OnXpGained += HandleXpGained;
                gameManager.OnLevelChanged += HandleLevelChanged;
                gameManager.OnLevelUp += HandleLevelUp;
            }

            if (forestZones != null)
            {
                forestZones.OnProgressChanged += HandleForestProgress;
            }

            WorldFogOfWarSystem.OnBiomeDiscovered += HandleBiomeDiscovered;
            WorldTerrainQuery.DeepWaterBlocked += ShowNotice;
            LogTrunk.HintRaised += HandleWoodHint;
            LogPiece.TooHeavyHintRaised += HandleWoodPieceTooHeavyHint;
        }

        private void OnDisable()
        {
            WorldFogOfWarSystem.OnBiomeDiscovered -= HandleBiomeDiscovered;
            WorldTerrainQuery.DeepWaterBlocked -= ShowNotice;
            LogTrunk.HintRaised -= HandleWoodHint;
            LogPiece.TooHeavyHintRaised -= HandleWoodPieceTooHeavyHint;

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
                gameManager.OnXpGained -= HandleXpGained;
                gameManager.OnLevelChanged -= HandleLevelChanged;
                gameManager.OnLevelUp -= HandleLevelUp;
            }

            if (forestZones != null)
            {
                forestZones.OnProgressChanged -= HandleForestProgress;
            }
        }

        private void Start()
        {
            CaptureBasePositions();

            if (economyManager != null)
            {
                _targetMoney = economyManager.CurrentMoney;
                _displayedMoney = _targetMoney;
                if (moneyText != null)
                {
                    moneyText.text = CurrencyFormatter.Format(_displayedMoney);
                }
            }

            if (toolController != null)
            {
                HandleToolEquipped(toolController.ActiveTool, toolController.ActiveToolIndex);
            }

            if (playerController != null)
            {
                _targetStamina = playerController.StaminaNormalized;
                _displayedStamina = _targetStamina;
                ApplyStaminaVisuals(_displayedStamina);
            }

            if (saleToastText != null)
            {
                SetToastVisible(false);
            }

            if (noticeText != null)
            {
                SetNoticeVisible(false);
            }

            if (saveIndicatorGroup != null)
            {
                saveIndicatorGroup.alpha = 0f;
            }

            RefreshProgressLabels();
            RefreshHolding();
        }

        private void Update()
        {
            if (GameInput.GetKeyDown(KeyCode.M) && (_worldMapOpen || playerController == null || !playerController.IsInputLocked))
            {
                SetWorldMapOpen(!_worldMapOpen);
            }

            if (_worldMapOpen)
            {
                _worldMapRefreshTimer -= Time.unscaledDeltaTime;
                if (_worldMapRefreshTimer <= 0f)
                {
                    _worldMapRefreshTimer = 0.25f;
                    RefreshWorldMapOverlay();
                }
            }

            UpdatePromptsAndDebarkBar();
            UpdateAnimatedCounters();
            UpdateSaleToast();
            UpdateNotice();
            UpdateSaveIndicator();
            RefreshHolding();
        }

        private void OnDestroy()
        {
            if (_worldMapTexture != null)
            {
                Destroy(_worldMapTexture);
                _worldMapTexture = null;
            }
        }

        public void SetWorldMapOpen(bool open)
        {
            _worldMapOpen = open;
            if (open)
            {
                EnsureWorldMapOverlay();
                if (_worldMapRoot != null)
                {
                    _worldMapRoot.SetActive(true);
                }

                _worldMapRefreshTimer = 0f;
                RefreshWorldMapOverlay();
            }
            else if (_worldMapRoot != null)
            {
                _worldMapRoot.SetActive(false);
            }
        }

        private void HandleBiomeDiscovered(BiomeType biome)
        {
            ShowNotice($"Discovered: {WorldBiomeMap.BiomeDisplayName(biome)}");
        }

        private void HandleWoodHint(LogTrunk _, string hint)
        {
            ShowNotice(hint);
        }

        private void HandleWoodPieceTooHeavyHint(LogPiece _, string hint)
        {
            ShowNotice(hint);
        }

        public void ShowSavingIndicator(bool saving)
        {
            if (saveIndicatorGroup == null || saveIndicatorText == null)
            {
                return;
            }

            _savingActive = saving;
            saveIndicatorGroup.gameObject.SetActive(true);
            saveIndicatorText.text = saving ? "Saving..." : "Saved";
            saveIndicatorText.color = saving ? UiTheme.AccentGold : UiTheme.AccentEmerald;
            _saveIndicatorTimer = saving ? 10f : 2.0f;
            saveIndicatorGroup.alpha = 1f;
        }

        public void ShowNotice(string message)
        {
            if (noticeText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            noticeText.text = message;
            SetNoticeVisible(true);
            _noticeTimer = 3.2f;
        }

        private void CaptureBasePositions()
        {
            if (_capturedPositions)
            {
                return;
            }

            _capturedPositions = true;
            if (saleToastGroup != null)
            {
                _toastBasePos = ((RectTransform)saleToastGroup.transform).anchoredPosition;
            }

            if (noticeGroup != null)
            {
                _noticeBasePos = ((RectTransform)noticeGroup.transform).anchoredPosition;
            }
        }

        private void HandleMoneyChanged(double newBalance, double delta)
        {
            _targetMoney = newBalance;
            if (Mathf.Approximately((float)delta, 0f))
            {
                _displayedMoney = newBalance;
                if (moneyText != null)
                {
                    moneyText.text = CurrencyFormatter.Format(_displayedMoney);
                }

                return;
            }

            _moneyPunch = Mathf.Max(_moneyPunch, delta > 0d ? 1f : 0.7f);

            RectTransform parent = ResolveJuiceParent();
            if (parent != null && moneyText != null)
            {
                Vector2 popPos = moneyText.rectTransform.anchoredPosition + new Vector2(120f, 18f);
                Color color = delta > 0d ? UiJuice.GainGreen : UiJuice.SpendAmber;
                UiJuice.SpawnFloatingLabel(parent, popPos, UiJuice.FormatDeltaCurrency(delta), color, 26f);
                if (delta > 0d)
                {
                    UiJuice.SpawnSparkBurst(parent, popPos, UiJuice.Gold, 6);
                }
            }
        }

        private void HandleXpChanged(double xp, double required)
        {
            _xp = xp;
            _xpRequired = required > 0d ? required : 1d;
            RefreshProgressLabels();
        }

        private void HandleXpGained(double xp, double required, double gained)
        {
            _xp = xp;
            _xpRequired = required > 0d ? required : 1d;
            RefreshProgressLabels();

            RectTransform parent = ResolveJuiceParent();
            if (parent != null && xpFillImage != null && gained > 0d)
            {
                Vector2 popPos = xpFillImage.rectTransform.anchoredPosition + new Vector2(40f, 22f);
                UiJuice.SpawnFloatingLabel(parent, popPos, $"+{NumberFormatter.Format(gained)} XP", UiJuice.GainGreen, 22f);
            }
        }

        private void HandleLevelChanged(int level)
        {
            _level = level;
            _initializedLevel = true;
            RefreshProgressLabels();
        }

        private void HandleLevelUp(int level)
        {
            _level = level;
            _levelPunch = 1f;
            RefreshProgressLabels();
            ShowNotice($"LEVEL UP — Lv {level}");

            RectTransform parent = ResolveJuiceParent();
            if (parent != null && levelText != null)
            {
                Vector2 popPos = levelText.rectTransform.anchoredPosition + new Vector2(80f, 36f);
                UiJuice.SpawnFloatingLabel(parent, popPos, $"LEVEL {level}!", UiJuice.Gold, 34f);
                UiJuice.SpawnSparkBurst(parent, popPos, UiJuice.Gold, 12);
            }
        }

        private void HandleForestProgress(int felled, int logs, string notice)
        {
            RefreshProgressLabels();

            if (!string.IsNullOrEmpty(notice))
            {
                ShowNotice(notice);
            }
        }

        private void HandleToolEquipped(ToolDefinition tool, int slotIndex)
        {
            if (activeToolNameText != null)
            {
                if (tool == null)
                {
                    activeToolNameText.text = "Bare Hands";
                }
                else if (slotIndex >= 0)
                {
                    activeToolNameText.text = $"[{slotIndex + 1}] {tool.DisplayName}";
                }
                else
                {
                    activeToolNameText.text = tool.DisplayName;
                }
            }

            if (activeToolIcon != null && tool != null && tool.Icon != null)
            {
                activeToolIcon.sprite = tool.Icon;
                activeToolIcon.enabled = true;
            }
        }

        private void HandleStaminaChanged(float normalizedStamina)
        {
            _targetStamina = Mathf.Clamp01(normalizedStamina);
        }

        private void HandleSaleFeedback(string itemName, double amount, Vector3 worldPos)
        {
            if (saleToastText == null)
            {
                return;
            }

            saleToastText.text = $"+{CurrencyFormatter.Format(amount)}   ·   {itemName}";
            SetToastVisible(true);
            _saleToastTimer = saleToastDuration;
            _moneyPunch = 1f;
        }

        private void UpdateAnimatedCounters()
        {
            float dt = Time.deltaTime;

            // Smooth rolling cash counter.
            if (moneyText != null)
            {
                double diff = _targetMoney - _displayedMoney;
                if (System.Math.Abs(diff) > 0.05d)
                {
                    double step = diff * System.Math.Min(1d, dt * 10d);
                    if (System.Math.Abs(step) < 0.25d)
                    {
                        _displayedMoney = _targetMoney;
                    }
                    else
                    {
                        _displayedMoney += step;
                    }

                    moneyText.text = CurrencyFormatter.Format(System.Math.Round(_displayedMoney));
                }
                else if (_displayedMoney != _targetMoney)
                {
                    _displayedMoney = _targetMoney;
                    moneyText.text = CurrencyFormatter.Format(_displayedMoney);
                }

                if (_moneyPunch > 0f)
                {
                    _moneyPunch = Mathf.MoveTowards(_moneyPunch, 0f, dt * 2.8f);
                    float scale = 1f + Mathf.Sin(_moneyPunch * Mathf.PI) * 0.11f;
                    moneyText.rectTransform.localScale = new Vector3(scale, scale, 1f);
                    moneyText.color = Color.Lerp(UiTheme.AccentGold, Color.white, Mathf.Sin(_moneyPunch * Mathf.PI) * 0.55f);
                }
                else
                {
                    moneyText.rectTransform.localScale = Vector3.one;
                    moneyText.color = UiTheme.AccentGold;
                }
            }

            // Smooth level badge punch on level up.
            if (levelText != null && _levelPunch > 0f)
            {
                _levelPunch = Mathf.MoveTowards(_levelPunch, 0f, dt * 2.0f);
                float s = 1f + Mathf.Sin(_levelPunch * Mathf.PI) * 0.16f;
                Transform badge = levelText.transform.parent != null ? levelText.transform.parent : levelText.transform;
                badge.localScale = new Vector3(s, s, 1f);
            }

            // Smooth XP bar fill.
            if (xpFillImage != null)
            {
                float targetXp = Mathf.Clamp01((float)(_xp / _xpRequired));
                _displayedXpFill = Mathf.Lerp(_displayedXpFill, targetXp, Mathf.Clamp01(dt * 8f));
                xpFillImage.fillAmount = _displayedXpFill;
            }

            // Smooth 100k forest progress fill.
            if (forestProgressFill != null && forestZones != null)
            {
                float goal = Mathf.Max(1, ForestZoneStreamer.ClearGoal);
                float target = Mathf.Clamp01(forestZones.TreesFelled / goal);
                _displayedForestFill = Mathf.Lerp(_displayedForestFill, target, Mathf.Clamp01(dt * 8f));
                forestProgressFill.fillAmount = _displayedForestFill;
            }

            // Smooth stamina bar & color gradient.
            if (staminaFillImage != null)
            {
                _displayedStamina = Mathf.Lerp(_displayedStamina, _targetStamina, Mathf.Clamp01(dt * 12f));
                ApplyStaminaVisuals(_displayedStamina);
            }
        }

        private void ApplyStaminaVisuals(float amount)
        {
            if (staminaFillImage == null)
            {
                return;
            }

            staminaFillImage.fillAmount = Mathf.Clamp01(amount);
            Color col = amount > 0.45f
                ? Color.Lerp(UiTheme.AccentAmber, UiTheme.AccentEmerald, Mathf.InverseLerp(0.45f, 0.9f, amount))
                : Color.Lerp(UiTheme.AccentDanger, UiTheme.AccentAmber, Mathf.InverseLerp(0.12f, 0.45f, amount));
            staminaFillImage.color = col;

            if (staminaValueText != null)
            {
                staminaValueText.text = $"{Mathf.RoundToInt(amount * 100f)}%";
            }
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
            VehicleAgent vehicle = interactionController.CurrentVehicle;
            bool hasTarget = (!isCarrying && interactionController.HasAnyTarget) ||
                             (isCarrying && vehicle != null && vehicle.CanAcceptLogFrom(carryController)) ||
                             (isCarrying && interactionController.CurrentInteractable is ICarryReceiver carryTarget && carryTarget.CanAcceptCarried(carryController)) ||
                             (vehicle != null && (vehicle.IsTowing || vehicle.IsBoarded));

            if (crosshairImage != null)
            {
                Color targetCol = hasTarget ? targetCrosshairColor : defaultCrosshairColor;
                crosshairImage.color = Color.Lerp(crosshairImage.color, targetCol, Time.deltaTime * 16f);
                float targetScale = hasTarget ? 1.38f : 1f;
                float currentScale = Mathf.Lerp(crosshairImage.rectTransform.localScale.x, targetScale, Time.deltaTime * 16f);
                crosshairImage.rectTransform.localScale = new Vector3(currentScale, currentScale, 1f);
            }

            if (isCarrying)
            {
                if (vehicle != null && vehicle.CanAcceptLogFrom(carryController))
                {
                    SetPromptsVisible(true, $"[E] Load onto cart ({vehicle.CargoCount}/{vehicle.CargoCapacity})", "[RMB] Toss instead");
                }
                else if (interactionController.CurrentInteractable is ICarryReceiver receiver && receiver.CanAcceptCarried(carryController))
                {
                    SetPromptsVisible(true, receiver.CarryPrompt, "[RMB] Toss instead");
                }
                else
                {
                    SetPromptsVisible(true, "E / Click to drop log", "Right Click to throw");
                }

                SetDebarkBarVisible(false, 0f);
                return;
            }

            ToolDefinition activeTool = toolController != null ? toolController.ActiveTool : null;
            WoodInspectContext inspectContext = activeTool != null
                ? new WoodInspectContext { Tool = activeTool.Category, ToolTier = activeTool.ToolTier, IsCarrying = false }
                : WoodInspectContext.BareHands;

            string interactLine;
            bool suppressDuplicateTrunkToolPrompt = false;
            if (interactionController.CurrentLogPiece != null)
            {
                interactLine = WoodInspectPromptFormatter.FormatPiece(interactionController.CurrentLogPiece, inspectContext);
                if (string.IsNullOrEmpty(interactLine) && interactionController.CurrentInteractable != null)
                {
                    interactLine = interactionController.CurrentInteractable.InteractionPrompt;
                }
            }
            else if (interactionController.CurrentLogTrunk != null)
            {
                interactLine = WoodInspectPromptFormatter.FormatTrunk(interactionController.CurrentLogTrunk, inspectContext);
                suppressDuplicateTrunkToolPrompt = !string.IsNullOrEmpty(interactLine) &&
                                                   interactionController.CurrentChoppable is LogTrunk;
                if (string.IsNullOrEmpty(interactLine) && interactionController.CurrentInteractable != null)
                {
                    interactLine = interactionController.CurrentInteractable.InteractionPrompt;
                }
            }
            else
            {
                interactLine = interactionController.CurrentInteractable != null
                    ? interactionController.CurrentInteractable.InteractionPrompt
                    : string.Empty;
            }

            string toolLine = suppressDuplicateTrunkToolPrompt ? string.Empty : BuildToolActionPrompt();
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

            bool isChopTool = activeTool.Category == ToolCategory.Axe ||
                              activeTool.Category == ToolCategory.Saw ||
                              activeTool.Category == ToolCategory.Hands;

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
                return "Buy / equip a Debarker to strip bark";
            }

            if (choppable != null && choppable.CanBeChopped)
            {
                return activeTool.Category == ToolCategory.Hands
                    ? choppable.GetChopPrompt(activeTool.ToolTier)
                    : "Equip an Axe to chop";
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
                int totalLines = CountPromptLines(interactLine) + CountPromptLines(toolLine);
                if (card != null)
                {
                    float width = totalLines > 2 ? 560f : (twoLines ? 540f : 490f);
                    float height = totalLines > 2 ? Mathf.Clamp(26f + totalLines * 22f, 78f, 172f) : (twoLines ? 78f : 48f);
                    card.sizeDelta = new Vector2(width, height);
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

        private static int CountPromptLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int lines = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    lines++;
                }
            }

            return lines;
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
                float fadeIn = Mathf.Clamp01((saleToastDuration - _saleToastTimer) / 0.18f);
                float fadeOut = Mathf.Clamp01(_saleToastTimer / 0.42f);
                float alpha = Mathf.Min(fadeIn, fadeOut);
                saleToastGroup.alpha = alpha;

                RectTransform rect = (RectTransform)saleToastGroup.transform;
                rect.anchoredPosition = _toastBasePos + new Vector2(0f, (1f - fadeIn) * 14f);
            }

            if (_saleToastTimer <= 0f)
            {
                SetToastVisible(false);
            }
        }

        private void SetToastVisible(bool visible)
        {
            GameObject root = saleToastGroup != null ? saleToastGroup.gameObject : saleToastText.gameObject;
            root.SetActive(visible);
            if (saleToastGroup != null)
            {
                saleToastGroup.alpha = visible ? 1f : 0f;
            }
        }

        private void SetNoticeVisible(bool visible)
        {
            GameObject root = noticeGroup != null ? noticeGroup.gameObject : noticeText.gameObject;
            root.SetActive(visible);
            if (noticeGroup != null)
            {
                noticeGroup.alpha = visible ? 1f : 0f;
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
                float fadeIn = Mathf.Clamp01((3.2f - _noticeTimer) / 0.2f);
                float fadeOut = Mathf.Clamp01(_noticeTimer / 0.45f);
                noticeGroup.alpha = Mathf.Min(fadeIn, fadeOut);
                RectTransform rect = (RectTransform)noticeGroup.transform;
                rect.anchoredPosition = _noticeBasePos + new Vector2(0f, (1f - fadeIn) * 12f);
            }

            if (_noticeTimer <= 0f)
            {
                SetNoticeVisible(false);
            }
        }

        private void UpdateSaveIndicator()
        {
            if (saveIndicatorGroup == null || _saveIndicatorTimer <= 0f)
            {
                return;
            }

            if (_savingActive)
            {
                saveIndicatorGroup.alpha = 0.72f + Mathf.Sin(Time.unscaledTime * 6f) * 0.25f;
                return;
            }

            _saveIndicatorTimer -= Time.unscaledDeltaTime;
            saveIndicatorGroup.alpha = Mathf.Clamp01(_saveIndicatorTimer / 0.5f);
            if (_saveIndicatorTimer <= 0f)
            {
                saveIndicatorGroup.alpha = 0f;
            }
        }

        private RectTransform ResolveJuiceParent()
        {
            if (juiceParent != null)
            {
                return juiceParent;
            }

            if (moneyText != null)
            {
                return moneyText.rectTransform.parent as RectTransform;
            }

            return transform as RectTransform;
        }

        private void RefreshHolding()
        {
            if (holdingText == null)
            {
                return;
            }

            bool holding = carryController != null && carryController.IsCarrying;
            VehicleAgent tow = VehicleAgent.ActiveTow;
            VehicleAgent driver = VehicleAgent.ActiveDriver;
            Transform target = holdingText.transform.parent != null && holdingText.transform.parent.name == "HoldingPill"
                ? holdingText.transform.parent
                : holdingText.transform;
            if (holding)
            {
                target.gameObject.SetActive(true);
                holdingText.text = "CARRYING LOG";
            }
            else if (driver != null && driver.IsBoarded)
            {
                target.gameObject.SetActive(true);
                string role = driver.IsTreeFell ? "Tree-Fell" : "Transport";
                holdingText.text = driver.HasCargo
                    ? $"Driving {role} ({driver.CargoCount}/{driver.CargoCapacity})"
                    : $"Driving {role}";
            }
            else if (tow != null && tow.IsTowing)
            {
                target.gameObject.SetActive(true);
                holdingText.text = tow.HasCargo
                    ? $"PULLING CART ({tow.CargoCount}/{tow.CargoCapacity})"
                    : "PULLING CART";
            }
            else
            {
                target.gameObject.SetActive(false);
            }
        }

        private void RefreshProgressLabels()
        {
            if (levelText != null)
            {
                levelText.text = $"LV. {_level}";
            }

            if (felledText != null && forestZones != null)
            {
                felledText.text = forestZones.TreesFelled.ToString("N0");
            }

            if (logsText != null && forestZones != null)
            {
                logsText.text = forestZones.LogsBuckled.ToString("N0");
            }

            if (forestZones != null && forestProgressText != null)
            {
                float pct = (forestZones.TreesFelled / (float)Mathf.Max(1, ForestZoneStreamer.ClearGoal)) * 100f;
                forestProgressText.text = $"{forestZones.TreesFelled:N0} / {ForestZoneStreamer.ClearGoal:N0}   ({pct:0.00}%)";
            }
        }

        private void EnsureWorldMapOverlay()
        {
            if (_worldMapRoot != null)
            {
                return;
            }

            Canvas parentCanvas = GetComponentInParent<Canvas>();
            if (parentCanvas == null)
            {
                parentCanvas = FindFirstObjectByType<Canvas>();
            }

            if (parentCanvas == null)
            {
                return;
            }

            GameObject root = new GameObject("WorldMapOverlay", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(parentCanvas.transform, false);
            RectTransform rt = root.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(560f, 620f);
            rt.anchoredPosition = Vector2.zero;

            Image bg = root.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.09f, 0.94f);
            bg.raycastTarget = false;

            GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(root.transform, false);
            RectTransform titleRt = titleGo.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.sizeDelta = new Vector2(-24f, 34f);
            titleRt.anchoredPosition = new Vector2(0f, -10f);
            TextMeshProUGUI titleTmp = titleGo.GetComponent<TextMeshProUGUI>();
            titleTmp.text = "WORLD MAP  [M] Close";
            titleTmp.fontSize = 20f;
            titleTmp.fontStyle = FontStyles.Bold;
            titleTmp.color = UiTheme.AccentGold;
            titleTmp.alignment = TextAlignmentOptions.Center;

            GameObject statsGo = new GameObject("Stats", typeof(RectTransform), typeof(TextMeshProUGUI));
            statsGo.transform.SetParent(root.transform, false);
            RectTransform statsRt = statsGo.GetComponent<RectTransform>();
            statsRt.anchorMin = new Vector2(0f, 1f);
            statsRt.anchorMax = new Vector2(1f, 1f);
            statsRt.pivot = new Vector2(0.5f, 1f);
            statsRt.sizeDelta = new Vector2(-24f, 26f);
            statsRt.anchoredPosition = new Vector2(0f, -42f);
            TextMeshProUGUI statsTmp = statsGo.GetComponent<TextMeshProUGUI>();
            statsTmp.fontSize = 14f;
            statsTmp.color = new Color(0.86f, 0.91f, 0.93f, 1f);
            statsTmp.alignment = TextAlignmentOptions.Center;

            GameObject mapGo = new GameObject("MapTexture", typeof(RectTransform), typeof(RawImage));
            mapGo.transform.SetParent(root.transform, false);
            RectTransform mapRt = mapGo.GetComponent<RectTransform>();
            mapRt.anchorMin = new Vector2(0.5f, 0.5f);
            mapRt.anchorMax = new Vector2(0.5f, 0.5f);
            mapRt.pivot = new Vector2(0.5f, 0.5f);
            mapRt.sizeDelta = new Vector2(488f, 488f);
            mapRt.anchoredPosition = new Vector2(0f, -10f);

            _worldMapTexture = new Texture2D(MapTexSize, MapTexSize, TextureFormat.RGBA32, false)
            {
                name = "RuntimeWorldMapTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            RawImage raw = mapGo.GetComponent<RawImage>();
            raw.texture = _worldMapTexture;
            raw.raycastTarget = false;

            GameObject legendGo = new GameObject("Legend", typeof(RectTransform), typeof(TextMeshProUGUI));
            legendGo.transform.SetParent(root.transform, false);
            RectTransform legendRt = legendGo.GetComponent<RectTransform>();
            legendRt.anchorMin = new Vector2(0f, 0f);
            legendRt.anchorMax = new Vector2(1f, 0f);
            legendRt.pivot = new Vector2(0.5f, 0f);
            legendRt.sizeDelta = new Vector2(-24f, 34f);
            legendRt.anchoredPosition = new Vector2(0f, 8f);
            TextMeshProUGUI legendTmp = legendGo.GetComponent<TextMeshProUGUI>();
            legendTmp.text = "White = Player  |  Gold = Hub  |  Cyan = Built Bridge  |  Amber = Bridge Site";
            legendTmp.fontSize = 12f;
            legendTmp.color = new Color(0.72f, 0.78f, 0.80f, 1f);
            legendTmp.alignment = TextAlignmentOptions.Center;

            _worldMapRoot = root;
            _worldMapImage = raw;
            _worldMapStatsText = statsTmp;
            BakeWorldMapBasePixels();
        }

        private void BakeWorldMapBasePixels()
        {
            _worldMapBasePixels = new Color32[MapTexSize * MapTexSize];
            _worldMapCompositePixels = new Color32[MapTexSize * MapTexSize];

            float half = WorldBiomeMap.TerrainSize * 0.5f;
            for (int y = 0; y < MapTexSize; y++)
            {
                float wz = -half + ((y + 0.5f) / MapTexSize) * WorldBiomeMap.TerrainSize;
                for (int x = 0; x < MapTexSize; x++)
                {
                    float wx = -half + ((x + 0.5f) / MapTexSize) * WorldBiomeMap.TerrainSize;
                    Color c;
                    if (WorldBiomeMap.TrySampleWaterSurface(wx, wz, out _))
                    {
                        c = new Color(0.14f, 0.44f, 0.68f, 1f);
                    }
                    else if (WorldBiomeMap.ForestRoadDistance(wx, wz) < 4.5f)
                    {
                        c = new Color(0.62f, 0.52f, 0.36f, 1f);
                    }
                    else
                    {
                        BiomeType biome = WorldBiomeMap.SamplePrimaryBiome(wx, wz);
                        c = BiomeMapColor(biome);
                    }

                    _worldMapBasePixels[y * MapTexSize + x] = c;
                }
            }
        }

        private static Color BiomeMapColor(BiomeType biome)
        {
            switch (biome)
            {
                case BiomeType.StarterClearing: return new Color(0.56f, 0.70f, 0.36f, 1f);
                case BiomeType.SoftwoodLowlands: return new Color(0.22f, 0.48f, 0.22f, 1f);
                case BiomeType.HillyHardwood: return new Color(0.42f, 0.56f, 0.24f, 1f);
                case BiomeType.SwampMoor: return new Color(0.24f, 0.34f, 0.24f, 1f);
                case BiomeType.StonyRocky: return new Color(0.48f, 0.48f, 0.46f, 1f);
                case BiomeType.AncientForest: return new Color(0.12f, 0.34f, 0.18f, 1f);
                case BiomeType.BurntForest: return new Color(0.22f, 0.19f, 0.18f, 1f);
                case BiomeType.ElevatedPlateau: return new Color(0.54f, 0.50f, 0.38f, 1f);
                default: return new Color(0.18f, 0.44f, 0.62f, 1f);
            }
        }

        private void RefreshWorldMapOverlay()
        {
            if (_worldMapTexture == null || _worldMapBasePixels == null)
            {
                return;
            }

            WorldFogOfWarSystem fog = WorldFogOfWarSystem.Instance;
            float half = WorldBiomeMap.TerrainSize * 0.5f;
            for (int y = 0; y < MapTexSize; y++)
            {
                float wz = -half + ((y + 0.5f) / MapTexSize) * WorldBiomeMap.TerrainSize;
                for (int x = 0; x < MapTexSize; x++)
                {
                    int idx = y * MapTexSize + x;
                    Color32 baseCol = _worldMapBasePixels[idx];
                    if (fog == null)
                    {
                        _worldMapCompositePixels[idx] = baseCol;
                        continue;
                    }

                    float wx = -half + ((x + 0.5f) / MapTexSize) * WorldBiomeMap.TerrainSize;
                    FogCellState state = fog.GetCellState(wx, wz);
                    if (state == FogCellState.Unexplored)
                    {
                        _worldMapCompositePixels[idx] = new Color32(14, 18, 20, 255);
                    }
                    else if (state == FogCellState.Explored)
                    {
                        _worldMapCompositePixels[idx] = new Color32(
                            (byte)(baseCol.r * 0.58f),
                            (byte)(baseCol.g * 0.58f),
                            (byte)(baseCol.b * 0.58f),
                            255);
                    }
                    else
                    {
                        _worldMapCompositePixels[idx] = baseCol;
                    }
                }
            }

            // Hub marker (Starter Clearing)
            PlotMapMarker(WorldBiomeMap.StarterHouseXz.x, WorldBiomeMap.StarterHouseXz.y, new Color32(250, 205, 70, 255), 3);

            // Crossing / Bridge markers C1..C4
            var crossings = WorldBiomeMap.Crossings;
            for (int i = 0; i < crossings.Count; i++)
            {
                RiverBridgeSite site = RiverBridgeSite.Find(crossings[i].Id);
                Color32 col = site != null && site.IsBuilt
                    ? new Color32(70, 235, 245, 255)
                    : new Color32(245, 165, 55, 255);
                PlotMapMarker(crossings[i].Position.x, crossings[i].Position.y, col, 2);
            }

            // Player marker
            if (playerController != null)
            {
                Vector3 p = playerController.transform.position;
                PlotMapMarker(p.x, p.z, new Color32(255, 255, 255, 255), 3);
                PlotMapMarker(p.x, p.z, new Color32(235, 65, 65, 255), 1);
            }

            _worldMapTexture.SetPixels32(_worldMapCompositePixels);
            _worldMapTexture.Apply(false);

            if (_worldMapStatsText != null)
            {
                float exploredPct = fog != null ? fog.ExploredFraction * 100f : 100f;
                int biomes = fog != null ? fog.DiscoveredBiomeCount : 9;
                float clearedPct = forestZones != null
                    ? (forestZones.TreesFelled / (float)Mathf.Max(1, ForestZoneStreamer.ClearGoal)) * 100f
                    : 0f;
                _worldMapStatsText.text = $"Explored: {exploredPct:0.0}%   |   Biomes: {biomes}/9   |   Cleared: {clearedPct:0.00}%";
            }
        }

        private void PlotMapMarker(float wx, float wz, Color32 color, int radius)
        {
            float half = WorldBiomeMap.TerrainSize * 0.5f;
            int px = Mathf.Clamp(Mathf.RoundToInt(((wx + half) / WorldBiomeMap.TerrainSize) * (MapTexSize - 1)), 0, MapTexSize - 1);
            int py = Mathf.Clamp(Mathf.RoundToInt(((wz + half) / WorldBiomeMap.TerrainSize) * (MapTexSize - 1)), 0, MapTexSize - 1);
            for (int dy = -radius; dy <= radius; dy++)
            {
                int y = py + dy;
                if (y < 0 || y >= MapTexSize) continue;
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = px + dx;
                    if (x < 0 || x >= MapTexSize) continue;
                    _worldMapCompositePixels[y * MapTexSize + x] = color;
                }
            }
        }
    }
}
