using System;
using UnityEngine;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Simple damage state for one vehicle: <see cref="Condition01"/> (1 = like new, 0 = wreck). Vehicles are kinematic and
    /// transform driven, so there are no collision callbacks; impacts are detected from the measured speed (hard stop) and
    /// vertical speed (hard landing). Damaged vehicles lose top speed (see <see cref="SpeedMultiplier"/>, consumed by
    /// <see cref="VehicleFuelComponent.SpeedLimitMultiplier"/>) and are fixed in the shared garage panel for a repair fee.
    /// There is no maintenance or wear over time: condition only changes through impacts or an explicit repair.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(60)]
    public sealed class VehicleDamageComponent : MonoBehaviour
    {
        public const float DamagedThreshold = 0.995f;
        public const float RepairCostFractionOfNew = 0.45f;
        public const float MinRepairFee = 25f;

        private const float TeleportGuardMeters = 40f;
        private const float MinImpactSpeedMps = 4.5f;
        private const float MinSpeedDropMps = 3.2f;
        private const float MinDecelMps2 = 22f;
        private const float DamagePerMpsLost = 0.016f;
        private const float HardLandingMps = 5.5f;
        private const float DamagePerLandingMps = 0.02f;
        private const float MaxDamagePerImpact = 0.45f;
        private const float ImpactCooldownSeconds = 0.6f;

        [SerializeField] private VehicleDefinitionSO definition;
        [SerializeField, Range(0f, 1f)] private float condition = 1f;

        private bool _hasLast;
        private Vector3 _lastPos;
        private float _lastSpeed;
        private float _lastVertical;
        private float _cooldown;

        public event Action<float> OnConditionChanged;
        public event Action<float, string> OnDamaged;

        public VehicleDefinitionSO Definition => definition;
        public float Condition01 => condition;
        public float DamageFraction => 1f - condition;
        public bool IsDamaged => condition < DamagedThreshold;

        /// <summary>1 above 60 % condition, falling to 0.55 for a wreck.</summary>
        public float SpeedMultiplier => condition >= 0.6f ? 1f : Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(condition / 0.6f));

        public void Initialize(VehicleDefinitionSO def, float startCondition = 1f)
        {
            definition = def;
            condition = Mathf.Clamp01(startCondition);
            _hasLast = false;
            OnConditionChanged?.Invoke(condition);
        }

        private void OnEnable()
        {
            _hasLast = false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            _cooldown = Mathf.Max(0f, _cooldown - dt);
            Vector3 pos = transform.position;
            if (!_hasLast)
            {
                _lastPos = pos;
                _lastSpeed = 0f;
                _lastVertical = 0f;
                _hasLast = true;
                return;
            }

            Vector3 delta = pos - _lastPos;
            _lastPos = pos;
            if (delta.magnitude > TeleportGuardMeters)
            {
                _lastSpeed = 0f;
                _lastVertical = 0f;
                return;
            }

            float planarSpeed = new Vector2(delta.x, delta.z).magnitude / dt;
            float vertical = delta.y / dt;

            if (_cooldown <= 0f)
            {
                float drop = _lastSpeed - planarSpeed;
                if (_lastSpeed >= MinImpactSpeedMps && drop >= MinSpeedDropMps && drop / dt >= MinDecelMps2)
                {
                    ApplyDamage(Mathf.Min(MaxDamagePerImpact, (drop - MinSpeedDropMps * 0.5f) * DamagePerMpsLost), "impact");
                }
                else if (_lastVertical <= -HardLandingMps && vertical > _lastVertical * 0.35f)
                {
                    ApplyDamage(Mathf.Min(MaxDamagePerImpact, (-_lastVertical - HardLandingMps * 0.5f) * DamagePerLandingMps), "hard landing");
                }
            }

            _lastSpeed = planarSpeed;
            _lastVertical = vertical;
        }

        /// <summary>Removes <paramref name="fraction"/> of condition (0..1). Returns the damage really applied.</summary>
        public float ApplyDamage(float fraction, string reason = "damage")
        {
            if (fraction <= 0f)
            {
                return 0f;
            }

            float before = condition;
            condition = Mathf.Clamp01(condition - fraction);
            float applied = before - condition;
            if (applied > 0f)
            {
                _cooldown = ImpactCooldownSeconds;
                OnConditionChanged?.Invoke(condition);
                OnDamaged?.Invoke(applied, reason);
            }

            return applied;
        }

        public void SetCondition(float value01)
        {
            float clamped = Mathf.Clamp01(value01);
            if (Mathf.Approximately(clamped, condition))
            {
                return;
            }

            condition = clamped;
            OnConditionChanged?.Invoke(condition);
        }

        public void RepairFully() => SetCondition(1f);

        /// <summary>Fee to restore a vehicle from <paramref name="condition01"/> to 100 %, scaled by what the vehicle is worth new.</summary>
        public static double GetRepairCost(VehicleDefinitionSO def, float condition01)
        {
            float damage = 1f - Mathf.Clamp01(condition01);
            if (damage < 0.005f)
            {
                return 0d;
            }

            double worth = def != null ? Math.Max(0d, def.basePurchaseCost) : 0d;
            return Math.Max(MinRepairFee, Math.Ceiling(worth * RepairCostFractionOfNew * damage));
        }

        public double RepairCost => GetRepairCost(definition, condition);
    }
}
