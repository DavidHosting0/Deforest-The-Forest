using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Machines;

namespace DeforestTheForest.Vehicles
{
    /// <summary>Shared references handed to every function module so modules never hunt for sibling components.</summary>
    public sealed class VehicleModuleContext
    {
        public GameObject Vehicle;
        public Transform Root;
        public VehicleDefinitionSO Definition;
        public VehicleAgent Agent;
        public VehicleFuelComponent Fuel;
        public VehicleUpgradeComponent Upgrades;
        public VehicleAnimatorController Animator;
        public VehicleLiveryController Livery;

        public static VehicleModuleContext Resolve(GameObject vehicle)
        {
            VehicleModuleContext ctx = new VehicleModuleContext();
            ctx.Refresh(vehicle);
            return ctx;
        }

        public void Refresh(GameObject vehicle)
        {
            Vehicle = vehicle;
            Root = vehicle != null ? vehicle.transform : null;
            if (vehicle == null)
            {
                return;
            }

            Agent = vehicle.GetComponent<VehicleAgent>();
            Fuel = vehicle.GetComponent<VehicleFuelComponent>();
            Upgrades = vehicle.GetComponent<VehicleUpgradeComponent>();
            Animator = vehicle.GetComponent<VehicleAnimatorController>();
            Livery = vehicle.GetComponent<VehicleLiveryController>();
            if (Upgrades != null && Upgrades.Definition != null)
            {
                Definition = Upgrades.Definition;
            }
            else if (Fuel != null && Fuel.Definition != null)
            {
                Definition = Fuel.Definition;
            }
        }
    }

    /// <summary>
    /// One role-specific gameplay behavior per vehicle (log hauler, winch, crane, harvester, chipper, sawmill, bulk tipper,
    /// helicopter, tanker, container). Modules are MonoBehaviours living on the vehicle root; they tick only while boarded
    /// or explicitly toggled ON. Fuel, upgrades, animation and livery are read through <see cref="VehicleModuleContext"/>.
    /// </summary>
    public interface IVehicleFunctionModule
    {
        VehicleFunctionType FunctionType { get; }
        string ModuleDisplayName { get; }

        /// <summary>True while the primary active function ([G]) is ON. Drives work fuel burn and role animation.</summary>
        bool IsWorking { get; }

        /// <summary>True when the work function keeps the engine running without a driver (stationary harvester, chipper, sawmill, tanker pump).</summary>
        bool KeepsEngineRunningUnoccupied { get; }

        /// <summary>0..1 cargo fill; feeds the fuel load factor and haul-rut wear.</summary>
        float CargoFill01 { get; }

        /// <summary>0..1 progress of the current work cycle (felling %, sawing %, pumping %) for the HUD work bar.</summary>
        float WorkProgress01 { get; }

        /// <summary>Compact HUD line, e.g. "LOGS 6/8", "CHIPS 6.4/10 m3", "TANK 4,250/5,000 L".</summary>
        string HudStatusText { get; }

        void Bind(VehicleModuleContext context);
        void OnBoarded();
        void OnExited();

        /// <summary>[G] / LMB. Returns true when the input was consumed.</summary>
        bool TryPrimaryAction();

        /// <summary>[F]. Returns true when the input was consumed.</summary>
        bool TryUnloadAction();

        void CaptureCargo(List<SavedCargoEntry> into);
        void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved);
    }

    /// <summary>
    /// Convenience base for function modules: resolves sibling components, tracks boarded state through
    /// <see cref="VehicleAgent.OnBoardedChanged"/> and exposes fuel gating. Modules may implement
    /// <see cref="IVehicleFunctionModule"/> directly instead.
    /// </summary>
    public abstract class VehicleFunctionModuleBase : MonoBehaviour, IVehicleFunctionModule
    {
        private VehicleModuleContext _context;
        private VehicleAgent _subscribedAgent;
        private bool _boardedFlag;

        public abstract VehicleFunctionType FunctionType { get; }
        public virtual string ModuleDisplayName => FunctionType.ToString();
        public abstract bool IsWorking { get; }
        public virtual bool KeepsEngineRunningUnoccupied => false;
        public virtual float CargoFill01 => 0f;
        public virtual float WorkProgress01 => 0f;
        public virtual string HudStatusText => string.Empty;

        public VehicleModuleContext Context
        {
            get
            {
                if (_context == null)
                {
                    _context = VehicleModuleContext.Resolve(gameObject);
                }

                return _context;
            }
        }

        public VehicleDefinitionSO Definition => Context.Definition;
        public VehicleFuelComponent Fuel => Context.Fuel;
        public VehicleUpgradeComponent Upgrades => Context.Upgrades;
        public VehicleAnimatorController Animator => Context.Animator;

        /// <summary>True while the player sits in this vehicle.</summary>
        public bool IsBoarded => _boardedFlag || (Context.Agent != null && Context.Agent.IsBoarded);

        /// <summary>False when the tank is empty (ground limp mode / aircraft auto-rotation disable active work).</summary>
        public bool CanWork => Fuel == null || Fuel.AllowsActiveWork;

        public void Bind(VehicleModuleContext context)
        {
            _context = context ?? VehicleModuleContext.Resolve(gameObject);
            SubscribeAgent();
            OnBound();
        }

        protected virtual void OnBound() { }

        protected virtual void Awake()
        {
            if (_context == null)
            {
                _context = VehicleModuleContext.Resolve(gameObject);
            }
        }

        protected virtual void OnEnable()
        {
            SubscribeAgent();
        }

        protected virtual void OnDisable()
        {
            if (_subscribedAgent != null)
            {
                _subscribedAgent.OnBoardedChanged -= HandleBoardedChanged;
                _subscribedAgent = null;
            }
        }

        private void SubscribeAgent()
        {
            VehicleAgent agent = Context.Agent;
            if (agent == _subscribedAgent)
            {
                return;
            }

            if (_subscribedAgent != null)
            {
                _subscribedAgent.OnBoardedChanged -= HandleBoardedChanged;
            }

            _subscribedAgent = agent;
            if (_subscribedAgent != null)
            {
                _subscribedAgent.OnBoardedChanged += HandleBoardedChanged;
            }
        }

        private void HandleBoardedChanged(bool boarded)
        {
            if (boarded)
            {
                OnBoarded();
            }
            else
            {
                OnExited();
            }
        }

        public virtual void OnBoarded()
        {
            _boardedFlag = true;
        }

        public virtual void OnExited()
        {
            _boardedFlag = false;
        }

        public virtual bool TryPrimaryAction() => false;
        public virtual bool TryUnloadAction() => false;
        public virtual void CaptureCargo(List<SavedCargoEntry> into) { }
        public virtual void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved) { }
    }
}
