using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.UI;

namespace DeforestTheForest.World
{
    /// <summary>
    /// Buildable bridge at one of the four river crossings (C1..C4). Interact with [E] on either bank to spend wood
    /// and stone; the bridge then spawns a deck collider and grants the fast crossing multiplier through
    /// <see cref="WorldTerrainQuery"/>. Built state persists through <see cref="ExportState"/> / <see cref="ImportState"/>.
    /// </summary>
    public sealed class RiverBridgeSite : MonoBehaviour, IInteractable
    {
        public const string SaveKey = "world_bridges_v1";

        private static readonly List<RiverBridgeSite> Sites = new List<RiverBridgeSite>();
        private static readonly HashSet<string> PendingBuilt = new HashSet<string>();

        [SerializeField] private string crossingId = "C1";
        [SerializeField] private Material deckMaterial;
        [SerializeField] private Material railMaterial;

        private CrossingInfo _crossing;
        private GameObject _deck;
        private GameObject _marker;
        private GameplayHudController _hud;
        private GameManager _gm;

        public static event Action<RiverBridgeSite> OnBridgeBuilt;

        public string CrossingId => crossingId;
        public CrossingInfo Crossing => _crossing ?? (_crossing = WorldBiomeMap.FindCrossing(crossingId));
        public bool IsBuilt { get; private set; }

        private static WorldBridgeParams Costs => WorldBiomeConfigSO.Active.bridge;

        public string InteractionPrompt
        {
            get
            {
                if (IsBuilt || Crossing == null)
                {
                    return string.Empty;
                }

                WorldBridgeParams c = Costs;
                return "[E] Build " + Crossing.Name + " bridge (" + c.woodCost + " planks + " + c.stoneCost + " stone)";
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            return !IsBuilt && Crossing != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor))
            {
                return;
            }

            WorldBridgeParams c = Costs;
            if (_gm == null)
            {
                _gm = FindFirstObjectByType<GameManager>();
            }

            if (_gm == null)
            {
                Notify("Bridge building needs the economy to be running.");
                return;
            }

            double wood = _gm.GetResource(c.woodResourceId);
            double stone = _gm.GetResource(c.stoneResourceId);
            if (wood < c.woodCost || stone < c.stoneCost)
            {
                Notify("Need " + c.woodCost + " planks and " + c.stoneCost + " stone (have " + (int)wood + " / " + (int)stone + ").");
                return;
            }

            if (!_gm.TryConsumeResource(c.woodResourceId, c.woodCost))
            {
                return;
            }

            if (!_gm.TryConsumeResource(c.stoneResourceId, c.stoneCost))
            {
                _gm.AddResource(c.woodResourceId, c.woodCost);
                return;
            }

            Build();
            Notify(Crossing.Name + " bridge built - crossing speed boosted.");
        }

        /// <summary>Builds the deck without charging resources (loading a save, cheats, tests).</summary>
        public void Build()
        {
            if (IsBuilt || Crossing == null)
            {
                return;
            }

            IsBuilt = true;
            SpawnDeck();
            if (_marker != null)
            {
                _marker.SetActive(false);
            }

            OnBridgeBuilt?.Invoke(this);
        }

        // ---------------------------------------------------------------- static helpers

