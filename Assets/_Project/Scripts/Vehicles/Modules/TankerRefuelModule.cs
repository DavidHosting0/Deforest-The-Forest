using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Special Fuel Tanker (Tankwagen) module: manages the 5,000-9,000 L cargo diesel tank separately from the
    /// drive tank. [T] inside cab transfers cargo diesel to own drive tank; [G] toggles radius auto-pump (8-14 m,
    /// 40-120 L/s) to the nearest needy <see cref="IFuelConsumer"/> via <see cref="VehicleFuelComponent.PumpTo"/>
    /// with live hose visual (<see cref="VehicleAnimatorController.SetHose"/>); supports manual foot-hose mode
    /// up to 12 m tether; and passively siphons buffered <see cref="FactoryItemType.BioFuel"/> from adjacent
    /// refineries (1 BioFuel = 40 L cargo diesel).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TankerRefuelModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float ManualHoseMaxTetherMeters = 12.0f;
        private const float ManualHoseConnectRadius = 3.5f;
        private const float RefinerySiphonInterval = 1.0f;
        private const float RefinerySiphonRadius = 6.5f;

        [Header("Pump Defaults")]
        [SerializeField] private float defaultPumpRadiusMeters = 8.0f;
        [SerializeField] private float defaultPumpRateLps = 40.0f;

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _pumpActive;
        private IFuelConsumer _activeTarget;
        private Transform _manualHoseHolder;
        private float _lastDeliveredRateLps;
        private float _refinerySiphonTimer;
        private FactoryManager _factory;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.TankerRefuel;
        public override bool IsWorking => (_pumpActive || _manualHoseHolder != null) && CargoDieselLiters > 0.01f;
        public override bool KeepsEngineRunningUnoccupied => _pumpActive || _manualHoseHolder != null;

        public bool IsPumpActive => _pumpActive;
        public bool IsManualHoseActive => _manualHoseHolder != null;
        public IFuelConsumer ActiveTarget => _activeTarget;
        public float LastDeliveredRateLps => _lastDeliveredRateLps;

        public float CargoDieselLiters => Fuel != null ? Fuel.CargoDieselLiters : 0f;
        public float CargoDieselCapacity => Fuel != null && Fuel.CargoDieselCapacity > 0f
            ? Fuel.CargoDieselCapacity
            : (Upgrades != null && Upgrades.TankerCargoLiters > 0f ? Upgrades.TankerCargoLiters : 5000f);

        public float PumpRadiusMeters => Upgrades != null
            ? Mathf.Max(4f, Upgrades.PumpRadiusMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : defaultPumpRadiusMeters);

        public float PumpRateLitersPerSecond => Upgrades != null
            ? Mathf.Max(10f, Upgrades.PumpRateLitersPerSecond)
            : defaultPumpRateLps;

        public override float CargoFill01 => CargoDieselCapacity > 0.01f
            ? Mathf.Clamp01(CargoDieselLiters / CargoDieselCapacity)
            : 0f;

        public override float WorkProgress01 => PumpRateLitersPerSecond > 0.01f
            ? Mathf.Clamp01(_lastDeliveredRateLps / PumpRateLitersPerSecond)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                string cargo = $"Tank {CargoDieselLiters:0}/{CargoDieselCapacity:0} L";
                if (_activeTarget != null && _lastDeliveredRateLps > 0.1f)
                {
                    return $"{cargo}  ·  Pumpt {_lastDeliveredRateLps:0} L/s";
                }

                if (_manualHoseHolder != null)
                {
                    return $"{cargo}  ·  Handschlauch aktiv";
                }

                return _pumpActive
                    ? $"{cargo}  ·  Pumpe EIN ({PumpRadiusMeters:0} m)"
                    : $"{cargo}  ·  [G] Pumpe  [T] Eigener Tank";
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            StopHoseVisuals();
            _manualHoseHolder = null;
            _activeTarget = null;
        }

        public override bool TryPrimaryAction()
        {
            if (!_pumpActive && (!CanWork || CargoDieselLiters <= 0.01f))
            {
                return false;
            }

            _pumpActive = !_pumpActive;
            if (!_pumpActive)
            {
                _activeTarget = null;
                _lastDeliveredRateLps = 0f;
                if (_manualHoseHolder == null)
                {
                    StopHoseVisuals();
                }
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            return TryTransferCargoToDrive();
        }

        /// <summary>Transfers cargo diesel into the tanker's own drive tank ([T] inside cab).</summary>
        public bool TryTransferCargoToDrive()
        {
            if (Fuel == null || CargoDieselLiters <= 0.01f || !Fuel.NeedsFuel)
            {
                return false;
            }

            float moved = Fuel.TransferCargoToDrive();
            return moved > 0.01f;
        }

        /// <summary>
        /// Toggles manual foot-hose mode for an on-foot player (12 m max tether). Stream E can invoke this
        /// when the player interacts with the tanker's rear hose nozzle.
        /// </summary>
        public bool TryToggleManualHose(Transform holder)
        {
            if (_manualHoseHolder != null)
            {
                _manualHoseHolder = null;
                if (!_pumpActive)
                {
                    StopHoseVisuals();
                }
                return true;
            }

            if (holder == null || CargoDieselLiters <= 0.01f)
            {
                return false;
            }

            if (Vector3.Distance(GetNozzleOrigin(), holder.position) > ManualHoseMaxTetherMeters)
            {
                return false;
            }

            _manualHoseHolder = holder;
            return true;
        }

        /// <summary>Pumps diesel to a specific consumer while holding the manual hose.</summary>
        public float TryManualPump(IFuelConsumer target, float dt)
        {
            if (Fuel == null || target == null || ReferenceEquals(target, Fuel) || dt <= 0f || CargoDieselLiters <= 0.01f)
            {
                return 0f;
            }

            float rate = PumpRateLitersPerSecond;
            float delivered = Fuel.PumpTo(target, rate * dt);
            _lastDeliveredRateLps = delivered / Mathf.Max(0.0001f, dt);

            if (Animator != null)
            {
                Vector3 targetPos = target.FuelCapAnchor != null ? target.FuelCapAnchor.position : transform.position;
                Animator.SetHose(true, targetPos);
                Animator.SetPumpLoad(Mathf.Clamp01(_lastDeliveredRateLps / rate));
            }

            return delivered;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (IsBoarded && GameInput.GetKeyDown(KeyCode.T))
            {
                TryTransferCargoToDrive();
            }

            TickRefinerySiphon(dt);

            if (_manualHoseHolder != null)
            {
                TickManualHose(dt);
                return;
            }

            if (!_pumpActive)
            {
                _lastDeliveredRateLps = 0f;
                return;
            }

            if (!CanWork || Fuel == null || CargoDieselLiters <= 0.01f)
            {
                _pumpActive = false;
                _activeTarget = null;
                _lastDeliveredRateLps = 0f;
                StopHoseVisuals();
                return;
            }

            TickRadiusAutoPump(dt);
        }

        private void TickRadiusAutoPump(float dt)
        {
            IFuelConsumer target = FindNearestNeedyConsumer(transform.position, PumpRadiusMeters);
            _activeTarget = target;

            if (target == null)
            {
                _lastDeliveredRateLps = 0f;
                StopHoseVisuals();
                return;
            }

            float rate = PumpRateLitersPerSecond;
            float delivered = Fuel.PumpTo(target, rate * dt);
            _lastDeliveredRateLps = delivered / Mathf.Max(0.0001f, dt);

            if (Animator != null)
            {
                Vector3 capPos = target.FuelCapAnchor != null ? target.FuelCapAnchor.position : transform.position;
                Animator.SetHose(delivered > 0.0001f, capPos);
                Animator.SetPumpLoad(Mathf.Clamp01(_lastDeliveredRateLps / Mathf.Max(1f, rate)));
            }
        }

        private void TickManualHose(float dt)
        {
            Vector3 nozzleOrigin = GetNozzleOrigin();
            float dist = Vector3.Distance(nozzleOrigin, _manualHoseHolder.position);
            if (dist > ManualHoseMaxTetherMeters || CargoDieselLiters <= 0.01f)
            {
                _manualHoseHolder = null;
                _activeTarget = null;
                _lastDeliveredRateLps = 0f;
                StopHoseVisuals();
                return;
            }

            IFuelConsumer nearby = FindNearestNeedyConsumer(_manualHoseHolder.position, ManualHoseConnectRadius);
            _activeTarget = nearby;

            if (nearby != null && (GameInput.GetKey(KeyCode.F) || GameInput.GetKey(KeyCode.R)))
            {
                TryManualPump(nearby, dt);
            }
            else
            {
                _lastDeliveredRateLps = 0f;
                if (Animator != null)
                {
                    Animator.SetHose(true, _manualHoseHolder.position + Vector3.up * 1.1f);
                    Animator.SetPumpLoad(0f);
                }
            }
        }

        private void TickRefinerySiphon(float dt)
        {
            if (Fuel == null || !Fuel.HasCargoTank || CargoDieselLiters >= CargoDieselCapacity - 0.5f)
            {
                return;
            }

            _refinerySiphonTimer -= dt;
            if (_refinerySiphonTimer > 0f)
            {
                return;
            }

            _refinerySiphonTimer = RefinerySiphonInterval;
            if (_factory == null)
            {
                _factory = FindFirstObjectByType<FactoryManager>();
            }

            if (_factory == null)
            {
                return;
            }

            float litersPerUnit = VehicleFuelConfigSO.Active != null
                ? VehicleFuelConfigSO.Active.litersPerBioFuel
                : 40f;
            float maxSqr = RefinerySiphonRadius * RefinerySiphonRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;

            for (int i = 0; i < machines.Count; i++)
            {
                ProcessingMachine machine = machines[i];
                if (machine == null || machine.OutputCount <= 0) continue;
                if (machine.OutputStoredType != FactoryItemType.BioFuel) continue;
                if ((machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                int pulled = machine.TryPullOutput(FactoryItemType.BioFuel, 1);
                if (pulled > 0)
                {
                    Fuel.ReceiveCargoDiesel(pulled * litersPerUnit);
                    return;
                }
            }
        }

        private IFuelConsumer FindNearestNeedyConsumer(Vector3 center, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(center, radius, _hits);
            IFuelConsumer best = null;
            float bestSqr = radius * radius;

            for (int i = 0; i < count; i++)
            {
                Collider col = _hits[i];
                if (col == null) continue;
                VehicleFuelComponent consumer = col.GetComponentInParent<VehicleFuelComponent>();
                if (consumer == null || ReferenceEquals(consumer, Fuel) || !consumer.NeedsFuel)
                {
                    continue;
                }

                float sqr = (consumer.transform.position - center).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = consumer;
                }
            }

            return best;
        }

        private Vector3 GetNozzleOrigin()
        {
            if (Animator != null && Animator.HoseNozzle != null)
            {
                return Animator.HoseNozzle.position;
            }

            return transform.position - transform.forward * 2.5f + Vector3.up * 1.1f;
        }

        private void StopHoseVisuals()
        {
            if (Animator != null)
            {
                Animator.SetHose(false, Vector3.zero);
                Animator.SetPumpLoad(0f);
            }
        }
    }
}
