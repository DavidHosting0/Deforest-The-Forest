using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.Tools;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.UI;
using DeforestTheForest.World;

namespace DeforestTheForest.Core
{
    [Serializable]
    public class SaveSlotData
    {
        public int schemaVersion = SaveSystem.CurrentSchemaVersion;
        public int slotIndex = 1;
        public long savedUtcTicks;
        public string savedIsoUtc = string.Empty;
        public float playTimeSeconds;

        // Economy & Progression
        public double currentMoney;
        public double lifetimeEarned;
        public int totalItemsSold;
        public int level = 1;
        public double xp;
        public double lifetimeXp;
        public List<SavedResourceEntry> resources = new List<SavedResourceEntry>();

        // Upgrades & Tools
        public List<SavedUpgradeEntry> upgrades = new List<SavedUpgradeEntry>();
        public List<string> unlockedToolIds = new List<string>();
        public int activeToolIndex;

        // Forest & 100k Trees
        public int treesFelled;
        public int logsBucked;
        public int zonesUnlocked = 1;
        public int[] felledTerrainIndices = Array.Empty<int>();

        // Player Transform
        public bool hasPlayerTransform;
        public float playerPosX;
        public float playerPosY;
        public float playerPosZ;
        public float playerYaw;
        public float playerPitch;

        // Extensible section for Camp Shop / Vehicles / Machines without breaking schema
        public string campShopJson = string.Empty;
        public List<SavedKeyValueEntry> customState = new List<SavedKeyValueEntry>();
    }

    [Serializable]
    public struct SavedResourceEntry
    {
        public string id;
        public double amount;
    }

    [Serializable]
    public struct SavedUpgradeEntry
    {
        public string id;
        public int level;
    }

    [Serializable]
    public struct SavedKeyValueEntry
    {
        public string key;
        public string value;
    }

    public struct SaveSlotSummary
    {
        public int SlotIndex;
        public bool Exists;
        public double Money;
        public int Level;
        public int TreesFelled;
        public float PlayTimeSeconds;
        public long SavedUtcTicks;
        public string LastSavedDisplay;
    }

    /// <summary>
    /// Multi-slot atomic JSON save/load & autosave system with .bak recovery.
    /// Stores up to 3 independent slots under persistentDataPath/saves/.
    /// </summary>
    public class SaveSystem : MonoBehaviour
    {
        public const int CurrentSchemaVersion = 1;
        public const int SlotCount = 3;

