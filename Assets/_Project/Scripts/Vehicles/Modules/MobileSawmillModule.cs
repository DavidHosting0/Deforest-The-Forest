using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 3 Mobile Sawmill: runs autonomously while parked/unoccupied (<see cref="KeepsEngineRunningUnoccupied"/>).
    /// Front intake hopper pulls loose <see cref="LogPiece"/>s into an internal buffer (6 base logs), saws
    /// <c>1 RawLog -&gt; 2 Planks</c> (+1 bonus plank when <see cref="VehicleUpgradeComponent.SawBonusPlankUnlocked"/>)
    /// over a 20 s base cycle (down to 9 s upgraded), exposes <see cref="WorkProgress01"/>, stores planks in the
    /// onboard rack (16-36), and feeds adjacent <see cref="ConveyorLine"/>s, <see cref="ContainerLogisticsModule"/>s,
    /// <see cref="ProcessingMachine"/>s, <see cref="SellZone"/>s, or <see cref="GameManager"/> on [F] or continuous output.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MobileSawmillModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float BaseIntakeInterval = 1.6f;
        private const float BaseAutoOutputInterval = 1.2f;
        private const float BeltFeedRadius = 5.0f;
        private const float ContainerHandoffRadius = 6.0f;
        private const float SellZoneRadius = 6.5f;

        [Header("Sawmill Anchors")]
        [SerializeField] private Transform intakeHopper = null;
        [SerializeField] private Transform outputChute = null;
        [SerializeField] private float defaultHopperRadius = 4.0f;
        [SerializeField] private float defaultCycleSeconds = 20.0f;

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _sawmillActive;
        private int _inputLogBuffer;
        private int _plankRackCount;
        private float _sawTimer;
        private float _intakeTimer;
        private float _outputTimer;
        private EconomyManager _economy;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.MobileSawmill;
        public override bool IsWorking => _sawmillActive && CanWork;
        public override bool KeepsEngineRunningUnoccupied => _sawmillActive;
        public bool IsSawmillActive => _sawmillActive;
        public int InputLogBuffer => _inputLogBuffer;
        public int PlankRackCount => _plankRackCount;

        public int InputLogCapacity
        {
            get
            {
                if (Upgrades != null && Upgrades.SecondaryCapacity > 0)
                {
                    return Upgrades.SecondaryCapacity;
                }

                return Definition != null && Definition.secondaryCapacity > 0 ? Definition.secondaryCapacity : 6;
            }
        }

        public int PlankCapacity => Upgrades != null
            ? Mathf.Max(8, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(8, Definition.baseCargoCapacity) : 16);

        public float CycleSeconds => Upgrades != null
            ? Mathf.Max(4.0f, Upgrades.WorkCycleSeconds)
            : (Definition != null && Definition.workCycleSeconds > 0f ? Definition.workCycleSeconds : defaultCycleSeconds);

        public float HopperRadiusMeters => Upgrades != null
            ? Mathf.Max(3f, Upgrades.HopperRadiusMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : defaultHopperRadius);

        public float IntakeSpeedMultiplier => Upgrades != null ? Mathf.Max(0.5f, Upgrades.IntakeSpeedMultiplier) : 1f;
        public float OutputSpeedMultiplier => Upgrades != null ? Mathf.Max(0.5f, Upgrades.OutputSpeedMultiplier) : 1f;
        public int PlanksPerLog => (Upgrades != null && Upgrades.SawBonusPlankUnlocked) ? 3 : 2;

        public override float CargoFill01 => PlankCapacity > 0
            ? Mathf.Clamp01((float)_plankRackCount / PlankCapacity)
            : 0f;

        public override float WorkProgress01 => _sawmillActive && _inputLogBuffer > 0 && CycleSeconds > 0.01f
            ? Mathf.Clamp01(_sawTimer / CycleSeconds)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                string state = _sawmillActive
                    ? (_inputLogBuffer > 0 ? $"Sägt {Mathf.RoundToInt(WorkProgress01 * 100f)}%" : "Wartet auf Stämme")
                    : "Sägewerk AUS";
                return $"Einlauf {_inputLogBuffer}/{InputLogCapacity}  ·  Bretter {_plankRackCount}/{PlankCapacity}  ·  {state}";
            }
        }

        public override bool TryPrimaryAction()
        {
            if (!_sawmillActive && !CanWork)
            {
                return false;
            }

            _sawmillActive = !_sawmillActive;
            if (_sawmillActive)
            {
                _intakeTimer = 0.2f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (_plankRackCount <= 0)
            {
                return false;
            }

            if (TryHandoffToNearbyContainer())
            {
                return true;
            }

            if (TryFeedNearbyFactoryOrBelts(maxItems: _plankRackCount) > 0)
            {
                return true;
            }

            if (TrySellInNearbyZone())
            {
                return true;
            }

            ResolveWorldManagers();
            if (_gameManager != null)
            {
                _gameManager.AddResource(FactoryItemIds.Planks, _plankRackCount);
                _plankRackCount = 0;
                return true;
            }

            return false;
        }

        /// <summary>Feeds a loose log directly into the sawmill input hopper.</summary>
        public bool TryFeedLog(LogPiece log)
        {
            if (log == null || log.IsHeld || log.IsSold || _inputLogBuffer >= InputLogCapacity)
            {
                return false;
            }

            log.OnSold();
            _inputLogBuffer++;
            return true;
        }

        /// <summary>Allows a <see cref="ContainerLogisticsModule"/> or player system to pull finished planks.</summary>
        public int TryPullPlanks(int maxAmount)
        {
            if (maxAmount <= 0 || _plankRackCount <= 0)
            {
                return 0;
            }

            int taken = Mathf.Min(maxAmount, _plankRackCount);
            _plankRackCount -= taken;
            return taken;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !_sawmillActive)
            {
                return;
            }

            if (!CanWork)
            {
                _sawmillActive = false;
                return;
            }

            TickIntake(dt);
            TickSawing(dt);
            TickAutoOutput(dt);
        }

        private void TickIntake(float dt)
        {
            if (_inputLogBuffer >= InputLogCapacity)
            {
                return;
            }

            _intakeTimer -= dt;
            if (_intakeTimer > 0f)
            {
                return;
            }

            _intakeTimer = BaseIntakeInterval / IntakeSpeedMultiplier;
            Vector3 origin = intakeHopper != null
                ? intakeHopper.position
                : transform.position + transform.forward * 2.2f;
            int count = Physics.OverlapSphereNonAlloc(origin, HopperRadiusMeters, _hits);

            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                LogPiece log = _hits[i].GetComponentInParent<LogPiece>();
                if (log != null && !log.IsHeld && !log.IsSold)
                {
                    TryFeedLog(log);
                    return;
                }
            }
        }

        private void TickSawing(float dt)
        {
            if (_inputLogBuffer <= 0 || _plankRackCount >= PlankCapacity)
            {
                return;
            }

            _sawTimer += dt;
            float cycle = CycleSeconds;
            if (_sawTimer < cycle)
            {
                return;
            }

            _sawTimer -= cycle;
            _inputLogBuffer--;
            _plankRackCount = Mathf.Min(PlankCapacity, _plankRackCount + PlanksPerLog);
        }

        private void TickAutoOutput(float dt)
        {
            if (_plankRackCount <= 0)
            {
                return;
            }

            _outputTimer -= dt;
            if (_outputTimer > 0f)
            {
                return;
            }

            _outputTimer = BaseAutoOutputInterval / OutputSpeedMultiplier;
            if (TryFeedNearbyFactoryOrBelts(maxItems: 1) > 0)
            {
                return;
            }

            TryHandoffToNearbyContainer(maxItems: 2);
        }

        private bool TryHandoffToNearbyContainer(int maxItems = int.MaxValue)
        {
            if (_plankRackCount <= 0) return false;
            Vector3 origin = outputChute != null ? outputChute.position : transform.position;
            int count = Physics.OverlapSphereNonAlloc(origin, ContainerHandoffRadius, _hits);

            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                ContainerLogisticsModule container = _hits[i].GetComponentInParent<ContainerLogisticsModule>();
                if (container == null) continue;

                int offer = Mathf.Min(_plankRackCount, maxItems);
                int taken = container.TryAcceptCargo(FactoryItemIds.Planks, offer);
                if (taken > 0)
                {
                    _plankRackCount -= taken;
                    return true;
                }
            }

            return false;
        }

        private int TryFeedNearbyFactoryOrBelts(int maxItems)
        {
            if (_plankRackCount <= 0 || maxItems <= 0) return 0;
            ResolveWorldManagers();
            if (_factory == null) return 0;

            int moved = 0;
            Vector3 origin = outputChute != null ? outputChute.position : transform.position;
            float maxSqr = BeltFeedRadius * BeltFeedRadius;

            IReadOnlyList<ConveyorLine> belts = _factory.Belts;
            for (int b = 0; b < belts.Count && moved < maxItems && _plankRackCount > 0; b++)
            {
                ConveyorLine belt = belts[b];
                if (belt == null || (belt.StartPoint - origin).sqrMagnitude > maxSqr) continue;

                while (moved < maxItems && _plankRackCount > 0 && belt.CanAccept(FactoryItemType.Planks) && belt.TryEnqueue(FactoryItemType.Planks))
                {
                    _plankRackCount--;
                    moved++;
                }
            }

            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;
            for (int m = 0; m < machines.Count && moved < maxItems && _plankRackCount > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                while (moved < maxItems && _plankRackCount > 0 && machine.TryAcceptInput(FactoryItemType.Planks, 1))
                {
                    _plankRackCount--;
                    moved++;
                }
            }

            return moved;
        }

        private bool TrySellInNearbyZone()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, SellZoneRadius, _hits);
            SellZone zone = null;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null) break;
            }

            if (zone == null) return false;

            ResolveWorldManagers();
            double unitValue = _factory != null && _factory.Config != null
                ? _factory.Config.GetSaleValue(FactoryItemType.Planks)
                : 14d;
            if (unitValue <= 0d) unitValue = 14d;

            int sold = _plankRackCount;
            _plankRackCount = 0;
            if (_economy != null && sold > 0)
            {
                _economy.AddMoney(unitValue * sold, $"{sold}x Bretter", zone.transform.position + Vector3.up);
            }

            return true;
        }

        private void ResolveWorldManagers()
        {
            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            if (_factory == null) _factory = FindFirstObjectByType<FactoryManager>();
            if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into == null) return;

            if (_inputLogBuffer > 0)
            {
                into.Add(new SavedCargoEntry
                {
                    kind = "sawmill_in",
                    resourceId = FactoryItemIds.RawLog,
                    count = _inputLogBuffer
                });
            }

            if (_plankRackCount > 0)
            {
                into.Add(new SavedCargoEntry
                {
                    kind = "resource",
                    resourceId = FactoryItemIds.Planks,
                    count = _plankRackCount
                });
            }
        }

        public override void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved)
        {
            _inputLogBuffer = 0;
            _plankRackCount = 0;
            if (saved == null) return;

            for (int i = 0; i < saved.Count; i++)
            {
                SavedCargoEntry entry = saved[i];
                if (entry.count <= 0) continue;

                if (entry.kind == "sawmill_in")
                {
                    _inputLogBuffer = Mathf.Min(InputLogCapacity, _inputLogBuffer + entry.count);
                }
                else if (entry.resourceId == FactoryItemIds.Planks)
                {
                    _plankRackCount = Mathf.Min(PlankCapacity, _plankRackCount + entry.count);
                }
            }
        }
    }
}
