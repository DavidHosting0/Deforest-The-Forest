using System;

namespace DeforestTheForest.Core
{
    public enum UpgradeStatType
    {
        ChopDamage = 0,
        SwingSpeed = 1,
        CritChance = 2,
        CritMultiplier = 3,
        DebarkSpeed = 4,
        LogValueMultiplier = 5,
        MoveSpeed = 6,
        // 7 was MaxStamina (removed).
        CarryThrowForce = 8,
        MachineSpeedMultiplier = 9
    }

    [Serializable]
    public struct StatSnapshot
    {
        public float ChopDamageBonus;
        public float ChopDamageMultiplier;
        public float SwingSpeedMultiplier;
        public float CritChance;
        public float CritMultiplier;
        public float DebarkSpeedMultiplier;
        public float LogValueMultiplier;
        public float MoveSpeedMultiplier;
        public float CarryThrowForceMultiplier;
        public float MachineSpeedMultiplier;

        public static StatSnapshot Default => new StatSnapshot
        {
            ChopDamageBonus = 0f,
            ChopDamageMultiplier = 1f,
            SwingSpeedMultiplier = 1f,
            CritChance = 0.05f,
            CritMultiplier = 1.75f,
            DebarkSpeedMultiplier = 1f,
            LogValueMultiplier = 1f,
            MoveSpeedMultiplier = 1f,
            CarryThrowForceMultiplier = 1f,
            MachineSpeedMultiplier = 1f
        };
    }

    public interface IStatProvider
    {
        StatSnapshot CurrentStats { get; }
        event Action<StatSnapshot> OnStatsChanged;
    }
}
