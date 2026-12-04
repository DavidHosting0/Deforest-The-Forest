using UnityEngine;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Anything that burns diesel and can be refilled by a <see cref="FuelStationPad"/> or a Tankwagen hose
    /// (vehicles today, diesel-powered factory/world machines later).
    /// </summary>
    public interface IFuelConsumer
    {
        string ConsumerDisplayName { get; }
        Transform FuelCapAnchor { get; }
        float CurrentFuelLiters { get; }
        float MaxFuelLiters { get; }
        float MissingFuelLiters { get; }
        bool NeedsFuel { get; }

        /// <summary>Adds up to <paramref name="liters"/> and returns the liters actually accepted.</summary>
        float ReceiveFuel(float liters);
    }
}
