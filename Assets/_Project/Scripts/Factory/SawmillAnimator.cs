using UnityEngine;

namespace DeForest.Factory
{
    public enum SawmillBladeMode
    {
        /// <summary>Spin a runtime-built disc that sits slightly proud of the blade baked into the single mesh.</summary>
        Procedural = 0,
        /// <summary>Spin a separate blade mesh (child of the model) around <see cref="SawmillAnimator.BladePivotLocal"/>.</summary>
        SeparatePart = 1
    }

    public enum SawmillLightState
    {
        Off = 0,
        Waiting = 1,
        Running = 2
    }

    /// <summary>
    /// Running feedback for the sawmill visual: the blade spins and the body vibrates only while the
    /// <see cref="ProcessingMachine"/> is crafting; a lamp shows green (running) / amber (waiting) / dark (off)
    /// and sawdust flies while cutting. Idle = completely still.
    /// To swap the fallback disc for a real blade mesh set <see cref="BladeMode"/> to SeparatePart and assign
    /// <see cref="bladePart"/> (SawmillTripoSetup does this automatically when the FBX contains a blade node).
    /// </summary>
    public class SawmillAnimator : MonoBehaviour
    {
        [Header("Blade")]
        [SerializeField] private SawmillBladeMode bladeMode = SawmillBladeMode.Procedural;
        [Tooltip("Separate blade mesh node (SeparatePart mode).")]
        [SerializeField] private Transform bladePart;
        [Tooltip("Spin pivot in the local space of bladePart.")]
        [SerializeField] private Vector3 bladePivotLocal;
        [Tooltip("Shaft axis in the space of this object (the blade plane is perpendicular to it).")]
        [SerializeField] private Vector3 shaftAxis = Vector3.forward;
        [SerializeField] private float maxDegreesPerSecond = 540f;
        [SerializeField] private float spinUpSeconds = 0.7f;
        [SerializeField] private float spinDownSeconds = 1.6f;

        [Header("Procedural blade (fallback)")]
        [SerializeField] private Material bladeMaterial;
        [SerializeField] private Vector3 proceduralCenter = new Vector3(0f, 1.79f, -0.30f);
        [SerializeField] private float proceduralRootRadius = 0.95f;
        [SerializeField] private float proceduralTipRadius = 1.09f;
        [SerializeField] private float proceduralThickness = 0.30f;
        [SerializeField] private int proceduralTeeth = 16;

        [Header("Vibration")]
        [SerializeField] private Transform vibrationTarget;
        [SerializeField] private float vibrationMeters = 0.004f;
        [SerializeField] private float vibrationDegrees = 0.12f;
        [SerializeField] private float vibrationHertz = 31f;

        [Header("Status lamp")]
        [SerializeField] private Vector3 lampLocalPosition = new Vector3(-0.75f, 1.02f, -1.3f);
        [SerializeField] private float lampHeight = 0.5f;

        [Header("Sawdust")]
        [SerializeField] private Vector3 dustLocalPosition = new Vector3(0.2f, 1.1f, -0.3f);
        [SerializeField] private float dustRatePerSecond = 55f;

        private static readonly Color RunningColor = new Color(0.20f, 1.00f, 0.30f);
        private static readonly Color WaitingColor = new Color(1.00f, 0.62f, 0.05f);
        private static readonly Color OffColor = new Color(0.20f, 0.04f, 0.04f);

        private ProcessingMachine _machine;
        private Transform _spinner;
        private Vector3 _spinnerPivotLocal;
        private Renderer _lampRenderer;
        private Light _lampLight;
        private ParticleSystem _dust;
        private Vector3 _vibBasePos;
        private Quaternion _vibBaseRot;
        private bool _vibCached;
        private float _spinSpeed;
        private float _vibPhase;
        private SawmillLightState _lightState = (SawmillLightState)(-1);
        private MaterialPropertyBlock _mpb;

