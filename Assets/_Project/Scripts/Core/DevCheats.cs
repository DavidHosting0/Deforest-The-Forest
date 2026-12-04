using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.Core
{
    /// <summary>
    /// Play Mode DEV cheats for cash, logs and vehicles. Logic compiles only for Editor / Development builds;
    /// shipping players destroy this component on Awake.
    /// </summary>
    public class DevCheats : MonoBehaviour
    {
        public const double DefaultCashGrant = 10000d;
        public const int DefaultStemGrant = 12;
        public const double DefaultRawLogGrant = 25d;
        public const string RawLogResourceId = "raw_log";
        public const string HintText =
            "DEV CHEATS  F5 +$10k  F6 +stems/raw_log  F7 spawn log  F8 free vehicles  F9 spawn vehicle  F10 next vehicle  F11 fly  ` #money/#logs/#spawnlog/#vehicles/#spawnveh/#fly/#help";

        [Header("References")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private SellZone sellZone;
        [SerializeField] private Transform player;
        [SerializeField] private GameObject logPrefab;
        [SerializeField] private TreeDefinition logTreeDefinition;

        [Header("Grants")]
        [SerializeField] private double cashGrant = DefaultCashGrant;
        [SerializeField] private int stemGrant = DefaultStemGrant;
        [SerializeField] private double rawLogGrant = DefaultRawLogGrant;
        [SerializeField] private int spawnLogCount = 3;

        [Header("Vehicles")]
        [SerializeField] private float vehicleSpawnDistance = 7f;

        [Header("Fly Mode")]
        [SerializeField] private float flySpeed = 18f;
        [SerializeField] private float flyBoostMultiplier = 2.5f;

        [Header("UX")]
        [SerializeField] private bool showOnScreenHint = true;

        /// <summary>
        /// True while the F8 / <c>#vehicles</c> toggle is on: the Garage ignores cash, garage tier, player level and stem
        /// requirements when buying vehicles. Always false in shipping players and when the toggle is off.
        /// </summary>
        public static bool VehicleCheatActive
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return _instance != null && _instance._vehicleCheat;
#else
                return false;
#endif
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static DevCheats _instance;
        private bool _vehicleCheat;
        private bool _flyCheat;
        private int _vehicleIndex;
        private bool _consoleOpen;
        private bool _focusConsole;
        private string _consoleBuffer = "#";
        private string _lastResult = string.Empty;
        private float _resultUntil;

        public static DevCheats Instance => _instance;

        private void Awake()
        {
            _instance = this;
            Debug.Log($"[DevCheats] Enabled. {HintText}");
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            if (_consoleOpen)
            {
                return;
            }

            if (_flyCheat)
            {
                TickFlyMode();
            }

            if (GameInput.GetKeyDown(KeyCode.BackQuote))
            {
                OpenConsole();
                return;
            }

            if (GameInput.GetKeyDown(KeyCode.F5))
            {
                GiveCash();
            }
            else if (GameInput.GetKeyDown(KeyCode.F6))
            {
                GiveLogs();
            }
            else if (GameInput.GetKeyDown(KeyCode.F7))
            {
                SpawnLogs();
            }
            else if (GameInput.GetKeyDown(KeyCode.F8))
            {
                SetVehicleCheat(!_vehicleCheat);
            }
            else if (GameInput.GetKeyDown(KeyCode.F9))
            {
                SpawnVehicle();
            }
            else if (GameInput.GetKeyDown(KeyCode.F10))
            {
                CycleVehicle();
            }
            else if (GameInput.GetKeyDown(KeyCode.F11))
            {
                SetFlyCheat(!_flyCheat);
            }
        }

        private void OnGUI()
        {
            if (showOnScreenHint)
            {
                const float pad = 10f;
                Rect hintRect = new Rect(pad, Screen.height - 36f - pad, Screen.width - pad * 2f, 28f);
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(hintRect, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(hintRect, "  " + HintText + VehicleStatusSuffix());
            }

            if (_consoleOpen)
            {
                float width = Mathf.Min(720f, Screen.width - 40f);
                Rect box = new Rect(20f, Screen.height * 0.35f, width, 70f);
                GUI.Box(box, "Dev console  (#money / #logs / #spawnlog / #vehicles / #spawnveh / #fly / #help, Enter run, Esc cancel)");
                GUI.SetNextControlName("DevCheatConsole");
                _consoleBuffer = GUI.TextField(new Rect(box.x + 10f, box.y + 28f, box.width - 20f, 24f), _consoleBuffer);
                if (_focusConsole)
                {
                    GUI.FocusControl("DevCheatConsole");
                    _focusConsole = false;
                }

                Event e = Event.current;
                if (e.type == EventType.KeyDown)
                {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                    {
                        RunConsoleCommand(_consoleBuffer);
                        CloseConsole();
                        e.Use();
                    }
                    else if (e.keyCode == KeyCode.Escape)
                    {
                        CloseConsole();
                        e.Use();
                    }
                }
            }

            if (!string.IsNullOrEmpty(_lastResult) && Time.unscaledTime < _resultUntil)
            {
                GUI.Label(new Rect(20f, Screen.height * 0.35f - 28f, 700f, 24f), _lastResult);
            }
        }

        private void OpenConsole()
        {
            _consoleOpen = true;
            _focusConsole = true;
            _consoleBuffer = "#";
        }

        private void CloseConsole()
        {
            _consoleOpen = false;
            _focusConsole = false;
            _consoleBuffer = "#";
        }

        private void SetResult(string message)
        {
            _lastResult = message;
            _resultUntil = Time.unscaledTime + 3.5f;
            Debug.Log(message);
        }

        /// <summary>F5 / <c>#money [amount]</c> — credits cash through GameManager.</summary>
        public void GiveCash(double? amount = null)
        {
            double grant = amount.HasValue && amount.Value > 0d ? amount.Value : cashGrant;
            if (gameManager == null)
            {
                SetResult("[DevCheats] GameManager missing — cannot add cash.");
                return;
            }

            if (!gameManager.TryAddCurrency(grant, "DEV cheat"))
            {
                SetResult("[DevCheats] TryAddCurrency failed (EconomyManager?).");
                return;
            }

            SetResult($"[DevCheats] +${grant:0} cash (balance ${gameManager.Currency:0}).");
        }

        /// <summary>
        /// F6 / <c>#logs [stems]</c> — SellZone deposit count for garage unlock + raw_log inventory.
        /// </summary>
        public void GiveLogs(int? stemCount = null, double? rawLogAmount = null)
        {
            int stems = stemCount.HasValue && stemCount.Value > 0 ? stemCount.Value : stemGrant;
            double rawLogs = rawLogAmount.HasValue && rawLogAmount.Value > 0d ? rawLogAmount.Value : rawLogGrant;

            if (sellZone != null)
            {
                sellZone.DebugAddLogStems(stems);
            }
            else
            {
                Debug.LogWarning("[DevCheats] SellZone missing — stem deposit skipped.");
            }

            if (gameManager != null)
            {
                gameManager.AddResource(RawLogResourceId, rawLogs);
            }
            else
            {
                Debug.LogWarning("[DevCheats] GameManager missing — raw_log inventory skipped.");
            }

            int deposited = sellZone != null ? sellZone.LogStemsDeposited : 0;
            double inventory = gameManager != null ? gameManager.GetResource(RawLogResourceId) : 0d;
            SetResult($"[DevCheats] +{stems} SellZone stems (total {deposited}), +{rawLogs:0} {RawLogResourceId} (total {inventory:0}).");
        }

        /// <summary>F7 / <c>#spawnlog [count]</c> — spawns physical LogPiece prefabs near the player.</summary>
        public void SpawnLogs(int? count = null)
        {
            int n = count.HasValue && count.Value > 0 ? count.Value : spawnLogCount;
            if (logPrefab == null)
            {
                SetResult("[DevCheats] logPrefab missing — assign TreesAndLogs/Log in the builder.");
                return;
            }

            Vector3 origin = player != null
                ? player.position + player.forward * 1.5f + Vector3.up * 0.6f
                : transform.position + Vector3.forward * 2f + Vector3.up;

            for (int i = 0; i < n; i++)
            {
                Vector3 offset = new Vector3((i - (n - 1) * 0.5f) * 0.55f, i * 0.05f, 0f);
                GameObject logObject = Instantiate(logPrefab, origin + offset, Quaternion.Euler(0f, i * 25f, 90f));
                LogPiece piece = logObject.GetComponent<LogPiece>();
                if (piece != null && logTreeDefinition != null)
                {
                    piece.Initialize(logTreeDefinition);
                }
            }

            SetResult($"[DevCheats] Spawned {n} log(s) near player.");
        }

        private string VehicleStatusSuffix()
        {
            VehicleDefinitionSO selected = GetSelectedVehicleDefinition();
            string name = selected != null ? selected.vehicleId : "-";
            return $"   [vehicle cheat {(_vehicleCheat ? "ON" : "off")}, F9 -> {name}, fly {(_flyCheat ? "ON" : "off")}]";
        }

        private static VehicleFleetManager ResolveFleet()
        {
            return VehicleFleetManager.Instance != null
                ? VehicleFleetManager.Instance
                : FindFirstObjectByType<VehicleFleetManager>();
        }

        private VehicleDefinitionSO GetSelectedVehicleDefinition()
        {
            VehicleFleetManager fleet = ResolveFleet();
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count == 0)
            {
                return null;
            }

            _vehicleIndex = Mathf.Clamp(_vehicleIndex, 0, fleet.Catalog.Count - 1);
            return fleet.Catalog[_vehicleIndex];
        }

        /// <summary>F8 / <c>#vehicles [on|off]</c> — free Garage purchases (no cash, tier, level or stem requirement).</summary>
        public void SetVehicleCheat(bool enabled)
        {
            _vehicleCheat = enabled;
            VehicleFleetManager fleet = ResolveFleet();
            if (fleet != null)
            {
                fleet.NotifyDevCheatChanged();
            }

            SetResult(enabled
                ? "[DevCheats] Vehicle cheat ON: Garage buys any vehicle for free. F9 spawns, F10 selects."
                : "[DevCheats] Vehicle cheat OFF: normal Garage rules.");
        }

        /// <summary>F10 — selects the next catalog vehicle for F9.</summary>
        public void CycleVehicle()
        {
            VehicleFleetManager fleet = ResolveFleet();
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count == 0)
            {
                SetResult("[DevCheats] VehicleFleetManager / catalog missing.");
                return;
            }

            _vehicleIndex = (_vehicleIndex + 1) % fleet.Catalog.Count;
            VehicleDefinitionSO def = fleet.Catalog[_vehicleIndex];
            SetResult($"[DevCheats] Selected vehicle {_vehicleIndex + 1}/{fleet.Catalog.Count}: {(def != null ? def.vehicleId : "null")}");
        }

        /// <summary>F9 / <c>#spawnveh [id|index]</c> — spawns a vehicle (no gating, no cost) in front of the player and adds it to the fleet.</summary>
        public void SpawnVehicle(string idOrIndex = null)
        {
            VehicleFleetManager fleet = ResolveFleet();
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count == 0)
            {
                SetResult("[DevCheats] VehicleFleetManager / catalog missing.");
                return;
            }

            VehicleDefinitionSO def = null;
            if (!string.IsNullOrWhiteSpace(idOrIndex))
            {
                def = fleet.FindDefinition(idOrIndex.Trim());
                if (def == null && int.TryParse(idOrIndex, out int oneBased) && oneBased >= 1 && oneBased <= fleet.Catalog.Count)
                {
                    def = fleet.Catalog[oneBased - 1];
                    _vehicleIndex = oneBased - 1;
                }

                if (def == null)
                {
                    SetResult($"[DevCheats] Unknown vehicle '{idOrIndex}'. Try #vehicleids");
                    return;
                }
            }
            else
            {
                def = GetSelectedVehicleDefinition();
            }

            if (def == null)
            {
                SetResult("[DevCheats] No vehicle selected.");
                return;
            }

            Transform anchor = player;
            if (anchor == null)
            {
                Camera cam = Camera.main;
                anchor = cam != null ? cam.transform : transform;
            }

            Vector3 flatForward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 0.0001f)
            {
                flatForward = Vector3.forward;
            }

            flatForward.Normalize();
            Vector3 position = anchor.position + flatForward * vehicleSpawnDistance;
            if (Physics.Raycast(position + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
            {
                position = hit.point;
            }

            position += Vector3.up * 0.75f;
            FleetVehicle spawned = fleet.SpawnVehicle(def, position, Quaternion.LookRotation(flatForward, Vector3.up), null);
            SetResult(spawned != null
                ? $"[DevCheats] Spawned vehicle '{def.vehicleId}' ahead of player."
                : $"[DevCheats] Spawn failed for '{def.vehicleId}' (vehiclePrefab missing?).");
        }

        /// <summary>F11 / <c>#fly [on|off]</c> — toggles a fast spectator fly mode for scene traversal.</summary>
        public void SetFlyCheat(bool enabled)
        {
            if (_flyCheat == enabled)
            {
                SetResult(enabled
                    ? "[DevCheats] Fly mode already ON."
                    : "[DevCheats] Fly mode already OFF.");
                return;
            }

            _flyCheat = enabled;
            FirstPersonController controller = ResolvePlayerController();
            if (controller != null)
            {
                controller.SetMotorSuppressed(enabled);
            }

            SetResult(enabled
                ? "[DevCheats] Fly mode ON: WASD move, Space up, Ctrl down, Shift boost, F11 off."
                : "[DevCheats] Fly mode OFF: normal player movement restored.");
        }

        private void TickFlyMode()
        {
            Transform anchor = ResolvePlayerTransform();
            if (anchor == null)
            {
                return;
            }

            Vector2 move = GameInput.MoveAxis;
            Transform look = Camera.main != null ? Camera.main.transform : anchor;
            Vector3 forward = Vector3.ProjectOnPlane(look.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up);
            }

            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }

            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            float up = 0f;
            if (GameInput.GetKey(KeyCode.Space))
            {
                up += 1f;
            }

            if (GameInput.GetKey(KeyCode.LeftControl) || GameInput.GetKey(KeyCode.RightControl))
            {
                up -= 1f;
            }

            Vector3 delta = forward * move.y + right * move.x + Vector3.up * up;
            if (delta.sqrMagnitude > 1f)
            {
                delta.Normalize();
            }

            float speed = flySpeed;
            if (GameInput.GetKey(KeyCode.LeftShift) || GameInput.GetKey(KeyCode.RightShift))
            {
                speed *= Mathf.Max(1f, flyBoostMultiplier);
            }

            anchor.position += delta * speed * Time.deltaTime;
        }

        private Transform ResolvePlayerTransform()
        {
            if (player != null)
            {
                return player;
            }

            FirstPersonController controller = ResolvePlayerController();
            if (controller != null)
            {
                player = controller.transform;
                return player;
            }

            return transform;
        }

        private FirstPersonController ResolvePlayerController()
        {
            Transform anchor = player;
            if (anchor != null)
            {
                FirstPersonController fromPlayer = anchor.GetComponent<FirstPersonController>();
                if (fromPlayer != null)
                {
                    return fromPlayer;
                }
            }

            return FindFirstObjectByType<FirstPersonController>();
        }

        private void ListVehicleIds()
        {
            VehicleFleetManager fleet = ResolveFleet();
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count == 0)
            {
                SetResult("[DevCheats] VehicleFleetManager / catalog missing.");
                return;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder("[DevCheats] Vehicle ids: ");
            for (int i = 0; i < fleet.Catalog.Count; i++)
            {
                if (fleet.Catalog[i] == null)
                {
                    continue;
                }

                sb.Append(i + 1).Append('=').Append(fleet.Catalog[i].vehicleId);
                if (i < fleet.Catalog.Count - 1)
                {
                    sb.Append(", ");
                }
            }

            SetResult(sb.ToString());
        }

        public void RunConsoleCommand(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("#"))
            {
                trimmed = trimmed.Substring(1).Trim();
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                SetResult("[DevCheats] Empty command. Try #help");
                return;
            }

            string[] parts = trimmed.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts[0].ToLowerInvariant();

            switch (cmd)
            {
                case "help":
                case "?":
                    SetResult("[DevCheats] #money [amt] | #logs [stems] | #spawnlog [n] | #vehicles [on|off] | #spawnveh [id|n] | #fly [on|off] | #vehicleids | F5-F11");
                    break;
                case "money":
                case "cash":
                {
                    double amt = cashGrant;
                    if (parts.Length > 1 && double.TryParse(parts[1], out double parsed) && parsed > 0d)
                    {
                        amt = parsed;
                    }

                    GiveCash(amt);
                    break;
                }
                case "logs":
                case "stems":
                {
                    int stems = stemGrant;
                    if (parts.Length > 1 && int.TryParse(parts[1], out int parsed) && parsed > 0)
                    {
                        stems = parsed;
                    }

                    GiveLogs(stems);
                    break;
                }
                case "spawnlog":
                case "spawn":
                {
                    int n = spawnLogCount;
                    if (parts.Length > 1 && int.TryParse(parts[1], out int parsed) && parsed > 0)
                    {
                        n = parsed;
                    }

                    SpawnLogs(n);
                    break;
                }
                case "vehicles":
                case "freevehicles":
                {
                    bool enable = !_vehicleCheat;
                    if (parts.Length > 1)
                    {
                        string arg = parts[1].ToLowerInvariant();
                        if (arg == "on" || arg == "1" || arg == "true")
                        {
                            enable = true;
                        }
                        else if (arg == "off" || arg == "0" || arg == "false")
                        {
                            enable = false;
                        }
                    }

                    SetVehicleCheat(enable);
                    break;
                }
                case "spawnveh":
                case "spawnvehicle":
                    SpawnVehicle(parts.Length > 1 ? parts[1] : null);
                    break;
                case "fly":
                {
                    bool enable = !_flyCheat;
                    if (parts.Length > 1)
                    {
                        string arg = parts[1].ToLowerInvariant();
                        if (arg == "on" || arg == "1" || arg == "true")
                        {
                            enable = true;
                        }
                        else if (arg == "off" || arg == "0" || arg == "false")
                        {
                            enable = false;
                        }
                    }

                    SetFlyCheat(enable);
                    break;
                }
                case "vehicleids":
                    ListVehicleIds();
                    break;
                default:
                    SetResult($"[DevCheats] Unknown command '{cmd}'. Try #help");
                    break;
            }
        }
#else
        private void Awake()
        {
            Destroy(this);
        }
#endif
    }
}
