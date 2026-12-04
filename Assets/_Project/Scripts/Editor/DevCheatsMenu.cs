using UnityEditor;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.EditorTools
{
    /// <summary>Editor menu wrappers for Play Mode DEV cheats (cash / SellZone stems / spawn logs).</summary>
    public static class DevCheatsMenu
    {
        private const string MenuRoot = "Tools/Deforest/Dev Cheats/";

        [MenuItem(MenuRoot + "Add Cash ($10k)", priority = 200)]
        public static void MenuAddCash()
        {
            if (!EnsurePlaying())
            {
                return;
            }

            DevCheats cheats = FindCheats();
            if (cheats != null)
            {
                cheats.GiveCash();
                return;
            }

            GameManager gm = Object.FindFirstObjectByType<GameManager>();
            if (gm == null || !gm.TryAddCurrency(DevCheats.DefaultCashGrant, "DEV cheat"))
            {
                Debug.LogWarning("[DevCheats] No GameManager / DevCheats in the loaded scene.");
                return;
            }

            Debug.Log($"[DevCheats] +${DevCheats.DefaultCashGrant:0} via GameManager (no DevCheats component).");
        }

        [MenuItem(MenuRoot + "Add Log Stems + raw_log (garage unlock)", priority = 201)]
        public static void MenuAddLogs()
        {
            if (!EnsurePlaying())
            {
                return;
            }

            DevCheats cheats = FindCheats();
            if (cheats != null)
            {
                cheats.GiveLogs();
                return;
            }

            SellZone zone = Object.FindFirstObjectByType<SellZone>();
            GameManager gm = Object.FindFirstObjectByType<GameManager>();
            if (zone == null && gm == null)
            {
                Debug.LogWarning("[DevCheats] No SellZone / GameManager / DevCheats in the loaded scene.");
                return;
            }

            zone?.DebugAddLogStems(DevCheats.DefaultStemGrant);
            gm?.AddResource(DevCheats.RawLogResourceId, DevCheats.DefaultRawLogGrant);
            int deposited = zone != null ? zone.LogStemsDeposited : 0;
            Debug.Log($"[DevCheats] stems total {deposited}, raw_log via GameManager (no DevCheats component).");
        }

        [MenuItem(MenuRoot + "Spawn Log Near Player", priority = 202)]
        public static void MenuSpawnLog()
        {
            if (!EnsurePlaying())
            {
                return;
            }

            DevCheats cheats = FindCheats();
            if (cheats != null)
            {
                cheats.SpawnLogs(1);
                return;
            }

            Debug.LogWarning("[DevCheats] DevCheats component missing — rebuild Vertical Slice or press F7 in a DEV scene.");
        }

        [MenuItem(MenuRoot + "Toggle Free Vehicles (Garage)", priority = 203)]
        public static void MenuToggleFreeVehicles()
        {
            if (!EnsurePlaying())
            {
                return;
            }

            DevCheats cheats = FindCheats();
            if (cheats == null)
            {
                Debug.LogWarning("[DevCheats] DevCheats component missing — rebuild Vertical Slice.");
                return;
            }

            cheats.SetVehicleCheat(!DevCheats.VehicleCheatActive);
        }

        [MenuItem(MenuRoot + "Spawn Selected Vehicle Near Player", priority = 204)]
        public static void MenuSpawnVehicle()
        {
            if (!EnsurePlaying())
            {
                return;
            }

            DevCheats cheats = FindCheats();
            if (cheats == null)
            {
                Debug.LogWarning("[DevCheats] DevCheats component missing — rebuild Vertical Slice.");
                return;
            }

            cheats.SpawnVehicle();
        }

        [MenuItem(MenuRoot + "Print Cheat Keys", priority = 220)]
        public static void MenuPrintKeys()
        {
            Debug.Log($"[DevCheats] {DevCheats.HintText}");
        }

        private static bool EnsurePlaying()
        {
            if (EditorApplication.isPlaying)
            {
                return true;
            }

            Debug.LogWarning("[DevCheats] Enter Play Mode first, then use Tools/Deforest/Dev Cheats.");
            return false;
        }

        private static DevCheats FindCheats()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return DevCheats.Instance != null
                ? DevCheats.Instance
                : Object.FindFirstObjectByType<DevCheats>();
#else
            return null;
#endif
        }
    }
}
