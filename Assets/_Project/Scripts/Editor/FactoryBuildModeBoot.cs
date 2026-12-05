using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// When Temp/factory-build-mode-run.txt appears, exit Play if needed then build catalog assets.
    /// Lets the open Unity instance pick up Baumodus work without a second batchmode lock.
    /// </summary>
    [InitializeOnLoad]
    public static class FactoryBuildModeBoot
    {
        private const string Sentinel = "Temp/factory-build-mode-run.txt";
        private static bool _hooked;

        static FactoryBuildModeBoot()
        {
            if (_hooked)
            {
                return;
            }

            _hooked = true;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (!File.Exists(Sentinel))
            {
                return;
            }

            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.isPlaying = false;
                return;
            }

            try
            {
                File.Delete(Sentinel);
            }
            catch
            {
                // retry next tick
                return;
            }

            EditorApplication.update -= Tick;
            _hooked = false;
            FactoryBuildCatalogBuilder.Build();
            Debug.Log("[FactoryBuildModeBoot] Catalog assets built; Unity bleibt offen.");
        }
    }
}
