using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Central tuning constants of the Wood &amp; Tree Economy (design doc sections 1, 4.2, 5 and 6).
    /// Pure data + stateless helpers so every system (trunks, pieces, vehicles, factory, HUD) agrees on the same numbers.
    /// </summary>
    public static class WoodEconomyConstants
    {
        public const int MinLogSegments = 4;
        public const int MaxLogSegments = 10;

        /// <summary>Pieces up to this weight can be carried by hand (E key). Heavier ones need a crane / vehicle.</summary>
        public const int MaxHandCarryKg = 500;
        public const float WalkSpeedFactorLight = 0.95f;
        public const float WalkSpeedFactorHeavy = 0.50f;

        /// <summary>Tier-3+ trunks (AncientSequoia, Ironwood) can only be bucked with a chainsaw of at least their tier.</summary>
        public const int HeavyTrunkMinToolTier = 3;

        public const float DebarkedPlankBonusMultiplier = 1.15f;
        public const double WoodChipUnitValue = 2d;

        public const float TrunkAngularDamping = 2.5f;
        public const float TrunkLinearDamping = 0.05f;
        public const float TrunkSleepVelocityThreshold = 0.05f;
        public const float TrunkSleepDelaySeconds = 3.0f;
        public const int SoftCapAwakeRigidbodies = 250;
        public const float MinRigidbodyMassKg = 20f;
        public const float MaxRigidbodyMassKg = 12000f;

        public const int MaxPersistedWorldWoodObjects = 400;
        public const int MaxSavePayloadBytes = 15 * 1024;
        public const string WorldWoodSaveKey = "world_trunks_logs_v1";
        public const int WorldWoodSchemaVersion = 1;

        /// <summary>Damage per second of the Starter Axe; <c>buckingHealthPerCut</c> is authored as cutSeconds x this value.</summary>
        public const float ReferenceBuckDps = 25f;

        public const string MsgTrunkTooMassive = "Stamm zu massiv - Kettensaege Tier 3/4 oder Harvester noetig!";
        public const string MsgNeedStrongerSaw = "Stamm zu massiv - staerkere Kettensaege noetig!";
        public const string MsgPieceTooHeavy = "Zu schwer - Kran, Forwarder, Skidder oder Skycrane nutzen!";

        /// <summary>Cylinder volume in m³ from diameter (m) and length (m).</summary>
        public static float CylinderVolumeM3(float diameterMeters, float lengthMeters)
        {
            float radius = Mathf.Max(0f, diameterMeters) * 0.5f;
            return Mathf.PI * radius * radius * Mathf.Max(0f, lengthMeters);
        }

        public const float BarkGlossiness = 0.06f;
        public const float PremiumDebarkedGlossiness = 0.12f;

        /// <summary>
        /// Bucking speed multiplier by tool (design 4.2): Hands 0.5x, Axe T1 1.0x, Axe T2 1.2x,
        /// Chainsaw Mk1/Mk2/Mk3 (Saw T2/T3/T4) 2.5x / 3.0x / 3.5x.
        /// </summary>
        public static float GetBuckMultiplier(ToolCategory category, int toolTier)
        {
            switch (category)
            {
                case ToolCategory.Hands:
                    return 0.5f;
                case ToolCategory.Axe:
                    return toolTier >= 2 ? 1.2f : 1f;
                case ToolCategory.Saw:
                    if (toolTier >= 4) return 3.5f;
                    if (toolTier == 3) return 3.0f;
                    return 2.5f;
                default:
                    return 0f;
            }
        }

        /// <summary>Base power of the reference tool of a category/tier (used to normalise upgrade-scaled hit power).</summary>
        public static float GetReferenceToolPower(ToolCategory category, int toolTier)
        {
            switch (category)
            {
                case ToolCategory.Hands:
                    return 5f;
                case ToolCategory.Axe:
                    return toolTier >= 2 ? 28f : 15f;
                case ToolCategory.Saw:
                    if (toolTier >= 4) return 28f;
                    if (toolTier == 3) return 20f;
                    return 13f;
                default:
                    return 15f;
            }
        }

        /// <summary>Nominal seconds between two hits of the reference tool (Bare Hands 0.75, Starter Axe 0.60, Iron Axe 0.55, Saw 0.20).</summary>
        public static float GetNominalSwingSeconds(ToolCategory category, int toolTier)
        {
            switch (category)
            {
                case ToolCategory.Hands:
                    return 0.75f;
                case ToolCategory.Axe:
                    return toolTier >= 2 ? 0.55f : 0.60f;
                case ToolCategory.Saw:
                    return 0.20f;
                default:
                    return 0.60f;
            }
        }

        /// <summary>Walk speed multiplier while carrying a piece: Lerp(0.95, 0.50, weightKg / 500).</summary>
        public static float GetCarrySpeedFactor(float weightKg)
        {
            float t = Mathf.Clamp01(weightKg / MaxHandCarryKg);
            return Mathf.Lerp(WalkSpeedFactorLight, WalkSpeedFactorHeavy, t);
        }

        public static bool IsHandCarryable(float weightKg)
        {
            return weightKg <= MaxHandCarryKg;
        }

        public static string FormatHeavyPieceHint(float weightKg)
        {
            return "Zu schwer (" + Mathf.RoundToInt(weightKg).ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))
                   + " kg) - Kran, Forwarder, Skidder oder Skycrane nutzen!";
        }
    }
}
