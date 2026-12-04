using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.TreesAndLogs;

namespace DeForest.Factory
{
    /// <summary>Where a bucked <see cref="LogPiece"/> ended up.</summary>
    public enum TrunkCutterOutputRoute
    {
        /// <summary>Left on the ground at the output anchor (or where the trunk lay).</summary>
        Dropped = 0,
        /// <summary>Consumed by the target <see cref="ProcessingMachine"/> (its <see cref="WoodValueLedger"/> got the species value).</summary>
        Machine = 1,
        /// <summary>Consumed by a ledger-only collector (no machine bound).</summary>
        Ledger = 2,
        /// <summary>Handed to <see cref="TrunkCutterStation.ExternalPieceSink"/> (e.g. a conveyor / vehicle loader).</summary>
        ExternalSink = 3
    }

    /// <summary>
    /// Stationary whole-trunk feed ramp (design doc section 4.4 / plan Stream D). Trunks delivered by Skidder, Long-Log Truck,
    /// Heavy Log Truck or Skycrane that come to rest inside the 4.5 m zone (or are handed over with <see cref="TryFeedTrunk"/>) are
    /// queued and bucked automatically, one <see cref="SecondsPerCut"/> per cut (1.5 s) or all at once with <see cref="buckAllInstant"/>.
    /// Pieces keep their species, weight and debarked state; they are dropped at the output anchor, deposited into a
    /// <see cref="WoodValueLedger"/> / <see cref="ProcessingMachine"/>, or handed to <see cref="ExternalPieceSink"/>.
    /// <para>Attach at the Sawmill Yard / <c>kreissaege_station</c>. The zone is polled (sleeping rigidbodies do not raise trigger-stay).</para>
    /// <para>The station is an industrial saw: it ignores the player's chainsaw tier and bucks with <see cref="stationSawTier"/> (default 4).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class TrunkCutterStation : MonoBehaviour
    {
        public const float DefaultZoneRadius = 4.5f;
        public const float DefaultSecondsPerCut = 1.5f;
        private const int MaxHitsPerCut = 32;
        private const float SyntheticPowerRatio = 8f;

        public enum JobState
        {
            Idle = 0,
            Cutting = 1
        }

        public readonly struct JobSummary
        {
            public readonly string SpeciesId;
            public readonly int PiecesProduced;
            public readonly float TrunkWeightKg;
            public readonly bool Completed;

            public JobSummary(string speciesId, int piecesProduced, float trunkWeightKg, bool completed)
            {
                SpeciesId = speciesId;
                PiecesProduced = piecesProduced;
                TrunkWeightKg = trunkWeightKg;
                Completed = completed;
            }
        }

        [Header("Identity")]
        [SerializeField] private string stationId = "trunk_cutter";

        [Header("Feed zone")]
        [Tooltip("Radius (m) around the zone center in which loose trunks are picked up automatically.")]
        [Min(0.5f)]
        [SerializeField] private float zoneRadius = DefaultZoneRadius;
        [Tooltip("Optional zone center / ramp alignment target. Defaults to this transform.")]
        [SerializeField] private Transform feedAnchor;
        [SerializeField] private bool autoAcceptFromZone = true;
        [Min(0.05f)]
        [SerializeField] private float pollInterval = 0.25f;
        [Min(1)]
        [SerializeField] private int queueCapacity = 3;
        [Tooltip("Snaps the trunk onto the ramp (position + axis along the anchor's forward) when its job starts.")]
        [SerializeField] private bool alignTrunkToRamp = true;

        [Header("Bucking")]
        [Min(0.1f)]
        [SerializeField] private float secondsPerCut = DefaultSecondsPerCut;
        [Tooltip("Spawn every piece in the first frame instead of one per cut (arcade / mobile sawmill option).")]
        [SerializeField] private bool buckAllInstant;
        [SerializeField] private bool autoDebark;
        [Range(1, 4)]
        [SerializeField] private int stationSawTier = 4;

        [Header("Output")]
        [Tooltip("Pieces are placed here and pushed along its forward axis. Empty = they stay where the trunk lay.")]
        [SerializeField] private Transform outputAnchor;
        [Min(0f)]
        [SerializeField] private float outputPushSpeed = 0.8f;
        [Min(0f)]
        [SerializeField] private float outputSpreadMeters = 0.6f;
        [Tooltip("Optional machine fed with the pieces (e.g. the sawmill). Ledger and machine are fed together.")]
        [SerializeField] private ProcessingMachine targetMachine;
        [Tooltip("Optional species-value ledger. Resolved from the target machine when empty.")]
        [SerializeField] private WoodValueLedger ledger;

        [Header("Feedback")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition sawCutCue;
        [SerializeField] private AudioCueDefinition trunkAcceptedCue;
        [SerializeField] private AudioCueDefinition jobFinishedCue;
        [SerializeField] private AudioSource sawLoopSource;
        [SerializeField] private ParticleSystem[] sawParticles;

        [Header("Events")]
        [SerializeField] private UnityEvent onSawStarted;
        [SerializeField] private UnityEvent onSawStopped;
        [SerializeField] private UnityEvent<Vector3> onCutCompleted;
        [SerializeField] private UnityEvent onJobFinished;

        private static readonly List<TrunkCutterStation> Registry = new List<TrunkCutterStation>(4);
        private static readonly List<LogTrunk> ScanBuffer = new List<LogTrunk>(32);

        private readonly List<LogTrunk> _queue = new List<LogTrunk>(4);
        private LogTrunk _job;
        private JobState _state;
        private float _timer;
        private int _cutsDone;
        private int _piecesThisJob;
        private float _jobWeightKg;
        private string _jobSpecies;
        private float _nextPoll;
        private float _speedMultiplier = 1f;
        private bool _sawing;
        private SaveData _pendingRestore;
        private float _pendingRestoreUntil;
        private int _piecesProducedTotal;
        private int _trunksProcessedTotal;

        /// <summary>Hand-over hook for conveyors / vehicle loaders. Return true when the piece was taken (the station then does nothing more with it).</summary>
        public Func<LogPiece, bool> ExternalPieceSink { get; set; }

        public event Action<TrunkCutterStation, LogTrunk> JobStarted;
        public event Action<TrunkCutterStation, int, int> CutStarted;
        public event Action<TrunkCutterStation, LogPiece> PieceCut;
        public event Action<TrunkCutterStation, LogPiece, TrunkCutterOutputRoute> PieceOutput;
        public event Action<TrunkCutterStation, JobSummary> JobFinished;
        public event Action<TrunkCutterStation, string> TrunkRejected;
        public event Action<TrunkCutterStation> StateChanged;

        public static IReadOnlyList<TrunkCutterStation> Stations => Registry;

        public string StationId => !string.IsNullOrEmpty(stationId)
            ? stationId
            : (targetMachine != null && !string.IsNullOrEmpty(targetMachine.InstanceId) ? targetMachine.InstanceId : name);

        public void SetStationId(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                stationId = id;
            }
        }
        public float ZoneRadius => zoneRadius;
        public Vector3 ZoneCenter => (feedAnchor != null ? feedAnchor : transform).position;
        public float SecondsPerCut => secondsPerCut / Mathf.Max(0.05f, _speedMultiplier);
        public bool BuckAllInstantEnabled { get => buckAllInstant; set => buckAllInstant = value; }
        public bool AutoDebark { get => autoDebark; set => autoDebark = value; }
        public bool AutoAcceptFromZone { get => autoAcceptFromZone; set => autoAcceptFromZone = value; }
        public ProcessingMachine TargetMachine { get => targetMachine; set => targetMachine = value; }
        public WoodValueLedger Ledger { get => ledger != null ? ledger : (targetMachine != null ? targetMachine.GetComponent<WoodValueLedger>() : null); set => ledger = value; }
        public JobState State => _state;
        public bool IsBusy => _state == JobState.Cutting;
        public bool IsSawing => _sawing;
        public LogTrunk CurrentTrunk => _job;
        public int QueueCount => _queue.Count;
        public int QueueCapacity => Mathf.Max(1, queueCapacity);
        public int PiecesProducedTotal => _piecesProducedTotal;
        public int TrunksProcessedTotal => _trunksProcessedTotal;

        /// <summary>0..1 progress of the cut in flight (0 when idle or in instant mode).</summary>
        public float CutProgress01 => _state == JobState.Cutting && !buckAllInstant ? Mathf.Clamp01(_timer / SecondsPerCut) : 0f;

        /// <summary>Cuts still needed for the current trunk (pieces - 1).</summary>
        public int CutsRemaining => _job != null ? _job.CutsRemaining : 0;

        /// <summary>Upgrade hook: 1 = base speed (1.5 s per cut), 2 = twice as fast.</summary>
        public void SetSpeedMultiplier(float multiplier)
        {
            _speedMultiplier = Mathf.Max(0.1f, multiplier);
        }

        #region Unity

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Registry.Clear();
            ScanBuffer.Clear();
        }

