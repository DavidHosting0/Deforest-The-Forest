using System;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch screenshot proofs for the Tripo tree variants (edit-mode renders, no play mode needed).
    /// -executeMethod DeforestTheForest.EditorTools.TreeProofCli.CaptureModelProofs | CaptureForestProofs
    /// </summary>
    public static class TreeProofCli
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string OutDir = @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media\trees";

        /// <summary>
        /// Captures the 4 distance-rendering proof shots (near, mid, far, horizon) and logs exact
        /// per-view timing + rendered tree/LOD stats.
        /// </summary>
        public static void CaptureRenderOptProofsBefore()
        {
            CaptureRenderOptProofsInternal("before", Path.Combine(Directory.GetCurrentDirectory(), "Logs"));
        }

        public static void CaptureRenderOptProofs()
        {
            CaptureRenderOptProofsInternal("render-opt", @"C:\Users\ytmad\AppData\Local\Cursor\AgentStores\cursor_agent_stores\bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254\files\media");
        }

        private static void CaptureRenderOptProofsInternal(string prefix, string outDir)
        {
            StringBuilder report = new StringBuilder();
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
                if (terrain == null)
                {
                    throw new InvalidOperationException("No terrain in VerticalSlice");
                }

                Directory.CreateDirectory(outDir);
                Vector3 clearing = FindClearing(terrain, report);
                Vector3 origin = terrain.transform.position;
                float clearingGround = terrain.SampleHeight(clearing) + origin.y;

                (string tag, Vector3 eye, Vector3 target, float fov)[] shots =
                {
                    ("near", clearing + new Vector3(4f, 1.8f, 18f), clearing + new Vector3(18f, 4.5f, 44f), 60f),
                    ("mid", clearing + new Vector3(0f, 1.8f, 0f), clearing + new Vector3(30f, 4f, 40f), 60f),
                    ("far", clearing + new Vector3(-55f, 38f, -75f), clearing + new Vector3(45f, 4f, 40f), 60f),
                    ("horizon", new Vector3(clearing.x, clearingGround + 24f, clearing.z - 28f), new Vector3(clearing.x + 160f, clearingGround + 16f, clearing.z + 200f), 60f)
                };

                foreach (var shot in shots)
                {
                    GameObject camGo = new GameObject("_OptProofCam");
                    Camera cam = camGo.AddComponent<Camera>();
                    cam.fieldOfView = shot.fov;
                    cam.nearClipPlane = 0.12f;
                    cam.farClipPlane = 1200f;
                    cam.transform.position = shot.eye;
                    cam.transform.LookAt(shot.target);
                    cam.allowHDR = false;

                    RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;
                    for (int w = 0; w < 3; w++)
                    {
                        cam.Render();
                    }

                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    Texture2D probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
                    for (int f = 0; f < 8; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }
                    sw.Stop();
                    UnityEngine.Object.DestroyImmediate(probe);

                    cam.Render();
                    RenderTexture.active = rt;
                    Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();

                    string fileName = $"{prefix}-{shot.tag}.png";
                    string path = Path.Combine(outDir, fileName);
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    ForestRenderOptimizer opt = ForestRenderOptimizer.Instance;
                    string optStats = opt != null && opt.Settings.useZoneInstancedTreeRenderer
                        ? $" | visibleTrees={opt.LastVisibleTrees} LOD0/1/2/3={opt.LastLod0Count}/{opt.LastLod1Count}/{opt.LastLod2Count}/{opt.LastLod3Count} instCalls={opt.LastInstancedDrawCalls} treeTris={opt.LastSubmittedTriangles / 1000f:0.0}k"
                        : string.Empty;
                    report.AppendLine($"{shot.tag,-8} | {sw.Elapsed.TotalMilliseconds / 8:0.0}ms{optStats} | {path}");

                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(rt);
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(camGo);
                }

                Finish(report, 0, $"render-opt-{prefix}.txt");
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish(report, 1, $"render-opt-{prefix}.txt");
            }
        }

        private const string PlayModeSessionKey = "Deforest_MeasurePlayModePerf";

        [InitializeOnLoadMethod]
        private static void ResumePlayModePerfAfterDomainReload()
        {
            if (!SessionState.GetBool(PlayModeSessionKey, false))
            {
                return;
            }

            SessionState.EraseBool(PlayModeSessionKey);
            int frameCount = 0;
            var samples = new System.Collections.Generic.List<double>(30);
            var sw = new System.Diagnostics.Stopwatch();
            RenderTexture rt = null;
            Texture2D probe = null;
            int lastTrees = 0, lastL0 = 0, lastL1 = 0, lastL2 = 0, lastL3 = 0, lastCalls = 0;
            long lastTris = 0;

            void Cleanup()
            {
                RenderTexture.active = null;
                if (Camera.main != null && Camera.main.targetTexture == rt)
                {
                    Camera.main.targetTexture = null;
                }

                if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                if (probe != null) UnityEngine.Object.DestroyImmediate(probe);
                rt = null;
                probe = null;
            }

            void Tick()
            {
                if (!EditorApplication.isPlaying)
                {
                    return;
                }

                frameCount++;
                if (frameCount < 35)
                {
                    return;
                }

                Camera cam = Camera.main;
                if (cam == null)
                {
                    EditorApplication.update -= Tick;
                    Cleanup();
                    EditorApplication.isPlaying = false;
                    Finish(new StringBuilder("FAIL: Camera.main missing in Play mode"), 1, "playmode-perf.txt");
                    return;
                }

                if (rt == null)
                {
                    rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                    probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;
                    for (int w = 0; w < 3; w++) cam.Render();
                }

                sw.Restart();
                cam.Render();
                RenderTexture.active = rt;
                probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);

                ForestRenderOptimizer opt = ForestRenderOptimizer.Instance;
                if (opt != null)
                {
                    lastTrees = opt.LastVisibleTrees;
                    lastL0 = opt.LastLod0Count;
                    lastL1 = opt.LastLod1Count;
                    lastL2 = opt.LastLod2Count;
                    lastL3 = opt.LastLod3Count;
                    lastCalls = opt.LastInstancedDrawCalls;
                    lastTris = opt.LastSubmittedTriangles;
                }

                if (samples.Count >= 30)
                {
                    EditorApplication.update -= Tick;
                    Cleanup();
                    samples.Sort();
                    double sum = 0;
                    for (int i = 0; i < samples.Count; i++) sum += samples[i];
                    double avg = sum / samples.Count;
                    double p50 = samples[samples.Count / 2];
                    double p95 = samples[Mathf.Min(samples.Count - 1, (int)(samples.Count * 0.95))];

                    var sb = new StringBuilder();
                    sb.AppendLine($"playmode @1920x1080 frames={samples.Count} avgMs={avg:0.00} p50Ms={p50:0.00} p95Ms={p95:0.00} fps={(avg > 0.001 ? 1000.0 / avg : 0):0.0}");
                    sb.AppendLine($"optimizer visibleTrees={lastTrees} LOD0/1/2/3={lastL0}/{lastL1}/{lastL2}/{lastL3} instCalls={lastCalls} treeTris={lastTris / 1000f:0.0}k");
                    sb.AppendLine($"quality lodBias={QualitySettings.lodBias} shadowDist={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades}");

                    EditorApplication.isPlaying = false;
                    Finish(sb, 0, "playmode-perf.txt");
                }
            }

            EditorApplication.update += Tick;
        }

        /// <summary>
        /// Play-mode (build-like) frame-time measurement with ForestZoneStreamer, StaticBatching,
        /// ForestRenderOptimizer, Player, UI, and Camera.main all active. Run WITHOUT -quit.
        /// -executeMethod DeforestTheForest.EditorTools.TreeProofCli.MeasurePlayModePerf
        /// </summary>
        public static void MeasurePlayModePerf()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(PlayModeSessionKey, true);
            EditorApplication.isPlaying = true;
        }

        public static void CaptureModelProofs()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                BuildStage(out GameObject stage);

                for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
                {
                    Place(stage, TreeVariantCatalog.TreeIds[t], t % 4, new Vector3(-48f + t * 12f, 0f, 0f), 0f);
                }

                Shoot("trees-ingame-lineup-all-9.png", new Vector3(0f, 22f, -78f), new Vector3(0f, 10f, 0f), 46f, report);
                Clear(stage);

                string[] closeIds = { "oak_branching", "oval_tall" };
                for (int row = 0; row < closeIds.Length; row++)
                {
                    for (int p = 0; p < 4; p++)
                    {
                        Place(stage, closeIds[row], p, new Vector3(-12f + p * 8f, 0f, row * 14f), 20f * p);
                    }
                }

                Shoot("trees-ingame-palettes-closeup.png", new Vector3(-2f, 7f, -22f), new Vector3(-2f, 4.2f, 9f), 52f, report);
                Clear(stage);

                GameObject lean = Place(stage, "windswept_lean", 0, Vector3.zero, 0f);
                AddHitboxOverlay(lean);
                Shoot("trees-ingame-lean-hitbox.png", new Vector3(0f, 4.2f, -18f), new Vector3(0f, 3.6f, 0f), 46f, report);

                GameObject oak = Place(stage, "oak_branching", 1, new Vector3(16f, 0f, 0f), 0f);
                AddHitboxOverlay(oak);
                GameObject sequoia = Place(stage, "sequoia_tall", 3, new Vector3(-22f, 0f, 6f), 0f);
                AddHitboxOverlay(sequoia);
                Shoot("trees-ingame-hitboxes-oak-sequoia.png", new Vector3(-3f, 8f, -34f), new Vector3(-3f, 7f, 0f), 52f, report);

                Finish(report, 0);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish(report, 1);
            }
        }

        public static void CaptureForestProofs()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
                if (terrain == null)
                {
                    throw new InvalidOperationException("No terrain in VerticalSlice");
                }

                terrain.drawTreesAndFoliage = true;
                terrain.treeDistance = 400f;
                terrain.treeBillboardDistance = 400f;
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                Vector3 centre = origin + new Vector3(size.x * 0.5f, 0f, size.z * 0.5f);
                report.AppendLine($"terrain origin={origin} size={size}");

                Vector3 clearing = FindClearing(terrain, report);
                Vector3 eye = clearing + new Vector3(-55f, 38f, -75f);
                eye.y = Mathf.Max(eye.y, terrain.SampleHeight(eye) + origin.y + 20f);
                Shoot("trees-ingame-forest-overview.png", eye, clearing + new Vector3(45f, 4f, 40f), 55f, report);

                Vector3 closeTarget = FindNearestTree(terrain, clearing, 30f, report, 0);
                Vector3 closeEye = closeTarget + new Vector3(-9f, 2.4f, -14f);
                Shoot("trees-ingame-forest-closeup.png", closeEye, closeTarget + Vector3.up * 3.5f, 55f, report);

                Vector3 secondTarget = FindNearestTree(terrain, clearing, 45f, report, 5);
                Shoot("trees-ingame-forest-closeup-b.png", secondTarget + new Vector3(8f, 2.4f, -13f), secondTarget + Vector3.up * 3.5f, 55f, report);

                Vector3 canopyEye = clearing + new Vector3(0f, 2f, -4f);
                Shoot("trees-ingame-forest-ground-level.png", canopyEye, clearing + new Vector3(30f, 6f, 40f), 70f, report);

                Finish(report, 0);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish(report, 1);
            }
        }

        /// <summary>
        /// Edit-mode frame-time and triangle estimate for the tree forest from three representative cameras.
        /// -executeMethod DeforestTheForest.EditorTools.TreeProofCli.MeasureForestPerf
        /// </summary>
        public static void MeasureForestPerf()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
                TerrainData data = terrain.terrainData;
                ForestRenderOptimizer optimizer = ForestRenderOptimizer.Instance;
                float effectiveTreeDist = optimizer != null && optimizer.Settings.useZoneInstancedTreeRenderer
                    ? optimizer.Settings.maxTreeDrawDistance
                    : terrain.treeDistance;
                report.AppendLine($"gpu={SystemInfo.graphicsDeviceName} trees={data.treeInstanceCount} treeDistance={effectiveTreeDist} (terrain.treeDistance={terrain.treeDistance}) billboardDistance={terrain.treeBillboardDistance} maxFullLOD={terrain.treeMaximumFullLODCount} lodBias={QualitySettings.lodBias} shadowDist={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades}");
                Vector3 clearing = FindClearing(terrain, report);
                Vector3 origin = terrain.transform.position;

                (string name, Vector3 eye, Vector3 target)[] views =
                {
                    ("clearing-eye-level", clearing + new Vector3(0f, 1.8f, 0f), clearing + new Vector3(30f, 4f, 40f)),
                    ("forest-edge-ground", clearing + new Vector3(-95f, 1.8f, -60f), clearing + new Vector3(-30f, 5f, 10f)),
                    ("high-overview", clearing + new Vector3(-55f, 38f, -75f), clearing + new Vector3(45f, 4f, 40f))
                };

                int[] baseTris = new int[TreeVariantCatalog.TreeIds.Length];
                int[] lod1Tris = new int[baseTris.Length];
                int[] lod2Tris = new int[baseTris.Length];
                int[] lod3Tris = new int[baseTris.Length];
                float[] height = new float[baseTris.Length];
                for (int t = 0; t < baseTris.Length; t++)
                {
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(TreeVariantCatalog.TreeIds[t], TreeVariantCatalog.Palettes[0]));
                    LODGroup group = prefab.GetComponent<LODGroup>();
                    LOD[] lods = group.GetLODs();
                    int[] tris = new int[4];
                    for (int l = 0; l < Mathf.Min(4, lods.Length); l++)
                    {
                        foreach (Renderer r in lods[l].renderers)
                        {
                            MeshFilter mf = r.GetComponent<MeshFilter>();
                            tris[l] += mf != null && mf.sharedMesh != null ? mf.sharedMesh.triangles.Length / 3 : 0;
                        }
                    }

                    baseTris[t] = tris[0];
                    lod1Tris[t] = tris[1];
                    lod2Tris[t] = tris[2];
                    lod3Tris[t] = tris[3];
                    height[t] = prefab.GetComponent<TreeVariantInfo>().HeightMeters;
                    report.AppendLine($"  {TreeVariantCatalog.TreeIds[t]}: LOD0={tris[0]} LOD1={tris[1]} LOD2={tris[2]} LOD3={tris[3]} height={height[t]:0.#}m");
                }

                TreeInstance[] trees = data.treeInstances;
                float[] thresholds = { 0.28f, 0.11f, 0.055f, 0.020f };
                foreach (var view in views)
                {
                    GameObject camGo = new GameObject("_PerfCam");
                    Camera cam = camGo.AddComponent<Camera>();
                    cam.fieldOfView = 60f;
                    cam.nearClipPlane = 0.12f;
                    cam.farClipPlane = 1500f;
                    cam.transform.position = view.eye;
                    cam.transform.LookAt(view.target);
                    cam.allowHDR = false;

                    long lodTris = 0;
                    long allLod0Tris = 0;
                    int visibleCount = 0;
                    int[] perLod = new int[4];
                    Plane[] planes = GeometryUtility.CalculateFrustumPlanes(cam);
                    float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    for (int i = 0; i < trees.Length; i++)
                    {
                        int type = TreeVariantCatalog.TreeIndexFromPrototype(trees[i].prototypeIndex);
                        Vector3 world = origin + new Vector3(trees[i].position.x * data.size.x, trees[i].position.y * data.size.y, trees[i].position.z * data.size.z);
                        float dist = Vector3.Distance(world, cam.transform.position);
                        if (dist > effectiveTreeDist)
                        {
                            continue;
                        }

                        float h = height[type] * trees[i].heightScale;
                        Bounds b = new Bounds(world + Vector3.up * (h * 0.5f), new Vector3(h * 0.9f, h, h * 0.9f));
                        if (!GeometryUtility.TestPlanesAABB(planes, b))
                        {
                            continue;
                        }

                        visibleCount++;
                        float relative = h / Mathf.Max(0.01f, 2f * dist * tanHalf);
                        int lod = relative >= thresholds[0] ? 0 : relative >= thresholds[1] ? 1 : relative >= thresholds[2] ? 2 : 3;
                        perLod[lod]++;
                        allLod0Tris += baseTris[type];
                        lodTris += lod == 0 ? baseTris[type] : lod == 1 ? lod1Tris[type] : lod == 2 ? lod2Tris[type] : lod3Tris[type];
                    }

                    RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;
                    Texture2D probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
                    for (int w = 0; w < 4; w++)
                    {
                        cam.Render();
                    }

                    int frames = 12;
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float msLod = (float)sw.Elapsed.TotalMilliseconds / frames;
                    int optVisible = optimizer != null ? optimizer.LastVisibleTrees : visibleCount;
                    int optL0 = optimizer != null ? optimizer.LastLod0Count : perLod[0];
                    int optL1 = optimizer != null ? optimizer.LastLod1Count : perLod[1];
                    int optL2 = optimizer != null ? optimizer.LastLod2Count : perLod[2];
                    int optL3 = optimizer != null ? optimizer.LastLod3Count : perLod[3];
                    int optCalls = optimizer != null ? optimizer.LastInstancedDrawCalls : 0;
                    long optTris = optimizer != null ? optimizer.LastSubmittedTriangles : lodTris;

                    float savedBias = QualitySettings.lodBias;
                    QualitySettings.lodBias = 100f;
                    for (int w = 0; w < 2; w++)
                    {
                        cam.Render();
                    }

                    sw.Restart();
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float msFull = (float)sw.Elapsed.TotalMilliseconds / frames;
                    QualitySettings.lodBias = savedBias;

                    terrain.drawTreesAndFoliage = false;
                    for (int w = 0; w < 2; w++)
                    {
                        cam.Render();
                    }

                    sw.Restart();
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float msNone = (float)sw.Elapsed.TotalMilliseconds / frames;
                    terrain.drawTreesAndFoliage = true;

                    ShadowQuality savedShadows = QualitySettings.shadows;
                    QualitySettings.shadows = ShadowQuality.Disable;
                    for (int w = 0; w < 2; w++)
                    {
                        cam.Render();
                    }

                    sw.Restart();
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float msNoShadow = (float)sw.Elapsed.TotalMilliseconds / frames;
                    QualitySettings.shadows = savedShadows;

                    float savedDistance = terrain.treeDistance;
                    float savedMaxDraw = optimizer != null ? optimizer.Settings.maxTreeDrawDistance : 0f;
                    if (optimizer != null && optimizer.Settings.useZoneInstancedTreeRenderer)
                    {
                        optimizer.Settings.maxTreeDrawDistance = 80f;
                    }
                    else
                    {
                        terrain.treeDistance = 80f;
                    }

                    for (int w = 0; w < 2; w++)
                    {
                        cam.Render();
                    }

                    sw.Restart();
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float msNear = (float)sw.Elapsed.TotalMilliseconds / frames;
                    if (optimizer != null && optimizer.Settings.useZoneInstancedTreeRenderer)
                    {
                        optimizer.Settings.maxTreeDrawDistance = savedMaxDraw;
                    }
                    else
                    {
                        terrain.treeDistance = savedDistance;
                    }

                    report.AppendLine($"   shadows={savedShadows} shadowDistance={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades}: no-shadow {msNoShadow:0.0}ms, treeDistance80 {msNear:0.0}ms");

                    report.AppendLine(
                        $"view {view.name}: visibleTrees={optVisible} LOD0/1/2/3={optL0}/{optL1}/{optL2}/{optL3} instCalls={optCalls} " +
                        $"treeTris={optTris / 1000f:0}k vs allLOD0={allLod0Tris / 1000f:0}k | render+sync {msLod:0.0}ms (LOD) vs {msFull:0.0}ms (forced LOD0) vs {msNone:0.0}ms (no terrain trees) @1920x1080");

                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(rt);
                    UnityEngine.Object.DestroyImmediate(probe);
                    UnityEngine.Object.DestroyImmediate(camGo);
                }

                {
                    GameObject camGo = new GameObject("_PerfCam2");
                    Camera cam = camGo.AddComponent<Camera>();
                    cam.fieldOfView = 60f;
                    cam.farClipPlane = 1500f;
                    cam.transform.position = views[0].eye;
                    cam.transform.LookAt(views[0].target);
                    RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;
                    Texture2D probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
                    TreeInstance[] original = data.treeInstances;
                    foreach (int keep in new[] { original.Length, original.Length / 4, original.Length / 16 })
                    {
                        TreeInstance[] subset = new TreeInstance[keep];
                        Array.Copy(original, subset, keep);
                        data.SetTreeInstances(subset, false);
                        for (int w = 0; w < 3; w++)
                        {
                            cam.Render();
                        }

                        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                        for (int f = 0; f < 10; f++)
                        {
                            cam.Render();
                            RenderTexture.active = rt;
                            probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                        }

                        report.AppendLine($"scaling: {keep} terrain tree instances -> {sw.Elapsed.TotalMilliseconds / 10:0.0}ms/frame (clearing-eye-level)");
                    }

                    TreePrototype[] originalProtos = data.treePrototypes;
                    GameObject legacy = JungleEnvironmentBuilder.LoadEnvironmentPrefab("BgTree_Tree_LowPoly_Evergreen_Med");
                    if (legacy != null)
                    {
                        TreeInstance[] flat = new TreeInstance[original.Length];
                        for (int i = 0; i < flat.Length; i++)
                        {
                            flat[i] = original[i];
                            flat[i].prototypeIndex = 0;
                        }

                        data.treePrototypes = new[] { new TreePrototype { prefab = legacy } };
                        data.SetTreeInstances(flat, false);
                        for (int w = 0; w < 3; w++)
                        {
                            cam.Render();
                        }

                        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                        for (int f = 0; f < 10; f++)
                        {
                            cam.Render();
                            RenderTexture.active = rt;
                            probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                        }

                        MeshFilter lmf = legacy.GetComponentInChildren<MeshFilter>();
                        report.AppendLine($"baseline: {flat.Length} instances of one legacy low-poly prefab ({(lmf != null ? lmf.sharedMesh.triangles.Length / 3 : -1)} tris, no LODGroup) -> {sw.Elapsed.TotalMilliseconds / 10:0.0}ms/frame");
                        data.treePrototypes = originalProtos;
                    }

                    data.SetTreeInstances(original, false);
                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(camGo);
                }

                Finish(report, 0, "tree-perf.txt");
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish(report, 1, "tree-perf.txt");
            }
        }

        /// <summary>
        /// Diagnostic breakdown of where Camera.Render time goes: draw calls, batches, tris, shadows,
        /// undergrowth, terrain details, LOD bias, and MSAA.
        /// -executeMethod DeforestTheForest.EditorTools.TreeProofCli.MeasureBreakdown
        /// </summary>
        public static void MeasureBreakdown()
        {
            StringBuilder report = new StringBuilder();
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
                TerrainData data = terrain.terrainData;
                GameObject undergrowth = GameObject.Find("Undergrowth");
                int undergrowthChildren = undergrowth != null ? undergrowth.transform.childCount : 0;
                report.AppendLine($"scene={ScenePath} trees={data.treeInstanceCount} undergrowthChildren={undergrowthChildren}");
                report.AppendLine($"quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} lodBias={QualitySettings.lodBias} shadows={QualitySettings.shadows} shadowDist={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades} aa={QualitySettings.antiAliasing}");
                report.AppendLine($"terrain detailDist={terrain.detailObjectDistance} detailDensity={terrain.detailObjectDensity} treeDist={terrain.treeDistance} billboardDist={terrain.treeBillboardDistance} maxFullLOD={terrain.treeMaximumFullLODCount}");

                Vector3 clearing = FindClearing(terrain, report);
                GameObject camGo = new GameObject("_BreakCam");
                Camera cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 60f;
                cam.nearClipPlane = 0.12f;
                cam.farClipPlane = 1600f;
                cam.transform.position = clearing + new Vector3(0f, 1.8f, 0f);
                cam.transform.LookAt(clearing + new Vector3(30f, 4f, 40f));
                cam.allowHDR = false;

                RenderTexture rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                Texture2D probe = new Texture2D(1, 1, TextureFormat.RGB24, false);

                using ProfilerRecorder drawRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                using ProfilerRecorder batchRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
                using ProfilerRecorder setPassRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
                using ProfilerRecorder triRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
                using ProfilerRecorder vertRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
                using ProfilerRecorder shadowCasterRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");

                void Sample(string label)
                {
                    for (int w = 0; w < 3; w++)
                    {
                        cam.Render();
                    }

                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    int frames = 10;
                    for (int f = 0; f < frames; f++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    }

                    sw.Stop();
                    float ms = (float)sw.Elapsed.TotalMilliseconds / frames;
                    report.AppendLine(
                        $"{label,-34} | {ms,6:0.0}ms | calls={drawRec.LastValue} batches={batchRec.LastValue} setPass={setPassRec.LastValue} tris={triRec.LastValue / 1000f:0}k shadows={shadowCasterRec.LastValue} | UnityStats: calls={UnityStats.drawCalls} tris={UnityStats.triangles / 1000f:0}k setPass={UnityStats.setPassCalls} shadowCasters={UnityStats.shadowCasters}");
                }

                Sample("baseline");

                float savedBias = QualitySettings.lodBias;
                QualitySettings.lodBias = 1.0f;
                Sample("lodBias=1.0");
                QualitySettings.lodBias = savedBias;

                float savedShadowDist = QualitySettings.shadowDistance;
                int savedCascades = QualitySettings.shadowCascades;
                QualitySettings.shadowDistance = 50f;
                QualitySettings.shadowCascades = 2;
                Sample("shadowDist=50 cascades=2");
                QualitySettings.shadowDistance = savedShadowDist;
                QualitySettings.shadowCascades = savedCascades;

                int savedAa = QualitySettings.antiAliasing;
                QualitySettings.antiAliasing = 0;
                Sample("antiAliasing=0");
                QualitySettings.antiAliasing = savedAa;

                float savedDetail = terrain.detailObjectDistance;
                terrain.detailObjectDistance = 0f;
                Sample("detailDist=0");
                terrain.detailObjectDistance = savedDetail;

                if (undergrowth != null)
                {
                    undergrowth.SetActive(false);
                    Sample("undergrowth=OFF");
                    undergrowth.SetActive(true);
                }

                terrain.drawTreesAndFoliage = false;
                Sample("terrainTreesAndFoliage=OFF");
                if (undergrowth != null)
                {
                    undergrowth.SetActive(false);
                    Sample("trees=OFF + undergrowth=OFF");
                    undergrowth.SetActive(true);
                }
                terrain.drawTreesAndFoliage = true;

                // Test what happens if only trees within 260m of cam are in TerrainData
                TreeInstance[] origTrees = data.treeInstances;
                Vector3 origin = terrain.transform.position;
                Vector3 size = data.size;
                var nearList = new System.Collections.Generic.List<TreeInstance>();
                for (int i = 0; i < origTrees.Length; i++)
                {
                    Vector3 w = origin + new Vector3(origTrees[i].position.x * size.x, origTrees[i].position.y * size.y, origTrees[i].position.z * size.z);
                    if (Vector3.Distance(w, cam.transform.position) <= 260f)
                    {
                        nearList.Add(origTrees[i]);
                    }
                }

                data.SetTreeInstances(nearList.ToArray(), false);
                terrain.treeDistance = 260f;
                Sample($"onlyNear260m ({nearList.Count} trees)");
                QualitySettings.lodBias = 1.0f;
                QualitySettings.shadowDistance = 50f;
                QualitySettings.shadowCascades = 2;
                Sample($"near260+lod1+shadow50 ({nearList.Count})");
                QualitySettings.lodBias = savedBias;
                QualitySettings.shadowDistance = savedShadowDist;
                QualitySettings.shadowCascades = savedCascades;
                data.SetTreeInstances(origTrees, false);

                float savedTreeDist = terrain.treeDistance;
                terrain.treeDistance = 0f;
                Sample("terrainTreeDistance=0 (46899 in data)");
                terrain.treeDistance = savedTreeDist;

                // Test empty TerrainData.treeInstances with drawTreesAndFoliage=true (grass details still on)
                data.SetTreeInstances(Array.Empty<TreeInstance>(), false);
                Sample("emptyTreeInstances + detailsON");
                if (undergrowth != null)
                {
                    undergrowth.SetActive(false);
                    Sample("emptyTrees + undergrowthOFF");
                    undergrowth.SetActive(true);
                }
                data.SetTreeInstances(origTrees, false);

                // Inspect LOD0 renderer/submesh counts on all 9 tree types and Undergrowth breakdown
                for (int t = 0; t < TreeVariantCatalog.TreeIds.Length; t++)
                {
                    string id = TreeVariantCatalog.TreeIds[t];
                    GameObject p = AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(id, TreeVariantCatalog.Palettes[0]));
                    LODGroup lg = p != null ? p.GetComponent<LODGroup>() : null;
                    LOD[] lods = lg != null ? lg.GetLODs() : Array.Empty<LOD>();
                    int r0 = lods.Length > 0 ? lods[0].renderers.Length : 0;
                    int sub0 = 0;
                    int tri0 = 0;
                    if (r0 > 0)
                    {
                        foreach (Renderer r in lods[0].renderers)
                        {
                            MeshFilter mf = r.GetComponent<MeshFilter>();
                            if (mf != null && mf.sharedMesh != null)
                            {
                                sub0 += mf.sharedMesh.subMeshCount;
                                tri0 += mf.sharedMesh.triangles.Length / 3;
                            }
                        }
                    }
                    report.AppendLine($"tree-struct {id}: lods={lods.Length} lod0Renderers={r0} lod0Submeshes={sub0} lod0Tris={tri0}");
                }

                if (undergrowth != null)
                {
                    var counts = new System.Collections.Generic.Dictionary<string, (int n, int tris)>();
                    for (int i = 0; i < undergrowth.transform.childCount; i++)
                    {
                        Transform ch = undergrowth.transform.GetChild(i);
                        string key = ch.name;
                        int tris = 0;
                        foreach (MeshFilter mf in ch.GetComponentsInChildren<MeshFilter>(true))
                        {
                            if (mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
                        }
                        if (!counts.TryGetValue(key, out var cur)) cur = (0, tris);
                        counts[key] = (cur.n + 1, tris);
                    }
                    foreach (var kv in counts)
                    {
                        report.AppendLine($"undergrowth {kv.Key}: count={kv.Value.n} trisEach={kv.Value.tris} totalTris={kv.Value.n * kv.Value.tris}");
                    }
                }

                // Scene root renderer summary
                foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                {
                    Renderer[] rs = root.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) continue;
                    int tris = 0;
                    foreach (Renderer r in rs)
                    {
                        MeshFilter mf = r.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
                    }
                    report.AppendLine($"scene-root {root.name}: renderers={rs.Length} tris={tris} active={root.activeSelf}");
                }

                // List available ProfilerCategory.Render stats
                var handles = new System.Collections.Generic.List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
                Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
                int listed = 0;
                foreach (var h in handles)
                {
                    var desc = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(h);
                    if (desc.Category == ProfilerCategory.Render && listed < 40)
                    {
                        report.AppendLine($"render-stat: {desc.Name} ({desc.DataType})");
                        listed++;
                    }
                }

                RenderTexture.active = null;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(probe);
                UnityEngine.Object.DestroyImmediate(camGo);

                Finish(report, 0, "tree-breakdown.txt");
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Finish(report, 1, "tree-breakdown.txt");
            }
        }

        private static Vector3 FindClearing(Terrain terrain, StringBuilder report)
        {
            GameObject home = GameObject.Find("StarterHouse");
            if (home == null)
            {
                home = GameObject.Find("Starter House");
            }

            Vector3 p = home != null ? home.transform.position : terrain.transform.position + new Vector3(terrain.terrainData.size.x * 0.5f, 0f, terrain.terrainData.size.z * 0.5f);
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            report.AppendLine($"clearing anchor={(home != null ? home.name : "terrain centre")} at {p}");
            return p;
        }

        private static Vector3 FindNearestTree(Terrain terrain, Vector3 from, float minDistance, StringBuilder report, int skip)
        {
            TreeInstance[] trees = terrain.terrainData.treeInstances;
            Vector3 size = terrain.terrainData.size;
            Vector3 origin = terrain.transform.position;
            int found = 0;
            float best = float.MaxValue;
            Vector3 bestPos = from;
            for (int pass = 0; pass <= skip; pass++)
            {
                best = float.MaxValue;
                for (int i = 0; i < trees.Length; i++)
                {
                    int type = TreeVariantCatalog.TreeIndexFromPrototype(trees[i].prototypeIndex);
                    if (type == 5 || type == 7)
                    {
                        continue;
                    }

                    Vector3 w = origin + new Vector3(trees[i].position.x * size.x, trees[i].position.y * size.y, trees[i].position.z * size.z);
                    float d = Vector3.Distance(w, from);
                    if (d >= minDistance && d < best && (pass == 0 || Vector3.Distance(w, bestPos) > 14f))
                    {
                        best = d;
                        bestPos = w;
                        found = i;
                    }
                }

                if (pass < skip)
                {
                    minDistance = best + 8f;
                }
            }

            report.AppendLine($"close-up tree #{found} prototype={trees[found].prototypeIndex} at {bestPos}");
            return bestPos;
        }

        private static void BuildStage(out GameObject stage)
        {
            stage = new GameObject("_TreeProofStage");
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(stage.transform, false);
            ground.transform.localScale = new Vector3(40f, 1f, 40f);
            Material gm = new Material(Shader.Find("Standard")) { color = new Color(0.30f, 0.42f, 0.2f) };
            gm.SetFloat("_Glossiness", 0f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = gm;
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());

            GameObject sun = new GameObject("Sun");
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.96f, 0.88f);
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.6f, 0.66f);
        }

        private static GameObject Place(GameObject stage, string id, int palette, Vector3 position, float yaw)
        {
            string path = TreeVariantCatalog.VariantPrefabPath(id, TreeVariantCatalog.Palettes[palette]);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                throw new InvalidOperationException("Missing prefab " + path);
            }

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage.transform);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            return go;
        }

        private static void Clear(GameObject stage)
        {
            for (int i = stage.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = stage.transform.GetChild(i);
                if (child.name != "Ground")
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }
        }

        private static void AddHitboxOverlay(GameObject tree)
        {
            Material mat = new Material(Shader.Find("Hidden/Internal-Colored")) { color = new Color(1f, 0.1f, 0.15f, 0.55f), renderQueue = 4000 };
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_Cull", (int)CullMode.Off);
            mat.SetInt("_ZWrite", 0);
            mat.SetInt("_ZTest", (int)CompareFunction.Always);
            foreach (CapsuleCollider capsule in tree.GetComponentsInChildren<CapsuleCollider>(true))
            {
                GameObject vis = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                vis.name = "HitboxOverlay";
                UnityEngine.Object.DestroyImmediate(vis.GetComponent<Collider>());
                vis.transform.SetParent(capsule.transform, false);
                vis.transform.localPosition = capsule.center;
                vis.transform.localRotation = Quaternion.identity;
                vis.transform.localScale = new Vector3(capsule.radius * 2f, capsule.height * 0.5f, capsule.radius * 2f);
                vis.GetComponent<MeshRenderer>().sharedMaterial = mat;
                vis.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private static void Shoot(string fileName, Vector3 eye, Vector3 target, float fov, StringBuilder report)
        {
            Directory.CreateDirectory(OutDir);
            GameObject camGo = new GameObject("_ProofCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.78f, 0.92f);
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1500f;
            cam.transform.position = eye;
            cam.transform.LookAt(target);

            RenderTexture rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            string path = Path.Combine(OutDir, fileName);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = null;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(camGo);
            report.AppendLine("shot " + path);
        }

        private static void Finish(StringBuilder report, int code, string fileName = "tree-proofs.txt")
        {
            Directory.CreateDirectory("Logs");
            File.WriteAllText(Path.Combine("Logs", fileName), report.ToString());
            Debug.Log("[Deforest] " + report);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }
    }
}
