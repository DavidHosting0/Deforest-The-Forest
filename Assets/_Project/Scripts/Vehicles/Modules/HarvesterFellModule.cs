using System.Collections.Generic;
using UnityEngine;
using DeForest.Factory;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 3 Harvester felling & delimbing module: [G] toggles automatic acquisition of standing
    /// <see cref="ChopableTree"/>s within a 150-degree front cone (7.5-13.1 m). Promotes nearby GPU-instanced
    /// terrain trees via <see cref="ForestZoneStreamer.TryPromoteNearRay"/>, locks the crane onto the trunk,
    /// counts down the 12 s base felling/delimbing cycle (5.4 s upgraded, scaled by tree size), exposes
    /// <see cref="WorkProgress01"/>, respects <see cref="VehicleUpgradeComponent.ToolTier"/> (Tier 4 unlocks
    /// Ancient Sequoia), and performs Auto-Delimb levels (Lv1 instant bucking, Lv2 +25% branches/bark,
    /// Lv3 auto-debark spawned logs, Lv4-5 bonus log yield on large trees).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HarvesterFellModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const float ScanInterval = 0.30f;
        private const float FrontConeHalfAngleDeg = 75f; // 150 deg front cone
        private const float MinSizeScale = 0.7f;
        private const float MaxSizeScale = 1.8f;

        private struct PendingDelimbJob
        {
            public ChopableTree tree;
            public Vector3 origin;
            public int autoDelimbLevel;
            public int scaledLogs;
            public float remainingWindow;
            public bool bucked;
        }

        [Header("Felling Tuning")]
        [SerializeField] private float defaultReachMeters = 7.5f;
        [SerializeField] private float defaultCycleSeconds = 12.0f;

        private readonly Collider[] _hits = new Collider[OverlapBufferSize];
        private readonly List<PendingDelimbJob> _pendingDelimbs = new List<PendingDelimbJob>(6);

        private bool _autoFellEnabled;
        private ChopableTree _activeTree;
        private float _workTimer;
        private float _activeDuration = 12f;
        private float _scanTimer;
        private string _tierBlockedHint = string.Empty;
        private GameManager _gameManager;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.HarvesterFell;
        public override bool IsWorking => _autoFellEnabled && (_activeTree != null || _pendingDelimbs.Count > 0);
        public bool IsAutoFellEnabled => _autoFellEnabled;
        public ChopableTree ActiveTree => _activeTree;

        public float ReachMeters => Upgrades != null
            ? Mathf.Max(5f, Upgrades.CraneRangeMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : defaultReachMeters);

        public float BaseCycleSeconds => Upgrades != null
            ? Mathf.Max(2.5f, Upgrades.WorkCycleSeconds)
            : (Definition != null && Definition.workCycleSeconds > 0f ? Definition.workCycleSeconds : defaultCycleSeconds);

        public int SawHeadTier => Upgrades != null
            ? Mathf.Max(1, Upgrades.ToolTier)
            : (Definition != null ? Mathf.Max(1, Definition.toolTier) : 3);

        public int AutoDelimbLevel => Upgrades != null ? Upgrades.AutoDelimbLevel : 0;

        public override float WorkProgress01 => _activeTree != null && _activeDuration > 0.01f
            ? Mathf.Clamp01(_workTimer / _activeDuration)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                if (_activeTree != null)
                {
                    int pct = Mathf.RoundToInt(WorkProgress01 * 100f);
                    string treeName = _activeTree.Definition != null ? _activeTree.Definition.DisplayName : "Baum";
                    return $"Fällt {treeName} ({pct}%)";
                }

                if (!string.IsNullOrEmpty(_tierBlockedHint))
                {
                    return _tierBlockedHint;
                }

                return _autoFellEnabled
                    ? $"Harvester aktiv (Tier {SawHeadTier}  ·  {ReachMeters:0.0} m)"
                    : $"Harvester bereit (Tier {SawHeadTier})";
            }
        }

        public override void OnExited()
        {
            base.OnExited();
            _autoFellEnabled = false;
            ClearActiveTarget();
        }

        public override bool TryPrimaryAction()
        {
            if (!_autoFellEnabled && !CanWork)
            {
                return false;
            }

            _autoFellEnabled = !_autoFellEnabled;
            if (!_autoFellEnabled)
            {
                ClearActiveTarget();
            }
            else
            {
                _scanTimer = 0f;
                PromoteTreesInFrontCone();
                ForestZoneStreamer.Instance?.EnsurePhysicsNear(transform.position, ReachMeters + 2.5f);
                AcquireNearestTree();
            }

            return true;
        }

        public override bool TryUnloadAction()
        {
            if (_activeTree != null)
            {
                ClearActiveTarget();
                return true;
            }

            return false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            TickPendingDelimbs(dt);

            if (!_autoFellEnabled)
            {
                return;
            }

            if (!CanWork || !IsBoarded)
            {
                _autoFellEnabled = false;
                ClearActiveTarget();
                return;
            }

            if (_activeTree != null)
            {
                TickActiveFelling(dt);
                return;
            }

            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = ScanInterval;
                PromoteTreesInFrontCone();
                AcquireNearestTree();
            }
        }

        private void PromoteTreesInFrontCone()
        {
            ForestZoneStreamer streamer = ForestZoneStreamer.Instance;
            if (streamer == null)
            {
                return;
            }

            Vector3 origin = transform.position + Vector3.up * 1.6f;
            float reach = ReachMeters;
            Vector3 flatForward = ResolveFlatForward();
            float[] yawAngles = { 0f, -25f, 25f, -55f, 55f };
            for (int i = 0; i < yawAngles.Length; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(yawAngles[i], Vector3.up) * flatForward;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.001f) continue;
                streamer.TryPromoteNearRay(new Ray(origin, dir.normalized), reach + 1.5f);
            }

            streamer.EnsurePhysicsNear(transform.position, reach + 2.5f);
        }

        private void AcquireNearestTree()
        {
            _tierBlockedHint = string.Empty;
            float reach = ReachMeters;
            ForestZoneStreamer.Instance?.EnsurePhysicsNear(transform.position, reach + 2.5f);

            ChopableTree best = null;
            float bestSqr = reach * reach;
            int blockedTier = 0;

            Vector3 flatForward = ResolveFlatForward();
            float minCos = Mathf.Cos(FrontConeHalfAngleDeg * Mathf.Deg2Rad);

            int treeLayer = LayerMask.NameToLayer("Tree");
            int mask = treeLayer >= 0 ? (1 << treeLayer) : ~0;
            int count = Physics.OverlapSphereNonAlloc(
                transform.position,
                reach,
                _hits,
                mask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                ConsiderHarvesterTarget(_hits[i]?.GetComponentInParent<ChopableTree>(), flatForward, minCos, ref best, ref bestSqr, ref blockedTier);
            }

            // Fallback: streamed trees may still have disabled colliders the same frame they promote.
            if (best == null)
            {
                ChopableTree[] trees = FindObjectsByType<ChopableTree>(FindObjectsInactive.Exclude);
                for (int i = 0; i < trees.Length; i++)
                {
                    ConsiderHarvesterTarget(trees[i], flatForward, minCos, ref best, ref bestSqr, ref blockedTier);
                }
            }

            if (best != null)
            {
                BeginFelling(best);
            }
            else if (blockedTier > 0)
            {
                _tierBlockedHint = $"Benötigt Sägekopf Tier {blockedTier}";
            }
        }

        private void ConsiderHarvesterTarget(
            ChopableTree tree,
            Vector3 flatForward,
            float minCos,
            ref ChopableTree best,
            ref float bestSqr,
            ref int blockedTier)
        {
            if (tree == null || !tree.CanBeChopped || tree.CurrentState != ChopableTree.TreeState.Standing)
            {
                return;
            }

            Vector3 delta = tree.transform.position - transform.position;
            delta.y = 0f;
            float sqr = delta.sqrMagnitude;
            if (sqr > bestSqr || sqr < 0.01f)
            {
                return;
            }

            Vector3 dir = delta / Mathf.Sqrt(sqr);
            if (Vector3.Dot(flatForward, dir) < minCos)
            {
                return;
            }

            int requiredTier = tree.Definition != null ? tree.Definition.RequiredToolTier : 1;
            if (SawHeadTier < requiredTier)
            {
                if (blockedTier == 0 || requiredTier < blockedTier)
                {
                    blockedTier = requiredTier;
                }

                return;
            }

            bestSqr = sqr;
            best = tree;
        }

        private Vector3 ResolveFlatForward()
        {
            if (Context.Agent != null)
            {
                Vector3 nose = Context.Agent.DriveForwardFlat();
                if (nose.sqrMagnitude > 0.001f)
                {
                    return nose.normalized;
                }
            }

            Vector3 flatForward = transform.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.001f)
            {
                flatForward = Vector3.forward;
            }

            return flatForward.normalized;
        }

        private void BeginFelling(ChopableTree tree)
        {
            _activeTree = tree;
            _workTimer = 0f;
            float sizeScale = Mathf.Clamp(tree.ScaledMaxHealth / 60f, MinSizeScale, MaxSizeScale);
            _activeDuration = Mathf.Max(2.0f, BaseCycleSeconds * sizeScale);

            if (Animator != null)
            {
                Animator.SetCraneTarget(GetTrunkGripPoint(tree));
                Animator.SetGrappleClosed(1f);
            }
        }

        private void TickActiveFelling(float dt)
        {
            if (_activeTree == null || _activeTree.CurrentState != ChopableTree.TreeState.Standing)
            {
                ClearActiveTarget();
                return;
            }

            float maxAllowedRange = ReachMeters + 2.2f;
            Vector3 flatDelta = _activeTree.transform.position - transform.position;
            flatDelta.y = 0f;
            if (flatDelta.sqrMagnitude > maxAllowedRange * maxAllowedRange)
            {
                ClearActiveTarget();
                return;
            }

            if (Animator != null)
            {
                Animator.SetCraneTarget(GetTrunkGripPoint(_activeTree));
                Animator.SetGrappleClosed(1f);
            }

            _workTimer += dt;
            if (_workTimer < _activeDuration)
            {
                return;
            }

            CompleteFelling(_activeTree);
            ClearActiveTarget();
        }

        private void CompleteFelling(ChopableTree tree)
        {
            Vector3 treePos = tree.transform.position;
            int scaledLogs = tree.ScaledLogCount;
            int delimbLv = AutoDelimbLevel;

            ToolHitInfo hit = new ToolHitInfo
            {
                Instigator = gameObject,
                Category = ToolCategory.Saw,
                Power = Mathf.Max(120f, tree.ScaledMaxHealth * 4f),
                IsCritical = true,
                HitPoint = GetTrunkGripPoint(tree),
                HitNormal = -transform.forward,
                HitDirection = transform.forward,
                ToolTier = SawHeadTier
            };

            for (int attempt = 0; attempt < 4 && tree.CurrentState == ChopableTree.TreeState.Standing; attempt++)
            {
                tree.ApplyChopHit(hit);
            }

            TerrainWearSystem.NotifyTreeCleared(treePos);

            if (delimbLv >= 2)
            {
                if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
                if (_gameManager != null)
                {
                    int bonusBark = Mathf.Max(1, Mathf.RoundToInt(scaledLogs * 0.25f));
                    _gameManager.AddResource(FactoryItemIds.BranchesBark, bonusBark);
                }
            }

            if (delimbLv >= 4 && scaledLogs >= 4)
            {
                if (_gameManager == null) _gameManager = FindFirstObjectByType<GameManager>();
                if (_gameManager != null)
                {
                    string bonusId = delimbLv >= 5 ? FactoryItemIds.DebarkedLog : FactoryItemIds.RawLog;
                    _gameManager.AddResource(bonusId, 1d);
                }
            }

            if (delimbLv >= 1)
            {
                _pendingDelimbs.Add(new PendingDelimbJob
                {
                    tree = tree,
                    origin = treePos,
                    autoDelimbLevel = delimbLv,
                    scaledLogs = scaledLogs,
                    remainingWindow = 4.2f,
                    bucked = false
                });
            }
        }

        private void TickPendingDelimbs(float dt)
        {
            for (int i = _pendingDelimbs.Count - 1; i >= 0; i--)
            {
                PendingDelimbJob job = _pendingDelimbs[i];
                job.remainingWindow -= dt;

                if (!job.bucked && job.tree != null && job.tree.CurrentState == ChopableTree.TreeState.FallenForBucking)
                {
                    ToolHitInfo buckHit = new ToolHitInfo
                    {
                        Instigator = gameObject,
                        Category = ToolCategory.Saw,
                        Power = 400f,
                        IsCritical = true,
                        HitPoint = job.tree.TrunkPivot.position,
                        HitNormal = Vector3.up,
                        HitDirection = transform.forward,
                        ToolTier = SawHeadTier
                    };

                    for (int k = 0; k < 12 && job.tree.CurrentState == ChopableTree.TreeState.FallenForBucking; k++)
                    {
                        job.tree.ApplyChopHit(buckHit);
                    }

                    job.bucked = true;
                    job.remainingWindow = Mathf.Min(job.remainingWindow, 0.9f);
                }

                if (job.bucked && job.autoDelimbLevel >= 3)
                {
                    DebarkLogsNear(job.origin, 9.0f);
                }

                if (job.remainingWindow <= 0f || (job.bucked && job.autoDelimbLevel < 3))
                {
                    _pendingDelimbs.RemoveAt(i);
                }
                else
                {
                    _pendingDelimbs[i] = job;
                }
            }
        }

        private void DebarkLogsNear(Vector3 center, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(center, radius, _hits);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                LogPiece log = _hits[i].GetComponentInParent<LogPiece>();
                if (log != null && !log.IsDebarked && !log.IsSold)
                {
                    log.CompleteDebarkInstant();
                }
            }
        }

        private void ClearActiveTarget()
        {
            _activeTree = null;
            _workTimer = 0f;
            if (Animator != null)
            {
                Animator.ClearCraneTarget();
                Animator.SetGrappleClosed(0f);
            }
        }

        private static Vector3 GetTrunkGripPoint(ChopableTree tree)
        {
            return tree.TrunkPivot.position + Vector3.up * 1.4f;
        }
    }
}