        /// <summary>Test / preview hook: behave as if the machine were crafting.</summary>
        public bool ForceRunning { get; set; }
        public SawmillBladeMode BladeMode => bladeMode;
        public Transform Spinner => _spinner;
        public Vector3 BladePivotLocal => bladePivotLocal;
        public float SpinSpeedDegreesPerSecond => _spinSpeed;
        public bool IsSpinning => _spinSpeed > 1f;
        public float BladeAngle { get; private set; }
        public SawmillLightState LightState => _lightState;
        public bool IsSawdustEmitting => _dust != null && _dust.emission.rateOverTime.constant > 0.01f;

        /// <summary>Editor/preview helper: advance the sawdust particles without the player loop.</summary>
        public void SimulateSawdust(float seconds)
        {
            if (_dust != null)
            {
                _dust.Simulate(seconds, true, true);
            }
        }
        public float VibrationOffsetMagnitude { get; private set; }

        private void Awake()
        {
            _machine = GetComponentInParent<ProcessingMachine>();
            Setup();
        }

        private void OnEnable()
        {
            if (_spinner == null)
            {
                Setup();
            }
        }

        public void Setup()
        {
            if (_machine == null)
            {
                _machine = GetComponentInParent<ProcessingMachine>();
            }

            ResolveSpinner();
            EnsureLamp();
            EnsureDust();
            CacheVibrationBase();
            ApplyLight(SawmillLightState.Waiting, 0f);
        }

        private void ResolveSpinner()
        {
            if (_spinner != null)
            {
                return;
            }

            if (bladeMode == SawmillBladeMode.SeparatePart && bladePart != null)
            {
                _spinner = bladePart;
                _spinnerPivotLocal = bladePivotLocal;
                return;
            }

            Transform existing = transform.Find("ProceduralBlade");
            if (existing != null)
            {
                _spinner = existing;
                _spinnerPivotLocal = Vector3.zero;
                return;
            }

            GameObject disc = new GameObject("ProceduralBlade");
            disc.transform.SetParent(transform, false);
            disc.transform.localPosition = proceduralCenter;
            disc.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, shaftAxis.normalized);
            MeshFilter mf = disc.AddComponent<MeshFilter>();
            mf.sharedMesh = BuildBladeMesh(proceduralRootRadius, proceduralTipRadius, proceduralThickness * 0.5f, Mathf.Max(6, proceduralTeeth));
            MeshRenderer mr = disc.AddComponent<MeshRenderer>();
            mr.sharedMaterial = bladeMaterial != null ? bladeMaterial : CreateFallbackBladeMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            _spinner = disc.transform;
            _spinnerPivotLocal = Vector3.zero;
        }

