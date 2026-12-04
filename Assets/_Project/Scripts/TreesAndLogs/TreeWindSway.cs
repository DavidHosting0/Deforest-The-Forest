using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Subtle idle breeze for low-poly trees. Rotates the target transform a few degrees
    /// so child meshes (including inverted-hull outline children) sway together.
    /// Attach to the tree root (or a crown pivot). Does not fight ChopableTree topple.
    /// </summary>
    public class TreeWindSway : MonoBehaviour
    {
        [Header("Target")]
        [Tooltip("Transform to rotate. Defaults to this object. Prefer the visual root so stump can stay still if parented separately.")]
        [SerializeField] private Transform swayTarget;

        [Header("Idle breeze")]
        [SerializeField] [Range(0.1f, 6f)] private float maxAngleDegrees = 1.35f;
        [SerializeField] [Range(0.05f, 2f)] private float speed = 0.32f;
        [Tooltip("Relative strength on local X (pitch) vs Z (roll).")]
        [SerializeField] private Vector2 axisWeights = new Vector2(1f, 0.72f);
        [SerializeField] private bool uniquePhasePerInstance = true;
        [SerializeField] private float secondaryBobDegrees = 0.25f;

        private Quaternion _baseLocalRotation;
        private float _phase;
        private float _speedJitter;
        private ChopableTree _chopable;

        private void Awake()
        {
            if (swayTarget == null)
            {
                swayTarget = transform;
            }

            _baseLocalRotation = swayTarget.localRotation;
            // Position-based phase keeps a stand from swaying in lockstep (no obsolete GetInstanceID).
            float id = Mathf.Abs(transform.position.x * 12.9898f + transform.position.z * 78.233f);
            _phase = uniquePhasePerInstance
                ? (id % 997f) * 0.173f + transform.position.x * 0.21f + transform.position.z * 0.17f
                : 0f;
            _speedJitter = 0.85f + (id % 100f) * 0.003f;
            _chopable = GetComponent<ChopableTree>();
            if (_chopable == null)
            {
                _chopable = GetComponentInParent<ChopableTree>();
            }
        }

        private void OnEnable()
        {
            if (swayTarget == null)
            {
                swayTarget = transform;
            }

            _baseLocalRotation = swayTarget.localRotation;
        }

        private void LateUpdate()
        {
            if (swayTarget == null)
            {
                return;
            }

            // Leave the tree alone while it is falling / bucked so scripted topple wins.
            if (_chopable != null && _chopable.CurrentState != ChopableTree.TreeState.Standing)
            {
                return;
            }

            float t = (Time.time * speed * _speedJitter) + _phase;
            float yawLean = Mathf.Sin(t) * maxAngleDegrees * axisWeights.x;
            float rollLean = Mathf.Sin(t * 0.79f + 1.1f) * maxAngleDegrees * axisWeights.y;
            float bob = Mathf.Sin(t * 1.37f + 0.4f) * secondaryBobDegrees;

            Quaternion wind = Quaternion.Euler(yawLean + bob * 0.35f, bob * 0.15f, rollLean);
            swayTarget.localRotation = _baseLocalRotation * wind;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            maxAngleDegrees = Mathf.Clamp(maxAngleDegrees, 0.1f, 8f);
            speed = Mathf.Clamp(speed, 0.05f, 3f);
            secondaryBobDegrees = Mathf.Clamp(secondaryBobDegrees, 0f, 2f);
        }
#endif
    }
}
