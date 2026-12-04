using System;
using System.IO;
using System.Text;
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
                report.AppendLine($"gpu={SystemInfo.graphicsDeviceName} trees={data.treeInstanceCount} treeDistance={terrain.treeDistance} billboardDistance={terrain.treeBillboardDistance} maxFullLOD={terrain.treeMaximumFullLODCount}");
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
                float[] height = new float[baseTris.Length];
                for (int t = 0; t < baseTris.Length; t++)
                {
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TreeVariantCatalog.VariantPrefabPath(TreeVariantCatalog.TreeIds[t], TreeVariantCatalog.Palettes[0]));
                    LODGroup group = prefab.GetComponent<LODGroup>();
                    LOD[] lods = group.GetLODs();
                    int[] tris = new int[3];
                    for (int l = 0; l < 3; l++)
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
                    height[t] = prefab.GetComponent<TreeVariantInfo>().HeightMeters;
                    report.AppendLine($"  {TreeVariantCatalog.TreeIds[t]}: LOD0={tris[0]} LOD1={tris[1]} LOD2={tris[2]} height={height[t]:0.#}m");
                }

                TreeInstance[] trees = data.treeInstances;
                float[] thresholds = { 0.26f, 0.09f, 0.02f };
                foreach (var view in views)
                {
                    GameObject camGo = new GameObject("_PerfCam");
                    Camera cam = camGo.AddComponent<Camera>();
                    cam.fieldOfView = 60f;
                    cam.nearClipPlane = 0.1f;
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
                        int type = trees[i].prototypeIndex / 4;
                        Vector3 world = origin + new Vector3(trees[i].position.x * data.size.x, trees[i].position.y * data.size.y, trees[i].position.z * data.size.z);
                        float dist = Vector3.Distance(world, cam.transform.position);
                        if (dist > terrain.treeDistance)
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
                        lodTris += lod == 0 ? baseTris[type] : lod == 1 ? lod1Tris[type] : lod == 2 ? lod2Tris[type] : 0;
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
                    terrain.treeDistance = 80f;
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
                    terrain.treeDistance = savedDistance;
                    report.AppendLine($"   shadows={savedShadows} shadowDistance={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades}: no-shadow {msNoShadow:0.0}ms, treeDistance80 {msNear:0.0}ms");

                    report.AppendLine(
                        $"view {view.name}: visibleTrees={visibleCount} LOD0/1/2/cull={perLod[0]}/{perLod[1]}/{perLod[2]}/{perLod[3]} " +
                        $"estTris(LOD)={lodTris / 1000f:0}k vs allLOD0={allLod0Tris / 1000f:0}k | render+sync {msLod:0.0}ms (LOD) vs {msFull:0.0}ms (forced LOD0) vs {msNone:0.0}ms (no terrain trees) @1920x1080");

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
                    int type = trees[i].prototypeIndex / 4;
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