        [Header("References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private UpgradeManager upgradeManager;
        [SerializeField] private ToolController toolController;
        [SerializeField] private ForestZoneStreamer forestZones;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private GameplayHudController hudController;

        [Header("Autosave")]
        [SerializeField] private float autosaveIntervalSeconds = 45f;
        [SerializeField] private float eventSaveDebounceSeconds = 1.5f;
        [SerializeField] private int felledBatchThreshold = 5;

        private readonly Dictionary<string, string> _customState = new Dictionary<string, string>(StringComparer.Ordinal);
        private string _campShopJson = string.Empty;
        private Vector3 _defaultSpawnPosition;
        private float _defaultSpawnYaw;
        private bool _capturedDefaultSpawn;

        private int _activeSlot = -1;
        private bool _sessionActive;
        private float _playTimeSeconds;
        private float _autosaveTimer;
        private float _pendingEventSaveTimer = -1f;
        private int _felledSinceLastSave;
        private string _directoryOverride;

        public int ActiveSlot => _activeSlot;
        public bool IsSessionActive => _sessionActive;
        public float PlayTimeSeconds => _playTimeSeconds;
        public string SavesDirectory => !string.IsNullOrEmpty(_directoryOverride)
            ? _directoryOverride
            : Path.Combine(Application.persistentDataPath, "saves");

        public event Action OnSaveStarted;
        public event Action OnSaveCompleted;
        public event Action OnLoadCompleted;

        public void SetDirectoryOverride(string absoluteDirectory)
        {
            _directoryOverride = absoluteDirectory;
        }

        public void BindRuntimeReferences(
            EconomyManager economy,
            GameManager gm,
            UpgradeManager upgrades,
            ToolController tools,
            ForestZoneStreamer forest,
            FirstPersonController player,
            GameplayHudController hud)
        {
            economyManager = economy;
            gameManager = gm;
            upgradeManager = upgrades;
            toolController = tools;
            forestZones = forest;
            playerController = player;
            hudController = hud;
        }

        public void SetCustomState(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            _customState[key] = value ?? string.Empty;
        }

        public string GetCustomState(string key, string fallback = "")
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            return _customState.TryGetValue(key, out string val) ? val : fallback;
        }

        public void SetCampShopJson(string json) => _campShopJson = json ?? string.Empty;
        public string GetCampShopJson() => _campShopJson;

        private void Awake()
        {
            CaptureDefaultSpawn();
        }

        private void OnEnable()
        {
            SubscribeGameplayEvents(true);
        }

        private void OnDisable()
        {
            SubscribeGameplayEvents(false);
        }

        private void Start()
        {
            CaptureDefaultSpawn();
        }

        private void Update()
        {
            if (!_sessionActive || _activeSlot < 1)
            {
                return;
            }

            float dt = Time.deltaTime;
            _playTimeSeconds += dt;

            _autosaveTimer -= dt;
            if (_autosaveTimer <= 0f)
            {
                _autosaveTimer = Mathf.Max(15f, autosaveIntervalSeconds);
                SaveActiveSlot("periodic");
                return;
            }

            if (_pendingEventSaveTimer > 0f)
            {
                _pendingEventSaveTimer -= dt;
                if (_pendingEventSaveTimer <= 0f)
                {
                    _pendingEventSaveTimer = -1f;
                    SaveActiveSlot("event");
                }
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus && _sessionActive && _activeSlot >= 1)
            {
                SaveActiveSlot("pause");
            }
        }

        private void OnApplicationQuit()
        {
            if (_sessionActive && _activeSlot >= 1)
            {
                SaveActiveSlot("quit");
            }
        }

        public void StartNewGameInSlot(int slotIndex)
        {
            int slot = ClampSlot(slotIndex);
            CaptureDefaultSpawn();

            _activeSlot = slot;
            _playTimeSeconds = 0f;
            _felledSinceLastSave = 0;
            _pendingEventSaveTimer = -1f;
            _autosaveTimer = Mathf.Max(15f, autosaveIntervalSeconds);
            _customState.Clear();
            _campShopJson = string.Empty;

            if (economyManager != null) economyManager.ApplyLoadedState(0d, 0d, 0);
            if (gameManager != null) gameManager.ResetToNewGame();
            if (upgradeManager != null) upgradeManager.ResetToNewGame();
            if (toolController != null) toolController.ApplyLoadedToolSelection(0);
            if (forestZones != null) forestZones.ApplyLoadedState(Array.Empty<int>(), 0, 0);
            if (ResourceNodeStreamer.Instance != null) ResourceNodeStreamer.Instance.ApplyLoadedBits(null);
            if (TerrainWearSystem.Instance != null) TerrainWearSystem.Instance.ResetAll();
            if (WorldFogOfWarSystem.Instance != null) WorldFogOfWarSystem.Instance.ResetAll();
            RiverBridgeSite.ResetAll();
            if (playerController != null && _capturedDefaultSpawn)
            {
                playerController.TeleportTo(_defaultSpawnPosition, _defaultSpawnYaw, 0f);
            }

            _sessionActive = true;
            SaveSlot(slot, "new_game");
        }

        public bool LoadGameFromSlot(int slotIndex)
        {
            int slot = ClampSlot(slotIndex);
            if (!TryReadSlot(slot, out SaveSlotData data))
            {
                return false;
            }

            ApplyDataToScene(data);
            _activeSlot = slot;
            _playTimeSeconds = Mathf.Max(0f, data.playTimeSeconds);
            _felledSinceLastSave = 0;
            _pendingEventSaveTimer = -1f;
            _autosaveTimer = Mathf.Max(15f, autosaveIntervalSeconds);
            _sessionActive = true;

            OnLoadCompleted?.Invoke();
            return true;
        }

        public bool SaveActiveSlot(string reason = "manual")
        {
            if (_activeSlot < 1 || _activeSlot > SlotCount)
            {
                return false;
            }

            return SaveSlot(_activeSlot, reason);
        }

        public bool SaveSlot(int slotIndex, string reason = "manual")
        {
            int slot = ClampSlot(slotIndex);
            OnSaveStarted?.Invoke();
            if (hudController != null)
            {
                hudController.ShowSavingIndicator(true);
            }

            SaveSlotData data = CaptureSceneData(slot);
            bool ok = WriteSlotAtomic(slot, data);
            if (ok)
            {
                _felledSinceLastSave = 0;
                _pendingEventSaveTimer = -1f;
                _autosaveTimer = Mathf.Max(15f, autosaveIntervalSeconds);
            }

            if (hudController != null)
            {
                hudController.ShowSavingIndicator(false);
            }

            OnSaveCompleted?.Invoke();
            return ok;
        }

        public bool DeleteSlot(int slotIndex)
        {
            int slot = ClampSlot(slotIndex);
            string mainPath = GetSlotPath(slot);
            string bakPath = mainPath + ".bak";
            string tmpPath = mainPath + ".tmp";
            bool deleted = false;

            try
            {
                if (File.Exists(mainPath)) { File.Delete(mainPath); deleted = true; }
                if (File.Exists(bakPath)) { File.Delete(bakPath); deleted = true; }
                if (File.Exists(tmpPath)) { File.Delete(tmpPath); }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveSystem] Failed deleting slot {slot}: {ex.Message}");
            }

            if (_activeSlot == slot)
            {
                _activeSlot = -1;
                _sessionActive = false;
            }

            return deleted;
        }

