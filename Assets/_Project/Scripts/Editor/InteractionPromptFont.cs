using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Creates (once) the TextMeshPro SDF asset for Rajdhani Bold (SIL OFL 1.1, see Art/Fonts/Rajdhani/OFL.txt)
    /// used by the interaction prompt. The asset is committed; this only regenerates it when missing.
    /// </summary>
    internal static class InteractionPromptFont
    {
        public const string Folder = VerticalSliceBuilder.Root + "/Art/Fonts/Rajdhani";
        public const string FontPath = Folder + "/Rajdhani-Bold.ttf";
        public const string AssetPath = Folder + "/Rajdhani-Bold SDF.asset";

        private const string Characters =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
            "\u00C4\u00D6\u00DC\u00E4\u00F6\u00FC\u00DF\u00B7\u00D7\u2013\u2014\u2026\u00E9\u00E8\u00E0\u00E7";

        public static TMP_FontAsset Ensure()
        {
            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
            if (existing != null && existing.atlasTexture != null)
            {
                return existing;
            }

            if (!File.Exists(FontPath))
            {
                Debug.LogWarning($"[Deforest] Interaction prompt font missing at {FontPath}; using the default TMP font.");
                return null;
            }

            AssetDatabase.ImportAsset(FontPath, ImportAssetOptions.ForceSynchronousImport);
            Font font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            if (font == null)
            {
                return null;
            }

            if (existing != null)
            {
                AssetDatabase.DeleteAsset(AssetPath);
            }

            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (asset == null)
            {
                return null;
            }

            asset.name = "Rajdhani-Bold SDF";
            AssetDatabase.CreateAsset(asset, AssetPath);
            asset.atlasTexture.name = "Rajdhani-Bold Atlas";
            asset.material.name = "Rajdhani-Bold Material";
            AssetDatabase.AddObjectToAsset(asset.atlasTexture, asset);
            AssetDatabase.AddObjectToAsset(asset.material, asset);

            asset.TryAddCharacters(Characters, out string missing);
            if (!string.IsNullOrEmpty(missing))
            {
                Debug.LogWarning($"[Deforest] Rajdhani SDF is missing glyphs: {missing}");
            }

            TMP_FontAsset fallback = TMP_Settings.defaultFontAsset;
            if (fallback != null && asset.fallbackFontAssetTable != null)
            {
                asset.fallbackFontAssetTable.Add(fallback);
            }

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
        }
    }
}