        public static string ExportState()
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < Sites.Count; i++)
            {
                if (Sites[i] != null && Sites[i].IsBuilt)
                {
                    ids.Add(Sites[i].crossingId);
                }
            }

            foreach (string pending in PendingBuilt)
            {
                if (!ids.Contains(pending))
                {
                    ids.Add(pending);
                }
            }

            ids.Sort(StringComparer.Ordinal);
            return string.Join(",", ids);
        }

        public static void ResetAll()
        {
            PendingBuilt.Clear();
            for (int i = 0; i < Sites.Count; i++)
            {
                RiverBridgeSite site = Sites[i];
                if (site == null)
                {
                    continue;
                }

                if (site.IsBuilt)
                {
                    WorldTerrainQuery.UnregisterBridge(site.crossingId);
                }

                site.IsBuilt = false;
                if (site._deck != null)
                {
                    Destroy(site._deck);
                    site._deck = null;
                }

                if (site._marker != null)
                {
                    site._marker.SetActive(true);
                }
            }
        }

        public static void ImportState(string csv)
        {
            ResetAll();
            if (string.IsNullOrEmpty(csv))
            {
                return;
            }

            string[] ids = csv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < ids.Length; i++)
            {
                PendingBuilt.Add(ids[i].Trim());
            }

            for (int i = 0; i < Sites.Count; i++)
            {
                if (Sites[i] != null)
                {
                    Sites[i].ApplyPending();
                }
            }
        }

        public static RiverBridgeSite Find(string id)
        {
            for (int i = 0; i < Sites.Count; i++)
            {
                if (Sites[i] != null && Sites[i].crossingId == id)
                {
                    return Sites[i];
                }
            }

            return null;
        }

        /// <summary>Creates a site GameObject (interaction trigger boxes on both banks) for a crossing.</summary>
        public static RiverBridgeSite CreateSite(Transform parent, CrossingInfo crossing, Material deckMat = null, Material railMat = null)
        {
            GameObject go = new GameObject("BridgeSite_" + crossing.Id);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(crossing.Position.x, crossing.DeckY, crossing.Position.y);
            RiverBridgeSite site = go.AddComponent<RiverBridgeSite>();
            site.crossingId = crossing.Id;
            site._crossing = crossing;
            site.deckMaterial = deckMat;
            site.railMaterial = railMat;
            site.BuildMarkers();
            go.SetActive(true);
            return site;
        }

        /// <summary>Creates one site per crossing (C1..C4) under the parent.</summary>
        public static List<RiverBridgeSite> CreateAll(Transform parent, Material deckMat = null, Material railMat = null)
        {
            List<RiverBridgeSite> result = new List<RiverBridgeSite>();
            IReadOnlyList<CrossingInfo> crossings = WorldBiomeMap.Crossings;
            for (int i = 0; i < crossings.Count; i++)
            {
                result.Add(CreateSite(parent, crossings[i], deckMat, railMat));
            }

            return result;
        }

        // ---------------------------------------------------------------- lifecycle

        private void Awake()
        {
            if (!Sites.Contains(this))
            {
                Sites.Add(this);
            }

            if (_crossing == null)
            {
                _crossing = WorldBiomeMap.FindCrossing(crossingId);
            }

            if (_marker == null)
            {
                BuildMarkers();
            }
        }

        private void Start()
        {
            ApplyPending();
        }

        private void OnDestroy()
        {
            Sites.Remove(this);
            if (IsBuilt)
            {
                WorldTerrainQuery.UnregisterBridge(crossingId);
            }
        }

        private void ApplyPending()
        {
            if (!IsBuilt && PendingBuilt.Contains(crossingId))
            {
                Build();
            }
        }

        private void Notify(string message)
        {
            if (_hud == null)
            {
                _hud = FindFirstObjectByType<GameplayHudController>();
            }

            if (_hud != null)
            {
                _hud.ShowNotice(message);
            }
        }

        // ---------------------------------------------------------------- geometry

        private Vector3 BridgeAxis()
        {
            Vector2 t = Crossing.Tangent;
            return new Vector3(-t.y, 0f, t.x).normalized;
        }

        private void BuildMarkers()
        {
            if (Crossing == null)
            {
                return;
            }

            Transform existing = transform.Find("BankMarkers");
            if (existing != null)
            {
                _marker = existing.gameObject;
                return;
            }

            _marker = new GameObject("BankMarkers");
            _marker.transform.SetParent(transform, false);
            Vector3 axis = BridgeAxis();
            float offset = Crossing.RiverHalfWidth + 2.6f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 xz = Crossing.Position + new Vector2(axis.x, axis.z) * (offset * side);
                float ground = WorldBiomeMap.SampleHeightMeters(xz.x, xz.y);
                GameObject bank = new GameObject(side < 0 ? "BankA" : "BankB");
                bank.transform.SetParent(_marker.transform, false);
                bank.transform.position = new Vector3(xz.x, ground + 1.2f, xz.y);
                BoxCollider box = bank.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(4.5f, 2.6f, 4.5f);

                GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "SitePost";
                DestroyCollider(post);
                post.transform.SetParent(bank.transform, false);
                post.transform.localPosition = new Vector3(0f, -0.2f, 0f);
                post.transform.localScale = new Vector3(0.22f, 2.2f, 0.22f);
                ApplyMaterial(post, RailMaterial());

                GameObject sign = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sign.name = "SiteSign";
                DestroyCollider(sign);
                sign.transform.SetParent(bank.transform, false);
                sign.transform.localPosition = new Vector3(0f, 0.7f, 0f);
                sign.transform.localScale = new Vector3(1.1f, 0.5f, 0.1f);
                ApplyMaterial(sign, DeckMaterial());
            }
        }

        private void SpawnDeck()
        {
            CrossingInfo c = Crossing;
            Vector3 axis = BridgeAxis();
            float length = c.SpanCount * c.SpanLength;
            Vector3 center = new Vector3(c.Position.x, c.DeckY, c.Position.y);

            string riverName = WorldBiomeMap.Rivers[c.RiverIndex].Name.Replace(" ", string.Empty);
            _deck = new GameObject(riverName + "Bridge_" + c.Id);
            _deck.transform.SetParent(transform, false);
            _deck.transform.position = center;
            _deck.transform.rotation = Quaternion.LookRotation(axis, Vector3.up);

            GameObject collider = new GameObject("DeckCollider");
            collider.transform.SetParent(_deck.transform, false);
            collider.transform.localPosition = new Vector3(0f, -0.25f, 0f);
            BoxCollider box = collider.AddComponent<BoxCollider>();
            box.size = new Vector3(c.DeckWidth, 0.5f, length + 1.5f);

            Material wood = DeckMaterial();
            Material rail = RailMaterial();
            for (int i = 0; i < c.SpanCount; i++)
            {
                float z = -length * 0.5f + c.SpanLength * (i + 0.5f);
                Visual("Span" + i, PrimitiveType.Cube, new Vector3(0f, -0.15f, z), new Vector3(c.DeckWidth, 0.3f, c.SpanLength - 0.15f), wood);
                for (int r = -1; r <= 1; r += 2)
                {
                    Visual("Rail" + i + (r < 0 ? "L" : "R"), PrimitiveType.Cube,
                        new Vector3(r * (c.DeckWidth * 0.5f - 0.12f), 0.55f, z), new Vector3(0.14f, 0.12f, c.SpanLength - 0.3f), rail);
                    Visual("Post" + i + (r < 0 ? "L" : "R"), PrimitiveType.Cube,
                        new Vector3(r * (c.DeckWidth * 0.5f - 0.12f), 0.25f, z - c.SpanLength * 0.5f + 0.2f), new Vector3(0.2f, 0.9f, 0.2f), rail);
                }

                float pierHeight = Mathf.Max(0.5f, c.DeckY - c.BedY + 0.3f);
                Visual("Pier" + i, PrimitiveType.Cube,
                    new Vector3(0f, -0.3f - pierHeight * 0.5f, z + c.SpanLength * 0.5f - 0.1f), new Vector3(c.DeckWidth - 0.6f, pierHeight, 0.5f), rail);
            }

            float halfWidth = c.DeckWidth * 0.5f;
            WorldTerrainQuery.RegisterBridge(c.Id, center, _deck.transform.eulerAngles.y, halfWidth, length * 0.5f + 0.75f, c.DeckY);
        }

        private GameObject Visual(string name, PrimitiveType type, Vector3 localPos, Vector3 scale, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            DestroyCollider(go);
            go.transform.SetParent(_deck.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            ApplyMaterial(go, material);
            return go;
        }

        private static void DestroyCollider(GameObject go)
        {
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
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

        private static void ApplyMaterial(GameObject go, Material material)
        {
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && material != null)
            {
                r.sharedMaterial = material;
            }
        }

        private static Material _fallbackWood;
        private static Material _fallbackRail;

        private Material DeckMaterial()
        {
            return deckMaterial != null ? deckMaterial : FallbackMaterial(ref _fallbackWood, "BridgeWood (runtime)", new Color(0.52f, 0.37f, 0.22f));
        }

        private Material RailMaterial()
        {
            return railMaterial != null ? railMaterial : FallbackMaterial(ref _fallbackRail, "BridgeRail (runtime)", new Color(0.36f, 0.25f, 0.15f));
        }

        private static Material FallbackMaterial(ref Material cache, string name, Color color)
        {
            if (cache != null)
            {
                return cache;
            }

            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            if (shader == null)
            {
                return null;
            }

            cache = new Material(shader) { name = name, color = color };
            return cache;
        }
    }
}