        public SaveSlotSummary GetSlotSummary(int slotIndex)
        {
            int slot = ClampSlot(slotIndex);
            if (!TryReadSlot(slot, out SaveSlotData data))
            {
                return new SaveSlotSummary { SlotIndex = slot, Exists = false };
            }

            string displayTime = "Unknown";
            if (data.savedUtcTicks > 0)
            {
                DateTime local = new DateTime(data.savedUtcTicks, DateTimeKind.Utc).ToLocalTime();
                displayTime = local.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
            }

            return new SaveSlotSummary
            {
                SlotIndex = slot,
                Exists = true,
                Money = data.currentMoney,
                Level = Math.Max(1, data.level),
                TreesFelled = Math.Max(0, data.treesFelled),
                PlayTimeSeconds = Math.Max(0f, data.playTimeSeconds),
                SavedUtcTicks = data.savedUtcTicks,
                LastSavedDisplay = displayTime
            };
        }

        public int GetLatestSlotIndex()
        {
            int bestSlot = -1;
            long bestTicks = -1;
            for (int i = 1; i <= SlotCount; i++)
            {
                SaveSlotSummary summary = GetSlotSummary(i);
                if (summary.Exists && summary.SavedUtcTicks > bestTicks)
                {
                    bestTicks = summary.SavedUtcTicks;
                    bestSlot = i;
                }
            }

            return bestSlot;
        }

        public bool HasAnySave() => GetLatestSlotIndex() > 0;

        /// <summary>Legacy compatibility entrypoints.</summary>
        public void SaveOffline() => SaveActiveSlot("legacy");
        public void LoadOffline()
        {
            int latest = GetLatestSlotIndex();
            if (latest > 0) LoadGameFromSlot(latest);
        }

        public void ClearOfflineSave()
        {
            for (int i = 1; i <= SlotCount; i++) DeleteSlot(i);
        }

