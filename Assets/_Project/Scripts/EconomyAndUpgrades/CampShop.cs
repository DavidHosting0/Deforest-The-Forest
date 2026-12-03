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
    /// World-space tool shop terminal. Interact with [E] to open the linked shop UI.
    /// Purchases spend <see cref="EconomyManager"/> currency and unlock tools (plus starter cart).
    /// Upgrades are sold at separate <see cref="UpgradeStation"/> benches — not here.
    /// </summary>
    public class CampShop : MonoBehaviour, IInteractable, IOfferShop
    {
        [Header("Offers")]
        [SerializeField] private List<ShopOfferDefinition> offers = new List<ShopOfferDefinition>();

        [Header("References")]
        [SerializeField] private EconomyManager economyManager;
        [SerializeField] private ToolController toolController;
        [SerializeField] private Transform vehicleSpawnPoint;
        [SerializeField] private GameObject defaultVehiclePrefab;

        [Header("UI")]
        [Tooltip("Assigned CampShopUI; opened on Interact.")]
        [SerializeField] private MonoBehaviour shopUiBehaviour;

        [Header("Prompt")]
        [SerializeField] private string interactionPrompt = "[E] Open Tool Shop";
        [SerializeField] private string shopTitle = "Tool Shop";

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition purchaseCue;
        [SerializeField] private AudioCueDefinition purchaseFailedCue;

        private readonly Dictionary<ShopOfferDefinition, int> _ownedCounts = new Dictionary<ShopOfferDefinition, int>();
        private ICampShopUi _shopUi;

        public string ShopTitle => shopTitle;
        public IReadOnlyList<ShopOfferDefinition> Offers => offers;
        public string InteractionPrompt => interactionPrompt;

        public event Action<ShopOfferDefinition, int> OnOfferPurchased;
        public event Action Opened;
        public event Action Closed;

        private void Awake()
        {
            _shopUi = shopUiBehaviour as ICampShopUi;
            for (int i = 0; i < offers.Count; i++)
            {
                ShopOfferDefinition offer = offers[i];
                if (offer != null && !_ownedCounts.ContainsKey(offer))
                {
                    _ownedCounts[offer] = 0;
                }
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            return interactor != null;
        }

        public void Interact(GameObject interactor)
        {
            OpenShop();
        }

        public void OpenShop()
        {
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
            if (offer == null || economyManager == null || IsSoldOut(offer))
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
                : transform.position + transform.forward * 2.5f + Vector3.up * 0.1f;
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
                instance.transform.localScale = new Vector3(1.2f, 0.6f, 1.8f);
            }

            instance.name = definition.DisplayName;

            // Ensure the player can raycast the cart even if the prefab was built without colliders.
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

    /// <summary>UI bridge so camp shop / garage can open without a hard UI assembly cycle beyond MonoBehaviour refs.</summary>
    public interface ICampShopUi
    {
        void OpenFromShop(IOfferShop shop);
    }
}
