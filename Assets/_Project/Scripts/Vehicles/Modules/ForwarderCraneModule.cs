using System;
using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 2 Forwarder articulated crane auto-loader: [G] activates the crane IK sequence (reach nearest
    /// <see cref="LogPiece"/> within 8-14 m via <see cref="VehicleAnimatorController.SetCraneTarget"/>, clamp grapple,
    /// lift and stack up to 14-24 logs into the rear bunk at ~1.4 s/log); [F] unloads into a <see cref="SellZone"/>,
    /// adjacent factory input, or neat roadside stack.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ForwarderCraneModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float ScanInterval = 0.25f;
        private const float SellZoneRadius = 7.0f;
        private const float FactoryRadius = 5.5f;

        private enum CranePhase
        {
            Idle = 0,
            Reaching = 1,
            Gripping = 2,
            LiftingToBunk = 3
        }

        [Header("Bunk Layout")]
        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private int bunkColumns = 4;
        [SerializeField] private Vector3 bunkSlotSpacing = new Vector3(0.42f, 0.34f, 0.0f);
        [SerializeField] private float sideUnloadOffset = 3.6f;

        private readonly List<LogPiece> _bunkLogs = new List<LogPiece>(24);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];

        private bool _autoLoadActive;
        private CranePhase _phase = CranePhase.Idle;
        private LogPiece _targetLog;
        private float _phaseTimer;
        private float _scanTimer;
        private int _virtualLogs;
        private EconomyManager _economy;
        private UpgradeManager _playerUpgrades;
        private FactoryManager _factory;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.ForwarderCrane;
        public override bool IsWorking => _autoLoadActive || _phase != CranePhase.Idle;
        public bool IsAutoLoadActive => _autoLoadActive;
        public int LoadedCount => _bunkLogs.Count + _virtualLogs;

        public int Capacity => Upgrades != null
            ? Mathf.Max(1, Upgrades.CargoCapacity)
            : (Definition != null ? Mathf.Max(1, Definition.baseCargoCapacity) : 14);

        public float CraneRangeMeters => Upgrades != null
            ? Mathf.Max(5f, Upgrades.CraneRangeMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : 8f);

        public float CraneSpeedMultiplier => Upgrades != null
            ? Mathf.Max(0.5f, Upgrades.CraneSpeedMultiplier)
            : 1f;

        public float CycleSeconds => Upgrades != null
            ? Mathf.Max(0.45f, Upgrades.WorkCycleSeconds)
            : (Definition != null && Definition.workCycleSeconds > 0f ? Definition.workCycleSeconds : 1.4f);

        public override float CargoFill01 => Capacity > 0 ? Mathf.Clamp01((float)LoadedCount / Capacity) : 0f;

        public override float WorkProgress01
        {
            get
            {
                if (_phase == CranePhase.Idle)
                {
                    return 0f;
                }

                float phaseBase = _phase == CranePhase.Reaching ? 0f : (_phase == CranePhase.Gripping ? 0.35f : 0.6f);
                float phaseSpan = _phase == CranePhase.Reaching ? 0.35f : (_phase == CranePhase.Gripping ? 0.25f : 0.4f);
                float stepDuration = Mathf.Max(0.15f, CycleSeconds * phaseSpan);
                return Mathf.Clamp01(phaseBase + Mathf.Clamp01(_phaseTimer / stepDuration) * phaseSpan);
            }
        }

        public override string HudStatusText
        {
            get
            {
                if (_phase != CranePhase.Idle)
                {
                    return $"Kran lädt  ·  {LoadedCount}/{Capacity} Stämme";
                }

                string state = _autoLoadActive ? "Kran-Automatik EIN" : "Kran bereit";
                return $"{LoadedCount}/{Capacity} Stämme  ·  {state}";
            }
        }

        protected override void OnBound()
        {
            ResolveCargoAnchor();
        }

        public override void OnExited()
        {
            base.OnExited();
            _autoLoadActive = false;
            AbortCraneSequence();
        }

        public override bool TryPrimaryAction()
        {
            if (!_autoLoadActive && !CanWork)
            {
                return false;
            }

            _autoLoadActive = !_autoLoadActive;
            if (!_autoLoadActive)
            {
                AbortCraneSequence();
            }
            else
            {
                _scanTimer = 0f;
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (LoadedCount <= 0)
            {
                return false;
            }

            AbortCraneSequence();
            if (TrySellInNearbyZone())
            {
                return true;
            }

            if (TryFeedNearbyFactory())
            {
                return true;
            }

            UnloadRoadsideStack();
            return true;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            PruneDestroyed();

            if (!_autoLoadActive && _phase == CranePhase.Idle)
            {
                return;
            }

            if (!CanWork || !IsBoarded)
            {
                _autoLoadActive = false;
                AbortCraneSequence();
                return;
            }

            TickCraneState(dt);
        }

        private void TickCraneState(float dt)
        {
            float cycle = CycleSeconds / CraneSpeedMultiplier;

            switch (_phase)
            {
                case CranePhase.Idle:
                    if (!_autoLoadActive || LoadedCount >= Capacity)
                    {
                        if (Animator != null)
                        {
                            Animator.ClearCraneTarget();
                            Animator.SetGrappleClosed(0f);
                        }
                        return;
                    }

                    _scanTimer -= dt;
                    if (_scanTimer <= 0f)
                    {
                        _scanTimer = ScanInterval;
                        _targetLog = FindNearestLooseLog();
                        if (_targetLog != null)
                        {
                            _phase = CranePhase.Reaching;
                            _phaseTimer = 0f;
                            if (Animator != null)
                            {
                                Animator.SetGrappleClosed(0f);
                                Animator.SetCraneTarget(_targetLog.transform.position + Vector3.up * 0.25f);
                            }
                        }
                    }
                    break;

                case CranePhase.Reaching:
                    if (!IsTargetValid(_targetLog) || LoadedCount >= Capacity)
                    {
                        AbortCraneSequence();
                        return;
                    }

                    _phaseTimer += dt;
                    if (Animator != null)
                    {
                        Animator.SetCraneTarget(_targetLog.transform.position + Vector3.up * 0.25f);
                    }

                    bool reached = (Animator != null && Animator.HasCrane && Animator.CraneAtTarget)
                        || _phaseTimer >= Mathf.Max(0.22f, cycle * 0.35f);
                    if (reached)
                    {
                        _phase = CranePhase.Gripping;
                        _phaseTimer = 0f;
                        if (Animator != null)
                        {
                            Animator.SetGrappleClosed(1f);
                        }
                    }
                    break;

                case CranePhase.Gripping:
                    if (!IsTargetValid(_targetLog) || LoadedCount >= Capacity)
                    {
                        AbortCraneSequence();
                        return;
                    }

                    _phaseTimer += dt;
                    if (_phaseTimer >= Mathf.Max(0.14f, cycle * 0.2f))
                    {
                        _targetLog.OnPickedUp(null);
                        _targetLog.transform.SetParent(null, true);
                        _phase = CranePhase.LiftingToBunk;
                        _phaseTimer = 0f;
                        if (Animator != null)
                        {
                            Animator.SetCraneTarget(GetNextBunkWorldPosition() + Vector3.up * 0.65f);
                        }
                    }
                    break;

                case CranePhase.LiftingToBunk:
                    if (_targetLog == null || _targetLog.IsSold)
                    {
                        AbortCraneSequence();
                        return;
                    }

                    _phaseTimer += dt;
                    Vector3 bunkDrop = GetNextBunkWorldPosition();
                    if (Animator != null)
                    {
                        Animator.SetCraneTarget(bunkDrop + Vector3.up * 0.45f);
                    }

                    Vector3 carryPos = Animator != null && Animator.HasCrane
                        ? Animator.GrappleWorldPosition - Vector3.up * 0.22f
                        : Vector3.Lerp(_targetLog.transform.position, bunkDrop + Vector3.up * 0.5f, 1f - Mathf.Exp(-10f * dt));
                    _targetLog.transform.position = carryPos;
                    _targetLog.transform.rotation = Quaternion.Slerp(_targetLog.transform.rotation, transform.rotation, 1f - Mathf.Exp(-8f * dt));

                    bool arrived = (Animator != null && Animator.HasCrane && Animator.CraneAtTarget && _phaseTimer >= 0.2f)
                        || _phaseTimer >= Mathf.Max(0.28f, cycle * 0.45f);
                    if (arrived)
                    {
                        CommitLogToBunk(_targetLog);
                        _targetLog = null;
                        _phase = CranePhase.Idle;
                        _phaseTimer = 0f;
                        if (Animator != null)
                        {
                            Animator.SetGrappleClosed(0f);
                            if (LoadedCount >= Capacity)
                            {
                                Animator.ClearCraneTarget();
                            }
                        }
                    }
                    break;
            }
        }

        private void AbortCraneSequence()
        {
            if (_phase == CranePhase.LiftingToBunk && _targetLog != null && !_targetLog.IsSold)
            {
                _targetLog.OnDropped(Vector3.zero);
            }

            _targetLog = null;
            _phase = CranePhase.Idle;
            _phaseTimer = 0f;

            if (Animator != null)
            {
                Animator.ClearCraneTarget();
                Animator.SetGrappleClosed(0f);
            }
        }

        private void CommitLogToBunk(LogPiece log)
        {
            ResolveCargoAnchor();
            _bunkLogs.Add(log);
            RefreshBunkLayout();
        }

        private Vector3 GetNextBunkWorldPosition()
        {
            ResolveCargoAnchor();
            return cargoAnchor.TransformPoint(GetBunkSlotLocalPosition(_bunkLogs.Count));
        }

        private Vector3 GetBunkSlotLocalPosition(int index)
        {
            int cols = Mathf.Max(1, bunkColumns);
            int col = index % cols;
            int layer = index / cols;
            float x = (col - (cols - 1) * 0.5f) * bunkSlotSpacing.x;
            float y = layer * bunkSlotSpacing.y;
            float z = (layer % 2 == 0) ? 0f : bunkSlotSpacing.z;
            return new Vector3(x, y, z);
        }

        private void RefreshBunkLayout()
        {
            ResolveCargoAnchor();
            for (int i = 0; i < _bunkLogs.Count; i++)
            {
                LogPiece log = _bunkLogs[i];
                if (log == null) continue;
                log.transform.SetParent(cargoAnchor, false);
                log.transform.localPosition = GetBunkSlotLocalPosition(i);
                log.transform.localRotation = Quaternion.identity;
            }
        }

        private LogPiece FindNearestLooseLog()
        {
            float range = CraneRangeMeters;
            int count = Physics.OverlapSphereNonAlloc(transform.position, range, _hits);
            LogPiece best = null;
            float bestSqr = range * range;

            for (int i = 0; i < count; i++)
            {
                Collider col = _hits[i];
                if (col == null) continue;
                LogPiece log = col.GetComponentInParent<LogPiece>();
                if (!IsTargetValid(log) || _bunkLogs.Contains(log))
                {
                    continue;
                }

                float sqr = (log.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = log;
                }
            }

            return best;
        }

        private static bool IsTargetValid(LogPiece log)
        {
            return log != null && !log.IsHeld && !log.IsSold;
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
            float mult = _playerUpgrades != null ? _playerUpgrades.CurrentStats.LogValueMultiplier : 1f;
            int sold = 0;
            double total = 0d;

            for (int i = _bunkLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _bunkLogs[i];
                _bunkLogs.RemoveAt(i);
                if (log == null || log.IsSold) continue;
                total += log.GetSaleValue(mult);
                log.OnSold();
                sold++;
            }

            if (_virtualLogs > 0)
            {
                total += Math.Ceiling(12d * Math.Max(0.01f, mult)) * _virtualLogs;
                sold += _virtualLogs;
                _virtualLogs = 0;
            }

            if (sold <= 0) return false;

            if (_economy != null && total > 0d)
            {
                _economy.AddMoney(total, $"{sold}x Forwarder-Stämme", zone.transform.position + Vector3.up);
            }

            zone.RegisterLogStemDeposits(sold);
            return true;
        }

        private bool TryFeedNearbyFactory()
        {
            ResolveWorldManagers();
            if (_factory == null) return false;

            int moved = 0;
            float maxSqr = FactoryRadius * FactoryRadius;
            Vector3 origin = transform.position;
            IReadOnlyList<ProcessingMachine> machines = _factory.Machines;

            for (int m = 0; m < machines.Count && LoadedCount > 0; m++)
            {
                ProcessingMachine machine = machines[m];
                if (machine == null || (machine.transform.position - origin).sqrMagnitude > maxSqr) continue;

                for (int i = _bunkLogs.Count - 1; i >= 0; i--)
                {
                    LogPiece log = _bunkLogs[i];
                    if (log == null)
                    {
                        _bunkLogs.RemoveAt(i);
                        continue;
                    }

                    FactoryItemType type = log.IsDebarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
                    if (machine.TryAcceptInput(type, 1))
                    {
                        _bunkLogs.RemoveAt(i);
                        log.OnSold();
                        moved++;
                    }
                }

                while (_virtualLogs > 0 && machine.TryAcceptInput(FactoryItemType.RawLog, 1))
                {
                    _virtualLogs--;
                    moved++;
                }
            }

            if (moved > 0)
            {
                RefreshBunkLayout();
                return true;
            }

            return false;
        }

        private void UnloadRoadsideStack()
        {
            Vector3 side = transform.right;
            side.y = 0f;
            if (side.sqrMagnitude < 0.001f) side = Vector3.right;
            side.Normalize();

            int idx = 0;
            int cols = Mathf.Max(1, bunkColumns);
            for (int i = _bunkLogs.Count - 1; i >= 0; i--)
            {
                LogPiece log = _bunkLogs[i];
                _bunkLogs.RemoveAt(i);
                if (log == null) continue;

                int col = idx % cols;
                int layer = idx / cols;
                Vector3 pos = transform.position + side * (sideUnloadOffset + col * 0.45f);
                float groundY = WorldTerrainQuery.GetGroundHeight(pos.x, pos.z);
                pos.y = (float.IsNaN(groundY) ? transform.position.y : groundY) + 0.3f + layer * 0.34f;

                log.transform.SetParent(null, true);
                log.transform.SetPositionAndRotation(pos, transform.rotation);
                log.OnDropped(Vector3.zero);
                idx++;
            }

            if (_virtualLogs > 0)
            {
                ResolveWorldManagers();
                if (_gameManager != null)
                {
                    _gameManager.AddResource(FactoryItemIds.RawLog, _virtualLogs);
                }

                _virtualLogs = 0;
            }
        }

        private void ResolveCargoAnchor()
        {
            if (cargoAnchor != null) return;
            Transform found = transform.Find("CargoAnchor") ?? transform.Find("VisualRoot/CargoAnchor");
            if (found == null)
            {
                GameObject go = new GameObject("CargoAnchor");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.45f, -1.6f);
                found = go.transform;
            }

            cargoAnchor = found;
        }

        private void ResolveWorldManagers()
        {
            if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
            if (_playerUpgrades == null) _playerUpgrades = FindFirstObjectByType<UpgradeManager>();
            if (_factory == null) _factory = FindFirstObjectByType<FactoryManager>();
            if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
        }

        private void PruneDestroyed()
        {
            for (int i = _bunkLogs.Count - 1; i >= 0; i--)
            {
                if (_bunkLogs[i] == null || _bunkLogs[i].IsSold)
                {
                    _bunkLogs.RemoveAt(i);
                }
            }
        }

        public override void CaptureCargo(List<SavedCargoEntry> into)
        {
            if (into == null) return;
            PruneDestroyed();
            int total = LoadedCount;
            if (total > 0)
            {
                into.Add(new SavedCargoEntry
                {
                    kind = "log",
                    resourceId = FactoryItemIds.RawLog,
                    count = total
                });
            }
        }

        public override void RestoreCargo(IReadOnlyList<SavedCargoEntry> saved)
        {
            _virtualLogs = 0;
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++)
            {
                if (saved[i].kind == "log" && saved[i].count > 0)
                {
                    _virtualLogs = Mathf.Min(Capacity, _virtualLogs + saved[i].count);
                }
            }
        }
    }
}
