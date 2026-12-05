using System;
using UnityEngine;

namespace DeForest.Factory
{
    public enum FactoryRotationAxis
    {
        X = 0,
        Y = 1,
        Z = 2
    }

    /// <summary>
    /// One spinning part on a factory machine (Tripo roller node, procedural cylinder, …).
    /// <see cref="nodeName"/> matches a Transform name under the machine visual root (deep find).
    /// </summary>
    [Serializable]
    public struct FactoryRotatingPartSpec
    {
        [Tooltip("Transform name under the machine visual (e.g. Roller_0, DebarkRing).")]
        public string nodeName;
        public FactoryRotationAxis axis;
        [Tooltip("Degrees per second at full speed.")]
        public float degreesPerSecond;
        [Tooltip("Flip spin direction.")]
        public bool reverse;

        public Vector3 LocalAxis
        {
            get
            {
                switch (axis)
                {
                    case FactoryRotationAxis.X: return Vector3.right;
                    case FactoryRotationAxis.Y: return Vector3.up;
                    default: return Vector3.forward;
                }
            }
        }
    }

    /// <summary>
    /// Optional motion block for a build-catalog entry. Applied by
    /// <see cref="FactoryMachineRotatingParts"/> after the visual is built / Tripo model attached.
    /// </summary>
    [Serializable]
    public struct FactoryMachineMotionSpec
    {
        [Tooltip("Named parts that spin while the machine runs (or preview is forced).")]
        public FactoryRotatingPartSpec[] rotatingParts;
        [Tooltip("Seconds to ramp from idle to full RPM.")]
        public float spinUpSeconds;
        [Tooltip("Seconds to coast down when work stops.")]
        public float spinDownSeconds;
        [Tooltip("If true, detail-panel / ghost previews may spin without a ProcessingMachine.")]
        public bool allowPreviewSpin;

        public bool HasParts => rotatingParts != null && rotatingParts.Length > 0;

