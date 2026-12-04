using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using DeforestTheForest.Core;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// Persists every loose <see cref="LogTrunk"/> and <see cref="LogPiece"/> into
    /// <c>SaveSystem.SetCustomState("world_trunks_logs_v1", json)</c> without touching <c>SaveSlotData</c>.
    /// Hooks <c>SaveSystem.OnSaveStarted</c> (capture) and <c>OnLoadCompleted</c> (restore), so no SaveSystem edit is required.
    ///
    /// Compact JSON (integers only):
    /// <code>{"v":1,"t":[[sp,x,y,z,rx,ry,rz,remaining,total,cutPermille,radiusPermille],...],"p":[[sp,x,y,z,rx,ry,rz,debarked,weightKg],...]}</code>
    /// positions in centimetres, rotations in whole degrees, sp = <see cref="WoodSpeciesId"/> index.
    /// </summary>
    public class WoodPersistenceManager : MonoBehaviour
    {
        [Serializable]
        public struct SpeciesPrefabEntry
        {
            public WoodSpeciesId species;
            public TreeDefinition definition;
            public GameObject trunkPrefab;
            [Tooltip("Optional. Falls back to definition.LogPiecePrefab.")]
            public GameObject piecePrefab;
        }

        public static WoodPersistenceManager Instance { get; private set; }

        [SerializeField] private SaveSystem saveSystem;
        [SerializeField] private SpeciesPrefabEntry[] speciesPrefabs = Array.Empty<SpeciesPrefabEntry>();
        [SerializeField] private int maxObjects = WoodEconomyConstants.MaxPersistedWorldWoodObjects;
        [Tooltip("Objects furthest from this transform (default: main camera) are dropped first when over the cap.")]
        [SerializeField] private Transform priorityOrigin;

        private bool _subscribed;

        public int LastSavedTrunks { get; private set; }
        public int LastSavedPieces { get; private set; }
        public int LastPayloadBytes { get; private set; }

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            Instance = this;
            Subscribe(true);
        }

        private void OnDisable()
        {
            Subscribe(false);
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void BindSaveSystem(SaveSystem system)
        {
            Subscribe(false);
            saveSystem = system;
            if (isActiveAndEnabled)
            {
                Subscribe(true);
            }
        }

        public void SetSpeciesPrefabs(SpeciesPrefabEntry[] entries)
        {
            speciesPrefabs = entries ?? Array.Empty<SpeciesPrefabEntry>();
        }

        private void Subscribe(bool subscribe)
        {
            if (subscribe)
            {
                if (_subscribed)
                {
                    return;
                }

                if (saveSystem == null)
                {
                    saveSystem = FindFirstObjectByType<SaveSystem>();
                }

                if (saveSystem == null)
                {
                    return;
                }

                saveSystem.OnSaveStarted += HandleSaveStarted;
                saveSystem.OnLoadCompleted += HandleLoadCompleted;
                _subscribed = true;
            }
            else if (_subscribed)
            {
                if (saveSystem != null)
                {
                    saveSystem.OnSaveStarted -= HandleSaveStarted;
                    saveSystem.OnLoadCompleted -= HandleLoadCompleted;
                }

                _subscribed = false;
            }
        }

        private void Start()
        {
            if (!_subscribed)
            {
                Subscribe(true);
            }
        }

        private void HandleSaveStarted()
        {
            if (saveSystem != null)
            {
                saveSystem.SetCustomState(WoodEconomyConstants.WorldWoodSaveKey, CaptureJson());
            }
        }

        private void HandleLoadCompleted()
        {
            if (saveSystem != null)
            {
                RestoreFromJson(saveSystem.GetCustomState(WoodEconomyConstants.WorldWoodSaveKey, string.Empty));
            }
        }

        private struct Candidate
        {
            public float DistanceSq;
            public LogTrunk Trunk;
            public LogPiece Piece;
        }

        /// <summary>Serialises the loose wood of the world (trunks first, nearest to the player first, capped).</summary>
        public string CaptureJson()
        {
            Vector3 origin = ResolveOrigin();
            List<Candidate> trunks = new List<Candidate>();
            foreach (LogTrunk trunk in LogTrunk.ActiveTrunks)
            {
                if (trunk == null || !trunk.HasSpec || trunk.IsSold || trunk.RemainingPieces < 1 || trunk.IsAttachedToVehicle)
                {
                    continue;
                }

                trunks.Add(new Candidate { Trunk = trunk, DistanceSq = (trunk.transform.position - origin).sqrMagnitude });
            }

            List<Candidate> pieces = new List<Candidate>();
            LogPiece[] allPieces = FindObjectsByType<LogPiece>(FindObjectsSortMode.None);
            for (int i = 0; i < allPieces.Length; i++)
            {
                LogPiece piece = allPieces[i];
                if (piece == null || piece.IsHeld || piece.IsSold || piece.transform.parent != null)
                {
                    continue;
                }

                if (!WoodSpeciesCatalog.TryGet(piece.Definition, out _))
                {
                    continue;
                }

                pieces.Add(new Candidate { Piece = piece, DistanceSq = (piece.transform.position - origin).sqrMagnitude });
            }

            trunks.Sort((a, b) => a.DistanceSq.CompareTo(b.DistanceSq));
            pieces.Sort((a, b) => a.DistanceSq.CompareTo(b.DistanceSq));

            int cap = Mathf.Max(1, maxObjects);
            int trunkCount = Mathf.Min(trunks.Count, cap);
            int pieceCount = Mathf.Min(pieces.Count, cap - trunkCount);

            StringBuilder sb = new StringBuilder(64 + (trunkCount + pieceCount) * 52);
            sb.Append("{\"v\":").Append(WoodEconomyConstants.WorldWoodSchemaVersion).Append(",\"t\":[");
            for (int i = 0; i < trunkCount; i++)
            {
                LogTrunk t = trunks[i].Trunk;
                if (i > 0) sb.Append(',');
                sb.Append('[').Append((int)t.Species);
                AppendPose(sb, t.transform);
                sb.Append(',').Append(t.RemainingPieces)
                  .Append(',').Append(t.TotalPieces)
                  .Append(',').Append(Mathf.RoundToInt(t.CutProgress * 1000f))
                  .Append(',').Append(Mathf.RoundToInt(t.RadiusScale * 1000f))
                  .Append(']');
            }

            sb.Append("],\"p\":[");
            for (int i = 0; i < pieceCount; i++)
            {
                LogPiece p = pieces[i].Piece;
                WoodSpeciesCatalog.TryGet(p.Definition, out WoodSpeciesSpec spec);
                if (i > 0) sb.Append(',');
                sb.Append('[').Append((int)spec.Id);
                AppendPose(sb, p.transform);
                sb.Append(',').Append(p.IsDebarked ? 1 : 0)
                  .Append(',').Append(p.Body != null ? Mathf.RoundToInt(p.Body.mass) : spec.PieceWeightKg)
                  .Append(']');
            }

            sb.Append("]}");
            string json = sb.ToString();

            LastSavedTrunks = trunkCount;
            LastSavedPieces = pieceCount;
            LastPayloadBytes = Encoding.UTF8.GetByteCount(json);
            if (LastPayloadBytes > WoodEconomyConstants.MaxSavePayloadBytes)
            {
                Debug.LogWarning("[WoodPersistence] Payload " + LastPayloadBytes + " B exceeds budget "
                                 + WoodEconomyConstants.MaxSavePayloadBytes + " B; lower maxObjects.", this);
            }

            return json;
        }

        /// <summary>Removes all loose, un-held wood (call on New Game or before a restore).</summary>
        public void ClearWorldWood()
        {
            List<LogTrunk> trunks = new List<LogTrunk>(LogTrunk.ActiveTrunks);
            for (int i = 0; i < trunks.Count; i++)
            {
                if (trunks[i] != null && !trunks[i].IsAttachedToVehicle)
                {
                    Destroy(trunks[i].gameObject);
                }
            }

            LogPiece[] pieces = FindObjectsByType<LogPiece>(FindObjectsSortMode.None);
            for (int i = 0; i < pieces.Length; i++)
            {
                LogPiece piece = pieces[i];
                if (piece != null && !piece.IsHeld && piece.transform.parent == null && WoodSpeciesCatalog.TryGet(piece.Definition, out _))
                {
                    Destroy(piece.gameObject);
                }
            }
        }

        /// <summary>Recreates persisted wood. Existing loose wood is cleared first. Returns the number of spawned objects.</summary>
        public int RestoreFromJson(string json)
        {
            ClearWorldWood();
            if (string.IsNullOrEmpty(json))
            {
                return 0;
            }

            if (!TryExtractArray(json, "\"t\":[", out List<int[]> trunkRows) ||
                !TryExtractArray(json, "\"p\":[", out List<int[]> pieceRows))
            {
                Debug.LogWarning("[WoodPersistence] Could not parse world wood save.", this);
                return 0;
            }

            int spawned = 0;
            for (int i = 0; i < trunkRows.Count && spawned < maxObjects; i++)
            {
                int[] r = trunkRows[i];
                if (r.Length < 11 || !TryResolve((WoodSpeciesId)r[0], out SpeciesPrefabEntry entry) || entry.trunkPrefab == null)
                {
                    continue;
                }

                GameObject go = Instantiate(entry.trunkPrefab, ReadPosition(r, 1), ReadRotation(r, 4));
                LogTrunk trunk = go.GetComponent<LogTrunk>();
                if (trunk == null)
                {
                    Destroy(go);
                    continue;
                }

                trunk.ApplyRestoredState(entry.definition, r[8], r[7], r[9] / 1000f, r[10] / 1000f);
                spawned++;
            }

            for (int i = 0; i < pieceRows.Count && spawned < maxObjects; i++)
            {
                int[] r = pieceRows[i];
                if (r.Length < 9 || !TryResolve((WoodSpeciesId)r[0], out SpeciesPrefabEntry entry))
                {
                    continue;
                }

                GameObject prefab = entry.piecePrefab != null ? entry.piecePrefab : (entry.definition != null ? entry.definition.LogPiecePrefab : null);
                if (prefab == null || !WoodSpeciesCatalog.TryGet((WoodSpeciesId)r[0], out WoodSpeciesSpec spec))
                {
                    continue;
                }

                LogPiece piece = LogTrunk.SpawnLogPiece(spec, entry.definition, prefab, ReadPosition(r, 1), ReadRotation(r, 4), 1f, r[7] != 0);
                if (piece != null)
                {
                    WoodPieceData data = new WoodPieceData
                    {
                        SpeciesId = spec.TreeId,
                        WeightKg = r[8],
                        LengthMeters = spec.PieceLengthMeters,
                        DiameterMeters = spec.TrunkDiameterMeters,
                        IsDebarked = r[7] != 0
                    };
                    LogTrunk.ApplyPieceData(piece, data);
                    spawned++;
                }
            }

            return spawned;
        }

        private bool TryResolve(WoodSpeciesId species, out SpeciesPrefabEntry entry)
        {
            for (int i = 0; i < speciesPrefabs.Length; i++)
            {
                if (speciesPrefabs[i].species == species)
                {
                    entry = speciesPrefabs[i];
                    return true;
                }
            }

            entry = default;
            return false;
        }

        private Vector3 ResolveOrigin()
        {
            if (priorityOrigin != null)
            {
                return priorityOrigin.position;
            }

            Camera cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        private static void AppendPose(StringBuilder sb, Transform t)
        {
            Vector3 p = t.position;
            Vector3 e = t.eulerAngles;
            sb.Append(',').Append(Mathf.RoundToInt(p.x * 100f))
              .Append(',').Append(Mathf.RoundToInt(p.y * 100f))
              .Append(',').Append(Mathf.RoundToInt(p.z * 100f))
              .Append(',').Append(Mathf.RoundToInt(e.x) % 360)
              .Append(',').Append(Mathf.RoundToInt(e.y) % 360)
              .Append(',').Append(Mathf.RoundToInt(e.z) % 360);
        }

        private static Vector3 ReadPosition(int[] row, int offset)
        {
            return new Vector3(row[offset] / 100f, row[offset + 1] / 100f, row[offset + 2] / 100f);
        }

        private static Quaternion ReadRotation(int[] row, int offset)
        {
            return Quaternion.Euler(row[offset], row[offset + 1], row[offset + 2]);
        }

        /// <summary>Parses <c>"key":[[1,2],[3,4]]</c> into integer rows (no allocations beyond the rows).</summary>
        private static bool TryExtractArray(string json, string marker, out List<int[]> rows)
        {
            rows = new List<int[]>();
            int start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return false;
            }

            int i = start + marker.Length;
            List<int> current = null;
            while (i < json.Length)
            {
                char c = json[i];
                if (c == '[')
                {
                    current = new List<int>(11);
                    i++;
                }
                else if (c == ']')
                {
                    if (current == null)
                    {
                        return true;
                    }

                    rows.Add(current.ToArray());
                    current = null;
                    i++;
                }
                else if (c == '-' || (c >= '0' && c <= '9'))
                {
                    int begin = i++;
                    while (i < json.Length && json[i] >= '0' && json[i] <= '9')
                    {
                        i++;
                    }

                    if (current == null || !int.TryParse(json.Substring(begin, i - begin), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
                    {
                        return false;
                    }

                    current.Add(value);
                }
                else
                {
                    i++;
                }
            }

            return false;
        }
    }
}
