using System;
using UnityEngine;
using DeforestTheForest.Machines;
using DeforestTheForest.Tools;

namespace DeforestTheForest.EconomyAndUpgrades
{
    public enum ShopOfferKind
    {
        Tool = 0,
        Vehicle = 1,
        Building = 2
    }

    /// <summary>
    /// One purchasable camp-shop row: unlock a tool (axe/spud) or grant a transport vehicle (hand cart).
    /// Costs use double currency via <see cref="EconomyManager"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Deforest The Forest/Economy/Shop Offer", fileName = "ShopOffer_New")]
    public class ShopOfferDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string offerId = "starter_axe";
        [SerializeField] private string displayName = "Starter Axe";
        [TextArea(2, 4)]
        [SerializeField] private string description = "Basic felling axe.";
        [SerializeField] private Sprite icon;
        [SerializeField] private ShopOfferKind offerKind = ShopOfferKind.Tool;

        [Header("Pricing")]
        [SerializeField] private double baseCost = 40d;
        [Tooltip("0 = one-time purchase. >0 allows repurchase with growth (vehicles).")]
        [Min(0)]
        [SerializeField] private int maxPurchases = 1;
        [SerializeField] private double costGrowthFactor = 1.45d;

        [Header("Fulfillment")]
        [SerializeField] private ToolDefinition unlockTool;
        [SerializeField] private VehicleDefinition unlockVehicle;

        public string OfferId => offerId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public ShopOfferKind OfferKind => offerKind;
        public double BaseCost => baseCost;
        public int MaxPurchases => maxPurchases;
        public double CostGrowthFactor => costGrowthFactor;
        public ToolDefinition UnlockTool => unlockTool;
        public VehicleDefinition UnlockVehicle => unlockVehicle;

        public bool IsOneTime => maxPurchases == 1;

        public double GetCostForOwnedCount(int ownedCount)
        {
            int safeOwned = Math.Max(0, ownedCount);
            if (maxPurchases == 1)
            {
                return Math.Ceiling(baseCost);
            }

            return Math.Ceiling(baseCost * Math.Pow(Math.Max(1d, costGrowthFactor), safeOwned));
        }

        /// <summary>Creates an in-memory offer (not an asset), e.g. the placeable garage injected by <c>GarageManager</c>.</summary>
        public static ShopOfferDefinition CreateRuntime(string id, string title, string text, ShopOfferKind kind, double cost, int purchaseLimit, double growth)
        {
            ShopOfferDefinition offer = CreateInstance<ShopOfferDefinition>();
            offer.name = "ShopOffer_" + id;
            offer.hideFlags = HideFlags.DontSave;
            offer.offerId = id;
            offer.displayName = title;
            offer.description = text;
            offer.offerKind = kind;
            offer.baseCost = cost;
            offer.maxPurchases = purchaseLimit;
            offer.costGrowthFactor = growth;
            return offer;
        }

        private void OnValidate()
        {
            if (baseCost < 0d) baseCost = 0d;
            if (costGrowthFactor < 1d) costGrowthFactor = 1d;
            if (maxPurchases < 0) maxPurchases = 0;
        }
    }
}