        /// <summary>
        /// Entrinder rollers — Tripo nodes Roller_01..04 spin on local X (same convention as SawmillAnimator shaft).
        /// Missing nodes are skipped so procedural placeholders (Roller_0..) still work as fallback.
        /// </summary>
        public static FactoryMachineMotionSpec EntrinderDefault()
        {
            return new FactoryMachineMotionSpec
            {
                spinUpSeconds = 0.55f,
                spinDownSeconds = 1.1f,
                allowPreviewSpin = true,
                rotatingParts = new[]
                {
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_01",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = 260f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_02",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = 260f,
                        reverse = true
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_03",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = 260f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_04",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = 260f,
                        reverse = true
                    },
                    // Procedural fallback names (pre-Tripo placeholder mesh).
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "DebarkRing",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 220f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_0",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 260f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_1",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 260f,
                        reverse = true
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_2",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 260f,
                        reverse = false
                    }
                }
            };
        }

        /// <summary>
        /// Stammzerteiler: Tripo nodes SawBlade (~900 RPM) + Rollers (~60 RPM) on local X.
        /// Procedural placeholder names (Roller_0..) kept as fallback with prior axes.
        /// </summary>
        public static FactoryMachineMotionSpec StammzerteilerDefault()
        {
            // RPM → °/s: deg = rpm * 360 / 60 = rpm * 6
            const float SawDegPerSec = 900f * 6f;   // 5400
            const float RollerDegPerSec = 60f * 6f; // 360
            return new FactoryMachineMotionSpec
            {
                spinUpSeconds = 0.7f,
                spinDownSeconds = 1.4f,
                allowPreviewSpin = true,
                rotatingParts = new[]
                {
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "SawBlade",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = SawDegPerSec,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Rollers",
                        axis = FactoryRotationAxis.X,
                        degreesPerSecond = RollerDegPerSec,
                        reverse = false
                    },
                    // Procedural fallback (pre-Tripo placeholder mesh).
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_0",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_1",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_2",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_3",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_4",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    },
                    new FactoryRotatingPartSpec
                    {
                        nodeName = "Roller_5",
                        axis = FactoryRotationAxis.Y,
                        degreesPerSecond = 180f,
                        reverse = false
                    }
                }
            };
        }

        /// <summary>Default motion for a known machine id, or empty when none.</summary>
        public static FactoryMachineMotionSpec ForMachineId(string machineId)
        {
            if (string.Equals(machineId, "entrinder", StringComparison.OrdinalIgnoreCase))
            {
                return EntrinderDefault();
            }

            if (string.Equals(machineId, "stammzerteiler", StringComparison.OrdinalIgnoreCase))
            {
                return StammzerteilerDefault();
            }

            return default;
        }
    }

    /// <summary>Attaches / configures <see cref="FactoryMachineRotatingParts"/> after a visual is built.</summary>
    public static class FactoryMachineMotion
    {
        public static FactoryMachineRotatingParts Apply(
            GameObject root,
            FactoryMachineMotionSpec motion,
            ProcessingMachine machine = null,
            bool forcePreview = false)
        {
            if (root == null || !motion.HasParts)
            {
                return null;
            }

            FactoryMachineRotatingParts parts = root.GetComponent<FactoryMachineRotatingParts>();
            if (parts == null)
            {
                parts = root.AddComponent<FactoryMachineRotatingParts>();
            }

            parts.Configure(motion);
            if (machine != null)
            {
                parts.BindMachine(machine);
            }

            parts.ForcePreview = forcePreview;
            return parts;
        }

        public static FactoryMachineRotatingParts ApplyForMachineId(
            GameObject root,
            string machineId,
            ProcessingMachine machine = null,
            FactoryBuildCatalogSO catalog = null,
            bool forcePreview = false)
        {
            FactoryMachineMotionSpec motion = default;
            if (catalog != null)
            {
                FactoryBuildCatalogEntrySO entry = catalog.Find(machineId);
                if (entry != null && entry.motion.HasParts)
                {
                    motion = entry.motion;
                }
            }

            if (!motion.HasParts)
            {
                motion = FactoryMachineMotionSpec.ForMachineId(machineId);
            }

            return Apply(root, motion, machine, forcePreview);
        }
    }

    /// <summary>
    /// Spins named child transforms while a sibling <see cref="ProcessingMachine"/> is running,
    /// or when <see cref="ForcePreview"/> is set (build-mode detail preview / ghost).
    /// Missing nodes are skipped so Tripo models can land gradually.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FactoryMachineRotatingParts : MonoBehaviour
    {
        [SerializeField] private FactoryMachineMotionSpec motion;
        [SerializeField] private ProcessingMachine machine;

        private Transform[] _parts = Array.Empty<Transform>();
        private Vector3[] _localEulerRates = Array.Empty<Vector3>();
        private float _speed01;

        /// <summary>Build-mode detail / ghost: spin as if crafting.</summary>
        public bool ForcePreview { get; set; }

        public bool IsSpinning => _speed01 > 0.02f;
        public float Speed01 => _speed01;

        public void Configure(FactoryMachineMotionSpec spec)
        {
            motion = spec;
            ResolveParts();
        }

        public void BindMachine(ProcessingMachine processingMachine)
        {
            machine = processingMachine;
        }

        private void Awake()
        {
            if (machine == null)
            {
                machine = GetComponent<ProcessingMachine>();
            }

            ResolveParts();
        }

        private void OnEnable()
        {
            ResolveParts();
        }

        private void Update()
        {
            if (_parts.Length == 0)
            {
                return;
            }

            bool wantRun = (machine != null && machine.IsRunning) ||
                           (ForcePreview && motion.allowPreviewSpin);

            float up = Mathf.Max(0.05f, motion.spinUpSeconds > 0f ? motion.spinUpSeconds : 0.5f);
            float down = Mathf.Max(0.05f, motion.spinDownSeconds > 0f ? motion.spinDownSeconds : 1f);
            float target = wantRun ? 1f : 0f;
            float rate = target > _speed01 ? (1f / up) : (1f / down);
            _speed01 = Mathf.MoveTowards(_speed01, target, rate * Time.deltaTime);
            if (_speed01 <= 0.001f)
            {
                return;
            }

            float dt = Time.deltaTime;
            for (int i = 0; i < _parts.Length; i++)
            {
                Transform part = _parts[i];
                if (part == null)
                {
                    continue;
                }

                part.Rotate(_localEulerRates[i] * _speed01 * dt, Space.Self);
            }
        }

        private void ResolveParts()
        {
            if (!motion.HasParts)
            {
                _parts = Array.Empty<Transform>();
                _localEulerRates = Array.Empty<Vector3>();
                return;
            }

            int count = 0;
            for (int i = 0; i < motion.rotatingParts.Length; i++)
            {
                FactoryRotatingPartSpec spec = motion.rotatingParts[i];
                if (string.IsNullOrEmpty(spec.nodeName))
                {
                    continue;
                }

                if (FindDeep(transform, spec.nodeName) != null)
                {
                    count++;
                }
            }

            _parts = new Transform[count];
            _localEulerRates = new Vector3[count];
            int w = 0;
            for (int i = 0; i < motion.rotatingParts.Length; i++)
            {
                FactoryRotatingPartSpec spec = motion.rotatingParts[i];
                if (string.IsNullOrEmpty(spec.nodeName))
                {
                    continue;
                }

                Transform node = FindDeep(transform, spec.nodeName);
                if (node == null)
                {
                    continue;
                }

                float deg = Mathf.Abs(spec.degreesPerSecond) * (spec.reverse ? -1f : 1f);
                _parts[w] = node;
                _localEulerRates[w] = spec.LocalAxis * deg;
                w++;
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            if (string.Equals(root.name, name, StringComparison.Ordinal))
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindDeep(root.GetChild(i), name);
                if (hit != null)
                {
                    return hit;
                }
            }

            return null;
        }
    }
}
