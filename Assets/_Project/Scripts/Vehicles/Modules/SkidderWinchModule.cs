using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles.Modules
{
    /// <summary>
    /// Tier 2 Skidder rear winch: [G] latches up to 4-7 loose <see cref="LogPiece"/>s within 16-28 m with rendered
    /// steel cables (<see cref="LineRenderer"/>), reels them into a fanned trailing bundle behind <c>WinchOrigin</c>,
    /// and drags them along terrain while carving skid trails. [F] unhooks all logs cleanly (or sells in a SellZone).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkidderWinchModule : VehicleFunctionModuleBase
    {
        private const int OverlapBufferSize = 48;
        private const int CableSegments = 10;
        private const float BaseReelSpeedMps = 4.6f;
        private const float BundleTrailDistance = 3.5f;
        private const float SkidTrailInterval = 0.2f;
        private const float SellZoneRadius = 7.0f;

        [Header("Winch Rig")]
        [SerializeField] private Transform winchOrigin;
        [SerializeField] private float cableWidth = 0.045f;
        [SerializeField] private float cableSagMeters = 0.22f;
        [SerializeField] private Color cableColor = new Color(0.24f, 0.26f, 0.28f, 1f);

        private sealed class LatchedLog
        {
            public LogPiece log;
            public float cableLength;
            public float fanOffset;
            public LineRenderer line;
            public Vector3 worldPos;
        }

        private readonly List<LatchedLog> _latched = new List<LatchedLog>(8);
        private readonly Collider[] _hits = new Collider[OverlapBufferSize];
        private readonly Vector3[] _cableBuffer = new Vector3[CableSegments];

        private static Material _cableMaterial;
        private bool _reelingTight;
        private float _trailTimer;
        private Vector3 _prevVehiclePos;
        private bool _hasPrevPos;
        private EconomyManager _economy;
        private UpgradeManager _playerUpgrades;

        public override VehicleFunctionType FunctionType => VehicleFunctionType.SkidderWinch;
        public override bool IsWorking => _latched.Count > 0;
        public int LatchedCount => _latched.Count;

        public int MaxPullCapacity => Upgrades != null
            ? Mathf.Max(1, Upgrades.WinchPullCapacity)
            : (Definition != null ? Mathf.Max(1, Definition.baseCargoCapacity) : 4);

        public float WinchRangeMeters => Upgrades != null
            ? Mathf.Max(6f, Upgrades.WinchRangeMeters)
            : (Definition != null && Definition.workRangeMeters > 0f ? Definition.workRangeMeters : 16f);

        public float ReelSpeedMultiplier => Upgrades != null
            ? Mathf.Max(0.5f, Upgrades.WinchReelSpeedMultiplier)
            : 1f;

        /// <summary>Speed factor for Stream E VehicleAgent integration while dragging logs.</summary>
        public float DragSpeedMultiplier
        {
            get
            {
                if (_latched.Count == 0)
                {
                    return 1f;
                }

                float traction = Upgrades != null ? Upgrades.OffroadTraction : 1f;
                float penaltyPerLog = Mathf.Lerp(0.055f, 0.032f, Mathf.Clamp01((traction - 0.8f) * 1.25f));
                return Mathf.Clamp(1f - _latched.Count * penaltyPerLog, 0.62f, 1f);
            }
        }

        public override float CargoFill01 => MaxPullCapacity > 0
            ? Mathf.Clamp01((float)_latched.Count / MaxPullCapacity)
            : 0f;

        public override string HudStatusText
        {
            get
            {
                if (_latched.Count == 0)
                {
                    return $"Winde frei (0/{MaxPullCapacity}  ·  {WinchRangeMeters:0} m)";
                }

                return _reelingTight
                    ? $"Winde: {_latched.Count}/{MaxPullCapacity} Stämme (Einholen)"
                    : $"Winde: {_latched.Count}/{MaxPullCapacity} Stämme im Schlepp";
            }
        }

        protected override void OnBound()
        {
            ResolveWinchOrigin();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            ReleaseAll(sellIfInZone: false);
        }

        public override bool TryPrimaryAction()
        {
            if (!CanWork)
            {
                return false;
            }

            int newlyLatched = LatchNearbyLogs();
            if (newlyLatched > 0)
            {
                _reelingTight = true;
                return true;
            }

            if (_latched.Count > 0)
            {
                _reelingTight = !_reelingTight;
                return true;
            }

            return false;
        }

        public override bool TryUnloadAction()
        {
            if (_latched.Count == 0)
            {
                return false;
            }

            ReleaseAll(sellIfInZone: true);
            return true;
        }

        public void ReleaseAll(bool sellIfInZone)
        {
            SellZone zone = sellIfInZone ? FindNearbySellZone() : null;
            if (zone != null)
            {
                if (_economy == null) _economy = FindFirstObjectByType<EconomyManager>();
                if (_playerUpgrades == null) _playerUpgrades = FindFirstObjectByType<UpgradeManager>();
            }

            float mult = _playerUpgrades != null ? _playerUpgrades.CurrentStats.LogValueMultiplier : 1f;
            int soldCount = 0;
            double totalEarned = 0d;

            for (int i = _latched.Count - 1; i >= 0; i--)
            {
                LatchedLog entry = _latched[i];
                if (entry.line != null)
                {
                    Destroy(entry.line.gameObject);
                }

                if (entry.log != null && !entry.log.IsSold)
                {
                    if (zone != null)
                    {
                        totalEarned += entry.log.GetSaleValue(mult);
                        entry.log.OnSold();
                        soldCount++;
                    }
                    else
                    {
                        entry.log.OnDropped(Vector3.zero);
                    }
                }
            }

            _latched.Clear();
            _reelingTight = false;

            if (Animator != null)
            {
                Animator.WinchSpinDegPerSec = 0f;
            }

            if (zone != null && soldCount > 0)
            {
                if (_economy != null && totalEarned > 0d)
                {
                    _economy.AddMoney(totalEarned, $"{soldCount}x Rücke-Stämme", zone.transform.position + Vector3.up);
                }

                zone.RegisterLogStemDeposits(soldCount);
            }
        }

        private int LatchNearbyLogs()
        {
            if (_latched.Count >= MaxPullCapacity)
            {
                return 0;
            }

            ResolveWinchOrigin();
            Vector3 origin = winchOrigin.position;
            float range = WinchRangeMeters;
            int count = Physics.OverlapSphereNonAlloc(origin, range, _hits);

            List<(LogPiece log, float sqr)> candidates = new List<(LogPiece, float)>(16);
            for (int i = 0; i < count; i++)
            {
                Collider col = _hits[i];
                if (col == null) continue;
                LogPiece log = col.GetComponentInParent<LogPiece>();
                if (log == null || log.IsHeld || log.IsSold || IsAlreadyLatched(log))
                {
                    continue;
                }

                float sqr = (log.transform.position - origin).sqrMagnitude;
                if (sqr <= range * range)
                {
                    candidates.Add((log, sqr));
                }
            }

            candidates.Sort((a, b) => a.sqr.CompareTo(b.sqr));

            int added = 0;
            for (int i = 0; i < candidates.Count && _latched.Count < MaxPullCapacity; i++)
            {
                AttachLog(candidates[i].log);
                added++;
            }

            if (added > 0)
            {
                RecalculateFanOffsets();
            }

            return added;
        }

        private void AttachLog(LogPiece log)
        {
            Vector3 startPos = log.transform.position;
            Quaternion startRot = log.transform.rotation;

            // Mark held & kinematic without parenting onto chassis so the log drags smoothly in world space.
            log.OnPickedUp(null);
            log.transform.SetParent(null, true);
            log.transform.SetPositionAndRotation(startPos, startRot);

            float dist = Vector3.Distance(winchOrigin.position, startPos);
            LatchedLog entry = new LatchedLog
            {
                log = log,
                cableLength = Mathf.Clamp(dist, BundleTrailDistance, WinchRangeMeters),
                worldPos = startPos,
                line = CreateCableLine(_latched.Count)
            };

            _latched.Add(entry);
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            PruneDestroyed();
            if (_latched.Count == 0)
            {
                if (Animator != null)
                {
                    Animator.WinchSpinDegPerSec = 0f;
                }

                _hasPrevPos = false;
                return;
            }

            ResolveWinchOrigin();
            Vector3 origin = winchOrigin.position;
            Vector3 back = -transform.forward;
            back.y = 0f;
            if (back.sqrMagnitude < 0.001f) back = Vector3.back;
            back.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, back).normalized;

            float vehicleSpeed = 0f;
            if (_hasPrevPos)
            {
                vehicleSpeed = (transform.position - _prevVehiclePos).magnitude / Mathf.Max(0.0001f, dt);
            }
            _prevVehiclePos = transform.position;
            _hasPrevPos = true;

            bool anyReeling = false;
            float reelSpeed = BaseReelSpeedMps * ReelSpeedMultiplier;

            for (int i = 0; i < _latched.Count; i++)
            {
                LatchedLog entry = _latched[i];
                if (_reelingTight && CanWork && entry.cableLength > BundleTrailDistance)
                {
                    entry.cableLength = Mathf.MoveTowards(entry.cableLength, BundleTrailDistance, reelSpeed * dt);
                    anyReeling = true;
                }

                Vector3 desiredPos = origin + back * entry.cableLength + right * entry.fanOffset;
                Vector3 currentPos = entry.worldPos;
                Vector3 toOrigin = origin - currentPos;
                float dist = toOrigin.magnitude;

                if (dist > entry.cableLength + 0.05f || _reelingTight)
                {
                    float followRate = _reelingTight ? 5.5f * ReelSpeedMultiplier : 4.2f;
                    currentPos = Vector3.Lerp(currentPos, desiredPos, 1f - Mathf.Exp(-followRate * dt));
                }

                // Keep hard tether inside cableLength
                Vector3 delta = currentPos - origin;
                float planarDist = new Vector2(delta.x, delta.z).magnitude;
                if (planarDist > entry.cableLength && planarDist > 0.001f)
                {
                    float scale = entry.cableLength / planarDist;
                    currentPos.x = origin.x + delta.x * scale;
                    currentPos.z = origin.z + delta.z * scale;
                }

                float groundY = WorldTerrainQuery.GetGroundHeight(currentPos.x, currentPos.z);
                if (!float.IsNaN(groundY))
                {
                    currentPos.y = groundY + 0.24f;
                }

                entry.worldPos = currentPos;
                entry.log.transform.position = currentPos;

                Vector3 alignDir = origin - currentPos;
                alignDir.y = 0f;
                if (alignDir.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(alignDir.normalized, Vector3.up);
                    entry.log.transform.rotation = Quaternion.Slerp(entry.log.transform.rotation, targetRot, 1f - Mathf.Exp(-8f * dt));
                }

                if (entry.line != null)
                {
                    float slack = Mathf.Clamp01(1f - Vector3.Distance(origin, currentPos) / Mathf.Max(0.5f, entry.cableLength));
                    float sag = cableSagMeters * (0.35f + slack * 1.4f);
                    VehicleAnimatorController.FillCatenary(origin, currentPos + Vector3.up * 0.15f, _cableBuffer, sag);
                    entry.line.positionCount = CableSegments;
                    entry.line.SetPositions(_cableBuffer);
                }
            }

            if (Animator != null)
            {
                Animator.WinchSpinDegPerSec = anyReeling ? 220f * ReelSpeedMultiplier : 0f;
            }

            if (vehicleSpeed > 0.7f)
            {
                _trailTimer -= dt;
                if (_trailTimer <= 0f)
                {
                    _trailTimer = SkidTrailInterval;
                    StampSkidTrails();
                }
            }
        }

        private void StampSkidTrails()
        {
            TerrainWearSystem wear = TerrainWearSystem.Instance;
            if (wear == null)
            {
                return;
            }

            for (int i = 0; i < _latched.Count; i++)
            {
                wear.StampTrail(_latched[i].worldPos, 0.85f, 0.12f);
            }
        }

        private void RecalculateFanOffsets()
        {
            int count = _latched.Count;
            for (int i = 0; i < count; i++)
            {
                _latched[i].fanOffset = (i - (count - 1) * 0.5f) * 0.58f;
            }
        }

        private bool IsAlreadyLatched(LogPiece log)
        {
            for (int i = 0; i < _latched.Count; i++)
            {
                if (_latched[i].log == log) return true;
            }

            return false;
        }

        private void PruneDestroyed()
        {
            bool removed = false;
            for (int i = _latched.Count - 1; i >= 0; i--)
            {
                if (_latched[i].log == null || _latched[i].log.IsSold)
                {
                    if (_latched[i].line != null)
                    {
                        Destroy(_latched[i].line.gameObject);
                    }

                    _latched.RemoveAt(i);
                    removed = true;
                }
            }

            if (removed)
            {
                RecalculateFanOffsets();
            }
        }

        private LineRenderer CreateCableLine(int index)
        {
            GameObject go = new GameObject("WinchCable_" + index);
            go.transform.SetParent(transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = CableSegments;
            lr.startWidth = cableWidth;
            lr.endWidth = cableWidth * 0.85f;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = GetCableMaterial();
            lr.startColor = cableColor;
            lr.endColor = cableColor;
            return lr;
        }

        private Material GetCableMaterial()
        {
            if (_cableMaterial != null)
            {
                return _cableMaterial;
            }

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            _cableMaterial = new Material(shader) { name = "SkidderWinchCable", color = cableColor };
            return _cableMaterial;
        }

        private SellZone FindNearbySellZone()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position, SellZoneRadius, _hits);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i] == null) continue;
                SellZone zone = _hits[i].GetComponentInParent<SellZone>();
                if (zone != null) return zone;
            }

            return null;
        }

        private void ResolveWinchOrigin()
        {
            if (winchOrigin != null) return;
            Transform found = transform.Find("WinchOrigin")
                ?? transform.Find("VisualRoot/WinchOrigin")
                ?? transform.Find("VisualRoot/WinchDrum");
            if (found == null)
            {
                GameObject go = new GameObject("WinchOrigin");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.15f, -2.1f);
                found = go.transform;
            }

            winchOrigin = found;
        }
    }
}
