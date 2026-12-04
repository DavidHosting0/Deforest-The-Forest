using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.Core
{
    /// <summary>
    /// Play Mode DEV cheats for cash + logs. Logic compiles only for Editor / Development builds;
    /// shipping players destroy this component on Awake.
    /// </summary>
    public class DevCheats : MonoBehaviour
    {
        public const double DefaultCashGrant = 10000d;
        public const int DefaultStemGrant = 12;
        public const double DefaultRawLogGrant = 25d;
        public const string RawLogResourceId = "raw_log";
        public const string HintText =
            "DEV CHEATS  F5 +$10k  F6 +stems  F7 spawn log  F8 vehicle cheat  F9 spawn vehicle  ` #help";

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

        [Header("UX")]
        [SerializeField] private bool showOnScreenHint = true;

        /// <summary>
        /// True only after F8 / <c>#vehicles on</c> while this component is alive in an Editor or Development build.
        /// Shipping players always read false, so shop gates stay unchanged.
        /// </summary>
        public static bool VehicleBypassActive
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return _vehicleBypass && _instance != null;
#else
                return false;
#endif
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static DevCheats _instance;
        private bool _consoleOpen;
        private bool _focusConsole;
        private string _consoleBuffer = "#";
        private string _lastResult = string.Empty;
        private float _resultUntil;
        private static bool _vehicleBypass;
        private int _spawnCursor;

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
                SetVehicleBypass(!_vehicleBypass);
            }
            else if (GameInput.GetKeyDown(KeyCode.F9))
            {
                SpawnCatalogVehicle(null);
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
                GUI.Label(hintRect, "  " + HintText);
            }

            if (_consoleOpen)
            {
                float width = Mathf.Min(720f, Screen.width - 40f);
                Rect box = new Rect(20f, Screen.height * 0.35f, width, 70f);
                GUI.Box(box, "Dev console  (#money #logs #spawnlog #vehicles #spawnvehicle #help, Enter, Esc)");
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

        /// <summary>F8 / <c>#vehicles on|off</c> — free, ungated vehicle shop while on.</summary>
        public void SetVehicleBypass(bool enabled)
        {
            _vehicleBypass = enabled;
            VehicleFleetManager.Instance?.NotifyDevBypassChanged();
            SetResult(enabled
                ? "[DevCheats] Vehicle cheat ON. Garage/shop ignores Stämme, level, garage tier, and money. F9 or #spawnvehicle [id] spawns."
                : "[DevCheats] Vehicle cheat OFF. Normal trunk, level, tier, and money checks.");
        }

        /// <summary>F9 / <c>#spawnvehicle [id|index]</c> — spawns a catalog vehicle in front of the player. No token cycles the catalog.</summary>
        public void SpawnCatalogVehicle(string token)
        {
            VehicleFleetManager fleet = VehicleFleetManager.Instance;
            if (fleet == null || fleet.Catalog == null || fleet.Catalog.Count == 0)
            {
                SetResult("[DevCheats] No vehicle catalog — VehicleFleetManager missing.");
                return;
            }

            VehicleDefinitionSO def = ResolveCatalogVehicle(fleet, token);
            if (def == null)
            {
                SetResult("[DevCheats] Unknown vehicle '" + token + "'. " + CatalogHint(fleet));
                return;
            }

            Vector3 forward = player != null ? player.forward : transform.forward;
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = Vector3.forward;
            }

            forward.y = 0f;
            forward.Normalize();
            Vector3 origin = player != null ? player.position : transform.position;
            Vector3 position = origin + forward * 8f + Vector3.up * 0.5f;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            FleetVehicle spawned = fleet.SpawnVehicle(def, position, rotation, null);
            if (spawned == null)
            {
                SetResult("[DevCheats] Spawn failed for " + def.vehicleId + " (prefab missing?).");
                return;
            }

            SetResult("[DevCheats] Spawned " + def.GetDisplayName(german: true) + " (" + def.vehicleId + ").");
        }

        private VehicleDefinitionSO ResolveCatalogVehicle(VehicleFleetManager fleet, string token)
        {
            List<VehicleDefinitionSO> defs = ListCatalog(fleet);
            if (defs.Count == 0)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                _spawnCursor = (_spawnCursor % defs.Count + defs.Count) % defs.Count;
                VehicleDefinitionSO next = defs[_spawnCursor];
                _spawnCursor++;
                return next;
            }

            string trimmed = token.Trim();
            if (int.TryParse(trimmed, out int index) && index >= 0 && index < defs.Count)
            {
                _spawnCursor = index + 1;
                return defs[index];
            }

            VehicleDefinitionSO byId = fleet.FindDefinition(trimmed);
            if (byId != null)
            {
                return byId;
            }

            for (int i = 0; i < defs.Count; i++)
            {
                VehicleDefinitionSO def = defs[i];
                if (def.vehicleId.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0
                    || (!string.IsNullOrEmpty(def.displayNameDe) && def.displayNameDe.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrEmpty(def.displayNameEn) && def.displayNameEn.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return def;
                }
            }

            return null;
        }

        private static List<VehicleDefinitionSO> ListCatalog(VehicleFleetManager fleet)
        {
            List<VehicleDefinitionSO> defs = new List<VehicleDefinitionSO>();
            IReadOnlyList<VehicleDefinitionSO> catalog = fleet.Catalog;
            for (int i = 0; i < catalog.Count; i++)
            {
                if (catalog[i] != null)
                {
                    defs.Add(catalog[i]);
                }
            }

            return defs;
        }

        private static string CatalogHint(VehicleFleetManager fleet)
        {
            List<VehicleDefinitionSO> defs = ListCatalog(fleet);
            int shown = Math.Min(defs.Count, 8);
            string[] ids = new string[shown];
            for (int i = 0; i < shown; i++)
            {
                ids[i] = i + ":" + defs[i].vehicleId;
            }

            string extra = defs.Count > shown ? " …" : string.Empty;
            return "Try #spawnvehicle 0 or an id (" + string.Join(", ", ids) + extra + ").";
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
                    SetResult("[DevCheats] F5 #money  F6 #logs  F7 #spawnlog  F8 #vehicles on|off  F9 #spawnvehicle [id]");
                    break;
                case "vehicles":
                case "vehiclecheat":
                {
                    bool enable = !_vehicleBypass;
                    if (parts.Length > 1)
                    {
                        string flag = parts[1].ToLowerInvariant();
                        if (flag == "on" || flag == "1" || flag == "true")
                        {
                            enable = true;
                        }
                        else if (flag == "off" || flag == "0" || flag == "false")
                        {
                            enable = false;
                        }
                    }

                    SetVehicleBypass(enable);
                    break;
                }
                case "spawnvehicle":
                case "spawnveh":
                    SpawnCatalogVehicle(parts.Length > 1 ? string.Join(" ", parts, 1, parts.Length - 1) : null);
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
