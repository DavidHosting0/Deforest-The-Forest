using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Machines;
using DeforestTheForest.Vehicles;
using DeforestTheForest.Vehicles.Modules;

namespace DeforestTheForest.UI.Vehicle
{
    /// <summary>
    /// Compact modern bottom-right vehicle dashboard shown only while boarded.
    /// Dense layout: title, emerald mode badge, gold km/h, neon diesel (Low/Critical pulse + nearest
    /// refuel hint), cargo/work bars, and a tiny keybind footer that replaces center WASD/E help.
    /// Self-builds its Canvas/UI hierarchy when serialized refs are unassigned.
    /// </summary>
    public sealed class VehicleHudOverlay : MonoBehaviour
    {
        private const float RefuelHintScanInterval = 0.75f;

        [Header("Optional Pre-Wired References")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private TMP_Text vehicleNameText;
        [SerializeField] private TMP_Text modeBadgeText;
        [SerializeField] private Image modeBadgeBackground;
        [SerializeField] private TMP_Text speedValueText;
        [SerializeField] private Image fuelFillImage;
        [SerializeField] private TMP_Text fuelValueText;
        [SerializeField] private TMP_Text fuelHintText;
        [SerializeField] private Image cargoFillImage;
        [SerializeField] private Image workFillImage;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private TMP_Text keybindsText;
        [SerializeField] private TMP_Text warningBannerText;

        private VehicleAgent _boundAgent;
        private VehicleFuelComponent _boundFuel;
        private VehicleAnimatorController _boundAnimator;
        private VehicleUpgradeComponent _boundUpgrades;
        private IVehicleFunctionModule _boundModule;
        private SkycraneFlightModule _boundSkycrane;
        private TankerRefuelModule _boundTanker;

        private Vector3 _prevVehiclePos;
        private bool _hasPrevPos;
        private float _fallbackSpeedMps;
        private float _refuelHintTimer;
        private string _cachedRefuelHint = string.Empty;
        private float _warningBannerTimer;
        private float _pulsePhase;

        public VehicleAgent BoundVehicle => _boundAgent;

        private void Awake()
        {
            EnsureUiBuilt();
            SetPanelVisible(false);
        }

        private void OnDisable()
        {
            UnbindCurrent();
        }

        /// <summary>Optional explicit binding hook for Stream E if a custom seat manager is used.</summary>
        public void BindVehicle(VehicleAgent agent)
        {
            if (ReferenceEquals(_boundAgent, agent))
            {
                return;
            }

            UnbindCurrent();
            _boundAgent = agent;
            _hasPrevPos = false;
            _fallbackSpeedMps = 0f;
            _cachedRefuelHint = string.Empty;
            _refuelHintTimer = 0f;

            if (_boundAgent == null)
            {
                SetPanelVisible(false);
                return;
            }

            GameObject go = _boundAgent.gameObject;
            _boundFuel = go.GetComponent<VehicleFuelComponent>();
            _boundAnimator = go.GetComponent<VehicleAnimatorController>();
            _boundUpgrades = go.GetComponent<VehicleUpgradeComponent>();
            _boundModule = go.GetComponent<IVehicleFunctionModule>();
            _boundSkycrane = go.GetComponent<SkycraneFlightModule>();
            _boundTanker = go.GetComponent<TankerRefuelModule>();

            if (_boundFuel != null)
            {
                _boundFuel.OnFuelWarning += HandleFuelWarning;
            }

            EnsureUiBuilt();
            SetPanelVisible(true);
            RefreshStaticLabels();
        }

        public void ShowTransientWarning(string message, float duration = 3.2f)
        {
            if (warningBannerText == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            warningBannerText.text = message;
            warningBannerText.gameObject.SetActive(true);
            _warningBannerTimer = Mathf.Max(0.5f, duration);
        }

        private void Update()
        {
            VehicleAgent active = VehicleAgent.ActiveDriver;
            if (!ReferenceEquals(active, _boundAgent))
            {
                BindVehicle(active);
            }

            if (_boundAgent == null)
            {
                return;
            }

            float dt = Time.deltaTime;
            _pulsePhase += dt * 5.2f;
            SampleFallbackSpeed(dt);
            RefreshTelemetry(dt);
        }

        private void UnbindCurrent()
        {
            if (_boundFuel != null)
            {
                _boundFuel.OnFuelWarning -= HandleFuelWarning;
            }

            _boundAgent = null;
            _boundFuel = null;
            _boundAnimator = null;
            _boundUpgrades = null;
            _boundModule = null;
            _boundSkycrane = null;
            _boundTanker = null;
        }

        private void HandleFuelWarning(VehicleFuelState state, string message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                ShowTransientWarning(message, state == VehicleFuelState.Empty ? 5f : 3.5f);
            }
        }

        private void RefreshStaticLabels()
        {
            if (vehicleNameText != null)
            {
                string title = _boundFuel != null && _boundFuel.Definition != null
                    ? _boundFuel.Definition.GetDisplayName(german: true)
                    : (_boundUpgrades != null && _boundUpgrades.Definition != null
                        ? _boundUpgrades.Definition.GetDisplayName(german: true)
                        : (_boundAgent.Definition != null ? _boundAgent.Definition.DisplayName : _boundAgent.name));
                vehicleNameText.text = title;
            }

            if (keybindsText != null)
            {
                string seatHint = _boundAgent != null && _boundAgent.SeatCount > 1
                    ? $"  [1-{_boundAgent.SeatCount}] Sitz"
                    : string.Empty;

                if (_boundSkycrane != null)
                {
                    keybindsText.text = $"[E] Aus  WASD Flug  [Space/Ctrl] Höhe  [V] Kam{seatHint}";
                }
                else if (_boundTanker != null)
                {
                    keybindsText.text = $"[E] Aus  WASD  [G] Pumpe  [R] Tanken  [V] Kam{seatHint}";
                }
                else
                {
                    keybindsText.text = $"[E] Aus  WASD Fahren  [G] Funktion  [F] Entladen  [V] Kam{seatHint}";
                }
            }
        }

        private void RefreshTelemetry(float dt)
        {
            // Speed & gear/mode
            float signedMps = _boundAnimator != null ? _boundAnimator.SignedSpeed : _fallbackSpeedMps;
            float speedKmh = _boundSkycrane != null
                ? _boundSkycrane.CurrentSpeedKmh
                : Mathf.Abs(signedMps) * 3.6f;

            if (speedValueText != null)
            {
                speedValueText.text = $"{Mathf.RoundToInt(speedKmh):0} km/h";
            }

            if (modeBadgeText != null)
            {
                string badge;
                Color badgeColor = UiTheme.AccentEmeraldDeep;

                if (_boundSkycrane != null)
                {
                    if (_boundSkycrane.IsAutoRotating)
                    {
                        badge = "AUTO-ROT";
                        badgeColor = UiTheme.AccentDanger;
                    }
                    else if (_boundSkycrane.IsHoverStabilized)
                    {
                        badge = "HOVER";
                        badgeColor = UiTheme.AccentTeal;
                    }
                    else if (_boundSkycrane.IsAirborne)
                    {
                        badge = $"FLUG {_boundSkycrane.AltitudeAboveGround:0}m";
                        badgeColor = UiTheme.AccentEmeraldDeep;
                    }
                    else
                    {
                        badge = "BODEN";
                        badgeColor = UiTheme.ButtonSecondary;
                    }
                }
                else if (_boundFuel != null && _boundFuel.IsEmpty)
                {
                    badge = "NOTLAUF";
                    badgeColor = UiTheme.AccentDanger;
                }
                else if (_boundAgent != null && _boundAgent.IsHandbraking)
                {
                    badge = "HANDBR";
                    badgeColor = UiTheme.AccentDanger;
                }
                else if (_boundAgent != null && _boundAgent.IsBraking)
                {
                    badge = "BRAKE";
                    badgeColor = UiTheme.AccentAmber;
                }
                else if (signedMps < -0.25f || (_boundAgent != null && _boundAgent.IsReversing))
                {
                    badge = "REV";
                    badgeColor = UiTheme.AccentAmber;
                }
                else if (Mathf.Abs(signedMps) > 0.25f)
                {
                    badge = "DRIVE";
                    badgeColor = UiTheme.AccentEmeraldDeep;
                }
                else
                {
                    badge = "PARK";
                    badgeColor = UiTheme.ButtonSecondary;
                }

                modeBadgeText.text = badge;
                if (modeBadgeBackground != null)
                {
                    modeBadgeBackground.color = badgeColor;
                }
            }

            // Fuel gauge
            if (_boundFuel != null)
            {
                float fill = _boundFuel.Fill01;
                if (fuelFillImage != null)
                {
                    fuelFillImage.fillAmount = fill;
                    fuelFillImage.color = ResolveFuelBarColor(_boundFuel.State);
                }

                if (fuelValueText != null)
                {
                    float lph = _boundFuel.BurnRateLitersPerSecond * 3600f;
                    string burn = lph > 0.1f ? $" · {lph:0.0} L/h" : string.Empty;
                    fuelValueText.text = $"Diesel {_boundFuel.CurrentFuelLiters:0}/{_boundFuel.MaxFuelLiters:0} L{burn}";
                }

                if (fuelHintText != null)
                {
                    if (_boundFuel.State >= VehicleFuelState.Low)
                    {
                        _refuelHintTimer -= dt;
                        if (_refuelHintTimer <= 0f)
                        {
                            _refuelHintTimer = RefuelHintScanInterval;
                            _cachedRefuelHint = BuildNearestRefuelHint();
                        }

                        fuelHintText.text = _cachedRefuelHint;
                        fuelHintText.color = _boundFuel.State == VehicleFuelState.Low ? UiTheme.AccentAmber : UiTheme.AccentDanger;
                        fuelHintText.gameObject.SetActive(!string.IsNullOrEmpty(_cachedRefuelHint));
                    }
                    else
                    {
                        fuelHintText.gameObject.SetActive(false);
                    }
                }
            }
            else if (fuelValueText != null)
            {
                fuelValueText.text = "Diesel --";
                if (fuelFillImage != null) fuelFillImage.fillAmount = 1f;
                if (fuelHintText != null) fuelHintText.gameObject.SetActive(false);
            }

            // Cargo & module work bar
            if (_boundModule != null)
            {
                if (cargoFillImage != null)
                {
                    cargoFillImage.fillAmount = _boundModule.CargoFill01;
                }

                if (workFillImage != null)
                {
                    float wp = _boundModule.WorkProgress01;
                    workFillImage.fillAmount = wp;
                    workFillImage.gameObject.SetActive(wp > 0.005f);
                }

                if (statusText != null)
                {
                    statusText.text = _boundModule.HudStatusText;
                }
            }
            else
            {
                if (cargoFillImage != null)
                {
                    cargoFillImage.fillAmount = _boundAgent.CargoCapacity > 0
                        ? Mathf.Clamp01((float)_boundAgent.CargoCount / _boundAgent.CargoCapacity)
                        : 0f;
                }

                if (workFillImage != null)
                {
                    workFillImage.gameObject.SetActive(false);
                }

                if (statusText != null)
                {
                    statusText.text = $"Ladung {_boundAgent.CargoCount}/{_boundAgent.CargoCapacity}";
                }
            }

            if (_warningBannerTimer > 0f && warningBannerText != null)
            {
                _warningBannerTimer -= dt;
                if (_warningBannerTimer <= 0f)
                {
                    warningBannerText.gameObject.SetActive(false);
                }
            }
        }

        private Color ResolveFuelBarColor(VehicleFuelState state)
        {
            switch (state)
            {
                case VehicleFuelState.Low:
                    return Color.Lerp(UiTheme.AccentAmber, UiTheme.AccentGold, 0.5f + 0.5f * Mathf.Sin(_pulsePhase));
                case VehicleFuelState.Critical:
                case VehicleFuelState.Empty:
                    return Color.Lerp(UiTheme.AccentDanger, Color.white, 0.35f + 0.35f * Mathf.Sin(_pulsePhase * 1.8f));
                default:
                    return UiTheme.AccentEmerald;
            }
        }

        private string BuildNearestRefuelHint()
        {
            if (_boundAgent == null) return string.Empty;
            Vector3 pos = _boundAgent.transform.position;

            float bestDist = float.MaxValue;
            string bestLabel = string.Empty;

            FuelStationPad pad = FuelStationPad.FindNearest(pos);
            if (pad != null)
            {
                bestDist = Vector3.Distance(pos, pad.transform.position);
                bestLabel = "Tankstelle";
            }

            VehicleFleetManager fleet = VehicleFleetManager.Instance;
            if (fleet != null)
            {
                IReadOnlyList<FleetVehicle> all = fleet.Vehicles;
                for (int i = 0; i < all.Count; i++)
                {
                    FleetVehicle fv = all[i];
                    if (fv == null || !fv.IsAlive || fv.GameObject == _boundAgent.gameObject) continue;
                    if (fv.Fuel == null || !fv.Fuel.HasCargoTank || fv.Fuel.CargoDieselLiters <= 1f) continue;

                    float dist = Vector3.Distance(pos, fv.Position);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestLabel = "Tankwagen";
                    }
                }
            }

            return bestDist < float.MaxValue
                ? $"Nächste Quelle: {bestLabel} ({Mathf.RoundToInt(bestDist)} m)"
                : "Reservekanister oder Tankstelle aufsuchen";
        }