        private void OnEnable()
        {
            if (!Registry.Contains(this))
            {
                Registry.Add(this);
            }
        }

        private void OnDisable()
        {
            Registry.Remove(this);
            SetSawing(false);
        }

        private void OnDestroy()
        {
            ReleaseJob(false);
        }

        private void Update()
        {
            float now = Time.time;
            if (autoAcceptFromZone && now >= _nextPoll)
            {
                _nextPoll = now + pollInterval;
                PollZone();
            }

            if (_pendingRestore != null && now > _pendingRestoreUntil)
            {
                _pendingRestore = null;
            }

            Tick(Time.deltaTime);
        }

        #endregion

        #region Public API

        /// <summary>Nearest enabled station whose zone contains <paramref name="position"/> (plus <paramref name="margin"/> metres).</summary>
        public static TrunkCutterStation FindStationFor(Vector3 position, float margin = 0f)
        {
            TrunkCutterStation best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < Registry.Count; i++)
            {
                TrunkCutterStation s = Registry[i];
                float limit = s.zoneRadius + margin;
                float sqr = (s.ZoneCenter - position).sqrMagnitude;
                if (sqr <= limit * limit && sqr < bestSqr)
                {
                    best = s;
                    bestSqr = sqr;
                }
            }

            return best;
        }

        public bool IsInZone(Vector3 worldPosition)
        {
            return (ZoneCenter - worldPosition).sqrMagnitude <= zoneRadius * zoneRadius;
        }

        public bool CanAcceptTrunk(ITrunkHaulable trunk, out string hintDe)
        {
            hintDe = string.Empty;
            LogTrunk log = ResolveLogTrunk(trunk);
            if (log == null)
            {
                hintDe = "Kein Stamm — Trunk Cutter braucht einen ganzen Stamm";
                return false;
            }

            if (!log.CanBeHauled)
            {
                hintDe = "Stamm nicht verfügbar";
                return false;
            }

            if (log == _job || _queue.Contains(log))
            {
                hintDe = "Stamm wird bereits verarbeitet";
                return false;
            }

            if (_queue.Count >= QueueCapacity)
            {
                hintDe = "Zufuhr voll (" + _queue.Count + "/" + QueueCapacity + ") — Säge abwarten";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Called by vehicle modules when they unload a whole trunk at the ramp. Detaches the trunk from the vehicle anchor if needed
        /// and queues it. Returns false (with a German hint) when it cannot be accepted.
        /// </summary>
        public bool TryFeedTrunk(ITrunkHaulable trunk, out string hintDe)
        {
            if (!CanAcceptTrunk(trunk, out hintDe))
            {
                TrunkRejected?.Invoke(this, hintDe);
                return false;
            }

            LogTrunk log = ResolveLogTrunk(trunk);
            if (log.IsAttachedToVehicle)
            {
                log.DetachFromVehicle(Vector3.zero);
            }

            Enqueue(log);
            return true;
        }

        public bool TryFeedTrunk(ITrunkHaulable trunk)
        {
            return TryFeedTrunk(trunk, out _);
        }

        /// <summary>Stops the current job (trunk keeps its remaining pieces) and clears the queue.</summary>
        public void CancelAll()
        {
            _queue.Clear();
            if (_job != null)
            {
                FinishJob(false);
            }
        }

        #endregion

        #region Zone / queue

        private void PollZone()
        {
            if (_queue.Count >= QueueCapacity && _pendingRestore == null)
            {
                return;
            }

            ScanBuffer.Clear();
            foreach (LogTrunk trunk in LogTrunk.ActiveTrunks)
            {
                if (trunk != null)
                {
                    ScanBuffer.Add(trunk);
                }
            }

            Vector3 center = ZoneCenter;
            float sqrRadius = zoneRadius * zoneRadius;
            for (int i = 0; i < ScanBuffer.Count; i++)
            {
                LogTrunk trunk = ScanBuffer[i];
                if (!trunk.CanBeHauled || trunk.IsAttachedToVehicle || trunk == _job || _queue.Contains(trunk))
                {
                    continue;
                }

                if ((trunk.transform.position - center).sqrMagnitude > sqrRadius || ClaimedByOtherStation(trunk))
                {
                    continue;
                }

                if (_pendingRestore != null && TryAdoptRestored(trunk))
                {
                    continue;
                }

                if (_queue.Count >= QueueCapacity)
                {
                    break;
                }

                Enqueue(trunk);
            }

            ScanBuffer.Clear();
        }

        private bool ClaimedByOtherStation(LogTrunk trunk)
        {
            for (int i = 0; i < Registry.Count; i++)
            {
                TrunkCutterStation other = Registry[i];
                if (other != this && (other._job == trunk || other._queue.Contains(trunk)))
                {
                    return true;
                }
            }

            return false;
        }

        private void Enqueue(LogTrunk trunk)
        {
            _queue.Add(trunk);
            PlayCue(trunkAcceptedCue, trunk.transform.position);
            RaiseStateChanged();
        }

        private static LogTrunk ResolveLogTrunk(ITrunkHaulable trunk)
        {
            if (trunk == null)
            {
                return null;
            }

            if (trunk is LogTrunk direct)
            {
                return direct;
            }

            Transform t = trunk.HaulTransform;
            return t != null ? t.GetComponentInParent<LogTrunk>() : null;
        }

        #endregion

        #region Job loop

        private void Tick(float deltaTime)
        {
            if (_state == JobState.Idle)
            {
                StartNextJob();
                if (_state == JobState.Idle)
                {
                    return;
                }
            }

            if (_job == null)
            {
                FinishJob(false);
                return;
            }

            if (_job.IsAttachedToVehicle)
            {
                FinishJob(false);
                return;
            }

            if (buckAllInstant)
            {
                BuckRemaining();
                return;
            }

            _timer += deltaTime;
            float duration = SecondsPerCut;
            if (_timer < duration)
            {
                return;
            }

            _timer -= duration;
            CompleteOneCut();
        }

        private void StartNextJob()
        {
            while (_queue.Count > 0)
            {
                LogTrunk next = _queue[0];
                _queue.RemoveAt(0);
                if (next == null || !next.CanBeHauled || next.IsAttachedToVehicle)
                {
                    continue;
                }

                BeginJob(next);
                return;
            }
        }

        private void BeginJob(LogTrunk trunk)
        {
            _job = trunk;
            _state = JobState.Cutting;
            _timer = 0f;
            _cutsDone = 0;
            _piecesThisJob = 0;
            _jobWeightKg = trunk.CurrentWeightKg;
            _jobSpecies = trunk.SpeciesId;
            trunk.OnPieceCut += HandleTrunkPieceCut;

            if (alignTrunkToRamp)
            {
                AlignToRamp(trunk);
            }

            SetSawing(true);
            JobStarted?.Invoke(this, trunk);
            RaiseStateChanged();
            if (CutsRemaining > 0 && !buckAllInstant)
            {
                CutStarted?.Invoke(this, 1, trunk.TotalPieces - 1);
            }
        }

        private void AlignToRamp(LogTrunk trunk)
        {
            Transform anchor = feedAnchor != null ? feedAnchor : transform;
            Vector3 forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f)
            {
                forward = Vector3.forward;
            }

            Quaternion rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            Vector3 position = anchor.position;
            Rigidbody body = trunk.Body;
            if (body != null)
            {
                SetLinearVelocity(body, Vector3.zero);
                body.angularVelocity = Vector3.zero;
                body.position = position;
                body.rotation = rotation;
            }

            trunk.transform.SetPositionAndRotation(position, rotation);
        }

        private static void SetLinearVelocity(Rigidbody body, Vector3 velocity)
        {
#if UNITY_6000_0_OR_NEWER
            body.linearVelocity = velocity;
#else
            body.velocity = velocity;
#endif
        }

        private void CompleteOneCut()
        {
            LogTrunk trunk = _job;
            if (trunk == null)
            {
                FinishJob(false);
                return;
            }

            int before = trunk.RemainingPieces;
            if (before <= 2)
            {
                BuckRemaining();
                return;
            }

            ToolHitInfo hit = new ToolHitInfo
            {
                Instigator = gameObject,
                Category = ToolCategory.Saw,
                ToolTier = stationSawTier,
                Power = WoodEconomyConstants.GetReferenceToolPower(ToolCategory.Saw, stationSawTier) * SyntheticPowerRatio,
                IsCritical = false,
                HitPoint = trunk.transform.TransformPoint(Vector3.forward * (trunk.CurrentLengthMeters * 0.5f)),
                HitNormal = Vector3.up,
                HitDirection = -trunk.transform.forward
            };

            for (int i = 0; i < MaxHitsPerCut && trunk != null && trunk.RemainingPieces == before; i++)
            {
                trunk.ApplyChopHit(hit);
            }

            if (trunk == null)
            {
                FinishJob(true);
                return;
            }

            if (trunk.RemainingPieces == before)
            {
                BuckRemaining();
                return;
            }

            _cutsDone++;
            onCutCompleted?.Invoke(trunk.transform.position);
            PlayCue(sawCutCue, trunk.transform.position);
            if (trunk.RemainingPieces <= 1)
            {
                FinishJob(true);
                return;
            }

            CutStarted?.Invoke(this, _cutsDone + 1, trunk.TotalPieces - 1);
            RaiseStateChanged();
        }

        private void BuckRemaining()
        {
            LogTrunk trunk = _job;
            if (trunk == null)
            {
                FinishJob(false);
                return;
            }

            Vector3 at = trunk.transform.position;
            trunk.BuckAllInstant(autoDebark);
            onCutCompleted?.Invoke(at);
            PlayCue(sawCutCue, at);
            FinishJob(true);
        }

        private void HandleTrunkPieceCut(LogTrunk trunk, LogPiece piece)
        {
            if (piece == null)
            {
                return;
            }

            _piecesThisJob++;
            _piecesProducedTotal++;
            if (autoDebark && !piece.IsDebarked)
            {
                piece.CompleteDebarkInstant();
            }

            PieceCut?.Invoke(this, piece);
            RouteOutput(piece);
        }

        private void FinishJob(bool completed)
        {
            LogTrunk trunk = _job;
            JobSummary summary = new JobSummary(_jobSpecies, _piecesThisJob, _jobWeightKg, completed);
            ReleaseJob(true);
            _state = JobState.Idle;
            _timer = 0f;
            if (completed)
            {
                _trunksProcessedTotal++;
            }

            if (_queue.Count == 0)
            {
                SetSawing(false);
            }

            if (trunk != null || completed)
            {
                PlayCue(jobFinishedCue, ZoneCenter);
                onJobFinished?.Invoke();
            }

            JobFinished?.Invoke(this, summary);
            RaiseStateChanged();
        }

        private void ReleaseJob(bool clear)
        {
            if (_job != null)
            {
                _job.OnPieceCut -= HandleTrunkPieceCut;
            }

            if (clear)
            {
                _job = null;
            }
        }

        #endregion

        #region Output

        private void RouteOutput(LogPiece piece)
        {
            TrunkCutterOutputRoute route = TrunkCutterOutputRoute.Dropped;
            Func<LogPiece, bool> sink = ExternalPieceSink;
            if (sink != null && sink(piece))
            {
                route = TrunkCutterOutputRoute.ExternalSink;
                PieceOutput?.Invoke(this, piece, route);
                return;
            }

            WoodValueLedger valueLedger = Ledger;
            if (targetMachine != null)
            {
                FactoryItemType type = FactoryMachineStation.ItemTypeOf(piece);
                if (targetMachine.CanAcceptInput(type) && targetMachine.TryAcceptInput(type))
                {
                    if (valueLedger != null)
                    {
                        valueLedger.DepositPiece(piece);
                    }

                    route = TrunkCutterOutputRoute.Machine;
                    PieceOutput?.Invoke(this, piece, route);
                    FactoryMachineStation.DisposeLog(piece);
                    return;
                }
            }
            else if (valueLedger != null && valueLedger.DepositPiece(piece))
            {
                route = TrunkCutterOutputRoute.Ledger;
                PieceOutput?.Invoke(this, piece, route);
                FactoryMachineStation.DisposeLog(piece);
                return;
            }

            PlaceAtOutput(piece);
            PieceOutput?.Invoke(this, piece, route);
        }

        private void PlaceAtOutput(LogPiece piece)
        {
            if (outputAnchor == null || piece == null)
            {
                return;
            }

            Vector3 jitter = outputAnchor.right * UnityEngine.Random.Range(-outputSpreadMeters, outputSpreadMeters)
                             + outputAnchor.forward * UnityEngine.Random.Range(0f, outputSpreadMeters * 0.5f);
            Vector3 position = outputAnchor.position + jitter;
            Rigidbody body = piece.Body;
            if (body != null)
            {
                body.position = position;
                SetLinearVelocity(body, outputAnchor.forward * outputPushSpeed);
                body.angularVelocity = Vector3.zero;
            }

            piece.transform.position = position;
        }

        #endregion

        #region Feedback

        private void SetSawing(bool on)
        {
            if (_sawing == on)
            {
                return;
            }

            _sawing = on;
            if (sawLoopSource != null)
            {
                if (on && !sawLoopSource.isPlaying)
                {
                    sawLoopSource.loop = true;
                    sawLoopSource.Play();
                }
                else if (!on)
                {
                    sawLoopSource.Stop();
                }
            }

            if (sawParticles != null)
            {
                for (int i = 0; i < sawParticles.Length; i++)
                {
                    ParticleSystem ps = sawParticles[i];
                    if (ps == null)
                    {
                        continue;
                    }

                    if (on)
                    {
                        ps.Play();
                    }
                    else
                    {
                        ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    }
                }
            }

            if (on)
            {
                onSawStarted?.Invoke();
            }
            else
            {
                onSawStopped?.Invoke();
            }
        }

        private void PlayCue(AudioCueDefinition cue, Vector3 position)
        {
            if (audioChannel != null && cue != null)
            {
                audioChannel.RaisePlayAtPoint(cue, position);
            }
        }

        private void RaiseStateChanged()
        {
            StateChanged?.Invoke(this);
        }

        #endregion

        #region Save / restore

        [Serializable]
        public class SaveData
        {
            public string stationId;
            public bool active;
            public string speciesId;
            public int totalPieces;
            public int remainingPieces;
            public float cutTimer;
            public int cutsDone;
            public int piecesThisJob;
            public float jobWeightKg;
            public float posX;
            public float posY;
            public float posZ;
            public bool buckAllInstant;
            public bool autoDebark;
            public int piecesProducedTotal;
            public int trunksProcessedTotal;
        }

        /// <summary>
        /// Snapshot of the station. The trunk itself is a world object persisted by the wood world saver; the station stores which trunk
        /// it was working on and re-adopts the matching trunk inside the zone after <see cref="Restore"/>.
        /// </summary>
        public SaveData Capture()
        {
            SaveData data = new SaveData
            {
                stationId = StationId,
                buckAllInstant = buckAllInstant,
                autoDebark = autoDebark,
                piecesProducedTotal = _piecesProducedTotal,
                trunksProcessedTotal = _trunksProcessedTotal
            };

            if (_state == JobState.Cutting && _job != null)
            {
                Vector3 p = _job.transform.position;
                data.active = true;
                data.speciesId = _job.SpeciesId;
                data.totalPieces = _job.TotalPieces;
                data.remainingPieces = _job.RemainingPieces;
                data.cutTimer = _timer;
                data.cutsDone = _cutsDone;
                data.piecesThisJob = _piecesThisJob;
                data.jobWeightKg = _jobWeightKg;
                data.posX = p.x;
                data.posY = p.y;
                data.posZ = p.z;
            }

            return data;
        }

        public void Restore(SaveData data)
        {
            CancelAllSilently();
            if (data == null)
            {
                return;
            }

            buckAllInstant = data.buckAllInstant;
            autoDebark = data.autoDebark;
            _piecesProducedTotal = Mathf.Max(0, data.piecesProducedTotal);
            _trunksProcessedTotal = Mathf.Max(0, data.trunksProcessedTotal);
            if (data.active && data.remainingPieces > 0)
            {
                _pendingRestore = data;
                _pendingRestoreUntil = Time.time + 10f;
                _nextPoll = 0f;
            }
        }

        public string ToJson()
        {
            return JsonUtility.ToJson(Capture());
        }

        public void FromJson(string json)
        {
            Restore(string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<SaveData>(json));
        }

        private bool TryAdoptRestored(LogTrunk trunk)
        {
            SaveData d = _pendingRestore;
            if (d == null || _job != null || trunk.SpeciesId != d.speciesId || trunk.RemainingPieces != d.remainingPieces)
            {
                return false;
            }

            _pendingRestore = null;
            BeginJob(trunk);
            _timer = Mathf.Max(0f, d.cutTimer);
            _cutsDone = d.cutsDone;
            _piecesThisJob = d.piecesThisJob;
            _jobWeightKg = d.jobWeightKg > 0f ? d.jobWeightKg : _jobWeightKg;
            return true;
        }

        private void CancelAllSilently()
        {
            _queue.Clear();
            _pendingRestore = null;
            if (_job != null)
            {
                ReleaseJob(true);
            }

            _state = JobState.Idle;
            _timer = 0f;
            SetSawing(false);
        }

        #endregion

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.35f);
            Vector3 c = (feedAnchor != null ? feedAnchor : transform).position;
            Gizmos.DrawWireSphere(c, zoneRadius);
            if (outputAnchor != null)
            {
                Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.8f);
                Gizmos.DrawLine(c, outputAnchor.position);
                Gizmos.DrawWireSphere(outputAnchor.position, 0.3f);
            }
        }
    }
}