        public string GetSlotPath(int slotIndex)
        {
            return Path.Combine(SavesDirectory, $"slot_{ClampSlot(slotIndex)}.json");
        }

        public SaveSlotData CaptureSceneData(int slotIndex)
        {
            DateTime utcNow = DateTime.UtcNow;
            SaveSlotData data = new SaveSlotData
            {
                schemaVersion = CurrentSchemaVersion,
                slotIndex = ClampSlot(slotIndex),
                savedUtcTicks = utcNow.Ticks,
                savedIsoUtc = utcNow.ToString("o", CultureInfo.InvariantCulture),
                playTimeSeconds = _playTimeSeconds,
                campShopJson = _campShopJson
            };

            if (economyManager != null)
            {
                data.currentMoney = economyManager.CurrentMoney;
                data.lifetimeEarned = economyManager.LifetimeEarned;
                data.totalItemsSold = economyManager.TotalItemsSold;
            }

            if (gameManager != null)
            {
                data.level = gameManager.Level;
                data.xp = gameManager.Xp;
                data.lifetimeXp = gameManager.LifetimeXp;
                foreach (KeyValuePair<string, double> pair in gameManager.Resources)
                {
                    data.resources.Add(new SavedResourceEntry { id = pair.Key, amount = pair.Value });
                }
            }

            if (upgradeManager != null)
            {
                Dictionary<string, int> levels = upgradeManager.GetSerializedLevels();
                foreach (KeyValuePair<string, int> kvp in levels)
                {
                    data.upgrades.Add(new SavedUpgradeEntry { id = kvp.Key, level = kvp.Value });
                }
            }

            if (toolController != null)
            {
                data.unlockedToolIds = toolController.GetUnlockedToolIds();
                data.activeToolIndex = Mathf.Max(0, toolController.ActiveToolIndex);
            }

            if (forestZones != null)
            {
                data.treesFelled = forestZones.TreesFelled;
                data.logsBucked = forestZones.LogsBuckled;
                data.zonesUnlocked = forestZones.ZonesUnlocked;
                data.felledTerrainIndices = forestZones.GetFelledTerrainIndices();
            }

            if (playerController != null)
            {
                Vector3 pos = playerController.transform.position;
                data.hasPlayerTransform = true;
                data.playerPosX = pos.x;
                data.playerPosY = pos.y;
                data.playerPosZ = pos.z;
                data.playerYaw = playerController.transform.eulerAngles.y;
                data.playerPitch = playerController.Pitch;
            }

            if (ResourceNodeStreamer.Instance != null)
            {
                _customState["world_nodes_v1"] = ResourceNodeStreamer.Instance.ExportStateBase64();
            }

            if (TerrainWearSystem.Instance != null)
            {
                _customState[TerrainWearSystem.SaveKey] = TerrainWearSystem.Instance.ExportState();
            }

            if (WorldFogOfWarSystem.Instance != null)
            {
                _customState[WorldFogOfWarSystem.SaveKey] = WorldFogOfWarSystem.Instance.ExportState();
            }

            _customState[RiverBridgeSite.SaveKey] = RiverBridgeSite.ExportState();

            foreach (KeyValuePair<string, string> pair in _customState)
            {
                data.customState.Add(new SavedKeyValueEntry { key = pair.Key, value = pair.Value });
            }

            return data;
        }