        private static Material CreateFallbackBladeMaterial()
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader) { name = "SawmillBladeRuntime", color = new Color(0.72f, 0.74f, 0.78f) };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.85f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.6f);
            return mat;
        }

        private void EnsureLamp()
        {
            if (_lampRenderer != null)
            {
                return;
            }

            Transform existing = transform.Find("StatusLamp");
            if (existing != null)
            {
                _lampRenderer = existing.GetComponentInChildren<MeshRenderer>();
                _lampLight = existing.GetComponentInChildren<Light>();
                return;
            }

            GameObject lamp = new GameObject("StatusLamp");
            lamp.transform.SetParent(transform, false);
            lamp.transform.localPosition = lampLocalPosition;

            GameObject stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stem.name = "LampStem";
            stem.transform.SetParent(lamp.transform, false);
            stem.transform.localScale = new Vector3(0.07f, lampHeight * 0.5f, 0.07f);
            stem.transform.localPosition = new Vector3(0f, lampHeight * 0.5f, 0f);
            RemoveCollider(stem);
            Renderer stemRenderer = stem.GetComponent<Renderer>();
            stemRenderer.sharedMaterial = CreateLitMaterial("SawmillLampStem", new Color(0.18f, 0.19f, 0.21f), false);

            GameObject bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bulb.name = "LampBulb";
            bulb.transform.SetParent(lamp.transform, false);
            bulb.transform.localPosition = new Vector3(0f, lampHeight + 0.08f, 0f);
            bulb.transform.localScale = Vector3.one * 0.2f;
            RemoveCollider(bulb);
            _lampRenderer = bulb.GetComponent<Renderer>();
            _lampRenderer.sharedMaterial = CreateLitMaterial("SawmillLampBulb", Color.white, true);
            _lampRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            _lampLight = bulb.AddComponent<Light>();
            _lampLight.type = LightType.Point;
            _lampLight.range = 3.2f;
            _lampLight.intensity = 0f;
            _lampLight.shadows = LightShadows.None;
        }

        private static Material CreateLitMaterial(string name, Color color, bool emissive)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader) { name = name, color = color };
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.4f);
            if (emissive)
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            return mat;
        }

        private static void RemoveCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c == null)
            {
                return;
            }

            c.enabled = false;
            if (Application.isPlaying) Destroy(c);
            else DestroyImmediate(c);
        }

        private void EnsureDust()
        {
            if (_dust != null)
            {
                return;
            }

            Transform existing = transform.Find("Sawdust");
            if (existing != null)
            {
                _dust = existing.GetComponent<ParticleSystem>();
                if (_dust != null)
                {
                    return;
                }
            }

            GameObject go = new GameObject("Sawdust");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = dustLocalPosition;
            go.transform.localRotation = Quaternion.Euler(-70f, 90f, 0f);

            _dust = go.AddComponent<ParticleSystem>();
            _dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = _dust.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 2.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.88f, 0.72f, 0.46f), new Color(0.68f, 0.50f, 0.28f));
            main.gravityModifier = 0.7f;
            main.maxParticles = 160;

            ParticleSystem.EmissionModule emission = _dust.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = _dust.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 28f;
            shape.radius = 0.12f;

            ParticleSystem.ColorOverLifetimeModule col = _dust.colorOverLifetime;
            col.enabled = true;
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = fade;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                psr.sharedMaterial = new Material(shader) { name = "SawmillDust" };
            }

            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _dust.Play();
        }

        private void CacheVibrationBase()
        {
            if (_vibCached)
            {
                return;
            }

            if (vibrationTarget == null)
            {
                Transform model = transform.Find("Model");
                vibrationTarget = model != null ? model : null;
            }

            if (vibrationTarget != null)
            {
                _vibBasePos = vibrationTarget.localPosition;
                _vibBaseRot = vibrationTarget.localRotation;
                _vibCached = true;
            }
        }

        private bool WantsRunning => ForceRunning || (_machine != null && _machine.IsRunning);

        private void Update()
        {
            Tick(Time.deltaTime);
        }

        public void Tick(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            if (_spinner == null)
            {
                Setup();
            }

            bool running = WantsRunning;
            float target = running ? maxDegreesPerSecond : 0f;
            float rate = maxDegreesPerSecond / Mathf.Max(0.05f, running ? spinUpSeconds : spinDownSeconds);
            _spinSpeed = Mathf.MoveTowards(_spinSpeed, target, rate * dt);
            float intensity = maxDegreesPerSecond > 0f ? _spinSpeed / maxDegreesPerSecond : 0f;

            if (_spinSpeed > 0.01f && _spinner != null)
            {
                float delta = _spinSpeed * dt;
                BladeAngle = Mathf.Repeat(BladeAngle + delta, 360f);
                Vector3 worldAxis = transform.TransformDirection(shaftAxis.normalized);
                Vector3 worldPivot = _spinner.TransformPoint(_spinnerPivotLocal);
                _spinner.RotateAround(worldPivot, worldAxis, -delta);
            }

            ApplyVibration(dt, intensity);
            UpdateLamp(running);
            UpdateDust(running, intensity);
        }

        private void ApplyVibration(float dt, float intensity)
        {
            if (vibrationTarget == null || !_vibCached)
            {
                VibrationOffsetMagnitude = 0f;
                return;
            }

            if (intensity <= 0.001f)
            {
                vibrationTarget.localPosition = _vibBasePos;
                vibrationTarget.localRotation = _vibBaseRot;
                VibrationOffsetMagnitude = 0f;
                return;
            }

            _vibPhase += dt * vibrationHertz * Mathf.PI * 2f;
            float a = Mathf.Sin(_vibPhase);
            float b = Mathf.Sin(_vibPhase * 1.37f + 1.1f);
            Vector3 offset = new Vector3(a * 0.6f, b, a * b * 0.7f) * (vibrationMeters * intensity);
            vibrationTarget.localPosition = _vibBasePos + offset;
            vibrationTarget.localRotation = _vibBaseRot * Quaternion.Euler(b * vibrationDegrees * intensity, 0f, a * vibrationDegrees * intensity);
            VibrationOffsetMagnitude = offset.magnitude;
        }

        private void UpdateLamp(bool running)
        {
            SawmillLightState next;
            if (_machine == null)
            {
                next = running ? SawmillLightState.Running : SawmillLightState.Waiting;
            }
            else if (!_machine.PoweredOn)
            {
                next = SawmillLightState.Off;
            }
            else
            {
                next = running ? SawmillLightState.Running : SawmillLightState.Waiting;
            }

            float pulse = next == SawmillLightState.Running ? 0.85f + 0.15f * Mathf.Sin(Time.time * 9f) : 1f;
            ApplyLight(next, pulse);
        }

        private void ApplyLight(SawmillLightState state, float pulse)
        {
            if (_lampRenderer == null)
            {
                return;
            }

            if (state == _lightState && state != SawmillLightState.Running)
            {
                return;
            }

            _lightState = state;
            Color c;
            float lightIntensity;
            switch (state)
            {
                case SawmillLightState.Running:
                    c = RunningColor;
                    lightIntensity = 1.4f;
                    break;
                case SawmillLightState.Waiting:
                    c = WaitingColor;
                    lightIntensity = 0.9f;
                    break;
                default:
                    c = OffColor;
                    lightIntensity = 0f;
                    break;
            }

            _mpb ??= new MaterialPropertyBlock();
            _lampRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor("_Color", state == SawmillLightState.Off ? OffColor : c * 0.35f);
            _mpb.SetColor("_EmissionColor", c * (state == SawmillLightState.Off ? 0.15f : 2.2f * pulse));
            _lampRenderer.SetPropertyBlock(_mpb);

            if (_lampLight != null)
            {
                _lampLight.color = c;
                _lampLight.intensity = lightIntensity * pulse;
            }
        }

        private void UpdateDust(bool running, float intensity)
        {
            if (_dust == null)
            {
                return;
            }

            ParticleSystem.EmissionModule emission = _dust.emission;
            emission.rateOverTime = running && intensity > 0.6f ? dustRatePerSecond * intensity : 0f;
        }

        /// <summary>Flat-shaded sawtooth disc in the XY plane, thickness along Z.</summary>
        public static Mesh BuildBladeMesh(float rootRadius, float tipRadius, float halfThickness, int teeth)
        {
            int ringCount = teeth * 2;
            Vector2[] ring = new Vector2[ringCount];
            float step = Mathf.PI * 2f / teeth;
            for (int i = 0; i < teeth; i++)
            {
                float a0 = i * step;
                ring[i * 2] = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * rootRadius;
                float a1 = a0 + step * 0.32f;
                ring[i * 2 + 1] = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * tipRadius;
            }

            var verts = new System.Collections.Generic.List<Vector3>(ringCount * 12);
            var tris = new System.Collections.Generic.List<int>(ringCount * 12);

            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                int i0 = verts.Count;
                verts.Add(a);
                verts.Add(b);
                verts.Add(c);
                tris.Add(i0);
                tris.Add(i0 + 1);
                tris.Add(i0 + 2);
            }

            Vector3 front = new Vector3(0f, 0f, -halfThickness);
            Vector3 back = new Vector3(0f, 0f, halfThickness);
            for (int i = 0; i < ringCount; i++)
            {
                Vector2 p0 = ring[i];
                Vector2 p1 = ring[(i + 1) % ringCount];
                Vector3 f0 = new Vector3(p0.x, p0.y, -halfThickness);
                Vector3 f1 = new Vector3(p1.x, p1.y, -halfThickness);
                Vector3 b0 = new Vector3(p0.x, p0.y, halfThickness);
                Vector3 b1 = new Vector3(p1.x, p1.y, halfThickness);

                Tri(front, f1, f0);
                Tri(back, b0, b1);
                Tri(f0, f1, b1);
                Tri(f0, b1, b0);
            }

            Mesh mesh = new Mesh { name = "SawmillBladeProcedural" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
