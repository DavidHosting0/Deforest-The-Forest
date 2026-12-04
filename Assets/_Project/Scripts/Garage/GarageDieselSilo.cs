using System;
using UnityEngine;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Fuel stock of one garage. A <see cref="PlaceableGarage"/> owns two independent instances: the ground diesel silo
    /// (feeds the truck pumps) and the heli fuel tank (feeds only the roof helipad pump). Stock only rises through
    /// diesel orders at the laptop terminal and only falls through <see cref="TryDraw"/> by a pump, so two garages never
    /// share fuel.
    /// </summary>
    public sealed class GarageDieselSilo : MonoBehaviour
    {
        public const float DefaultSiloCapacityLiters = 10000f;
        public const float DefaultHeliCapacityLiters = 2000f;

        [SerializeField] private GarageFuelKind kind = GarageFuelKind.GroundDiesel;
        [SerializeField] private float capacityLiters = DefaultSiloCapacityLiters;
        [SerializeField] private float stockLiters;
        [SerializeField] private string displayName = "Diesel-Silo";

        private float _totalDrawn;
        private float _totalAdded;

        public event Action<GarageDieselSilo> OnStockChanged;

        public GarageFuelKind Kind => kind;
        public float CapacityLiters => capacityLiters;
        public float StockLiters => stockLiters;
        public float FreeCapacityLiters => Mathf.Max(0f, capacityLiters - stockLiters);
        public float Fill01 => capacityLiters > 0.01f ? Mathf.Clamp01(stockLiters / capacityLiters) : 0f;
        public bool IsEmpty => stockLiters <= 0.01f;
        public string DisplayName => displayName;
        public float TotalDrawnLiters => _totalDrawn;
        public float TotalAddedLiters => _totalAdded;

        public string EmptyMessage => kind == GarageFuelKind.HeliFuel
            ? "Heli-Tank leer - Kerosin am Laptop im Büro bestellen."
            : "Diesel-Silo leer - Diesel am Laptop im Büro bestellen.";

        public void Configure(GarageFuelKind fuelKind, float capacity, float stock, string label)
        {
            kind = fuelKind;
            capacityLiters = Mathf.Max(1f, capacity);
            stockLiters = Mathf.Clamp(stock, 0f, capacityLiters);
            if (!string.IsNullOrEmpty(label))
            {
                displayName = label;
            }

            OnStockChanged?.Invoke(this);
        }

        public void SetStock(float liters)
        {
            float clamped = Mathf.Clamp(liters, 0f, capacityLiters);
            if (Mathf.Approximately(clamped, stockLiters))
            {
                return;
            }

            stockLiters = clamped;
            OnStockChanged?.Invoke(this);
        }

        public void SetCapacity(float capacity)
        {
            capacityLiters = Mathf.Max(1f, capacity);
            stockLiters = Mathf.Min(stockLiters, capacityLiters);
            OnStockChanged?.Invoke(this);
        }

        /// <summary>Adds up to <paramref name="liters"/> (limited by free capacity); returns the liters accepted.</summary>
        public float Add(float liters)
        {
            if (liters <= 0f)
            {
                return 0f;
            }

            float accepted = Mathf.Min(liters, FreeCapacityLiters);
            if (accepted <= 0f)
            {
                return 0f;
            }

            stockLiters += accepted;
            _totalAdded += accepted;
            OnStockChanged?.Invoke(this);
            return accepted;
        }

        /// <summary>Removes up to <paramref name="liters"/> from the stock; returns the liters really drawn (0 when empty).</summary>
        public float TryDraw(float liters)
        {
            if (liters <= 0f || stockLiters <= 0f)
            {
                return 0f;
            }

            float drawn = Mathf.Min(liters, stockLiters);
            stockLiters -= drawn;
            _totalDrawn += drawn;
            if (stockLiters < 0.0001f)
            {
                stockLiters = 0f;
            }

            OnStockChanged?.Invoke(this);
            return drawn;
        }

        /// <summary>Gives liters back that a consumer did not accept (does not count as an order).</summary>
        public void Refund(float liters)
        {
            if (liters <= 0f)
            {
                return;
            }

            stockLiters = Mathf.Min(capacityLiters, stockLiters + liters);
            _totalDrawn = Mathf.Max(0f, _totalDrawn - liters);
            OnStockChanged?.Invoke(this);
        }
    }
}