        public void ApplyDataToScene(SaveSlotData data)
        {
            if (data == null)
            {
                return;
            }

            _campShopJson = data.campShopJson ?? string.Empty;
            _customState.Clear();
            if (data.customState != null)
            {
                for (int i = 0; i < data.customState.Count; i++)
                {
                    if (!string.IsNullOrEmpty(data.customState[i].key))
                    {
                        _customState[data.customState[i].key] = data.customState[i].value ?? string.Empty;
                    }
                }
            }

            if (economyManager != null)
            {
                economyManager.ApplyLoadedState(data.currentMoney, data.lifetimeEarned, data.totalItemsSold);
            }

            if (gameManager != null)
            {
                List<GameManager.ResourceAmount> resList = new List<GameManager.ResourceAmount>();
                if (data.resources != null)
                {
                    for (int i = 0; i < data.resources.Count; i++)
                    {
                        resList.Add(new GameManager.ResourceAmount
                        {
                            resourceId = data.resources[i].id,
                            amount = data.resources[i].amount
                        });
                    }
                }

                gameManager.ApplyLoadedState(Math.Max(1, data.level), data.xp, data.lifetimeXp, resList);
            }

            if (upgradeManager != null)
            {
                Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.Ordinal);
                if (data.upgrades != null)
                {
                    for (int i = 0; i < data.upgrades.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(data.upgrades[i].id))
                        {
                            map[data.upgrades[i].id] = data.upgrades[i].level;
                        }
                    }
                }

                upgradeManager.ApplyLoadedLevels(map);
            }

            if (toolController != null)
            {
                toolController.ApplyLoadedToolSelection(data.activeToolIndex);
            }

            if (forestZones != null)
            {
                forestZones.ApplyLoadedState(data.felledTerrainIndices ?? Array.Empty<int>(), data.treesFelled, data.logsBucked);
            }

            if (ResourceNodeStreamer.Instance != null)
            {
                _customState.TryGetValue("world_nodes_v1", out string nodesPayload);
                ResourceNodeStreamer.Instance.ApplyStateBase64(nodesPayload ?? string.Empty);
            }

            if (TerrainWearSystem.Instance != null)
            {
                if (_customState.TryGetValue(TerrainWearSystem.SaveKey, out string trailsPayload) && !string.IsNullOrEmpty(trailsPayload))
                {
                    TerrainWearSystem.Instance.ImportState(trailsPayload);
                }
                else
                {
                    TerrainWearSystem.Instance.ResetAll();
                }
            }

            if (WorldFogOfWarSystem.Instance != null)
            {
                if (_customState.TryGetValue(WorldFogOfWarSystem.SaveKey, out string fogPayload) && !string.IsNullOrEmpty(fogPayload))
                {
                    WorldFogOfWarSystem.Instance.ImportState(fogPayload);
                }
                else
                {
                    WorldFogOfWarSystem.Instance.ResetAll();
                }
            }

            _customState.TryGetValue(RiverBridgeSite.SaveKey, out string bridgesPayload);
            RiverBridgeSite.ImportState(bridgesPayload ?? string.Empty);

