using UnityEngine;
using DeforestTheForest.Audio;

namespace DeforestTheForest.Machines
{
    /// <summary>Shared buy→spawn path for Camp Shop and Garage vehicles.</summary>
    public static class VehicleSpawner
    {
        public static GameObject Spawn(
            VehicleDefinition definition,
            GameObject defaultPrefab,
            Transform spawnPoint,
            Transform fallbackOrigin,
            float forwardOffset,
            AudioEventChannel audioChannel,
            AudioCueDefinition purchaseCue)
        {
            if (definition == null)
            {
                return null;
            }

            GameObject prefab = definition.VehiclePrefab != null ? definition.VehiclePrefab : defaultPrefab;
            Vector3 spawnPos = spawnPoint != null
                ? spawnPoint.position
                : fallbackOrigin.position + fallbackOrigin.forward * forwardOffset + Vector3.up * 0.1f;
            Quaternion spawnRot = spawnPoint != null ? spawnPoint.rotation : fallbackOrigin.rotation;

            GameObject instance;
            bool builtVisuals = false;
            if (prefab != null)
            {
                instance = Object.Instantiate(prefab, spawnPos, spawnRot);
            }
            else
            {
                instance = new GameObject(definition.DisplayName);
                instance.transform.position = spawnPos;
                instance.transform.rotation = spawnRot;
                VehicleVisualFactory.BuildInto(instance, definition.VehicleId);
                builtVisuals = true;
            }

            instance.name = definition.DisplayName;

            // Prefabs without a distinct silhouette still get a readable mesh at runtime.
            if (!builtVisuals && !HasDistinctVisual(instance) && definition.VehicleId != "hand_cart")
            {
                VehicleVisualFactory.BuildInto(instance, definition.VehicleId);
            }

            if (instance.GetComponentInChildren<Collider>() == null)
            {
                BoxCollider box = instance.AddComponent<BoxCollider>();
                bool driveable = definition.IsDriveable;
                box.center = new Vector3(0f, driveable ? 0.7f : 0.55f, 0f);
                box.size = driveable ? new Vector3(1.8f, 1.4f, 3.2f) : new Vector3(1.3f, 1.1f, 2.0f);
            }

            int interactableLayer = LayerMask.NameToLayer("Interactable");
            if (interactableLayer >= 0)
            {
                SetLayerRecursive(instance, interactableLayer);
            }

            VehicleAgent agent = instance.GetComponent<VehicleAgent>();
            if (agent == null)
            {
                agent = instance.AddComponent<VehicleAgent>();
            }

            agent.SetDefinition(definition);
            if (audioChannel != null)
            {
                agent.SetAudio(audioChannel, purchaseCue, purchaseCue, purchaseCue);
            }

            return instance;
        }

        private static bool HasDistinctVisual(GameObject root)
        {
            if (root == null)
            {
                return false;
            }

            // A single root MeshFilter (CreatePrimitive cube) is not distinct enough.
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>();
            return filters != null && filters.Length >= 3;
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }
    }
}
