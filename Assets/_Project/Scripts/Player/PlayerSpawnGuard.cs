using UnityEngine;

namespace DeforestTheForest.Player
{
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(CharacterController))]
    public class PlayerSpawnGuard : MonoBehaviour
    {
        [SerializeField] private float probeHeight = 400f;
        [SerializeField] private float groundClearance = 0.1f;
        [SerializeField] private float liftStep = 0.5f;
        [SerializeField] private int maxLiftSteps = 60;
        [SerializeField] private float respawnBelowY = -60f;

        private CharacterController _controller;
        private Vector3 _spawnPosition;
        private bool _placed;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _spawnPosition = transform.position;

            // VerticalSlice.unity still bakes the legacy Kenney PlayerBody PrefabInstance.
            // Swap to ForestryWorker before the first camera frame so FPV is never inside the hood.
            FirstPersonController fpc = GetComponent<FirstPersonController>();
            if (fpc != null)
            {
                PlayerAvatarRuntime.Ensure(fpc);
            }
        }

        private void Start()
        {
            Place();
        }

        private void Update()
        {
            if (_placed && transform.position.y < respawnBelowY)
            {
                transform.position = _spawnPosition;
                Place();
            }
        }

        private void Place()
        {
            Physics.SyncTransforms();

            bool wasEnabled = _controller.enabled;
            _controller.enabled = false;

            Vector3 origin = new Vector3(_spawnPosition.x, _spawnPosition.y + probeHeight, _spawnPosition.z);
            int mask = ~(1 << gameObject.layer);
            Vector3 position = _spawnPosition;

            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, probeHeight * 3f, mask, QueryTriggerInteraction.Ignore))
            {
                position = hit.point + Vector3.up * groundClearance;
            }
            else
            {
                Debug.LogWarning("[Deforest] PlayerSpawnGuard found no ground below the spawn point; keeping the authored position.", this);
            }

            transform.position = position;
            Physics.SyncTransforms();

            int steps = 0;
            while (steps < maxLiftSteps && IsOverlapping(mask))
            {
                transform.position += Vector3.up * liftStep;
                Physics.SyncTransforms();
                steps++;
            }

            _controller.enabled = wasEnabled;
            _placed = true;
        }

        private bool IsOverlapping(int mask)
        {
            Vector3 center = transform.TransformPoint(_controller.center);
            float radius = Mathf.Max(0.01f, _controller.radius - 0.05f);
            float halfSegment = Mathf.Max(0f, _controller.height * 0.5f - radius);
            Vector3 bottom = center + Vector3.down * halfSegment;
            Vector3 top = center + Vector3.up * halfSegment;
            return Physics.CheckCapsule(bottom, top, radius, mask, QueryTriggerInteraction.Ignore);
        }
    }
}
