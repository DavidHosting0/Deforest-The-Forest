#if UNITY_EDITOR
using System;
using System.IO;
using DeforestTheForest.World;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Applies the Blender-exported 6144 m open-world heightmap (<c>WorldHeightmap16.bytes</c>)
    /// into Unity <see cref="TerrainData"/> so Play Mode uses the designed map, not the 1400 m valley.
    /// Encoding matches tools/bake_world_map.py: little-endian uint16, row 0 = south (-half),
    /// normalized = (worldY + base_offset) / height_range.
    /// </summary>
    public static class BlenderOpenWorldTerrainBuilder
    {
        public const float MapSize = 6144f;
        public const float HalfSize = 3072f;
        public const float HeightRange = 320f;
        public const float BaseOffset = 40f;
        public const int HeightResolution = 2049;
        public const int AlphamapResolution = 1024;
        public const string HeightBytesResource = "Terrain/WorldHeightmap16";
        public const string HeightBytesAssetPath = "Assets/_Project/Resources/Terrain/WorldHeightmap16.bytes";
        public const string MetaAssetPath = "Assets/_Project/Resources/Terrain/world_terrain_meta.json";
        public const string LandmarksAssetPath = "Assets/_Project/Resources/Terrain/world_landmarks.json";
        public const string LandmarksExportPath = "Art/Blender/Export/world_landmarks.json";

        public static string HeightmapSha256()
        {
            string path = Path.GetFullPath(HeightBytesAssetPath);
            if (!File.Exists(path))
            {
                return "missing";
            }

            using var sha = System.Security.Cryptography.SHA256.Create();
            using FileStream stream = File.OpenRead(path);
            byte[] hash = sha.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", string.Empty);
        }

        public static bool TryLoadHeightBytes(out byte[] raw, out int resolution)
        {
            raw = null;
            resolution = 0;

            TextAsset ta = Resources.Load<TextAsset>(HeightBytesResource);
            if (ta != null && ta.bytes != null && ta.bytes.Length >= 8)
            {
                raw = ta.bytes;
            }
            else if (File.Exists(HeightBytesAssetPath))
            {
                raw = File.ReadAllBytes(HeightBytesAssetPath);
            }

            if (raw == null || raw.Length < 8)
            {
                return false;
            }

            int count = raw.Length / 2;
            int res = Mathf.RoundToInt(Mathf.Sqrt(count));
            if (res * res != count)
            {
                return false;
            }

            resolution = res;
            return true;
        }

        public static float[,] LoadNormalizedHeights()
        {
            if (!TryLoadHeightBytes(out byte[] raw, out int res))
            {
                throw new InvalidOperationException(
                    "[BlenderOpenWorld] Missing or invalid WorldHeightmap16.bytes (expected square LE uint16 grid).");
            }

            float[,] heights = new float[res, res];
            for (int z = 0; z < res; z++)
            {
                int row = z * res;
                for (int x = 0; x < res; x++)
                {
                    int i = (row + x) * 2;
                    ushort sample = (ushort)(raw[i] | (raw[i + 1] << 8));
                    heights[z, x] = sample / 65535f;
                }
            }

            return heights;
        }

        public const string Splat0ExportPath = "Art/Blender/Export/world_ground_splat0_4096.png";
        public const string Splat1ExportPath = "Art/Blender/Export/world_ground_splat1_4096.png";

        /// <summary>Resizes terrain data and writes the Blender open-world heightmap + splat layers.</summary>
        public static void ApplyHeightmap(TerrainData data, bool showProgress = true)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            float[,] heights = LoadNormalizedHeights();
            int res = heights.GetLength(0);

            if (showProgress)
            {
                EditorUtility.DisplayProgressBar("Blender open world", "Applying 6144 m heightmap…", 0.2f);
            }

            data.heightmapResolution = res;
            data.size = new Vector3(MapSize, HeightRange, MapSize);
            data.SetHeights(0, 0, heights);

            ApplyGroundTexturesAndSplats(data, heights, showProgress);

            if (showProgress)
            {
                EditorUtility.ClearProgressBar();
            }

            Debug.Log($"[BlenderOpenWorld] TerrainData set to {MapSize:0} m, height {HeightRange:0} m, res {res}, sha256={HeightmapSha256()}");
        }

        /// <summary>
        /// Re-binds TerrainLayers (stylized LP albedo + light normals) and writes alphamaps from Blender splat PNGs
        /// when available. Safe to call on an already-resized 6144 m TerrainData without touching heights.
        /// </summary>
        public static void ApplyGroundTexturesAndSplats(TerrainData data, float[,] heightsOrNull = null, bool showProgress = true)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            TerrainLayer[] layers = WorldBiomeTerrainBuilder.EnsureTerrainLayers();
            // Force texture rebind — batchmode -nographics can leave diffuse slots empty → grey ground.
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i] != null && layers[i].diffuseTexture == null)
                {
                    Debug.LogWarning($"[BlenderOpenWorld] TerrainLayer[{i}] {layers[i].name} missing diffuseTexture after Ensure.");
                }
            }

            data.terrainLayers = layers;
            data.alphamapResolution = AlphamapResolution;

            float[,,] alpha;
            if (TryLoadBlenderAlphamaps(AlphamapResolution, out alpha, showProgress))
            {
                data.SetAlphamaps(0, 0, alpha);
                Debug.Log($"[BlenderOpenWorld] Applied Blender splat0/splat1 alphamaps at {AlphamapResolution}.");
            }
            else
            {
                float[,] heights = heightsOrNull ?? LoadNormalizedHeights();
                data.SetAlphamaps(0, 0, BuildSimpleAlphamaps(heights, showProgress));
                Debug.LogWarning("[BlenderOpenWorld] Blender splat PNGs missing/unreadable — used slope-based green alphamap fallback.");
            }

            EditorUtility.SetDirty(data);
        }

        public static Vector3 TerrainOrigin => new Vector3(-HalfSize, -BaseOffset, -HalfSize);

        public static bool TerrainLooksOpenWorld(TerrainData data)
        {
            return data != null
                   && data.size.x >= 4000f
                   && data.size.z >= 4000f
                   && data.heightmapResolution >= 1025;
        }

        /// <summary>
        /// Load Blender control maps (4096 RGBA8, row0=north) into Unity alphamap [z,x,layer]
        /// with z=0 at south. Downsamples with box filter to <paramref name="outRes"/>.
        /// </summary>
        public static bool TryLoadBlenderAlphamaps(int outRes, out float[,,] alpha, bool showProgress = false)
        {
            alpha = null;
            if (!File.Exists(Splat0ExportPath) || !File.Exists(Splat1ExportPath))
            {
                return false;
            }

            Texture2D splat0 = LoadPngUncompressed(Splat0ExportPath);
            Texture2D splat1 = LoadPngUncompressed(Splat1ExportPath);
            if (splat0 == null || splat1 == null)
            {
                return false;
            }

            try
            {
                int src = splat0.width;
                if (splat0.height != src || splat1.width != src || splat1.height != src)
                {
                    return false;
                }

                Color32[] px0 = splat0.GetPixels32();
                Color32[] px1 = splat1.GetPixels32();
                alpha = new float[outRes, outRes, 8];
                float scale = src / (float)outRes;

                for (int az = 0; az < outRes; az++)
                {
                    if (showProgress && (az & 31) == 0)
                    {
                        EditorUtility.DisplayProgressBar("Blender open world", "Importing splat maps", az / (float)outRes);
                    }

                    // Unity az=0 → south (-half). PNG row 0 → north (+half).
                    int srcRow0 = Mathf.Clamp(src - 1 - Mathf.FloorToInt((az + 0.5f) * scale), 0, src - 1);
                    for (int ax = 0; ax < outRes; ax++)
                    {
                        int srcCol = Mathf.Clamp(Mathf.FloorToInt((ax + 0.5f) * scale), 0, src - 1);
                        int idx = srcRow0 * src + srcCol;
                        Color32 c0 = px0[idx];
                        Color32 c1 = px1[idx];
                        float r0 = c0.r, g0 = c0.g, b0 = c0.b, a0 = c0.a;
                        float r1 = c1.r, g1 = c1.g, b1 = c1.b, a1 = c1.a;
                        float sum = r0 + g0 + b0 + a0 + r1 + g1 + b1 + a1;
                        if (sum < 1f)
                        {
                            alpha[az, ax, 0] = 1f;
                            continue;
                        }

                        float inv = 1f / sum;
                        alpha[az, ax, 0] = r0 * inv;
                        alpha[az, ax, 1] = g0 * inv;
                        alpha[az, ax, 2] = b0 * inv;
                        alpha[az, ax, 3] = a0 * inv;
                        alpha[az, ax, 4] = r1 * inv;
                        alpha[az, ax, 5] = g1 * inv;
                        alpha[az, ax, 6] = b1 * inv;
                        alpha[az, ax, 7] = a1 * inv;
                    }
                }

                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(splat0);
                UnityEngine.Object.DestroyImmediate(splat1);
            }
        }

        private static Texture2D LoadPngUncompressed(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!tex.LoadImage(bytes, markNonReadable: false))
            {
                UnityEngine.Object.DestroyImmediate(tex);
                return null;
            }

            return tex;
        }

        private static float[,,] BuildSimpleAlphamaps(float[,] heights, bool showProgress)
        {
            int res = AlphamapResolution;
            int hres = heights.GetLength(0);
            float[,,] alpha = new float[res, res, 8];
            float hstep = MapSize / (hres - 1);

            for (int az = 0; az < res; az++)
            {
                if (showProgress && (az & 31) == 0)
                {
                    EditorUtility.DisplayProgressBar("Blender open world", "Splat layers", az / (float)res);
                }

                float wz = -HalfSize + (az + 0.5f) * (MapSize / res);
                for (int ax = 0; ax < res; ax++)
                {
                    float wx = -HalfSize + (ax + 0.5f) * (MapSize / res);
                    int hx = Mathf.Clamp(Mathf.RoundToInt((wx + HalfSize) / hstep), 1, hres - 2);
                    int hz = Mathf.Clamp(Mathf.RoundToInt((wz + HalfSize) / hstep), 1, hres - 2);
                    float h = heights[hz, hx];
                    float dhx = (heights[hz, hx + 1] - heights[hz, hx - 1]) * HeightRange / (2f * hstep);
                    float dhz = (heights[hz + 1, hx] - heights[hz - 1, hx]) * HeightRange / (2f * hstep);
                    float slope = Mathf.Atan(Mathf.Sqrt(dhx * dhx + dhz * dhz)) * Mathf.Rad2Deg;
                    float worldY = h * HeightRange - BaseOffset;

                    float rock = Mathf.SmoothStep(18f, 42f, slope);
                    float river = worldY < -1.5f ? 1f : 0f;
                    float swamp = (river < 0.5f && worldY < 2f && slope < 8f) ? 0.35f : 0f;
                    float trail = 0f;
                    float clearing = Vector2.Distance(new Vector2(wx, wz), WorldBiomeMap.ClearingCenter) < 40f ? 0.55f : 0f;
                    float moss = (1f - rock) * (1f - river) * 0.25f;
                    float ash = 0f;
                    float forest = Mathf.Clamp01(1f - rock - river - swamp - clearing - moss);

                    float[] w =
                    {
                        forest + clearing * 0.35f,
                        moss,
                        clearing * 0.65f + trail,
                        trail,
                        rock,
                        swamp,
                        river,
                        ash
                    };
                    float sum = 0f;
                    for (int i = 0; i < 8; i++)
                    {
                        sum += w[i];
                    }

                    float inv = sum > 1e-5f ? 1f / sum : 0f;
                    if (inv == 0f)
                    {
                        alpha[az, ax, 0] = 1f;
                        continue;
                    }

                    for (int i = 0; i < 8; i++)
                    {
                        alpha[az, ax, i] = w[i] * inv;
                    }
                }
            }

            return alpha;
        }
    }
}
#endif
