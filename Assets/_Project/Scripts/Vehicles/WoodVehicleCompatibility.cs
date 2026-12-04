using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Vehicle kinds of the wood matrix (design doc 5.2). Independent of the Stream C vehicle assembly on purpose: vehicles are
    /// identified by their string <c>vehicleId</c> ("LogTruck", "Skycrane", ...) which <see cref="WoodVehicleCompatibility.TryResolve"/> maps here.
    /// </summary>
    public enum WoodVehicleKind
    {
        Unknown = -1,
        Hand = 0,
        HandCart = 1,
        LogTruck = 2,
        Tractor = 3,
        Skidder = 4,
        Pickup = 5,
        Forwarder = 6,
        Harvester = 7,
        ChipperTruck = 8,
        LongLogTruck = 9,
        HeavyLogTruck = 10,
        MobileSawmill = 11,
        BiomassTruck = 12,
        Skycrane = 13,
        TankerTruck = 14,
        ContainerTruck = 15
    }

    /// <summary>String ids of the 14 vehicles (== <c>VehicleDef_&lt;VehicleId&gt;</c>) plus the hand cart / bare hands.</summary>
    public static class WoodVehicleIds
    {
        public const string Hand = "hand";
        public const string HandCart = "hand_cart";
        public const string LogTruck = "LogTruck";
        public const string Tractor = "Tractor";
        public const string Skidder = "Skidder";
        public const string Pickup = "Pickup";
        public const string Forwarder = "Forwarder";
        public const string Harvester = "Harvester";
        public const string ChipperTruck = "ChipperTruck";
        public const string LongLogTruck = "LongLogTruck";
        public const string HeavyLogTruck = "HeavyLogTruck";
        public const string MobileSawmill = "MobileSawmill";
        public const string BiomassTruck = "BiomassTruck";
        public const string Skycrane = "Skycrane";
        public const string TankerTruck = "TankerTruck";
        public const string ContainerTruck = "ContainerTruck";

        public static readonly string[] AllVehicles =
        {
            LogTruck, Tractor, Skidder, Pickup, Forwarder, Harvester, ChipperTruck,
            LongLogTruck, HeavyLogTruck, MobileSawmill, BiomassTruck, Skycrane, TankerTruck, ContainerTruck
        };
    }

    public enum WoodRejectReason
    {
        None = 0,
        UnknownVehicle,
        NoWoodCargo,
        TrunkNotSupported,
        PieceNotSupported,
        PieceTooHeavy,
        TrunkTooHeavy,
        TrunkTooLong,
        CapacityFull,
        TrunkAttached,
        TrunkUnavailable,
        SawTierTooLow
    }

    /// <summary>Verdict of a compatibility query with a ready-to-show hint in both languages.</summary>
    public readonly struct WoodCompatibilityResult
    {
        public readonly bool Allowed;
        public readonly WoodRejectReason Reason;
        public readonly string HintDe;
        public readonly string HintEn;
        public readonly float LimitValue;

        public WoodCompatibilityResult(bool allowed, WoodRejectReason reason, string hintDe, string hintEn, float limitValue = 0f)
        {
            Allowed = allowed;
            Reason = reason;
            HintDe = hintDe ?? string.Empty;
            HintEn = hintEn ?? string.Empty;
            LimitValue = limitValue;
        }

        public static WoodCompatibilityResult Ok => new WoodCompatibilityResult(true, WoodRejectReason.None, string.Empty, string.Empty);

        public string Hint(bool german) => german ? HintDe : HintEn;
    }

    /// <summary>What the player / vehicle already carries (all values optional; overrides 0 = use the matrix).</summary>
    public struct WoodVehicleLoad
    {
        public int PiecesLoaded;
        public int TrunksLoaded;
        public float WeightKgLoaded;
        /// <summary>Pass <c>VehicleUpgradeComponent.CargoCapacity</c> / <c>WinchPullCapacity</c> / <c>RotorLiftLogs</c> here to use the live upgrade stat.</summary>
        public int PieceCapacityOverride;
        public int TrunkCapacityOverride;
    }

    /// <summary>One row of the 14-vehicle matrix (+ hand / hand cart). Capacities interpolate linearly from level 0 to level 5.</summary>
    public readonly struct WoodVehicleProfile
    {
        public readonly WoodVehicleKind Kind;
        public readonly string VehicleId;
        public readonly string NameDe;
        public readonly string NameEn;
        public readonly int Tier;
        public readonly bool CarriesTrunks;
        public readonly bool CarriesPieces;
        public readonly float MaxPieceKg;
        public readonly int PiecesBase;
        public readonly int PiecesMax;
        public readonly int TrunksBase;
        public readonly int TrunksMax;
        public readonly float TrunkTotalKgBase;
        public readonly float TrunkTotalKgMax;
        public readonly float MaxTrunkLengthMeters;
        public readonly float LoadedSlowdown;

        public WoodVehicleProfile(WoodVehicleKind kind, string id, string nameDe, string nameEn, int tier,
            float maxPieceKg, int piecesBase, int piecesMax,
            int trunksBase, int trunksMax, float trunkKgBase, float trunkKgMax, float maxTrunkLength, float loadedSlowdown)
        {
            Kind = kind;
            VehicleId = id;
            NameDe = nameDe;
            NameEn = nameEn;
            Tier = tier;
            MaxPieceKg = maxPieceKg;
            PiecesBase = piecesBase;
            PiecesMax = piecesMax;
            TrunksBase = trunksBase;
            TrunksMax = trunksMax;
            TrunkTotalKgBase = trunkKgBase;
            TrunkTotalKgMax = trunkKgMax;
            MaxTrunkLengthMeters = maxTrunkLength;
            LoadedSlowdown = loadedSlowdown;
            CarriesPieces = piecesMax > 0 && maxPieceKg > 0f;
            CarriesTrunks = trunksMax > 0;
        }

        public bool IsKnown => Kind != WoodVehicleKind.Unknown;

        public string Name(bool german) => german ? NameDe : NameEn;
    }

    /// <summary>
    /// Central wood / weight compatibility helper queried by every vehicle module (design doc 5.2, plan Stream D).
    /// Pure static maths: no scene access, no dependency on the vehicle assembly, so it compiles before the vehicle branch is merged.
    /// <para>Level semantics: <c>upgradeLevel</c> is the vehicle's capacity upgrade level 0..5; capacities lerp from the base to the
    /// max value of the matrix. Pass real upgrade stats through <see cref="WoodVehicleLoad"/> overrides when available.</para>
    /// </summary>
    public static class WoodVehicleCompatibility
    {
        public const int MaxUpgradeLevel = 5;
        /// <summary>Crane / heavy-hauler piece limit (Forwarder grapple, Skycrane sling, Heavy Log Truck, Mobile Sawmill intake).</summary>
        public const float HeavyPieceLimitKg = 2000f;
        /// <summary>Tier-1 haul limits (design 5.2): Hand Cart / Tractor / Pickup 500 kg, Log Truck 600 kg.</summary>
        public const float Tier1PieceLimitKg = 500f;
        public const float LogTruckPieceLimitKg = 600f;
        public const int HarvesterBaseToolTier = 3;
        public const int HarvesterTier4SawLevel = 3;
        public const int HarvesterAutoBuckLevel = 1;
        public const int HarvesterAutoDebarkLevel = 3;
        public const int HarvesterBonusPieceLevel = 4;

        private static readonly WoodVehicleProfile[] Profiles =
        {
            //                         kind                         id                          de                          en                    tier pieceKg           pcs  trunks  trunkKg          maxLen slow
            new WoodVehicleProfile(WoodVehicleKind.Hand,           WoodVehicleIds.Hand,         "Hände",                    "Bare hands",           0, 500f,             1,  1, 0, 0,      0f,     0f,      0f,  0f),
            new WoodVehicleProfile(WoodVehicleKind.HandCart,       WoodVehicleIds.HandCart,     "Handwagen",                "Hand Cart",            0, 500f,             2,  2, 0, 0,      0f,     0f,      0f,  0.35f),
            new WoodVehicleProfile(WoodVehicleKind.LogTruck,       WoodVehicleIds.LogTruck,     "Holztransporter",          "Log Truck",            1, 600f,             8, 18, 0, 0,      0f,     0f,      0f,  0.18f),
            new WoodVehicleProfile(WoodVehicleKind.Tractor,        WoodVehicleIds.Tractor,      "Traktor",                  "Tractor",              1, 500f,             6, 16, 0, 0,      0f,     0f,      0f,  0.20f),
            new WoodVehicleProfile(WoodVehicleKind.Skidder,        WoodVehicleIds.Skidder,      "Rückezug / Skidder",       "Skidder",              1, HeavyPieceLimitKg, 4,  7, 1, 2, 2500f,  5500f,  22f, 0.30f),
            new WoodVehicleProfile(WoodVehicleKind.Pickup,         WoodVehicleIds.Pickup,       "Pickup",                   "Pickup",               1, 500f,             2,  5, 0, 0,      0f,     0f,      0f,  0.22f),
            new WoodVehicleProfile(WoodVehicleKind.Forwarder,      WoodVehicleIds.Forwarder,    "Forwarder",                "Forwarder",            2, HeavyPieceLimitKg, 14, 24, 0, 0,     0f,     0f,      0f,  0.15f),
            new WoodVehicleProfile(WoodVehicleKind.Harvester,      WoodVehicleIds.Harvester,    "Harvester",                "Harvester",            2, 0f,               0,  0, 0, 0,      0f,     0f,      0f,  0f),
            new WoodVehicleProfile(WoodVehicleKind.ChipperTruck,   WoodVehicleIds.ChipperTruck, "Häcksler-LKW",             "Chipper Truck",        2, HeavyPieceLimitKg, 10, 20, 0, 0,     0f,     0f,      0f,  0.12f),
            new WoodVehicleProfile(WoodVehicleKind.LongLogTruck,   WoodVehicleIds.LongLogTruck, "Langholz-LKW",             "Long-Log Truck",       2, HeavyPieceLimitKg, 20, 30, 2, 4,  8000f, 14000f,  12f, 0.18f),
            new WoodVehicleProfile(WoodVehicleKind.HeavyLogTruck,  WoodVehicleIds.HeavyLogTruck,"Schwerlast-Holztransporter","Heavy Log Truck",      3, HeavyPieceLimitKg, 35, 50, 2, 4, 28000f, 42000f,  20f, 0.20f),
            new WoodVehicleProfile(WoodVehicleKind.MobileSawmill,  WoodVehicleIds.MobileSawmill,"Mobile Säge-Einheit",      "Mobile Sawmill",       3, HeavyPieceLimitKg, 6,  6, 0, 0,      0f,     0f,      0f,  0.10f),
            new WoodVehicleProfile(WoodVehicleKind.BiomassTruck,   WoodVehicleIds.BiomassTruck, "Biomasse-Transporter",     "Biomass Truck",        3, 0f,               0,  0, 0, 0,      0f,     0f,      0f,  0.12f),
            new WoodVehicleProfile(WoodVehicleKind.Skycrane,       WoodVehicleIds.Skycrane,     "Helikopter / Skycrane",    "Skycrane",             3, HeavyPieceLimitKg, 6, 10, 1, 1, 4500f, 11000f,  22f, 0.25f),
            new WoodVehicleProfile(WoodVehicleKind.TankerTruck,    WoodVehicleIds.TankerTruck,  "Tankwagen",                "Tanker Truck",         4, 0f,               0,  0, 0, 0,      0f,     0f,      0f,  0f),
            new WoodVehicleProfile(WoodVehicleKind.ContainerTruck, WoodVehicleIds.ContainerTruck,"Container-LKW",           "Container Truck",      4, 0f,               0,  0, 0, 0,      0f,     0f,      0f,  0.15f),
        };

        #region Id resolution

        /// <summary>
        /// Resolves a vehicle id. Case-, underscore- and dash-insensitive ("log_truck" == "LogTruck") and understands the legacy
        /// aliases of the vehicle overhaul (pickup_truck, flatbed_hauler, heavy_logging_truck, chainsaw_skidder, forest_harvester,
        /// feller_buncher, mega_saw_crawler).
        /// </summary>
        public static bool TryResolve(string vehicleId, out WoodVehicleKind kind)
        {
            kind = WoodVehicleKind.Unknown;
            if (string.IsNullOrEmpty(vehicleId))
            {
                return false;
            }

            string key = Normalize(vehicleId);
            switch (key)
            {
                case "hand":
                case "hands":
                case "barehands":
                case "player":
                    kind = WoodVehicleKind.Hand;
                    return true;
                case "pickuptruck": kind = WoodVehicleKind.Pickup; return true;
                case "flatbedhauler": kind = WoodVehicleKind.LogTruck; return true;
                case "heavyloggingtruck": kind = WoodVehicleKind.HeavyLogTruck; return true;
                case "chainsawskidder": kind = WoodVehicleKind.Skidder; return true;
                case "forestharvester":
                case "fellerbuncher":
                    kind = WoodVehicleKind.Harvester;
                    return true;
                case "megasawcrawler": kind = WoodVehicleKind.MobileSawmill; return true;
            }

            for (int i = 0; i < Profiles.Length; i++)
            {
                if (Normalize(Profiles[i].VehicleId) == key)
                {
                    kind = Profiles[i].Kind;
                    return true;
                }
            }

            return false;
        }

        public static WoodVehicleKind Resolve(string vehicleId)
        {
            return TryResolve(vehicleId, out WoodVehicleKind kind) ? kind : WoodVehicleKind.Unknown;
        }

        public static WoodVehicleProfile GetProfile(WoodVehicleKind kind)
        {
            for (int i = 0; i < Profiles.Length; i++)
            {
                if (Profiles[i].Kind == kind)
                {
                    return Profiles[i];
                }
            }

            return default;
        }

        public static WoodVehicleProfile GetProfile(string vehicleId)
        {
            return GetProfile(Resolve(vehicleId));
        }

        public static int ProfileCount => Profiles.Length;

        public static WoodVehicleProfile GetProfileAt(int index)
        {
            return Profiles[index];
        }

        private static string Normalize(string id)
        {
            char[] buffer = new char[id.Length];
            int n = 0;
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                if (c == '_' || c == '-' || c == ' ')
                {
                    continue;
                }

                buffer[n++] = char.ToLowerInvariant(c);
            }

            return new string(buffer, 0, n);
        }

        #endregion

        #region Capacities

        public static int GetPieceCapacity(WoodVehicleKind kind, int upgradeLevel)
        {
            WoodVehicleProfile p = GetProfile(kind);
            return LerpInt(p.PiecesBase, p.PiecesMax, upgradeLevel);
        }

        public static int GetTrunkCapacity(WoodVehicleKind kind, int upgradeLevel)
        {
            WoodVehicleProfile p = GetProfile(kind);
            return LerpInt(p.TrunksBase, p.TrunksMax, upgradeLevel);
        }

        /// <summary>Total weight (kg) of all whole trunks the vehicle can carry / pull at once.</summary>
        public static float GetTrunkTotalKg(WoodVehicleKind kind, int upgradeLevel)
        {
            WoodVehicleProfile p = GetProfile(kind);
            return Mathf.Lerp(p.TrunkTotalKgBase, p.TrunkTotalKgMax, Level01(upgradeLevel));
        }

        public static float GetMaxPieceKg(WoodVehicleKind kind)
        {
            return GetProfile(kind).MaxPieceKg;
        }

        private static float Level01(int level)
        {
            return Mathf.Clamp01(level / (float)MaxUpgradeLevel);
        }

        private static int LerpInt(int a, int b, int level)
        {
            return Mathf.RoundToInt(Mathf.Lerp(a, b, Level01(level)));
        }

        #endregion

        #region Trunks

        public static bool CanAcceptTrunk(string vehicleId, ITrunkHaulable trunk, int upgradeLevel, WoodVehicleLoad load = default)
        {
            return EvaluateTrunk(vehicleId, trunk, upgradeLevel, load).Allowed;
        }

        public static bool CanAcceptTrunk(string vehicleId, ITrunkHaulable trunk, int upgradeLevel, out string hintDe, WoodVehicleLoad load = default)
        {
            WoodCompatibilityResult r = EvaluateTrunk(vehicleId, trunk, upgradeLevel, load);
            hintDe = r.HintDe;
            return r.Allowed;
        }

        public static WoodCompatibilityResult EvaluateTrunk(string vehicleId, ITrunkHaulable trunk, int upgradeLevel, WoodVehicleLoad load = default)
        {
            if (trunk == null || !trunk.CanBeHauled)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.TrunkUnavailable,
                    "Stamm nicht verfügbar", "Trunk unavailable");
            }

            if (trunk.IsAttachedToVehicle)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.TrunkAttached,
                    "Stamm hängt bereits an einem Fahrzeug", "Trunk is already attached to a vehicle");
            }

            return EvaluateTrunk(vehicleId, trunk.CurrentWeightKg, trunk.CurrentLengthMeters, upgradeLevel, load);
        }

        /// <summary>Data-only variant (HUD previews, tests, modules that do not hold the trunk object yet).</summary>
        public static WoodCompatibilityResult EvaluateTrunk(string vehicleId, float trunkWeightKg, float trunkLengthMeters, int upgradeLevel, WoodVehicleLoad load = default)
        {
            if (!TryResolve(vehicleId, out WoodVehicleKind kind))
            {
                return Unknown(vehicleId);
            }

            return EvaluateTrunk(kind, trunkWeightKg, trunkLengthMeters, upgradeLevel, load);
        }

        public static WoodCompatibilityResult EvaluateTrunk(WoodVehicleKind kind, float trunkWeightKg, float trunkLengthMeters, int upgradeLevel, WoodVehicleLoad load = default)
        {
            WoodVehicleProfile p = GetProfile(kind);
            if (!p.IsKnown)
            {
                return Unknown(kind.ToString());
            }

            if (!p.CarriesTrunks)
            {
                return TrunkRejectedNotSupported(p);
            }

            if (trunkLengthMeters > p.MaxTrunkLengthMeters + 1e-3f)
            {
                string len = trunkLengthMeters.ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));
                string max = p.MaxTrunkLengthMeters.ToString("0.#", CultureInfo.GetCultureInfo("de-DE"));
                return new WoodCompatibilityResult(false, WoodRejectReason.TrunkTooLong,
                    "Stamm zu lang (" + len + " m, max. " + max + " m) — Schwerlast-Holztransporter oder Skycrane nutzen!",
                    "Trunk too long (" + trunkLengthMeters.ToString("0.0", CultureInfo.InvariantCulture) + " m, max "
                    + p.MaxTrunkLengthMeters.ToString("0.#", CultureInfo.InvariantCulture) + " m) - use Heavy Log Truck or Skycrane!",
                    p.MaxTrunkLengthMeters);
            }

            int capacity = load.TrunkCapacityOverride > 0 ? load.TrunkCapacityOverride : GetTrunkCapacity(kind, upgradeLevel);
            if (load.TrunksLoaded >= capacity)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.CapacityFull,
                    p.NameDe + " ist voll (" + load.TrunksLoaded + "/" + capacity + " Stämme)",
                    p.NameEn + " is full (" + load.TrunksLoaded + "/" + capacity + " trunks)", capacity);
            }

            float totalLimit = GetTrunkTotalKg(kind, upgradeLevel);
            if (load.WeightKgLoaded + trunkWeightKg > totalLimit + 1e-3f)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.TrunkTooHeavy,
                    "Stamm zu schwer (" + FormatWeightKg(trunkWeightKg, true) + " kg, Limit " + FormatWeightKg(totalLimit, true)
                    + " kg) — Upgrade oder Schwerlast-Holztransporter/Skycrane nutzen!",
                    "Trunk too heavy (" + FormatWeightKg(trunkWeightKg, false) + " kg, limit " + FormatWeightKg(totalLimit, false)
                    + " kg) - upgrade or use Heavy Log Truck/Skycrane!",
                    totalLimit);
            }

            return WoodCompatibilityResult.Ok;
        }

        private static WoodCompatibilityResult TrunkRejectedNotSupported(in WoodVehicleProfile p)
        {
            if (p.Kind == WoodVehicleKind.Harvester)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.TrunkNotSupported,
                    "Harvester fällt und zersägt Bäume selbst — er transportiert keine Stämme",
                    "The Harvester fells and bucks trees itself - it does not haul trunks");
            }

            return new WoodCompatibilityResult(false, WoodRejectReason.TrunkNotSupported,
                "Ganzer Stamm — erst zersägen oder Skidder/Langholz-LKW/Skycrane nutzen!",
                "Whole trunk - buck it first or use Skidder/Long-Log Truck/Skycrane!");
        }

        #endregion

        #region Pieces

        public static bool CanAcceptPiece(string vehicleId, LogPiece piece, int upgradeLevel, WoodVehicleLoad load = default)
        {
            return EvaluatePiece(vehicleId, ResolvePieceWeightKg(piece), upgradeLevel, load).Allowed;
        }

        public static bool CanAcceptPiece(string vehicleId, float pieceWeightKg, int upgradeLevel, WoodVehicleLoad load = default)
        {
            return EvaluatePiece(vehicleId, pieceWeightKg, upgradeLevel, load).Allowed;
        }

        public static bool CanAcceptPiece(string vehicleId, float pieceWeightKg, int upgradeLevel, out string hintDe, WoodVehicleLoad load = default)
        {
            WoodCompatibilityResult r = EvaluatePiece(vehicleId, pieceWeightKg, upgradeLevel, load);
            hintDe = r.HintDe;
            return r.Allowed;
        }

        public static WoodCompatibilityResult EvaluatePiece(string vehicleId, LogPiece piece, int upgradeLevel, WoodVehicleLoad load = default)
        {
            return EvaluatePiece(vehicleId, ResolvePieceWeightKg(piece), upgradeLevel, load);
        }

        public static WoodCompatibilityResult EvaluatePiece(string vehicleId, float pieceWeightKg, int upgradeLevel, WoodVehicleLoad load = default)
        {
            if (!TryResolve(vehicleId, out WoodVehicleKind kind))
            {
                return Unknown(vehicleId);
            }

            return EvaluatePiece(kind, pieceWeightKg, upgradeLevel, load);
        }

        public static WoodCompatibilityResult EvaluatePiece(WoodVehicleKind kind, float pieceWeightKg, int upgradeLevel, WoodVehicleLoad load = default)
        {
            WoodVehicleProfile p = GetProfile(kind);
            if (!p.IsKnown)
            {
                return Unknown(kind.ToString());
            }

            if (!p.CarriesPieces)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.PieceNotSupported,
                    p.NameDe + " transportiert kein Stückholz",
                    p.NameEn + " does not carry log pieces");
            }

            if (pieceWeightKg > p.MaxPieceKg + 1e-3f)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.PieceTooHeavy,
                    FormatHeavyPieceHint(pieceWeightKg, true), FormatHeavyPieceHint(pieceWeightKg, false), p.MaxPieceKg);
            }

            int capacity = load.PieceCapacityOverride > 0 ? load.PieceCapacityOverride : GetPieceCapacity(kind, upgradeLevel);
            if (load.PiecesLoaded >= capacity)
            {
                return new WoodCompatibilityResult(false, WoodRejectReason.CapacityFull,
                    p.NameDe + " ist voll (" + load.PiecesLoaded + "/" + capacity + " Stücke)",
                    p.NameEn + " is full (" + load.PiecesLoaded + "/" + capacity + " pieces)", capacity);
            }

            return WoodCompatibilityResult.Ok;
        }

        /// <summary>"Zu schwer (1.330 kg) — Kran/Forwarder/Skycrane nutzen!"</summary>
        public static string FormatHeavyPieceHint(float weightKg, bool german)
        {
            return german
                ? "Zu schwer (" + FormatWeightKg(weightKg, true) + " kg) — Kran/Forwarder/Skycrane nutzen!"
                : "Too heavy (" + FormatWeightKg(weightKg, false) + " kg) - use a crane/Forwarder/Skycrane!";
        }

        #endregion

        #region Carry speed

        /// <summary>
        /// Movement speed factor while carrying wood. <b>Hand</b>: <c>Lerp(0.95, 0.50, kg/500)</c> (0 when over the 500 kg limit).
        /// <b>Vehicles</b>: <c>1 - LoadedSlowdown x saturate(loadedKg / capacityKg)</c>, capacity = piece capacity x max piece weight
        /// or the trunk total limit. Slowdown constants are tuning values in the profile table.
        /// </summary>
        public static float EvaluateCarrySpeedMultiplier(string vehicleId, float loadedKg, int upgradeLevel)
        {
            return TryResolve(vehicleId, out WoodVehicleKind kind) ? EvaluateCarrySpeedMultiplier(kind, loadedKg, upgradeLevel) : 1f;
        }

        public static float EvaluateCarrySpeedMultiplier(WoodVehicleKind kind, float loadedKg, int upgradeLevel)
        {
            if (loadedKg <= 0f)
            {
                return 1f;
            }

            if (kind == WoodVehicleKind.Hand)
            {
                return WoodEconomyConstants.IsHandCarryable(loadedKg) ? WoodEconomyConstants.GetCarrySpeedFactor(loadedKg) : 0f;
            }

            WoodVehicleProfile p = GetProfile(kind);
            if (!p.IsKnown || p.LoadedSlowdown <= 0f)
            {
                return 1f;
            }

            float capacityKg = Mathf.Max(
                GetPieceCapacity(kind, upgradeLevel) * Mathf.Max(0f, p.MaxPieceKg),
                GetTrunkTotalKg(kind, upgradeLevel));
            if (kind == WoodVehicleKind.HandCart)
            {
                capacityKg = p.PiecesBase * 500f;
            }

            float fill = capacityKg > 0f ? Mathf.Clamp01(loadedKg / capacityKg) : 1f;
            return Mathf.Clamp(1f - p.LoadedSlowdown * fill, 0.2f, 1f);
        }

        #endregion

        #region Harvester

        public struct HarvesterFellPlan
        {
            public bool CanFell;
            public int ToolTier;
            public bool AutoBuck;
            public bool AutoDebark;
            public int BonusPieces;
            public string HintDe;
            public string HintEn;
        }

        /// <summary>Harvester tool tier: base 3, 4 from "Säge-Leistung" level 3 (Ancient Sequoia needs 3, Ironwood 4).</summary>
        public static int GetHarvesterToolTier(int sawUpgradeLevel)
        {
            return HarvesterBaseToolTier + (sawUpgradeLevel >= HarvesterTier4SawLevel ? 1 : 0);
        }

        public static bool CanHarvesterFell(int speciesTier, int sawUpgradeLevel, int autoDelimbLevel)
        {
            return GetHarvesterFellPlan(speciesTier, sawUpgradeLevel, autoDelimbLevel).CanFell;
        }

        public static bool CanHarvesterFell(int speciesTier, int sawUpgradeLevel, int autoDelimbLevel, out string hintDe)
        {
            HarvesterFellPlan plan = GetHarvesterFellPlan(speciesTier, sawUpgradeLevel, autoDelimbLevel);
            hintDe = plan.HintDe;
            return plan.CanFell;
        }

        /// <summary>
        /// "Automatisches Entasten": Lv1+ buck the felled trunk into pieces, Lv3+ debark them, Lv4-5 +1 bonus piece on large trees.
        /// Below Lv1 the harvester leaves the whole <c>LogTrunk</c> on the ground.
        /// </summary>
        public static HarvesterFellPlan GetHarvesterFellPlan(int speciesTier, int sawUpgradeLevel, int autoDelimbLevel)
        {
            int toolTier = GetHarvesterToolTier(sawUpgradeLevel);
            HarvesterFellPlan plan = new HarvesterFellPlan
            {
                ToolTier = toolTier,
                CanFell = speciesTier <= toolTier,
                AutoBuck = autoDelimbLevel >= HarvesterAutoBuckLevel,
                AutoDebark = autoDelimbLevel >= HarvesterAutoDebarkLevel,
                BonusPieces = autoDelimbLevel >= HarvesterBonusPieceLevel ? 1 : 0,
                HintDe = string.Empty,
                HintEn = string.Empty
            };

            if (!plan.CanFell)
            {
                bool needsSawLevel = speciesTier >= HarvesterBaseToolTier + 1;
                plan.HintDe = needsSawLevel
                    ? "Harvester: Säge-Leistung Lv " + HarvesterTier4SawLevel + " nötig (Tier " + speciesTier + ")"
                    : "Harvester-Tier " + toolTier + " reicht nicht für Tier " + speciesTier;
                plan.HintEn = needsSawLevel
                    ? "Harvester: saw power level " + HarvesterTier4SawLevel + " required (tier " + speciesTier + ")"
                    : "Harvester tier " + toolTier + " is too low for tier " + speciesTier;
                plan.AutoBuck = false;
                plan.AutoDebark = false;
                plan.BonusPieces = 0;
            }

            return plan;
        }

        #endregion

        #region Recommendations / utilities

        /// <summary>Names of the vehicles that can haul such a trunk at their maximum upgrade level (for HUD hints).</summary>
        public static string DescribeTrunkHaulers(float trunkWeightKg, float trunkLengthMeters, bool german)
        {
            string result = string.Empty;
            for (int i = 0; i < Profiles.Length; i++)
            {
                WoodVehicleProfile p = Profiles[i];
                if (!p.CarriesTrunks)
                {
                    continue;
                }

                if (!EvaluateTrunk(p.Kind, trunkWeightKg, trunkLengthMeters, MaxUpgradeLevel).Allowed)
                {
                    continue;
                }

                result += (result.Length > 0 ? ", " : string.Empty) + p.Name(german);
            }

            return result;
        }

        /// <summary>Vehicles able to lift a piece of that weight (heavy pieces list the cranes only).</summary>
        public static string DescribePieceHaulers(float pieceWeightKg, bool german)
        {
            string result = string.Empty;
            for (int i = 0; i < Profiles.Length; i++)
            {
                WoodVehicleProfile p = Profiles[i];
                if (!p.CarriesPieces || p.Kind == WoodVehicleKind.Hand || p.Kind == WoodVehicleKind.HandCart || pieceWeightKg > p.MaxPieceKg)
                {
                    continue;
                }

                result += (result.Length > 0 ? ", " : string.Empty) + p.Name(german);
            }

            return result;
        }

        /// <summary>Weight of a piece in kg: LogPiece.WeightKg when Stream E added it, otherwise the species catalog value, otherwise 0 (unknown).</summary>
        public static float ResolvePieceWeightKg(LogPiece piece)
        {
            if (piece == null)
            {
                return 0f;
            }

            if (WoodPieceMembers.TryGetNumber(piece, WoodPieceMembers.WeightNames, out float kg) && kg > 0f)
            {
                return kg;
            }

            return WoodSpeciesCatalog.TryGet(piece.Definition, out WoodSpeciesSpec spec) ? spec.PieceWeightKg : 0f;
        }

        public static float ResolvePieceLengthMeters(LogPiece piece)
        {
            if (piece == null)
            {
                return 0f;
            }

            if (WoodPieceMembers.TryGetNumber(piece, WoodPieceMembers.LengthNames, out float m) && m > 0f)
            {
                return m;
            }

            return WoodSpeciesCatalog.TryGet(piece.Definition, out WoodSpeciesSpec spec) ? spec.PieceLengthMeters : 0f;
        }

        /// <summary>Diameter of a piece; derived from the actual weight when the piece does not store it (weight scales with radius squared).</summary>
        public static float ResolvePieceDiameterMeters(LogPiece piece)
        {
            if (piece == null)
            {
                return 0f;
            }

            if (WoodPieceMembers.TryGetNumber(piece, WoodPieceMembers.DiameterNames, out float m) && m > 0f)
            {
                return m;
            }

            if (!WoodSpeciesCatalog.TryGet(piece.Definition, out WoodSpeciesSpec spec))
            {
                return 0f;
            }

            float weight = ResolvePieceWeightKg(piece);
            float ratio = spec.PieceWeightKg > 0 && weight > 0f ? weight / spec.PieceWeightKg : 1f;
            return spec.TrunkDiameterMeters * Mathf.Sqrt(ratio);
        }

        /// <summary>Thousands-grouped integer kg ("1.330" German, "1,330" English) without depending on the runtime's ICU data.</summary>
        public static string FormatWeightKg(float kg, bool german)
        {
            long value = (long)Math.Round(kg, MidpointRounding.AwayFromZero);
            string digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
            char sep = german ? '.' : ',';
            System.Text.StringBuilder sb = new System.Text.StringBuilder(digits.Length + 4);
            if (value < 0)
            {
                sb.Append('-');
            }

            for (int i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0)
                {
                    sb.Append(sep);
                }

                sb.Append(digits[i]);
            }

            return sb.ToString();
        }

        private static WoodCompatibilityResult Unknown(string id)
        {
            return new WoodCompatibilityResult(false, WoodRejectReason.UnknownVehicle,
                "Unbekanntes Fahrzeug '" + id + "'", "Unknown vehicle '" + id + "'");
        }

        #endregion

        #region Self test

        /// <summary>Engine-free check of the matrix against the design doc (all 14 vehicles + hand cart resolve, limits, hints).</summary>
        public static bool RunSelfTest(out string report)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int errors = 0;

            void Expect(bool condition, string message)
            {
                if (!condition)
                {
                    errors++;
                    sb.AppendLine("FAIL " + message);
                }
            }

            for (int i = 0; i < WoodVehicleIds.AllVehicles.Length; i++)
            {
                Expect(TryResolve(WoodVehicleIds.AllVehicles[i], out _), "id does not resolve: " + WoodVehicleIds.AllVehicles[i]);
            }

            Expect(Resolve("hand_cart") == WoodVehicleKind.HandCart, "hand_cart");
            Expect(Resolve("pickup_truck") == WoodVehicleKind.Pickup, "legacy pickup_truck");
            Expect(ProfileCount == 16, "profile count " + ProfileCount);

            WoodSpeciesSpec sequoia = WoodSpeciesCatalog.Get(WoodSpeciesId.AncientSequoia);
            WoodSpeciesSpec ironwood = WoodSpeciesCatalog.Get(WoodSpeciesId.Ironwood);
            WoodSpeciesSpec maple = WoodSpeciesCatalog.Get(WoodSpeciesId.GoldenMaple);

            Expect(!EvaluatePiece(WoodVehicleIds.HandCart, sequoia.PieceWeightKg, 5).Allowed, "hand cart must reject 1330 kg");
            Expect(!EvaluatePiece(WoodVehicleIds.LogTruck, 601f, 5).Allowed && EvaluatePiece(WoodVehicleIds.LogTruck, 600f, 0).Allowed, "log truck 600 kg limit");
            Expect(!EvaluatePiece(WoodVehicleIds.Pickup, 501f, 5).Allowed && EvaluatePiece(WoodVehicleIds.Pickup, 500f, 0).Allowed, "pickup 500 kg limit");
            Expect(EvaluatePiece(WoodVehicleIds.Forwarder, ironwood.PieceWeightKg, 0).Allowed, "forwarder must lift 1597 kg");
            Expect(EvaluatePiece(WoodVehicleIds.MobileSawmill, ironwood.PieceWeightKg, 0).Allowed, "mobile sawmill must take 1597 kg");
            Expect(!EvaluatePiece(WoodVehicleIds.Forwarder, 2001f, 5).Allowed, "forwarder 2000 kg limit");
            Expect(!EvaluatePiece(WoodVehicleIds.BiomassTruck, 10f, 0).Allowed, "biomass truck carries no pieces");

            Expect(EvaluatePiece(WoodVehicleIds.LogTruck, 100f, 0, new WoodVehicleLoad { PiecesLoaded = 8 }).Reason == WoodRejectReason.CapacityFull, "log truck capacity 8");
            Expect(EvaluatePiece(WoodVehicleIds.LogTruck, 100f, 5, new WoodVehicleLoad { PiecesLoaded = 17 }).Allowed, "log truck capacity 18 at lv5");

            Expect(!EvaluateTrunk(WoodVehicleIds.LogTruck, 452f, 7.2f, 5).Allowed, "log truck rejects whole trunks");
            Expect(EvaluateTrunk(WoodVehicleIds.Skidder, 2140f, 10.5f, 0).Allowed, "skidder pulls cypress trunk");
            Expect(!EvaluateTrunk(WoodVehicleIds.Skidder, maple.TotalWeightKg, maple.TrunkLengthMeters, 0).Allowed, "skidder lv0 limit 2500 kg");
            Expect(EvaluateTrunk(WoodVehicleIds.LongLogTruck, maple.TotalWeightKg, maple.TrunkLengthMeters, 0).Allowed, "long log truck takes 12 m maple");
            Expect(EvaluateTrunk(WoodVehicleIds.LongLogTruck, sequoia.TotalWeightKg, sequoia.TrunkLengthMeters, 5).Reason == WoodRejectReason.TrunkTooLong, "long log truck rejects 20 m sequoia");
            Expect(EvaluateTrunk(WoodVehicleIds.HeavyLogTruck, sequoia.TotalWeightKg, sequoia.TrunkLengthMeters, 0).Allowed, "heavy truck takes 20 m sequoia");
            Expect(EvaluateTrunk(WoodVehicleIds.Skycrane, ironwood.TotalWeightKg, ironwood.TrunkLengthMeters, 5).Allowed, "skycrane lv5 lifts ironwood trunk");
            Expect(!EvaluateTrunk(WoodVehicleIds.Skycrane, sequoia.TotalWeightKg, sequoia.TrunkLengthMeters, 0).Allowed, "skycrane lv0 cannot lift sequoia trunk");

            Expect(CanHarvesterFell(3, 0, 0) && !CanHarvesterFell(4, 2, 0) && CanHarvesterFell(4, 3, 0), "harvester tier gate");
            HarvesterFellPlan plan = GetHarvesterFellPlan(1, 0, 3);
            Expect(plan.AutoBuck && plan.AutoDebark && plan.BonusPieces == 0, "harvester auto-delimb lv3");

            Expect(Mathf.Abs(EvaluateCarrySpeedMultiplier(WoodVehicleKind.Hand, 250f, 0) - 0.725f) < 1e-4f, "hand carry speed lerp");
            Expect(EvaluateCarrySpeedMultiplier(WoodVehicleKind.Hand, 501f, 0) == 0f, "hand cannot carry > 500 kg");
            Expect(EvaluateCarrySpeedMultiplier(WoodVehicleKind.Tractor, 0f, 0) == 1f, "empty vehicle full speed");

            Expect(FormatWeightKg(1330f, true) == "1.330" && FormatWeightKg(10640f, false) == "10,640" && FormatWeightKg(57f, true) == "57", "weight format");
            Expect(FormatHeavyPieceHint(1330f, true) == "Zu schwer (1.330 kg) — Kran/Forwarder/Skycrane nutzen!", "heavy hint text");

            sb.Insert(0, errors == 0 ? "[WoodVehicleCompatibility] RunSelfTest PASS\n" : "[WoodVehicleCompatibility] RunSelfTest FAIL (" + errors + ")\n");
            report = sb.ToString();
            return errors == 0;
        }

        #endregion
    }

    /// <summary>
    /// Reads optional numeric members (property or field) of <see cref="LogPiece"/> by name so Stream D keeps compiling before and after
    /// Stream E adds <c>WeightKg</c> / <c>LengthMeters</c> / <c>DiameterMeters</c>. Lookups are cached per name; misses are cached too.
    /// </summary>
    internal static class WoodPieceMembers
    {
        public static readonly string[] WeightNames = { "WeightKg", "weightKg", "_weightKg" };
        public static readonly string[] LengthNames = { "LengthMeters", "lengthMeters", "_lengthMeters" };
        public static readonly string[] DiameterNames = { "DiameterMeters", "diameterMeters", "_diameterMeters" };

        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly System.Collections.Generic.Dictionary<string, MemberInfo> Cache =
            new System.Collections.Generic.Dictionary<string, MemberInfo>(8);

        public static bool TryGetNumber(LogPiece piece, string[] names, out float value)
        {
            value = 0f;
            Type type = piece.GetType();
            for (int i = 0; i < names.Length; i++)
            {
                MemberInfo member = Find(type, names[i]);
                if (member == null)
                {
                    continue;
                }

                object raw = member is PropertyInfo p ? p.GetValue(piece) : ((FieldInfo)member).GetValue(piece);
                if (raw is float f)
                {
                    value = f;
                    return true;
                }

                if (raw is int n)
                {
                    value = n;
                    return true;
                }

                if (raw is double d)
                {
                    value = (float)d;
                    return true;
                }
            }

            return false;
        }

        private static MemberInfo Find(Type type, string name)
        {
            string key = type.FullName + "." + name;
            if (Cache.TryGetValue(key, out MemberInfo cached))
            {
                return cached;
            }

            MemberInfo found = (MemberInfo)type.GetProperty(name, Flags) ?? type.GetField(name, Flags);
            Cache[key] = found;
            return found;
        }
    }
}
