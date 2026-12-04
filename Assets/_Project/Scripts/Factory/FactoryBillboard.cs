using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>Turns world-space factory labels toward the camera and hides them when the player is far away.</summary>
    public class FactoryBillboard : MonoBehaviour
    {
        [SerializeField] private float maxVisibleDistance = 22f;
        [SerializeField] private Renderer[] renderers;

        private Camera _camera;
        private bool _visible = true;

        public void SetRenderers(params Renderer[] targets) => renderers = targets;

        private void LateUpdate()
        {
            if (_camera == null)
            {
                _camera = Camera.main;
                if (_camera == null)
                {
                    return;
                }
            }

            Vector3 toCamera = _camera.transform.position - transform.position;
            bool visible = toCamera.sqrMagnitude <= maxVisibleDistance * maxVisibleDistance;
            if (visible != _visible && renderers != null)
            {
                _visible = visible;
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null)
                    {
                        renderers[i].enabled = visible;
                    }
                }
            }

            if (visible)
            {
                transform.rotation = Quaternion.LookRotation(-toCamera.normalized, Vector3.up);
            }
        }
    }
}