            if (playerController != null && data.hasPlayerTransform)
            {
                playerController.TeleportTo(
                    new Vector3(data.playerPosX, data.playerPosY, data.playerPosZ),
                    data.playerYaw,
                    data.playerPitch);
            }
        }

        private bool WriteSlotAtomic(int slotIndex, SaveSlotData data)
        {
            string mainPath = GetSlotPath(slotIndex);
            string bakPath = mainPath + ".bak";
            string tmpPath = mainPath + ".tmp";

            try
            {
                Directory.CreateDirectory(SavesDirectory);
                string json = JsonUtility.ToJson(data, false);
                if (string.IsNullOrEmpty(json))
                {
                    return false;
                }

                File.WriteAllText(tmpPath, json, Encoding.UTF8);

                if (File.Exists(mainPath))
                {
                    File.Copy(mainPath, bakPath, true);
                    File.Delete(mainPath);
                }

                File.Move(tmpPath, mainPath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveSystem] Atomic write failed for slot {slotIndex}: {ex.Message}");
                return false;
            }
        }

        public bool TryReadSlot(int slotIndex, out SaveSlotData data)
        {
            string mainPath = GetSlotPath(slotIndex);
            string bakPath = mainPath + ".bak";

            if (TryDeserializeFile(mainPath, out data))
            {
                return true;
            }

            if (TryDeserializeFile(bakPath, out data))
            {
                Debug.LogWarning($"[SaveSystem] Slot {slotIndex} primary save was missing or corrupted; recovered from .bak backup.");
                try
                {
                    File.Copy(bakPath, mainPath, true);
                }
                catch
                {
                    // Recovery data is still valid in memory.
                }

                return true;
            }

            data = null;
            return false;
        }

        private static bool TryDeserializeFile(string path, out SaveSlotData data)
        {
            data = null;
            if (!File.Exists(path))
            {
                return false;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json) || json[0] != '{')
                {
                    return false;
                }

                SaveSlotData parsed = JsonUtility.FromJson<SaveSlotData>(json);
                if (parsed == null || parsed.schemaVersion <= 0)
                {
                    return false;
                }

                data = parsed;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void CaptureDefaultSpawn()
        {
            if (_capturedDefaultSpawn || playerController == null)
            {
                return;
            }

            _defaultSpawnPosition = playerController.transform.position;
            _defaultSpawnYaw = playerController.transform.eulerAngles.y;
            _capturedDefaultSpawn = true;
        }

        private void SubscribeGameplayEvents(bool subscribe)
        {
            if (economyManager != null)
            {
                if (subscribe) economyManager.OnSaleFeedback += HandleSaleTriggered;
                else economyManager.OnSaleFeedback -= HandleSaleTriggered;
            }

            if (upgradeManager != null)
            {
                if (subscribe) upgradeManager.OnUpgradePurchased += HandleUpgradeTriggered;
                else upgradeManager.OnUpgradePurchased -= HandleUpgradeTriggered;
            }

            if (gameManager != null)
            {
                if (subscribe) gameManager.OnLevelChanged += HandleLevelTriggered;
                else gameManager.OnLevelChanged -= HandleLevelTriggered;
            }

            if (forestZones != null)
            {
                if (subscribe) forestZones.OnFelledCountChanged += HandleFelledTriggered;
                else forestZones.OnFelledCountChanged -= HandleFelledTriggered;
            }

            if (subscribe)
            {
                HarvestableNode.AnyNodeHarvested += HandleNodeHarvested;
                RiverBridgeSite.OnBridgeBuilt += HandleBridgeBuilt;
            }
            else
            {
                HarvestableNode.AnyNodeHarvested -= HandleNodeHarvested;
                RiverBridgeSite.OnBridgeBuilt -= HandleBridgeBuilt;
            }
        }

        private void HandleNodeHarvested(HarvestableNode node) => RequestEventSave();
        private void HandleBridgeBuilt(RiverBridgeSite site) => RequestEventSave();

        private void HandleSaleTriggered(string itemName, double amount, Vector3 pos) => RequestEventSave();
        private void HandleUpgradeTriggered(UpgradeDefinition def, int newLevel) => RequestEventSave();
        private void HandleLevelTriggered(int newLevel)
        {
            if (_sessionActive) RequestEventSave();
        }

        private void HandleFelledTriggered(int totalFelled)
        {
            if (!_sessionActive) return;
            _felledSinceLastSave++;
            if (_felledSinceLastSave >= Mathf.Max(1, felledBatchThreshold))
            {
                SaveActiveSlot("felled_batch");
            }
            else
            {
                RequestEventSave(2.2f);
            }
        }

        private void RequestEventSave(float customDelay = -1f)
        {
            if (!_sessionActive || _activeSlot < 1)
            {
                return;
            }

            float delay = customDelay > 0f ? customDelay : Mathf.Max(0.25f, eventSaveDebounceSeconds);
            _pendingEventSaveTimer = _pendingEventSaveTimer < 0f
                ? delay
                : Mathf.Min(_pendingEventSaveTimer, delay);
        }

        private static int ClampSlot(int slotIndex) => Mathf.Clamp(slotIndex, 1, SlotCount);

        public static string FormatPlayTime(float seconds)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int hours = total / 3600;
            int mins = (total % 3600) / 60;
            int secs = total % 60;
            return hours > 0 ? $"{hours}h {mins:00}m" : $"{mins}m {secs:00}s";
        }
    }
}
