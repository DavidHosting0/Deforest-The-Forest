using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.GarageSystem;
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
        [SerializeField] private string interactionPrompt = "[E] Open  ·  Tool Shop";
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

        /// <summary>Adds an offer at runtime (no-op when already listed).</summary>
        public void AddOffer(ShopOfferDefinition offer)
        {
            if (offer == null || offers.Contains(offer))
            {
                return;
            }

            offers.Add(offer);
            _ownedCounts[offer] = 0;
        }

        public bool HasOfferId(string offerId)
        {
            for (int i = 0; i < offers.Count; i++)
            {
                if (offers[i] != null && offers[i].OfferId == offerId)
                {
                    return true;
                }
            }

            return false;
        }

        public int GetOwnedCount(ShopOfferDefinition offer)
        {
            if (offer == null)
            {
                return 0;
            }

            if (offer.OfferKind == ShopOfferKind.Building)
            {
                return GarageManager.Instance != null ? GarageManager.Instance.PurchasedCount : 0;
            }

            return _ownedCounts.TryGetValue(offer, out int count) ? count : 0;
        }

        public bool IsSoldOut(ShopOfferDefinition offer)
        {
            if (offer == null)
            {
                return true;
            }

            if (offer.OfferKind == ShopOfferKind.Building)
            {
                return false;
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

            if (offer.OfferKind == ShopOfferKind.Building)
            {
                return GarageManager.Instance != null ? GarageManager.Instance.GetNextGaragePrice() : offer.BaseCost;
            }

            return offer.GetCostForOwnedCount(GetOwnedCount(offer));
        }

        public bool CanPurchase(ShopOfferDefinition offer)
        {
            if (offer == null || economyManager == null || IsSoldOut(offer))
            {
                return false;
            }

            if (offer.OfferKind == ShopOfferKind.Building)
            {
                return GarageManager.Instance != null && GarageManager.Instance.CanPurchaseGarage();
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

            if (offer.OfferKind == ShopOfferKind.Building)
            {
                GarageManager garageManager = GarageManager.Instance;
                if (garageManager == null || !garageManager.TryPurchaseGarage(out _))
                {
                    if (audioChannel != null && purchaseFailedCue != null)
                    {
                        audioChannel.RaisePlay2D(purchaseFailedCue);
                    }

                    return false;
                }

                if (audioChannel != null && purchaseCue != null)
                {
                    audioChannel.RaisePlay2D(purchaseCue);
                }

                OnOfferPurchased?.Invoke(offer, garageManager.PurchasedCount);
                return true;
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
            VehicleSpawner.Spawn(
                definition,
                defaultVehiclePrefab,
                vehicleSpawnPoint,
                transform,
                forwardOffset: 2.5f,
                audioChannel,
                purchaseCue);
        }
    }

    /// <summary>UI bridge so camp shop / garage can open without a hard UI assembly cycle beyond MonoBehaviour refs.</summary>
    public interface ICampShopUi
    {
        void OpenFromShop(IOfferShop shop);
    }
}
