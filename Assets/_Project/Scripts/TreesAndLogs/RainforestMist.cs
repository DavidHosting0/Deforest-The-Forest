using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// A low sheet of humidity that follows the player through the canopy.
    /// </summary>
    public class RainforestMist : MonoBehaviour
    {
        [SerializeField] private Transform follow;
        [SerializeField] private float height = 1.4f;

        private void Awake()
        {
            ParticleSystem particles = gameObject.GetComponent<ParticleSystem>();
            if (particles == null)
            {
                particles = gameObject.AddComponent<ParticleSystem>();
            }

            ParticleSystem.MainModule main = particles.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = 9f;
            main.startSpeed = 0.12f;
            main.startSize = new ParticleSystem.MinMaxCurve(6f, 14f);
            main.startColor = new Color(0.78f, 0.86f, 0.78f, 0.07f);
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.rateOverTime = 5f;

            ParticleSystem.ShapeModule shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(28f, 3.5f, 28f);

            ParticleSystem.VelocityOverLifetimeModule velocity = particles.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = 0.25f;
            velocity.y = 0.04f;
            velocity.z = 0.08f;

            ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.material = new Material(Shader.Find("Legacy Shaders/Particles/Alpha Blended"));
            renderer.material.mainTexture = SoftCircle();
        }

        private void LateUpdate()
        {
            if (follow == null)
            {
                return;
            }

            Vector3 position = follow.position;
            position.y += height;
            transform.position = position;
        }

        private static Texture2D SoftCircle()
        {
            const int size = 32;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - distance);
                    alpha *= alpha;
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            texture.Apply();
            return texture;
        }
    }
}
