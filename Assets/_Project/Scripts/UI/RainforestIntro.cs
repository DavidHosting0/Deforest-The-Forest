using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;

namespace DeforestTheForest.UI
{
    /// <summary>
    /// Title card over a slow canopy orbit with Continue / New Game / Load Game slot selection.
    /// Selecting a slot loads or initializes it in SaveSystem, eases the camera down to the player,
    /// then enables look and movement.
    /// </summary>
    public class RainforestIntro : MonoBehaviour
    {
        private enum Phase
        {
            Menu = 0,
            Flying = 1,
            Done = 2
        }

        private enum SlotMode
        {
            None = 0,
            NewGame = 1,
            LoadGame = 2
        }

        [Header("Scene References")]
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private SaveSystem saveSystem;
        [SerializeField] private Transform cameraRestParent;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Terrain terrain;

        [Header("Primary Menu UI")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private RectTransform playButtonRect;
        [SerializeField] private Button continueButton;
        [SerializeField] private TMP_Text continueButtonLabel;
        [SerializeField] private Button newGameButton;
        [SerializeField] private Button loadGameButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private CanvasGroup gameplayGroup;

        [Header("Slot Picker Modal")]
        [SerializeField] private GameObject slotModalRoot;
        [SerializeField] private TMP_Text slotModalTitle;
        [SerializeField] private Button slotModalCloseButton;
        [SerializeField] private Button[] slotActionButtons;
        [SerializeField] private TMP_Text[] slotTitleTexts;
        [SerializeField] private TMP_Text[] slotMetaTexts;
        [SerializeField] private TMP_Text[] slotActionLabels;
        [SerializeField] private Button[] slotDeleteButtons;

        [Header("Confirm Bar")]
        [SerializeField] private GameObject confirmBarRoot;
        [SerializeField] private TMP_Text confirmText;
        [SerializeField] private Button confirmYesButton;
        [SerializeField] private Button confirmNoButton;

        [Header("Fly-in Tuning")]
        [SerializeField] private float flyDuration = 2.6f;
        [SerializeField] private float hudFadeDuration = 0.7f;
        [SerializeField] private Vector3 gameplayCameraLocalPosition = new Vector3(0f, 0.06f, 0.02f);
        [SerializeField] private Vector3 gameplayCameraLocalEuler = Vector3.zero;

        private Phase _phase = Phase.Menu;
        private SlotMode _slotMode = SlotMode.None;
        private int _pendingConfirmSlot = -1;
        private bool _pendingDeleteConfirm;
        private float _orbitAngle = 28f;

        public bool HandoffComplete => _phase == Phase.Done;

        private void Awake()
        {
            ResolveMissingReferences();
            WirePrimaryButtons();
            WireSlotModalButtons();

            gameplayCameraLocalPosition = new Vector3(0f, 0.06f, 0.02f);
            gameplayCameraLocalEuler = Vector3.zero;
            if (viewCamera != null) viewCamera.nearClipPlane = 0.12f;

            if (gameplayGroup != null)
            {
                gameplayGroup.alpha = 0f;
                gameplayGroup.interactable = false;
                gameplayGroup.blocksRaycasts = false;
            }

            if (slotModalRoot != null) slotModalRoot.SetActive(false);
            if (confirmBarRoot != null) confirmBarRoot.SetActive(false);

            LockPlayer();
        }

        private void ResolveMissingReferences()
        {
            if (saveSystem == null)
            {
                saveSystem = FindAnyObjectByType<SaveSystem>();
            }
        }

        private void WirePrimaryButtons()
        {
            if (continueButton != null) continueButton.onClick.AddListener(HandleContinueClicked);
            if (newGameButton != null) newGameButton.onClick.AddListener(() => OpenSlotModal(SlotMode.NewGame));
            if (loadGameButton != null) loadGameButton.onClick.AddListener(() => OpenSlotModal(SlotMode.LoadGame));
            if (quitButton != null) quitButton.onClick.AddListener(QuitGame);
            if (slotModalCloseButton != null) slotModalCloseButton.onClick.AddListener(CloseSlotModal);
            if (confirmYesButton != null) confirmYesButton.onClick.AddListener(HandleConfirmYes);
            if (confirmNoButton != null) confirmNoButton.onClick.AddListener(HideConfirmBar);

            // Legacy title scenes keep an orange Play Button on playButtonRect with empty onClick
            // while continue/newGame stay null after the multi-slot menu landed. Wire it as a
            // standalone CTA (do NOT treat it as continueButton — that would hide it with no save).
            Button legacyPlay = GetLegacyPlayButton();
            if (legacyPlay != null)
            {
                legacyPlay.onClick.AddListener(HandleContinueClicked);
            }
        }

        private Button GetLegacyPlayButton()
        {
            if (playButtonRect == null) return null;
            Button playButton = playButtonRect.GetComponent<Button>();
            if (playButton == null) return null;
            if (playButton == continueButton || playButton == newGameButton
                || playButton == loadGameButton || playButton == quitButton)
            {
                return null;
            }

            return playButton;
        }

        private void WireSlotModalButtons()
        {
            if (slotActionButtons != null)
            {
                for (int i = 0; i < slotActionButtons.Length; i++)
                {
                    int slotIndex = i + 1;
                    if (slotActionButtons[i] != null)
                    {
                        slotActionButtons[i].onClick.AddListener(() => HandleSlotActionClicked(slotIndex));
                    }
                }
            }

            if (slotDeleteButtons != null)
            {
                for (int i = 0; i < slotDeleteButtons.Length; i++)
                {
                    int slotIndex = i + 1;
                    if (slotDeleteButtons[i] != null)
                    {
                        slotDeleteButtons[i].onClick.AddListener(() => HandleSlotDeleteClicked(slotIndex));
                    }
                }
            }
        }

        private void Start()
        {
            if (viewCamera != null)
            {
                viewCamera.transform.SetParent(null, true);
            }

            RefreshPrimaryMenuButtons();
            LockPlayer();
            ApplyOrbit();
        }

        private void LateUpdate()
        {
            if (_phase != Phase.Menu)
            {
                return;
            }

            LockPlayer();
            _orbitAngle += 4.5f * Time.deltaTime;
            ApplyOrbit();
            PulsePrimaryButton();
        }

        private void RefreshPrimaryMenuButtons()
        {
            if (saveSystem == null)
            {
                if (continueButton != null) continueButton.gameObject.SetActive(false);
                if (loadGameButton != null) loadGameButton.gameObject.SetActive(false);
                return;
            }

            int latest = saveSystem.GetLatestSlotIndex();
            bool hasSave = latest > 0;
            if (continueButton != null)
            {
                continueButton.gameObject.SetActive(hasSave);
                if (hasSave && continueButtonLabel != null)
                {
                    SaveSlotSummary summary = saveSystem.GetSlotSummary(latest);
                    continueButtonLabel.text = $"CONTINUE  ·  SLOT {latest}   ({CurrencyFormatter.Format(summary.Money)} · LV.{summary.Level})";
                }
            }

            if (loadGameButton != null)
            {
                loadGameButton.interactable = hasSave;
            }

            if (playButtonRect == null)
            {
                playButtonRect = hasSave && continueButton != null
                    ? (RectTransform)continueButton.transform
                    : (newGameButton != null ? (RectTransform)newGameButton.transform : null);
            }
        }

        private void HandleContinueClicked()
        {
            if (_phase != Phase.Menu) return;
            if (saveSystem != null)
            {
                int latest = saveSystem.GetLatestSlotIndex();
                if (latest > 0 && saveSystem.LoadGameFromSlot(latest))
                {
                    BeginPlay();
                    return;
                }

                saveSystem.StartNewGameInSlot(1);
            }

            BeginPlay();
        }

        private void OpenSlotModal(SlotMode mode)
        {
            if (_phase != Phase.Menu) return;
            _slotMode = mode;
            HideConfirmBar();

            if (slotModalRoot != null)
            {
                slotModalRoot.SetActive(true);
            }

            if (slotModalTitle != null)
            {
                slotModalTitle.text = mode == SlotMode.NewGame ? "Choose Slot for New Game" : "Load Saved Game";
            }

            RefreshSlotRows();
        }

        private void CloseSlotModal()
        {
            _slotMode = SlotMode.None;
            HideConfirmBar();
            if (slotModalRoot != null) slotModalRoot.SetActive(false);
            RefreshPrimaryMenuButtons();
        }

        private void RefreshSlotRows()
        {
            if (saveSystem == null) return;
            for (int i = 0; i < SaveSystem.SlotCount; i++)
            {
                int slot = i + 1;
                SaveSlotSummary s = saveSystem.GetSlotSummary(slot);

                if (slotTitleTexts != null && i < slotTitleTexts.Length && slotTitleTexts[i] != null)
                {
                    slotTitleTexts[i].text = s.Exists
                        ? $"Slot {slot}   ·   {CurrencyFormatter.Format(s.Money)}   ·   Level {s.Level}"
                        : $"Slot {slot}   ·   Empty";
                    slotTitleTexts[i].color = s.Exists ? UiTheme.TextPrimary : UiTheme.TextMuted;
                }

                if (slotMetaTexts != null && i < slotMetaTexts.Length && slotMetaTexts[i] != null)
                {
                    slotMetaTexts[i].text = s.Exists
                        ? $"{s.TreesFelled:N0} trees felled   ·   Played {SaveSystem.FormatPlayTime(s.PlayTimeSeconds)}   ·   Saved {s.LastSavedDisplay}"
                        : "Ready for a fresh rainforest clear.";
                }

                if (slotActionButtons != null && i < slotActionButtons.Length && slotActionButtons[i] != null)
                {
                    bool canClick = _slotMode == SlotMode.NewGame || s.Exists;
                    slotActionButtons[i].interactable = canClick;
                }

                if (slotActionLabels != null && i < slotActionLabels.Length && slotActionLabels[i] != null)
                {
                    if (_slotMode == SlotMode.NewGame)
                    {
                        slotActionLabels[i].text = s.Exists ? "Overwrite" : "Start";
                    }
                    else
                    {
                        slotActionLabels[i].text = s.Exists ? "Load" : "Empty";
                    }
                }

                if (slotDeleteButtons != null && i < slotDeleteButtons.Length && slotDeleteButtons[i] != null)
                {
                    slotDeleteButtons[i].gameObject.SetActive(s.Exists);
                }
            }
        }

        private void HandleSlotActionClicked(int slotIndex)
        {
            if (_phase != Phase.Menu || saveSystem == null) return;

            SaveSlotSummary s = saveSystem.GetSlotSummary(slotIndex);
            if (_slotMode == SlotMode.NewGame)
            {
                if (s.Exists)
                {
                    ShowConfirmBar(slotIndex, isDelete: false, $"Overwrite Slot {slotIndex} ({CurrencyFormatter.Format(s.Money)}, Lv.{s.Level})?");
                    return;
                }

                saveSystem.StartNewGameInSlot(slotIndex);
                BeginPlay();
            }
            else if (_slotMode == SlotMode.LoadGame && s.Exists)
            {
                if (saveSystem.LoadGameFromSlot(slotIndex))
                {
                    BeginPlay();
                }
            }
        }

        private void HandleSlotDeleteClicked(int slotIndex)
        {
            if (saveSystem == null) return;
            SaveSlotSummary s = saveSystem.GetSlotSummary(slotIndex);
            if (!s.Exists) return;
            ShowConfirmBar(slotIndex, isDelete: true, $"Permanently delete Slot {slotIndex} ({CurrencyFormatter.Format(s.Money)}, Lv.{s.Level})?");
        }

        private void ShowConfirmBar(int slotIndex, bool isDelete, string message)
        {
            _pendingConfirmSlot = slotIndex;
            _pendingDeleteConfirm = isDelete;
            if (confirmText != null) confirmText.text = message;
            if (confirmBarRoot != null) confirmBarRoot.SetActive(true);
        }

        private void HideConfirmBar()
        {
            _pendingConfirmSlot = -1;
            _pendingDeleteConfirm = false;
            if (confirmBarRoot != null) confirmBarRoot.SetActive(false);
        }

        private void HandleConfirmYes()
        {
            int slot = _pendingConfirmSlot;
            bool isDelete = _pendingDeleteConfirm;
            HideConfirmBar();

            if (slot < 1 || saveSystem == null) return;

            if (isDelete)
            {
                saveSystem.DeleteSlot(slot);
                RefreshSlotRows();
                RefreshPrimaryMenuButtons();
                return;
            }

            saveSystem.StartNewGameInSlot(slot);
            BeginPlay();
        }

        public void BeginPlay()
        {
            if (_phase != Phase.Menu || viewCamera == null || cameraRestParent == null)
            {
                return;
            }

            _phase = Phase.Flying;
            if (slotModalRoot != null) slotModalRoot.SetActive(false);
            if (menuRoot != null) menuRoot.SetActive(false);
            StartCoroutine(FlyToPlayer());
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private IEnumerator FlyToPlayer()
        {
            Transform cam = viewCamera.transform;
            Vector3 startPos = cam.position;
            Quaternion startRot = cam.rotation;
            float duration = Mathf.Max(0.4f, flyDuration);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = Smooth(Smooth(t));
                Vector3 endPos = cameraRestParent.TransformPoint(gameplayCameraLocalPosition);
                Quaternion endRot = cameraRestParent.rotation * Quaternion.Euler(gameplayCameraLocalEuler);
                Vector3 pos = Vector3.Lerp(startPos, endPos, eased);
                pos.y += Mathf.Sin(eased * Mathf.PI) * 12f;
                cam.position = pos;
                cam.rotation = Quaternion.Slerp(startRot, endRot, eased);
                yield return null;
            }

            cam.SetParent(cameraRestParent, false);
            cam.localPosition = gameplayCameraLocalPosition;
            cam.localRotation = Quaternion.Euler(gameplayCameraLocalEuler);
            if (viewCamera != null) viewCamera.nearClipPlane = 0.12f;

            _phase = Phase.Done;
            ReleaseGameplayMotor();

            yield return FadeHud();
        }

        /// <summary>
        /// Guarantees walk/look after title handoff: clears shop/title input lock, unsuppresses vehicle motor,
        /// and re-enables CharacterController if a prior seat boarding left it off.
        /// </summary>
        private void ReleaseGameplayMotor()
        {
            if (playerController == null)
            {
                playerController = FindAnyObjectByType<FirstPersonController>();
            }

            if (playerController == null)
            {
                return;
            }

            playerController.SetMotorSuppressed(false);
            playerController.SetInputLocked(false);

            CharacterController cc = playerController.GetComponent<CharacterController>();
            if (cc != null && !cc.enabled)
            {
                cc.enabled = true;
            }
        }

        private IEnumerator FadeHud()
        {
            if (gameplayGroup == null) yield break;

            float duration = Mathf.Max(0.05f, hudFadeDuration);
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                gameplayGroup.alpha = Mathf.Clamp01(elapsed / duration);
                yield return null;
            }

            gameplayGroup.alpha = 1f;
            gameplayGroup.interactable = true;
            gameplayGroup.blocksRaycasts = true;
        }

