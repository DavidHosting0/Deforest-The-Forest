using System;
using System.Collections.Generic;

namespace DeforestTheForest.EconomyAndUpgrades
{
    /// <summary>
    /// Shared purchase API for <see cref="CampShop"/> and <see cref="Garage"/> so one UI can open either terminal.
    /// </summary>
    public interface IOfferShop
    {
        string ShopTitle { get; }
        IReadOnlyList<ShopOfferDefinition> Offers { get; }

        event Action<ShopOfferDefinition, int> OnOfferPurchased;
        event Action Opened;
        event Action Closed;

        void NotifyClosed();
        int GetOwnedCount(ShopOfferDefinition offer);
        bool IsSoldOut(ShopOfferDefinition offer);
        double GetNextCost(ShopOfferDefinition offer);
        bool CanPurchase(ShopOfferDefinition offer);
        bool TryPurchase(ShopOfferDefinition offer);
    }
}
