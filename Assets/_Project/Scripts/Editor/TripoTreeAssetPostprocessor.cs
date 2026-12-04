using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Enforces import settings for the Tripo tree FBX models and palette textures so a fresh checkout imports
    /// them identically (no auto colliders, no embedded materials, readable meshes for LOD generation).
    /// </summary>
    internal sealed class TripoTreeAssetPostprocessor : AssetPostprocessor
    {
        public const string TreesRoot = "Assets/_Project/Art/Models/Environment/Trees/";

        private static bool IsTreeModel(string path)
        {
            return path.StartsWith(TreesRoot, System.StringComparison.OrdinalIgnoreCase)
                   && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);
        }

        private void OnPreprocessModel()
        {
            if (!IsTreeModel(assetPath))
            {
                return;
            }

            ModelImporter importer = (ModelImporter)assetImporter;
            // globalScale is intentionally left alone: TreeVariantBuilder calibrates it per tree so the mesh is
            // exactly recommended_ingame_height_m tall, and the value lives in the committed .meta.
            importer.useFileScale = false;
            importer.addCollider = false;
            importer.isReadable = true;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importBlendShapes = false;
            importer.importVisibility = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.weldVertices = true;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.None;
            importer.generateSecondaryUV = false;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            importer.preserveHierarchy = false;
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(TreesRoot, System.StringComparison.OrdinalIgnoreCase)
                || !assetPath.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            TextureImporter importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 1;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.crunchedCompression = false;
            importer.isReadable = false;
        }
    }
}
