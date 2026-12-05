#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Batch checks for the starter house hub: a physics walk through the house with a real CharacterController
    /// (same dimensions as the player) and in-scene screenshots.
    /// -executeMethod DeforestTheForest.EditorTools.StarterHouseVerify.WalkBatch
    /// -executeMethod DeforestTheForest.EditorTools.StarterHouseVerify.ShotsBatch  (needs a GPU, no -nographics)
    /// </summary>
    public static class StarterHouseVerify
    {
        private const string ScenePath = "Assets/_Project/Scenes/VerticalSlice.unity";
        private const string WalkReport = "Logs/starter-house-walk-report.txt";

        private struct Leg
        {
            public string Name;
            public Vector3 LocalTarget;
        }

        public static void WalkBatch()
        {
            var report = new StringBuilder();
            bool ok = false;
            try
            {
                ok = Walk(report);
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION: " + ex);
                Debug.LogException(ex);
            }

            Directory.CreateDirectory("Logs");
            File.WriteAllText(WalkReport, report.ToString());
            Debug.Log((ok ? "[Deforest] Starter house walk PASS\n" : "[Deforest] Starter house walk FAIL\n") + report);
            EditorApplication.Exit(ok ? 0 : 4);
        }

        private static bool Walk(StringBuilder report)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject house = GameObject.Find("StarterHouse");
            GameObject player = GameObject.FindWithTag("Player");
            if (house == null || player == null)
            {
                report.AppendLine($"FAIL: house={(house != null)} player={(player != null)}");
                return false;
            }

            var controller = player.GetComponent<CharacterController>();
            Physics.SyncTransforms();
            controller.enabled = false;
            Vector3 spawn = player.transform.position;
            Transform spawnAnchor = house.transform.Find("Anchors/Spawn");
            report.AppendLine($"spawn player={spawn} anchor={spawnAnchor.position}");
            player.transform.position = spawnAnchor.position + Vector3.up * 0.1f;
            controller.enabled = true;
            Physics.SyncTransforms();

            Leg[] legs =
            {
                new Leg { Name = "spawn -> lean-to (tool shop)", LocalTarget = new Vector3(3.85f, 0f, 0.35f) },
                new Leg { Name = "lean-to -> cabin interior (upgrade)", LocalTarget = new Vector3(0.14f, 0f, 0.84f) },
                new Leg { Name = "-> delivery zone centre", LocalTarget = new Vector3(0.0f, 0f, -3.85f) },
                new Leg { Name = "-> open bay mouth", LocalTarget = new Vector3(0.0f, 0f, -2.8f) },
                new Leg { Name = "-> lean-to workshop", LocalTarget = new Vector3(4.2f, 0f, 0.0f) },
                new Leg { Name = "-> front edge", LocalTarget = new Vector3(0.0f, 0f, -5.25f) },
                new Leg { Name = "-> apron", LocalTarget = new Vector3(0.0f, 0f, -9.1f) },
                new Leg { Name = "-> road start", LocalTarget = new Vector3(0.0f, 0f, -13.3f) },
                new Leg { Name = "road -> back to cabin front", LocalTarget = new Vector3(0.0f, 0f, -5.25f) },
                new Leg { Name = "-> log-side sell port", LocalTarget = new Vector3(-5.25f, 0f, -1.05f) },
                new Leg { Name = "-> spawn", LocalTarget = new Vector3(0.0f, 0f, -5.25f) },
            };

            bool all = true;
            foreach (Leg leg in legs)
            {
                Vector3 target = house.transform.TransformPoint(leg.LocalTarget);
                bool reached = WalkTo(controller, target, out float steps, out float finalDist);
                Vector3 p = player.transform.position;
                report.AppendLine($"{(reached ? "OK  " : "STUCK")} {leg.Name}: pos={p:F2} dist={finalDist:F2} steps={steps}");
                all &= reached;
            }

            int mask = LayerMask.GetMask("Default", "Tree", "Log", "Interactable");
            (string shopName, float x)[] shops = { ("CampShop", 3.85f), ("UpgradeShop", 0.14f) };
            foreach ((string shopName, float x) in shops)
            {
                GameObject shop = GameObject.Find(shopName);
                Vector3 eye = house.transform.TransformPoint(new Vector3(x, 1.12f + 1.62f, 1.9f));
                Vector3 aim = house.transform.TransformPoint(new Vector3(x, 2.2f, 3.0f));
                bool hitOk = Physics.Raycast(eye, (aim - eye).normalized, out RaycastHit hit, 3.2f, mask, QueryTriggerInteraction.Collide)
                    && shop != null && hit.collider.transform.IsChildOf(shop.transform);
                report.AppendLine($"{(hitOk ? "OK  " : "MISS")} interaction ray hits {shopName}: {(hit.collider != null ? hit.collider.name : "nothing")} d={hit.distance:F2} localHit={house.transform.InverseTransformPoint(hit.point):F2} eyeLocal={house.transform.InverseTransformPoint(eye):F2} boxLocalCenter={(shop != null ? house.transform.InverseTransformPoint(shop.GetComponent<BoxCollider>().bounds.center) : Vector3.zero):F2} boxSize={(shop != null ? shop.GetComponent<BoxCollider>().bounds.size : Vector3.zero):F2}");
                all &= hitOk;
            }

            Leg[] walls =
            {
                new Leg { Name = "through counter to staff side", LocalTarget = new Vector3(-2.0f, 0f, 5.5f) },
                new Leg { Name = "through back wall", LocalTarget = new Vector3(0.0f, 0f, 14.0f) },
                new Leg { Name = "through left wall", LocalTarget = new Vector3(-16.0f, 0f, 0f) },
            };
            foreach (Leg leg in walls)
            {
                Vector3 start = house.transform.TransformPoint(new Vector3(-0.8f, 0f, 0f));
                controller.enabled = false;
                player.transform.position = new Vector3(start.x, spawnAnchor.position.y + 0.1f, start.z);
                controller.enabled = true;
                Physics.SyncTransforms();
                bool reached = WalkTo(controller, house.transform.TransformPoint(leg.LocalTarget), out float steps, out float finalDist);
                report.AppendLine($"{(reached ? "LEAK   " : "BLOCKED")} {leg.Name}: pos={player.transform.position:F2} dist={finalDist:F2}");
                all &= !reached;
            }

            return all;
        }

        private static bool WalkTo(CharacterController controller, Vector3 target, out float steps, out float finalDist)
        {
            const float dt = 0.02f;
            const float speed = 4.5f;
            float verticalVelocity = 0f;
            Vector3 lastProgressPos = controller.transform.position;
            int sinceProgress = 0;
            steps = 0;
            finalDist = 0f;
            for (int i = 0; i < 2400; i++)
            {
                Vector3 pos = controller.transform.position;
                Vector3 flat = target - pos;
                flat.y = 0f;
                finalDist = flat.magnitude;
                if (finalDist < 0.35f)
                {
                    steps = i;
                    return true;
                }

                verticalVelocity = controller.isGrounded ? -2f : verticalVelocity - 20f * dt;
                Vector3 move = flat.normalized * speed + Vector3.up * verticalVelocity;
                controller.Move(move * dt);
                Physics.SyncTransforms();
                sinceProgress++;
                if (sinceProgress >= 50)
                {
                    Vector3 delta = controller.transform.position - lastProgressPos;
                    delta.y = 0f;
                    if (delta.magnitude < 0.3f)
                    {
                        steps = i;
                        return false;
                    }

                    lastProgressPos = controller.transform.position;
                    sinceProgress = 0;
                }
            }

            steps = 2400;
            return false;
        }

        public static void ShotsBatch()
        {
            string mediaDir = Environment.GetEnvironmentVariable("STARTHOUSE_MEDIA");
            if (string.IsNullOrEmpty(mediaDir))
            {
                mediaDir = "Logs";
            }

            Directory.CreateDirectory(mediaDir);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject house = GameObject.Find("StarterHouse");
            if (house == null)
            {
                Debug.LogError("[Deforest] StarterHouse not found in scene.");
                EditorApplication.Exit(2);
                return;
            }

            foreach (Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                c.enabled = false;
            }

            GameObject playerObj = GameObject.FindWithTag("Player");
            if (playerObj != null)
            {
                foreach (Renderer r in playerObj.GetComponentsInChildren<Renderer>())
                {
                    r.enabled = false;
                }
            }

            Transform t = house.transform;
            Shot(mediaDir, "exterior", t.TransformPoint(new Vector3(13f, 5.5f, -30f)), t.TransformPoint(new Vector3(0f, 3f, 0f)), 50f);
            Shot(mediaDir, "interior-counter", t.TransformPoint(new Vector3(-0.8f, 2.75f, -0.5f)), t.TransformPoint(new Vector3(-1.2f, 2.6f, 3.0f)), 70f);
            Shot(mediaDir, "delivery-zone", t.TransformPoint(new Vector3(1.5f, 4.2f, -12.5f)), t.TransformPoint(new Vector3(1.5f, 1.2f, -3.0f)), 62f);
            Shot(mediaDir, "conveyor-rails", t.TransformPoint(new Vector3(14f, 3.2f, -12f)), t.TransformPoint(new Vector3(9f, 0.6f, -3.6f)), 60f);
            EditorApplication.Exit(0);
        }

        private static void Shot(string dir, string label, Vector3 from, Vector3 lookAt, float fov)
        {
            var go = new GameObject("ShotCam");
            Camera cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.12f;
            cam.farClipPlane = 1600f;
            cam.clearFlags = CameraClearFlags.Skybox;
            go.transform.position = from;
            go.transform.LookAt(lookAt);
            const int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, $"starthouse-ingame-{label}.png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(go);
            rt.Release();
        }
    }
}
#endif
