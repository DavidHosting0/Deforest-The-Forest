using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Runtime repaint ("Umlackieren"). Swaps the crisp base-color livery on every paintable renderer
    /// (Body, Cab, Hood, ContainerBox, TankBody) through a <see cref="MaterialPropertyBlock"/> that sets both
    /// <c>_MainTex</c> (Built-in Standard) and <c>_BaseMap</c> (URP fallback). No material instancing, GPU batching stays intact.
    /// Hardware / glass / tires are never touched.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleLiveryController : MonoBehaviour
    {
        public const int AllUnlockedMask = (1 << VehicleDefinitionSO.LiveryCount) - 1;

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly string[] PaintablePrefixes =
        {
            "Body", "Cab", "Hood", "ContainerBox", "TankBody",
            "TipperBedPivot", "TailgatePivot", "FillHatchPivot",
            "ContainerSlot_", "CraneBase", "CraneBoom", "CraneStick",
            "IntakeHopper", "DischargeChute", "OutputChute"
        };
        private static readonly string[] ExcludedNames = { "Hardware" };
        private static MaterialPropertyBlock _block;

        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField] private int liveryIndex;
        [SerializeField] private int unlockedLiveryMask = 1;
        [Tooltip("Extra renderer names (prefix match) treated as paintable in addition to Body/Cab/Hood/ContainerBox/TankBody.")]
        [SerializeField] private string[] extraPaintableNames = Array.Empty<string>();

        private readonly List<Renderer> _paintable = new List<Renderer>(8);
        private bool _collected;
        private int _appliedIndex = -1;

        public event Action<int> OnLiveryChanged;

        public VehicleDefinitionSO Definition => definition;
        public int LiveryIndex => liveryIndex;
        public int UnlockedLiveryMask => unlockedLiveryMask;
        public int PaintableRendererCount
        {
            get
            {
                EnsureCollected();
                return _paintable.Count;
            }
        }

        public void Initialize(VehicleDefinitionSO def, int index = 0, int unlockedMask = 1)
        {
            definition = def;
            unlockedLiveryMask = (unlockedMask | 1) & AllUnlockedMask;
            _collected = false;
            ApplyLivery(Mathf.Clamp(index, 0, VehicleDefinitionSO.LiveryCount - 1), persist: true);
        }

        private void Awake()
        {
            unlockedLiveryMask |= 1;
        }

        private void Start()
        {
            if (definition != null && _appliedIndex < 0)
            {
                ApplyLivery(liveryIndex, persist: true);
            }
        }

        /// <summary>Re-scans child renderers (call after swapping the visual hierarchy at runtime).</summary>
        public void RefreshRenderers()
        {
            _collected = false;
            EnsureCollected();
            _appliedIndex = -1;
            ApplyLivery(liveryIndex, persist: true);
        }

        public bool IsUnlocked(int index) => index >= 0 && index < VehicleDefinitionSO.LiveryCount && (unlockedLiveryMask & (1 << index)) != 0;

        public double GetUnlockCost(int index)
        {
            if (definition == null || definition.liveries == null || index < 0 || index >= definition.liveries.Length)
            {
                return -1d;
            }

            return definition.liveries[index].unlockCost;
        }

        public void SetUnlockedMask(int mask)
        {
            unlockedLiveryMask = (mask | 1) & AllUnlockedMask;
        }

        /// <summary>Applies and remembers the livery. Locked liveries are rejected (use <see cref="TryUnlock"/> or <see cref="PreviewLivery"/>).</summary>
        public bool ApplyLivery(int index, bool persist = true)
        {
            if (index < 0 || index >= VehicleDefinitionSO.LiveryCount)
            {
                return false;
            }

            if (persist && !IsUnlocked(index))
            {
                return false;
            }

            if (persist)
            {
                liveryIndex = index;
            }

            Paint(index);
            OnLiveryChanged?.Invoke(persist ? index : liveryIndex);
            return true;
        }

        /// <summary>Shows a livery without owning or persisting it (garage preview turntable, swatch hover).</summary>
        public void PreviewLivery(int index)
        {
            if (index >= 0 && index < VehicleDefinitionSO.LiveryCount)
            {
                Paint(index);
            }
        }

        public void EndPreview() => Paint(liveryIndex);

        public bool TryUnlock(int index, EconomyManager economy)
        {
            if (definition == null || index < 0 || index >= VehicleDefinitionSO.LiveryCount)
            {
                return false;
            }

            if (IsUnlocked(index))
            {
                return true;
            }

            double cost = GetUnlockCost(index);
            if (economy != null && cost > 0d && !economy.TrySpend(cost))
            {
                return false;
            }

            unlockedLiveryMask |= 1 << index;
            DeforestTheForest.GarageSystem.GarageLedger.Record(DeforestTheForest.GarageSystem.GarageLedgerCategory.Paint, cost);
            return true;
        }

        /// <summary>Unlocks (paying if needed) and applies in one step; used by the garage Apply button.</summary>
        public bool TryUnlockAndApply(int index, EconomyManager economy)
        {
            return TryUnlock(index, economy) && ApplyLivery(index, persist: true);
        }

        private void Paint(int index)
        {
            EnsureCollected();
            _appliedIndex = index;
            Texture2D texture = null;
            if (definition != null && definition.liveries != null && index < definition.liveries.Length)
            {
                texture = definition.liveries[index].baseColorTexture;
            }

            ApplyTexture(_paintable, texture);
        }

        /// <summary>Applies <paramref name="texture"/> to renderers with property blocks; a null texture clears the override.</summary>
        public static void ApplyTexture(IReadOnlyList<Renderer> renderers, Texture texture)
        {
            if (_block == null)
            {
                _block = new MaterialPropertyBlock();
            }

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                if (texture == null)
                {
                    r.SetPropertyBlock(null);
                    continue;
                }

                r.GetPropertyBlock(_block);
                _block.SetTexture(MainTexId, texture);
                _block.SetTexture(BaseMapId, texture);
                r.SetPropertyBlock(_block);
            }
        }

        /// <summary>Paints an arbitrary vehicle/preview instance (garage turntable) without needing the component.</summary>
        public static void PaintInstance(GameObject instance, VehicleDefinitionSO def, int index)
        {
            if (instance == null || def == null || def.liveries == null || index < 0 || index >= def.liveries.Length)
            {
                return;
            }

            VehicleLiveryController controller = instance.GetComponent<VehicleLiveryController>();
            if (controller != null)
            {
                controller.PreviewLivery(index);
                return;
            }

            List<Renderer> renderers = new List<Renderer>(8);
            CollectPaintable(instance.transform, renderers, null);
            ApplyTexture(renderers, def.liveries[index].baseColorTexture);
        }

        private void EnsureCollected()
        {
            if (_collected)
            {
                return;
            }

            _collected = true;
            _paintable.Clear();
            CollectPaintable(transform, _paintable, extraPaintableNames);
        }

        private static void CollectPaintable(Transform root, List<Renderer> into, string[] extraNames)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer)
                {
                    continue;
                }

                if (IsPaintable(r.transform, root, extraNames))
                {
                    into.Add(r);
                }
            }
        }

        private static bool IsPaintable(Transform t, Transform root, string[] extraNames)
        {
            for (Transform cur = t; cur != null && cur != root; cur = cur.parent)
            {
                string n = cur.name;
                for (int e = 0; e < ExcludedNames.Length; e++)
                {
                    if (n.StartsWith(ExcludedNames[e], StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
            }

            for (Transform cur = t; cur != null && cur != root; cur = cur.parent)
            {
                string n = cur.name;
                for (int p = 0; p < PaintablePrefixes.Length; p++)
                {
                    if (n.StartsWith(PaintablePrefixes[p], StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                if (extraNames != null)
                {
                    for (int p = 0; p < extraNames.Length; p++)
                    {
                        if (!string.IsNullOrEmpty(extraNames[p]) && n.StartsWith(extraNames[p], StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
