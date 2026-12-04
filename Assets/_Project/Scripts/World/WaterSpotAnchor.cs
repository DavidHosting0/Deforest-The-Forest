using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.World
{
    public enum WaterSpotType
    {
        PulpPump = 0,
        HydropowerDam = 1,
        BiomassIntake = 2
    }

    /// <summary>
    /// Marks a shore position at one of the three Wasserstellen (W1 Mill Bend Basin, W2 Cascade Gorge, W3 Delta Lagoon)
    /// where future water or power machines attach. Pure data plus a small dock marker; no gameplay yet.
    /// </summary>
    public sealed class WaterSpotAnchor : MonoBehaviour
    {
        private static readonly List<WaterSpotAnchor> All = new List<WaterSpotAnchor>();

        [SerializeField] private string spotId = "W1";
        [SerializeField] private string anchorName = "MillBend";
        [SerializeField] private WaterSpotType spotType = WaterSpotType.PulpPump;
        [SerializeField] private float headDrop;
        [SerializeField] private Vector3 waterPoint;
        [SerializeField] private Vector3 flowDirection = Vector3.forward;

        public string SpotId => spotId;
        public string AnchorName => anchorName;
        public WaterSpotType SpotType => spotType;
        public float HeadDrop => headDrop;
        public Vector3 WaterPoint => waterPoint;
        public Vector3 FlowDirection => flowDirection;
        public bool IsOccupied { get; set; }

        public static IReadOnlyList<WaterSpotAnchor> Anchors => All;

        public static WaterSpotAnchor Find(string spotIdOrName)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (All[i] != null && (All[i].spotId == spotIdOrName || All[i].anchorName == spotIdOrName))
                {
                    return All[i];
                }
            }

            return null;
        }

        public static WaterSpotAnchor FindNearest(Vector3 position, float maxDistance)
        {
            WaterSpotAnchor best = null;
            float bestSqr = maxDistance * maxDistance;
            for (int i = 0; i < All.Count; i++)
            {
                if (All[i] == null)
                {
                    continue;
                }

                float sqr = (All[i].transform.position - position).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = All[i];
                }
            }

            return best;
        }

        public static string AnchorNameFor(string id)
        {
            switch (id)
            {
                case "W1": return "MillBend";
                case "W2": return "CascadeGorge";
                case "W3": return "DeltaLagoon";
                default: return id;
            }
        }

        public static WaterSpotType SpotTypeFor(string id)
        {
            switch (id)
            {
                case "W2": return WaterSpotType.HydropowerDam;
                case "W3": return WaterSpotType.BiomassIntake;
                default: return WaterSpotType.PulpPump;
            }
        }

        /// <summary>Creates an anchor on the dry shore of a water spot, plus a lightweight dock marker.</summary>
        public static WaterSpotAnchor CreateAnchor(Transform parent, WaterSpotInfo info, Material dockMaterial = null)
        {
            RiverInfo river = WorldBiomeMap.Rivers[info.RiverIndex];
            Vector2 tangent = info.FlowDirection.sqrMagnitude > 0.0001f ? info.FlowDirection.normalized : Vector2.right;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            float reach = Mathf.Max(info.Radius, 8f);
            WorldBiomeMap.SampleRiverAt(river, NearestArc(river, info.Position), out _, out _, out float halfWidth, out _, out _, out _);
            reach = Mathf.Max(reach, halfWidth) + 3.5f;

            Vector2 shore = info.Position + normal * reach;
            float other = ShoreScore(info.Position - normal * reach);
            if (other > ShoreScore(shore))
            {
                normal = -normal;
                shore = info.Position + normal * reach;
            }

            float ground = WorldBiomeMap.SampleHeightMeters(shore.x, shore.y);
            GameObject go = new GameObject("WaterSpot_" + AnchorNameFor(info.Id));
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(shore.x, ground, shore.y);
            Vector2 toWater = -normal;
            go.transform.rotation = Quaternion.LookRotation(new Vector3(toWater.x, 0f, toWater.y), Vector3.up);

            WaterSpotAnchor anchor = go.AddComponent<WaterSpotAnchor>();
            anchor.spotId = info.Id;
            anchor.anchorName = AnchorNameFor(info.Id);
            anchor.spotType = SpotTypeFor(info.Id);
            anchor.headDrop = info.HeadDrop;
            anchor.flowDirection = new Vector3(tangent.x, 0f, tangent.y);
            anchor.waterPoint = FindWaterEdge(shore, toWater, info.SurfaceY);
            anchor.BuildDockMarker(dockMaterial);
            return anchor;
        }

        /// <summary>Creates the three anchors (W1..W3) under the parent.</summary>
        public static List<WaterSpotAnchor> CreateAll(Transform parent, Material dockMaterial = null)
        {
            List<WaterSpotAnchor> result = new List<WaterSpotAnchor>();
            IReadOnlyList<WaterSpotInfo> spots = WorldBiomeMap.WaterSpots;
            for (int i = 0; i < spots.Count; i++)
            {
                result.Add(CreateAnchor(parent, spots[i], dockMaterial));
            }

            return result;
        }

        private void Awake()
        {
            if (!All.Contains(this))
            {
                All.Add(this);
            }
        }

        private void OnDestroy()
        {
            All.Remove(this);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 1.5f);
            Gizmos.DrawLine(transform.position, waterPoint);
            Gizmos.DrawWireSphere(waterPoint, 0.8f);
        }

        private static float ShoreScore(Vector2 xz)
        {
            float depth = WorldBiomeMap.SampleWaterDepth(xz.x, xz.y);
            float slope = WorldBiomeMap.SampleSlopeDegrees(xz.x, xz.y);
            return depth * 10f + slope;
        }

        private static float NearestArc(RiverInfo river, Vector2 pos)
        {
            float best = float.MaxValue;
            float arc = 0f;
            for (int i = 0; i < river.Count; i++)
            {
                float d = (river.Points[i] - pos).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    arc = river.Arc[i];
                }
            }

            return arc;
        }

        private static Vector3 FindWaterEdge(Vector2 from, Vector2 direction, float surfaceY)
        {
            Vector2 p = from;
            for (int i = 0; i < 160; i++)
            {
                p = from + direction * (i * 0.5f);
                if (WorldBiomeMap.SampleWaterDepth(p.x, p.y) > 0.3f)
                {
                    break;
                }
            }

            return new Vector3(p.x, surfaceY, p.y);
        }

        private void BuildDockMarker(Material wood)
        {
            if (wood == null)
            {
                Shader shader = Shader.Find("Standard");
                if (shader == null)
                {
                    shader = Shader.Find("Sprites/Default");
                }

                wood = new Material(shader) { name = "DockWood (runtime)", color = new Color(0.45f, 0.32f, 0.2f) };
            }

            Vector3 toWater = waterPoint - transform.position;
            toWater.y = 0f;
            float length = Mathf.Clamp(toWater.magnitude * 0.25f, 2.5f, 5f);

            GameObject dock = GameObject.CreatePrimitive(PrimitiveType.Cube);
            dock.name = "DockPlanks";
            RemoveCollider(dock);
            dock.transform.SetParent(transform, false);
            dock.transform.localPosition = new Vector3(0f, 0.15f, length * 0.5f);
            dock.transform.localScale = new Vector3(1.6f, 0.18f, length);
            dock.GetComponent<Renderer>().sharedMaterial = wood;

            for (int i = 0; i < 2; i++)
            {
                GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "DockPost" + i;
                RemoveCollider(post);
                post.transform.SetParent(transform, false);
                post.transform.localPosition = new Vector3(i == 0 ? -0.7f : 0.7f, 0.5f, length);
                post.transform.localScale = new Vector3(0.18f, 1.0f, 0.18f);
                post.GetComponent<Renderer>().sharedMaterial = wood;
            }
        }

        private static void RemoveCollider(GameObject go)
        {
            Collider col = go.GetComponent<Collider>();
            if (col == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(col);
            }
            else
            {
                DestroyImmediate(col);
            }
        }
    }
}