        private void SampleFallbackSpeed(float dt)
        {
            if (_boundAgent == null || dt <= 0f) return;
            Vector3 pos = _boundAgent.transform.position;
            if (!_hasPrevPos)
            {
                _prevVehiclePos = pos;
                _hasPrevPos = true;
                return;
            }

            Vector3 delta = pos - _prevVehiclePos;
            _prevVehiclePos = pos;
            float signed = Vector3.Dot(delta, _boundAgent.transform.forward) / dt;
            _fallbackSpeedMps = Mathf.Lerp(_fallbackSpeedMps, signed, 1f - Mathf.Exp(-10f * dt));
        }

        private void SetPanelVisible(bool visible)
        {
            if (panelRoot != null && panelRoot.activeSelf != visible)
            {
                panelRoot.SetActive(visible);
            }
        }

        private void EnsureUiBuilt()
        {
            if (panelRoot != null)
            {
                return;
            }

            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
            {
                canvas = FindFirstObjectByType<Canvas>();
            }

            if (canvas == null)
            {
                GameObject canvasGo = new GameObject("VehicleHudCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvasGo.transform.SetParent(transform, false);
                canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 25;
                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
            }

            GameObject root = new GameObject("VehicleHudCluster", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            root.transform.SetParent(canvas.transform, false);
            RectTransform rt = (RectTransform)root.transform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-20f, 20f);
            // Compact modern BR dashboard (replaces 360×184 placeholder card).
            rt.sizeDelta = new Vector2(312f, 152f);

            Image bg = root.GetComponent<Image>();
            UiTheme.DressHudCard(bg, stripe: false, bolts: false);
            bg.raycastTarget = false;
            bg.pixelsPerUnitMultiplier = 1.55f;

            VerticalLayoutGroup vlg = root.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 8, 8);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Header row: Name + Mode Badge + Speed
            GameObject header = CreateRow(root.transform, "HeaderRow", 26f);
            vehicleNameText = CreateLabel(header.transform, "VehicleName", 13f, FontStyles.Bold, UiTheme.TextPrimary, TextAlignmentOptions.Left);
            vehicleNameText.enableAutoSizing = true;
            vehicleNameText.fontSizeMin = 10f;
            vehicleNameText.fontSizeMax = 13f;
            vehicleNameText.overflowMode = TextOverflowModes.Ellipsis;
            SetFlexWidth(vehicleNameText.gameObject, 1f);

            GameObject badgeGo = new GameObject("ModeBadge", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            badgeGo.transform.SetParent(header.transform, false);
            modeBadgeBackground = badgeGo.GetComponent<Image>();
            modeBadgeBackground.sprite = GarageUiKit.RoundedSprite;
            modeBadgeBackground.type = Image.Type.Sliced;
            modeBadgeBackground.color = UiTheme.AccentEmeraldDeep;
            modeBadgeBackground.pixelsPerUnitMultiplier = 2.2f;
            LayoutElement badgeLe = badgeGo.GetComponent<LayoutElement>();
            badgeLe.minWidth = 58f;
            badgeLe.preferredWidth = 64f;
            badgeLe.preferredHeight = 18f;
            modeBadgeText = CreateLabel(badgeGo.transform, "BadgeText", 9f, FontStyles.Bold, UiTheme.TextPrimary, TextAlignmentOptions.Center);
            Stretch(modeBadgeText.rectTransform);

            speedValueText = CreateLabel(header.transform, "SpeedText", 16f, FontStyles.Bold, UiTheme.AccentGold, TextAlignmentOptions.Right);
            LayoutElement speedLe = speedValueText.gameObject.AddComponent<LayoutElement>();
            speedLe.minWidth = 72f;

            // Fuel gauge — neon emerald fill
            fuelValueText = CreateLabel(root.transform, "FuelText", 11f, FontStyles.Normal, UiTheme.TextSecondary, TextAlignmentOptions.Left);
            fuelFillImage = CreateBar(root.transform, "FuelBar", 7f, UiTheme.AccentEmerald);
            fuelHintText = CreateLabel(root.transform, "FuelHint", 10f, FontStyles.Bold, UiTheme.AccentAmber, TextAlignmentOptions.Left);
            fuelHintText.gameObject.SetActive(false);

            // Cargo & work bars
            statusText = CreateLabel(root.transform, "ModuleStatus", 11f, FontStyles.Normal, UiTheme.TextPrimary, TextAlignmentOptions.Left);
            cargoFillImage = CreateBar(root.transform, "CargoBar", 6f, UiTheme.AccentGold);
            workFillImage = CreateBar(root.transform, "WorkBar", 4f, UiTheme.AccentTeal);
            workFillImage.gameObject.SetActive(false);

            // Warning banner
            warningBannerText = CreateLabel(root.transform, "WarningBanner", 10f, FontStyles.Bold, UiTheme.AccentDanger, TextAlignmentOptions.Left);
            warningBannerText.gameObject.SetActive(false);

            // Tiny keybind footer (replaces center WASD/E help while boarded)
            keybindsText = CreateLabel(root.transform, "Keybinds", 9f, FontStyles.Normal, UiTheme.TextMuted, TextAlignmentOptions.Left);
            keybindsText.textWrappingMode = TextWrappingModes.Normal;

            panelRoot = root;
        }

        private static GameObject CreateRow(Transform parent, string name, float height)
        {
            GameObject row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            return row;
        }

        private static TMP_Text CreateLabel(Transform parent, string name, float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.alignment = align;
            text.raycastTarget = false;
            return text;
        }

        private static Image CreateBar(Transform parent, string name, float height, Color fillColor)
        {
            GameObject track = new GameObject(name + "_Track", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            track.transform.SetParent(parent, false);
            track.GetComponent<Image>().color = UiTheme.TrackDark;
            track.GetComponent<Image>().raycastTarget = false;
            LayoutElement le = track.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.flexibleWidth = 1f;

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(track.transform, false);
            Image fill = fillGo.GetComponent<Image>();
            fill.color = fillColor;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillAmount = 0f;
            fill.raycastTarget = false;
            Stretch(fill.rectTransform);
            return fill;
        }

        private static void SetFlexWidth(GameObject go, float flex)
        {
            LayoutElement le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            le.flexibleWidth = flex;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
