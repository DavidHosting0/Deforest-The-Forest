using UnityEditor;
using UnityEngine;
using DeforestTheForest.World;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Bakes the 1400x1400m world terrain from <see cref="WorldBiomeMap"/>: heightmap plus eight splat layers
    /// (two RGBA alphamap passes). Trees are not touched here; the jungle builder or zone streamer owns those.
    /// Layer order: 0 ForestFloor, 1 Moss, 2 BareEarth, 3 PackedTrail, 4 Rock, 5 SwampPeat, 6 Riverbed, 7 CharredAsh.
    /// </summary>
    public static class WorldBiomeTerrainBuilder
    {
        public const string Root = "Assets/_Project";
        public const string GroundTextureFolder = Root + "/Art/Textures/Ground/";
        public const string TerrainDataFolder = Root + "/Data/Terrain";
        public const string WorldTerrainAssetPath = TerrainDataFolder + "/WorldBiomeTerrainData.asset";

        /// <summary>Writes heights, terrain layers and alphamaps into the given terrain data (editor only).</summary>
        public static void WriteTerrain(TerrainData data)
        {
            WriteTerrain(data, true);
        }

        public static void WriteTerrain(TerrainData data, bool showProgress)
        {
            WorldBiomeMap.Configure(WorldBiomeConfigSO.Active.map);

            int hres = WorldBiomeMap.HeightmapResolution;
            data.heightmapResolution = hres;
            data.size = new Vector3(WorldBiomeMap.TerrainSize, WorldBiomeMap.TerrainHeight, WorldBiomeMap.TerrainSize);

            float[,] heights = BuildHeights(showProgress);
            data.SetHeights(0, 0, heights);

            data.alphamapResolution = WorldBiomeMap.AlphamapResolution;
            data.terrainLayers = EnsureTerrainLayers();
            float[,,] alpha = BuildAlphamaps(heights, showProgress);
            data.SetAlphamaps(0, 0, alpha);

            if (showProgress)
            {
                EditorUtility.ClearProgressBar();
            }
        }

        public static float[,] BuildHeights(bool showProgress)
        {
            int res = WorldBiomeMap.HeightmapResolution;
            float step = WorldBiomeMap.TerrainSize / (res - 1);
            float[,] heights = new float[res, res];
            for (int zi = 0; zi < res; zi++)
            {
                if (showProgress && (zi & 15) == 0)
                {
                    EditorUtility.DisplayProgressBar("World terrain", "Heightmap", zi / (float)res);
                }

                float wz = -WorldBiomeMap.HalfSize + zi * step;
                for (int xi = 0; xi < res; xi++)
                {
                    float wx = -WorldBiomeMap.HalfSize + xi * step;
                    heights[zi, xi] = WorldBiomeMap.SampleNormalizedHeight(wx, wz);
                }
            }

            return heights;
        }

        public static TerrainLayer[] EnsureTerrainLayers()
        {
            EnsureFolder(Root + "/Data", "Terrain");
            // Kenney-like Voronoi facet LP albedo + soft facet normals (matte). Keep 8-layer / 2-pass contract.
            return new[]
            {
                MakeLayer("TerrainLayer_ForestFloor", "LP_Grass.png", "LP_Grass_N.png", 12f, 0.18f, 0f),
                MakeLayer("TerrainLayer_Moss", "LP_GrassDark.png", "LP_GrassDark_N.png", 12f, 0.16f, 0f),
                MakeLayer("TerrainLayer_Mud", "LP_Dirt.png", "LP_Dirt_N.png", 14f, 0.18f, 0f),
                MakeLayer("TerrainLayer_RootsMulch", "LP_Path.png", "LP_Path_N.png", 14f, 0.14f, 0f),
                MakeLayer("TerrainLayer_Rock", "LP_Rock.png", "LP_Rock_N.png", 18f, 0.22f, 0f),
                MakeLayer("TerrainLayer_SwampPeat", "LP_SwampPeat.png", "LP_SwampPeat_N.png", 13f, 0.14f, 0f),
                MakeLayer("TerrainLayer_Riverbed", "LP_Riverbed.png", "LP_Riverbed_N.png", 14f, 0.16f, 0f),
                MakeLayer("TerrainLayer_CharredAsh", "LP_CharredAsh.png", "LP_CharredAsh_N.png", 13f, 0.14f, 0f)
            };
        }

        /// <summary>Alphamap [z, x, layer] with eight layers that always sum to one.</summary>
        public static float[,,] BuildAlphamaps(float[,] heights, bool showProgress)
        {
            int res = WorldBiomeMap.AlphamapResolution;
            int hres = WorldBiomeMap.HeightmapResolution;
            float texel = WorldBiomeMap.TerrainSize / res;
            float hstep = WorldBiomeMap.TerrainSize / (hres - 1);
            float[,,] alpha = new float[res, res, 8];
            BiomeSample bs = new BiomeSample { Weights = new float[9] };
            float[] w = new float[8];

            for (int az = 0; az < res; az++)
            {
                if (showProgress && (az & 7) == 0)
                {
                    EditorUtility.DisplayProgressBar("World terrain", "Splat layers", az / (float)res);
                }

                float wz = -WorldBiomeMap.HalfSize + (az + 0.5f) * texel;
                for (int ax = 0; ax < res; ax++)
                {
                    float wx = -WorldBiomeMap.HalfSize + (ax + 0.5f) * texel;
                    WorldBiomeMap.SampleBiomeNonAlloc(wx, wz, ref bs);

                    int hx = Mathf.Clamp(Mathf.RoundToInt((wx + WorldBiomeMap.HalfSize) / hstep), 1, hres - 2);
                    int hz = Mathf.Clamp(Mathf.RoundToInt((wz + WorldBiomeMap.HalfSize) / hstep), 1, hres - 2);
                    float dhx = (heights[hz, hx + 1] - heights[hz, hx - 1]) * WorldBiomeMap.TerrainHeight / (2f * hstep);
                    float dhz = (heights[hz + 1, hx] - heights[hz - 1, hx]) * WorldBiomeMap.TerrainHeight / (2f * hstep);
                    float slope = Mathf.Atan(Mathf.Sqrt(dhx * dhx + dhz * dhz)) * Mathf.Rad2Deg;

                    ComputeLayerWeights(wx, wz, slope, bs, w);
                    float sum = 0f;
                    for (int l = 0; l < 8; l++)
                    {
                        sum += w[l];
                    }

                    float inv = sum > 1e-5f ? 1f / sum : 0f;
                    if (inv == 0f)
                    {
                        alpha[az, ax, 0] = 1f;
                        continue;
                    }

                    for (int l = 0; l < 8; l++)
                    {
                        alpha[az, ax, l] = w[l] * inv;
                    }
                }
            }

            return alpha;
        }

        private static void ComputeLayerWeights(float wx, float wz, float slope, BiomeSample bs, float[] w)
        {
            float[] b = bs.Weights;
            float wClear = b[(int)BiomeType.StarterClearing];
            float wLow = b[(int)BiomeType.SoftwoodLowlands];
            float wHill = b[(int)BiomeType.HillyHardwood];
            float wSwamp = b[(int)BiomeType.SwampMoor];
            float wStony = b[(int)BiomeType.StonyRocky];
            float wAncient = b[(int)BiomeType.AncientForest];
            float wBurnt = b[(int)BiomeType.BurntForest];
            float wPlat = b[(int)BiomeType.ElevatedPlateau];

            float patchA = WorldBiomeMap.Fbm(wx, wz, 1f / 22f, 3, 311f);
            float patchB = WorldBiomeMap.Fbm(wx, wz, 1f / 9f, 2, 557f);
            float patchC = WorldBiomeMap.Fbm(wx, wz, 1f / 38f, 3, 733f);

            float forest = (wLow * 1.0f + wHill * 0.85f + wClear * 0.9f + wPlat * 0.24f + wAncient * 0.2f + wStony * 0.16f) * (0.6f + 0.55f * patchA);
            float moss = (wAncient * 1.0f + wLow * 0.22f * patchB + wHill * 0.2f * patchC + wSwamp * 0.2f + wPlat * 0.68f * (0.75f + 0.25f * patchB) + wStony * 0.28f * patchB) * (0.55f + 0.7f * patchB);
            float bare = wStony * (0.08f + 0.10f * patchC) + wPlat * (0.08f + 0.10f * patchB) + wBurnt * 0.22f * patchA
                         + wClear * 0.12f * patchB + wHill * 0.06f * patchC + wLow * 0.04f * patchB;
            float peat = wSwamp * (0.85f + 0.3f * patchA);
            float ash = wBurnt * (0.8f + 0.35f * patchB);

            float road = 1f - Smooth(1.6f, 3.6f, WorldBiomeMap.ForestRoadDistance(wx, wz));
            float ramp = WorldBiomeMap.SampleRampMask(wx, wz);
            float crossing = 0f;
            float crossingDist = WorldBiomeMap.DistanceToNearestCrossing(wx, wz, out int crossingIndex);
            if (crossingIndex >= 0)
            {
                crossing = 1f - Smooth(7f, 14f, crossingDist);
            }

            float path = Mathf.Max(road, Mathf.Max(ramp * 0.9f, crossing * 0.6f));
            float housePad = WorldBiomeMap.StarterHousePadWeight(wx, wz);
            bare += housePad * 0.8f;

            float rock = Smooth(13f, 25f, slope + (patchB - 0.5f) * 5f) + wStony * 0.55f * Smooth(6f, 16f, slope);
            float plateauWall = Smooth(0.04f, 0.5f, bs.PlateauBlend) * (1f - Smooth(0.9f, 1f, bs.PlateauBlend)) * Smooth(10f, 20f, slope);
            rock = Mathf.Clamp01(Mathf.Max(rock, plateauWall));

            float riverbed = 1f - Smooth(0.6f, 5.2f, bs.RiverSignedDist);

            w[0] = forest;
            w[1] = moss;
            w[2] = bare;
            w[3] = 0f;
            w[4] = 0f;
            w[5] = peat;
            w[6] = 0f;
            w[7] = ash;

            Normalize(w);
            ScaleExcept(w, 3, path);
            w[3] = path;
            Normalize(w);

            ScaleExcept(w, 4, rock);
            w[4] = rock;
            Normalize(w);

            ScaleExcept(w, 6, riverbed);
            w[6] = riverbed;
            Normalize(w);
        }

        private static void Normalize(float[] w)
        {
            float sum = 0f;
            for (int i = 0; i < w.Length; i++)
            {
                sum += w[i];
            }

            if (sum < 1e-5f)
            {
                w[0] = 1f;
                return;
            }

            float inv = 1f / sum;
            for (int i = 0; i < w.Length; i++)
            {
                w[i] *= inv;
            }
        }

        /// <summary>Scales every layer except <paramref name="keep"/> so the kept layer can be set to exactly <paramref name="amount"/>.</summary>
        private static void ScaleExcept(float[] w, int keep, float amount)
        {
            float others = 0f;
            for (int i = 0; i < w.Length; i++)
            {
                if (i != keep)
                {
                    others += w[i];
                }
            }

            float target = Mathf.Clamp01(1f - amount);
            float scale = others > 1e-5f ? target / others : 0f;
            for (int i = 0; i < w.Length; i++)
            {
                if (i != keep)
                {
                    w[i] *= scale;
                }
            }
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static TerrainLayer MakeLayer(
            string assetName,
            string textureFile,
            string normalFile,
            float tileSize,
            float normalScale,
            float smoothness)
        {
            string path = TerrainDataFolder + "/" + assetName + ".terrainlayer";
            string texturePath = GroundTextureFolder + textureFile;
            string normalPath = string.IsNullOrEmpty(normalFile) ? null : GroundTextureFolder + normalFile;
            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.Default);
            if (!string.IsNullOrEmpty(normalPath))
            {
                AssetDatabase.ImportAsset(normalPath, ImportAssetOptions.Default);
            }

            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            bool created = layer == null;
            if (created)
            {
                layer = new TerrainLayer();
            }

            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            layer.normalMapTexture = string.IsNullOrEmpty(normalPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            layer.tileSize = new Vector2(tileSize, tileSize);
            layer.smoothness = smoothness;
            layer.metallic = 0f;
            layer.normalScale = normalScale;

            if (created)
            {
                AssetDatabase.CreateAsset(layer, path);
            }
            else
            {
                EditorUtility.SetDirty(layer);
            }

            return layer;
        }

        private static void EnsureFolder(string parent, string name)
        {
            string full = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(full))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        [MenuItem("Tools/Deforest/World/Bake Biome Terrain Asset")]
        public static void BakeTerrainAsset()
        {
            EnsureFolder(Root + "/Data", "Terrain");
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(WorldTerrainAssetPath);
            bool created = data == null;
            if (created)
            {
                data = new TerrainData { name = "WorldBiomeTerrainData" };
                AssetDatabase.CreateAsset(data, WorldTerrainAssetPath);
            }

            WriteTerrain(data, true);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log("[WorldBiomeTerrainBuilder] Baked " + WorldTerrainAssetPath + (created ? " (new)" : " (updated)")
                      + ". Assign it to the scene Terrain and TerrainCollider; the jungle trees are not modified.");
        }

        [MenuItem("Tools/Deforest/World/Log Biome Samples")]
        public static void LogBiomeSamples()
        {
            Vector2[] points =
            {
                WorldBiomeMap.ClearingCenter, WorldBiomeMap.StarterHouseXz, new Vector2(-100f, -188f),
                new Vector2(270f, 25f), new Vector2(-380f, 360f), new Vector2(385f, 295f)
            };
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 p = points[i];
                Debug.Log("[WorldBiomeMap] (" + p.x + ", " + p.y + ") h=" + WorldBiomeMap.SampleHeightMeters(p.x, p.y).ToString("F2")
                          + " biome=" + WorldBiomeMap.SamplePrimaryBiome(p.x, p.y));
            }
        }
    }
}