        private void ApplyOrbit()
        {
            if (viewCamera == null) return;

            Vector2 grove = new Vector2(58f, 22f);
            float radians = _orbitAngle * Mathf.Deg2Rad;
            float x = grove.x + Mathf.Sin(radians) * 34f;
            float z = grove.y + Mathf.Cos(radians) * 34f;
            float ground = SampleGround(x, z);
            float lookGround = SampleGround(grove.x, grove.y);
            Vector3 position = new Vector3(x, ground + 11f, z);
            Vector3 look = new Vector3(grove.x, lookGround + 6f, grove.y);
            Transform cam = viewCamera.transform;
            cam.position = position;
            cam.rotation = Quaternion.LookRotation((look - position).normalized, Vector3.up);
        }

        private float SampleGround(float x, float z)
        {
            if (terrain == null) return 0f;
            return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
        }

        private void PulsePrimaryButton()
        {
            if (playButtonRect == null || !playButtonRect.gameObject.activeInHierarchy) return;
            float scale = 1f + Mathf.Sin(Time.unscaledTime * 2.2f) * 0.015f;
            playButtonRect.localScale = new Vector3(scale, scale, 1f);
        }

        private void LockPlayer()
        {
            if (playerController != null && _phase != Phase.Done)
            {
                playerController.SetInputLocked(true);
            }
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
