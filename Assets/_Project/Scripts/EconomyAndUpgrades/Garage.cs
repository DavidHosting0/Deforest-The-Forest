using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.Machines;
using DeforestTheForest.Tools;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>
    /// World-space garage terminal. Unlocks after depositing enough log stems into a linked <see cref="SellZone"/>,
    /// then sells transport and tree-fell vehicles via the shared camp-shop UI.
    /// </summary>
    public class Garage : MonoBehaviour, IInteractable, IOfferShop
    {
        public const int DefaultUnlockLogStemThreshold = 12;

        [Header("Unlock")]
        [Tooltip("Log stems that must be sold/deposited into the linked SellZone before the garage opens.")]
        [Min(1)]
        [SerializeField] private int unlockLogStemThreshold = DefaultUnlockLogStemThreshold;
        [SerializeField] private SellZone sellZone;

        [Header("Offers")]
        [SerializeField] private List<ShopOfferDefinition> offers = new List<ShopOfferDefinition>();

        [Header("References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private ToolController toolController;
        [SerializeField] private Transform vehicleSpawnPoint;
        [SerializeField] private GameObject defaultVehiclePrefab;

        [Header("UI")]
        [SerializeField] private MonoBehaviour shopUiBehaviour;

        [Header("Prompt")]
        [SerializeField] private string lockedPromptFormat = "[E] Garage locked ({0}/{1} stems)";
        [SerializeField] private string unlockedPrompt = "[E] Open Garage";
        [SerializeField] private string shopTitle = "Garage";

        [Header("Visuals")]
        [SerializeField] private GameObject lockedVisual;
        [SerializeField] private GameObject unlockedVisual;
        [SerializeField] private MonoBehaviour progressLabelBehaviour;

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition purchaseCue;
        [SerializeField] private AudioCueDefinition purchaseFailedCue;
        [SerializeField] private AudioCueDefinition unlockCue;

        private readonly Dictionary<ShopOfferDefinition, int> _ownedCounts = new Dictionary<ShopOfferDefinition, int>();
        private ICampShopUi _shopUi;
        private IGarageProgressLabel _progressLabel;
        private bool _wasUnlocked;

        public string ShopTitle => shopTitle;
        public IReadOnlyList<ShopOfferDefinition> Offers => offers;
        public int UnlockLogStemThreshold => unlockLogStemThreshold;
        public int DepositedLogStems => sellZone != null ? sellZone.LogStemsDeposited : 0;
        public bool IsUnlocked => DepositedLogStems >= unlockLogStemThreshold;

        public string InteractionPrompt
        {
            get
            {
                if (IsUnlocked)
                {
                    return unlockedPrompt;
                }

                return string.Format(lockedPromptFormat, DepositedLogStems, unlockLogStemThreshold);
            }
        }

        public event Action<ShopOfferDefinition, int> OnOfferPurchased;
        public event Action Opened;
        public event Action Closed;
        public event Action Unlocked;

        private void Awake()
        {
            _shopUi = shopUiBehaviour as ICampShopUi;
            _progressLabel = progressLabelBehaviour as IGarageProgressLabel;
            for (int i = 0; i < offers.Count; i++)
            {
                ShopOfferDefinition offer = offers[i];
                if (offer != null && !_ownedCounts.ContainsKey(offer))
                {
                    _ownedCounts[offer] = 0;
                }
            }

            _wasUnlocked = IsUnlocked;
            RefreshVisuals();
        }

        private void OnEnable()
        {
            if (sellZone != null)
            {
                sellZone.OnLogStemDeposited += HandleLogStemDeposited;
            }
        }

        private void OnDisable()
        {
            if (sellZone != null)
            {
                sellZone.OnLogStemDeposited -= HandleLogStemDeposited;
            }
        }

        private void Start()
        {
            RefreshVisuals();
        }

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!IsUnlocked)
            {
                RefreshVisuals();
                return;
            }

            OpenShop();
        }

        public void OpenShop()
        {
            if (!IsUnlocked)
            {
                return;
            }

            if (_shopUi == null)
            {
                _shopUi = shopUiBehaviour as ICampShopUi;
            }

            _shopUi?.OpenFromShop(this);
            Opened?.Invoke();
        }

        public void NotifyClosed()
        {
            Closed?.Invoke();
        }

        public int GetOwnedCount(ShopOfferDefinition offer)
        {
            if (offer == null)
            {
                return 0;
            }

            return _ownedCounts.TryGetValue(offer, out int count) ? count : 0;
        }

        public bool IsSoldOut(ShopOfferDefinition offer)
        {
            if (offer == null)
            {
                return true;
            }

            if (offer.OfferKind == ShopOfferKind.Tool &&
                offer.UnlockTool != null &&
                toolController != null &&
                toolController.OwnsTool(offer.UnlockTool))
            {
                return true;
            }

            if (offer.MaxPurchases <= 0)
            {
                return false;
            }

            return GetOwnedCount(offer) >= offer.MaxPurchases;
        }

        public double GetNextCost(ShopOfferDefinition offer)
        {
            if (offer == null)
            {
                return 0d;
            }

            return offer.GetCostForOwnedCount(GetOwnedCount(offer));
        }

        public bool CanPurchase(ShopOfferDefinition offer)
        {
            if (!IsUnlocked || offer == null || economyManager == null || IsSoldOut(offer))
            {
                return false;
            }

            if (offer.OfferKind == ShopOfferKind.Tool)
            {
                if (offer.UnlockTool == null)
                {
                    return false;
                }

                if (toolController != null && toolController.OwnsTool(offer.UnlockTool))
                {
                    return false;
                }
            }
            else if (offer.OfferKind == ShopOfferKind.Vehicle && offer.UnlockVehicle == null)
            {
                return false;
            }

            return economyManager.CanAfford(GetNextCost(offer));
        }

        public bool TryPurchase(ShopOfferDefinition offer)
        {
            if (!CanPurchase(offer))
            {
                if (audioChannel != null && purchaseFailedCue != null)
                {
                    audioChannel.RaisePlay2D(purchaseFailedCue);
                }
                return false;
            }

            double cost = GetNextCost(offer);
            if (!economyManager.TrySpend(cost))
            {
                return false;
            }

            if (!_ownedCounts.ContainsKey(offer))
            {
                _ownedCounts[offer] = 0;
            }

            _ownedCounts[offer]++;
            Fulfill(offer);

            if (audioChannel != null && purchaseCue != null)
            {
                audioChannel.RaisePlay2D(purchaseCue);
            }

            OnOfferPurchased?.Invoke(offer, _ownedCounts[offer]);
            return true;
        }

        private void HandleLogStemDeposited(int totalStems)
        {
            bool unlockedNow = totalStems >= unlockLogStemThreshold;
            if (unlockedNow && !_wasUnlocked)
            {
                _wasUnlocked = true;
                if (audioChannel != null && unlockCue != null)
                {
                    audioChannel.RaisePlayAtPoint(unlockCue, transform.position);
                }

                Unlocked?.Invoke();
            }

            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            bool unlocked = IsUnlocked;
            if (lockedVisual != null)
            {
                lockedVisual.SetActive(!unlocked);
            }

            if (unlockedVisual != null)
            {
                unlockedVisual.SetActive(unlocked);
            }

            if (_progressLabel == null)
            {
                _progressLabel = progressLabelBehaviour as IGarageProgressLabel;
            }

            _progressLabel?.SetProgress(DepositedLogStems, unlockLogStemThreshold, unlocked);
        }

        private void Fulfill(ShopOfferDefinition offer)
        {
            if (offer.OfferKind == ShopOfferKind.Tool && offer.UnlockTool != null && toolController != null)
            {
                toolController.UnlockTool(offer.UnlockTool, autoEquip: true);
                return;
            }

            if (offer.OfferKind == ShopOfferKind.Vehicle && offer.UnlockVehicle != null)
            {
                SpawnVehicle(offer.UnlockVehicle);
            }
        }

        private void SpawnVehicle(VehicleDefinition definition)
        {
            GameObject prefab = definition.VehiclePrefab != null ? definition.VehiclePrefab : defaultVehiclePrefab;
            Vector3 spawnPos = vehicleSpawnPoint != null
                ? vehicleSpawnPoint.position
                : transform.position + transform.forward * 3f + Vector3.up * 0.1f;
            Quaternion spawnRot = vehicleSpawnPoint != null ? vehicleSpawnPoint.rotation : transform.rotation;

            GameObject instance;
            if (prefab != null)
            {
                instance = Instantiate(prefab, spawnPos, spawnRot);
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = definition.DisplayName;
                instance.transform.position = spawnPos;
                instance.transform.rotation = spawnRot;
                bool isFell = definition.Role == VehicleRole.TreeFell;
                instance.transform.localScale = isFell
                    ? new Vector3(1.6f, 1.0f, 2.4f)
                    : new Vector3(1.4f, 0.75f, 2.2f);
            }

            instance.name = definition.DisplayName;

            if (instance.GetComponentInChildren<Collider>() == null)
            {
                BoxCollider box = instance.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.55f, -0.1f);
                box.size = new Vector3(1.3f, 1.1f, 2.0f);
            }

            int interactableLayer = LayerMask.NameToLayer("Interactable");
            if (interactableLayer >= 0)
            {
                SetLayerRecursive(instance, interactableLayer);
            }

            VehicleAgent agent = instance.GetComponent<VehicleAgent>();
            if (agent == null)
            {
                agent = instance.AddComponent<VehicleAgent>();
            }

            agent.SetDefinition(definition);
            if (audioChannel != null)
            {
                agent.SetAudio(audioChannel, purchaseCue, purchaseCue, purchaseCue);
            }
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }
    }

    /// <summary>Optional world-space progress readout for the locked garage.</summary>
    public interface IGarageProgressLabel
    {
        void SetProgress(int deposited, int required, bool unlocked);
    }
}
