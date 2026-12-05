using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Machines;
using DeforestTheForest.TreesAndLogs;
using DeforestTheForest.Vehicles.Modules;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Drives bed cargo visuals (baked Tripo logs in <c>Hardware_Geo</c>, peeled chip mounds, named
    /// CargoLoad nodes) from the real module fill amount. Empty vehicles hide bed cargo; bulk cargo
    /// scales fill height by <see cref="IVehicleFunctionModule.CargoFill01"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleCargoBedVisual : MonoBehaviour
    {
        private const float EmptyEpsilon = 0.001f;
        private const float RefreshInterval = 0.12f;

        private static readonly string[] NamedCargoRoots =
        {
            "CargoLoad", "CargoLogs", "CargoChips", "BedCargo", "LoadVisual",
            "CargoFill", "ChipFill", "ChipPile", "LogLoad", "Späne", "Spane", "Chips", "Logs"
        };

        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private bool peelBodyCargoIslands = true;

        private readonly List<Transform> _toggleRoots = new List<Transform>(8);
        private readonly List<Transform> _scaleRoots = new List<Transform>(4);
        private readonly List<Vector3> _scaleBases = new List<Vector3>(4);

        private VehicleAgent _agent;
        private IVehicleFunctionModule[] _modules;
        private Transform _peeledRoot;
        private float _refreshTimer;
        private bool _bound;
        private VisualMode _mode = VisualMode.Toggle;

        private enum VisualMode
        {
            Toggle,
            BulkScale
        }

        private void Awake()
        {
            EnsureBound();
            if (_agent != null)
            {
                _agent.OnCargoChanged += OnAgentCargoChanged;
            }

            RefreshVisuals();
        }

        private void OnEnable()
        {
            EnsureBound();
            RefreshVisuals();
        }

        private void OnDestroy()
        {
            if (_agent != null)
            {
                _agent.OnCargoChanged -= OnAgentCargoChanged;
            }
        }

        private void LateUpdate()
        {
            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f)
            {
                return;
            }

            _refreshTimer = RefreshInterval;
            RefreshVisuals();
        }

        /// <summary>Forces an immediate sync (call after load/unload).</summary>
        public void ForceRefresh()
        {
            EnsureBound();
            RefreshVisuals();
        }

        private void OnAgentCargoChanged(int _)
        {
            RefreshVisuals();
        }

        private void EnsureBound()
        {
            if (_bound)
            {
                return;
            }

            _bound = true;
            _agent = GetComponent<VehicleAgent>();
            _modules = GetComponents<IVehicleFunctionModule>();
            ResolveCargoAnchor();
            _mode = ResolveMode();
            CollectNamedCargoRoots();
            CollectHardwareCargo();
            if (peelBodyCargoIslands)
            {
                PeelBakedCargoIslands();
            }

            if (_mode == VisualMode.BulkScale && _toggleRoots.Count == 0)
            {
                EnsureProceduralChipMound();
            }

            // Start empty until the first fill sample — Tripo meshes ship with cargo painted on.
            ApplyVisibility(0f, hasPhysicalLogs: false);
        }

        private void EnsureProceduralChipMound()
        {
            EnsurePeeledRoot();
            Transform existing = _peeledRoot.Find("ChipMoundProxy");
            if (existing != null)
            {
                RegisterToggle(existing);
                RegisterScale(existing);
                return;
            }

            GameObject mound = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mound.name = "ChipMoundProxy";
            Collider col = mound.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            mound.transform.SetParent(_peeledRoot, false);
            Vector3 local = cargoAnchor != null
                ? transform.InverseTransformPoint(cargoAnchor.position)
                : new Vector3(0f, 1.6f, -1.4f);
            mound.transform.localPosition = local + Vector3.up * 0.15f;
            mound.transform.localRotation = Quaternion.identity;
            mound.transform.localScale = new Vector3(1.55f, 0.72f, 1.9f);

            MeshRenderer mr = mound.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                // Match wood-chip albedo without depending on an authored chip material.
                Color chip = new Color(0.72f, 0.55f, 0.32f, 1f);
                Material mat = mr.sharedMaterial != null ? new Material(mr.sharedMaterial) : new Material(Shader.Find("Standard"));
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", chip);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", chip);
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }

            RegisterToggle(mound.transform);
            RegisterScale(mound.transform);
        }

        private VisualMode ResolveMode()
        {
            if (_modules == null)
            {
                return VisualMode.Toggle;
            }

            for (int i = 0; i < _modules.Length; i++)
            {
                IVehicleFunctionModule module = _modules[i];
                if (module == null)
                {
                    continue;
                }

                if (module is MobileChipperModule || module is BiomassBulkModule ||
                    module.FunctionType == VehicleFunctionType.MobileChipper ||
                    module.FunctionType == VehicleFunctionType.BiomassBulk)
                {
                    return VisualMode.BulkScale;
                }
            }

            return VisualMode.Toggle;
        }

        private void ResolveCargoAnchor()
        {
            if (cargoAnchor != null)
            {
                return;
            }

            cargoAnchor = transform.Find("CargoAnchor");
            if (cargoAnchor == null)
            {
                Transform vis = transform.Find("VisualRoot") ?? transform.Find("Model");
                if (vis != null)
                {
                    cargoAnchor = vis.Find("CargoAnchor");
                }
            }
        }

        private void CollectNamedCargoRoots()
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t == transform)
                {
                    continue;
                }

                if (!LooksLikeNamedCargo(t.name))
                {
                    continue;
                }

                RegisterToggle(t);
                if (_mode == VisualMode.BulkScale)
                {
                    RegisterScale(t);
                }
            }
        }

        private static bool LooksLikeNamedCargo(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            for (int i = 0; i < NamedCargoRoots.Length; i++)
            {
                if (name.IndexOf(NamedCargoRoots[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private void CollectHardwareCargo()
        {
            // Blender vehicle rig packs baked bed logs into Hardware_Geo (stakes stay on Body_Geo).
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null)
                {
                    continue;
                }

                if (!string.Equals(t.name, "Hardware_Geo", StringComparison.Ordinal) &&
                    !string.Equals(t.name, "Hardware", StringComparison.Ordinal))
                {
                    continue;
                }

                RegisterToggle(t);
                if (_mode == VisualMode.BulkScale)
                {
                    RegisterScale(t);
                }
            }
        }

        private void PeelBakedCargoIslands()
        {
            if (_mode == VisualMode.Toggle && HasHardwareToggle())
            {
                // Log haulers already expose Hardware_Geo as the cargo mesh.
                return;
            }

            MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null || mf.transform == null)
                {
                    continue;
                }

                string n = mf.gameObject.name;
                bool tipper = n.IndexOf("TipperBed", StringComparison.OrdinalIgnoreCase) >= 0;
                bool body = string.Equals(n, "Body_Geo", StringComparison.Ordinal) ||
                            string.Equals(n, "Body", StringComparison.Ordinal);
                if (!tipper && !body)
                {
                    continue;
                }

                // Never peel the chassis body for pure log haulers that already have Hardware_Geo.
                if (body && _mode == VisualMode.Toggle)
                {
                    continue;
                }

                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null)
                {
                    continue;
                }

                CargoKind kind = tipper || _mode == VisualMode.BulkScale ? CargoKind.Bulk : CargoKind.Auto;
                PeelCargoFromMesh(mf, mr, kind);
            }
        }

        private bool HasHardwareToggle()
        {
            for (int i = 0; i < _toggleRoots.Count; i++)
            {
                Transform t = _toggleRoots[i];
                if (t != null && t.name.IndexOf("Hardware", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private enum CargoKind
        {
            Auto,
            Logs,
            Bulk
        }

        private void PeelCargoFromMesh(MeshFilter mf, MeshRenderer mr, CargoKind prefer)
        {
            Mesh src = mf.sharedMesh;
            if (src == null || !src.isReadable || src.vertexCount < 24 || src.triangles == null || src.triangles.Length < 72)
            {
                return;
            }

            Vector3[] verts = src.vertices;
            int[] tris = src.triangles;
            int vertCount = verts.Length;
            int[] parent = new int[vertCount];
            for (int i = 0; i < vertCount; i++)
            {
                parent[i] = i;
            }

            for (int i = 0; i < tris.Length; i += 3)
            {
                Union(parent, tris[i], tris[i + 1]);
                Union(parent, tris[i], tris[i + 2]);
            }

            Dictionary<int, int> rootToComp = new Dictionary<int, int>(32);
            int[] vertComp = new int[vertCount];
            int compCount = 0;
            for (int i = 0; i < vertCount; i++)
            {
                int r = Find(parent, i);
                if (!rootToComp.TryGetValue(r, out int comp))
                {
                    comp = compCount++;
                    rootToComp[r] = comp;
                }

                vertComp[i] = comp;
            }

            if (compCount <= 1)
            {
                return;
            }

            int[] triCount = new int[compCount];
            for (int i = 0; i < tris.Length; i += 3)
            {
                triCount[vertComp[tris[i]]]++;
            }

            int largest = 0;
            int bestTris = -1;
            for (int c = 0; c < compCount; c++)
            {
                if (triCount[c] > bestTris)
                {
                    bestTris = triCount[c];
                    largest = c;
                }
            }

            Bounds meshBounds = src.bounds;
            Vector3 cargoLocal = ResolveCargoLocalPoint(mf.transform);
            List<int> cargoComps = new List<int>(16);
            for (int c = 0; c < compCount; c++)
            {
                if (c == largest || triCount[c] < 4)
                {
                    continue;
                }

                Bounds b = ComponentBounds(verts, vertComp, c);
                if (IsCargoIsland(b, meshBounds, cargoLocal, prefer, triCount[c], bestTris))
                {
                    cargoComps.Add(c);
                }
            }

            if (cargoComps.Count == 0)
            {
                return;
            }

            EnsurePeeledRoot();
            HashSet<int> cargoSet = new HashSet<int>(cargoComps);
            Mesh cargoMesh = BuildCombinedSubmesh(src, vertComp, cargoSet);
            Mesh remainMesh = BuildCombinedSubmesh(src, vertComp, null, exclude: cargoSet);
            if (cargoMesh == null)
            {
                return;
            }

            GameObject go = new GameObject(mf.gameObject.name + "_CargoLoad");
            go.transform.SetParent(mf.transform.parent != null ? mf.transform.parent : transform, false);
            go.transform.localPosition = mf.transform.localPosition;
            go.transform.localRotation = mf.transform.localRotation;
            go.transform.localScale = mf.transform.localScale;
            go.transform.SetParent(_peeledRoot, true);

            MeshFilter nmf = go.AddComponent<MeshFilter>();
            nmf.sharedMesh = cargoMesh;
            MeshRenderer nmr = go.AddComponent<MeshRenderer>();
            nmr.sharedMaterials = mr.sharedMaterials;
            nmr.shadowCastingMode = mr.shadowCastingMode;
            nmr.receiveShadows = mr.receiveShadows;

            RegisterToggle(go.transform);
            if (_mode == VisualMode.BulkScale)
            {
                RegisterScale(go.transform);
            }

            if (remainMesh != null)
            {
                remainMesh.name = src.name + "_EmptyBed";
                mf.sharedMesh = remainMesh;
            }
        }

        private Vector3 ResolveCargoLocalPoint(Transform meshSpace)
        {
            Vector3 world;
            if (cargoAnchor != null)
            {
                world = cargoAnchor.position;
            }
            else if (_agent != null)
            {
                world = _agent.transform.TransformPoint(new Vector3(0f, 1.4f, -1.2f));
            }
            else
            {
                world = transform.TransformPoint(new Vector3(0f, 1.4f, -1.2f));
            }

            return meshSpace.InverseTransformPoint(world);
        }

        private static bool IsCargoIsland(
            Bounds island,
            Bounds meshBounds,
            Vector3 cargoLocal,
            CargoKind prefer,
            int tris,
            int largestTris)
        {
            Vector3 e = island.size;
            Vector3 c = island.center;

            // Reject chassis-sized leftovers.
            if (tris > largestTris * 0.55f)
            {
                return false;
            }

            float dist = Vector3.Distance(c, cargoLocal);
            bool nearCargo = dist < Mathf.Max(3.8f, meshBounds.size.magnitude * 0.35f);
            bool aboveBed = c.y > cargoLocal.y - 0.55f;

            bool logLike = e.z > 1.05f && e.z / Mathf.Max(e.y, 0.01f) > 2.2f && e.y < 1.35f;
            bool moundLike = e.x > 0.55f && e.z > 0.55f && e.y > 0.18f &&
                             Mathf.Max(e.x, e.z) / Mathf.Max(Mathf.Min(e.x, e.z), 0.01f) < 4.5f;
            bool wallLike = Mathf.Min(e.x, e.z) < 0.12f && Mathf.Max(e.x, e.y, e.z) > 0.8f;

            if (wallLike)
            {
                return false;
            }

            if (prefer == CargoKind.Logs || prefer == CargoKind.Auto)
            {
                if (logLike && nearCargo && aboveBed)
                {
                    return true;
                }
            }

            if (prefer == CargoKind.Bulk || prefer == CargoKind.Auto)
            {
                if (moundLike && nearCargo && aboveBed)
                {
                    return true;
                }

                // Tipper / hopper interior scraps: sit inside the bed AABB and aren't the shell.
                if (nearCargo && aboveBed && e.y > 0.2f && e.x > 0.35f && e.z > 0.35f &&
                    tris < largestTris * 0.4f)
                {
                    return true;
                }

                // Aggressive chip peel: Tripo chip piles often shatter into many small islands that
                // fail the mound test individually but still sit in the bunker volume.
                if (prefer == CargoKind.Bulk && nearCargo && aboveBed && !wallLike &&
                    tris >= 4 && tris < largestTris * 0.25f &&
                    c.y > cargoLocal.y - 0.15f &&
                    (e.x > 0.2f || e.z > 0.2f || e.y > 0.15f))
                {
                    return true;
                }
            }

            return false;
        }

        private void EnsurePeeledRoot()
        {
            if (_peeledRoot != null)
            {
                return;
            }

            Transform existing = transform.Find("CargoLoadVisual");
            if (existing != null)
            {
                _peeledRoot = existing;
                return;
            }

            GameObject go = new GameObject("CargoLoadVisual");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            _peeledRoot = go.transform;
        }

        private void RegisterToggle(Transform t)
        {
            if (t == null || _toggleRoots.Contains(t))
            {
                return;
            }

            _toggleRoots.Add(t);
        }

        private void RegisterScale(Transform t)
        {
            if (t == null || _scaleRoots.Contains(t))
            {
                return;
            }

            _scaleRoots.Add(t);
            _scaleBases.Add(t.localScale);
        }

        private void RefreshVisuals()
        {
            float fill = SampleFill01();
            bool physicalLogs = CountPhysicalLogs() > 0;
            ApplyVisibility(fill, physicalLogs);
        }

        private float SampleFill01()
        {
            float fill = 0f;
            if (_modules != null)
            {
                for (int i = 0; i < _modules.Length; i++)
                {
                    if (_modules[i] != null)
                    {
                        fill = Mathf.Max(fill, _modules[i].CargoFill01);
                    }
                }
            }

            if (_agent != null && _agent.CargoCapacity > 0)
            {
                fill = Mathf.Max(fill, Mathf.Clamp01((float)_agent.CargoCount / _agent.CargoCapacity));
            }

            return fill;
        }

        private int CountPhysicalLogs()
        {
            int count = 0;
            Transform root = cargoAnchor != null ? cargoAnchor : transform;
            LogPiece[] logs = root.GetComponentsInChildren<LogPiece>(true);
            for (int i = 0; i < logs.Length; i++)
            {
                if (logs[i] != null && !logs[i].IsSold)
                {
                    count++;
                }
            }

            return count;
        }

        private void ApplyVisibility(float fill01, bool hasPhysicalLogs)
        {
            bool showBaked = fill01 > EmptyEpsilon;
            // Real LogPiece meshes already occupy the bed — hide the baked Tripo stack to avoid doubles.
            if (hasPhysicalLogs && _mode == VisualMode.Toggle)
            {
                showBaked = false;
            }

            for (int i = 0; i < _toggleRoots.Count; i++)
            {
                Transform t = _toggleRoots[i];
                if (t == null)
                {
                    continue;
                }

                if (t.gameObject.activeSelf != showBaked)
                {
                    t.gameObject.SetActive(showBaked);
                }
            }

            for (int i = 0; i < _scaleRoots.Count; i++)
            {
                Transform t = _scaleRoots[i];
                if (t == null)
                {
                    continue;
                }

                Vector3 basis = _scaleBases[i];
                if (!showBaked)
                {
                    t.localScale = basis;
                    continue;
                }

                if (_mode == VisualMode.BulkScale)
                {
                    float y = Mathf.Lerp(0.12f, 1f, Mathf.Clamp01(fill01));
                    t.localScale = new Vector3(basis.x, basis.y * y, basis.z);
                }
                else
                {
                    t.localScale = basis;
                }
            }
        }

        private static Mesh BuildCombinedSubmesh(
            Mesh src,
            int[] vertComp,
            HashSet<int> include,
            HashSet<int> exclude = null)
        {
            Vector3[] srcV = src.vertices;
            Vector3[] srcN = src.normals;
            Vector2[] srcUv = src.uv;
            Vector4[] srcT = src.tangents;
            Color[] srcC = src.colors;
            int[] srcTris = src.triangles;

            List<Vector3> v = new List<Vector3>(srcV.Length / 3);
            List<Vector3> n = new List<Vector3>(srcV.Length / 3);
            List<Vector2> uv = new List<Vector2>(srcV.Length / 3);
            List<Vector4> tan = new List<Vector4>(srcV.Length / 3);
            List<Color> col = new List<Color>(srcV.Length / 3);
            List<int> tris = new List<int>(srcTris.Length / 3);
            int[] map = new int[srcV.Length];
            for (int i = 0; i < map.Length; i++)
            {
                map[i] = -1;
            }

            bool hasN = srcN != null && srcN.Length == srcV.Length;
            bool hasUv = srcUv != null && srcUv.Length == srcV.Length;
            bool hasT = srcT != null && srcT.Length == srcV.Length;
            bool hasC = srcC != null && srcC.Length == srcV.Length;

            for (int i = 0; i < srcTris.Length; i += 3)
            {
                int a = srcTris[i];
                int comp = vertComp[a];
                bool keep;
                if (include != null)
                {
                    keep = include.Contains(comp);
                }
                else
                {
                    keep = exclude == null || !exclude.Contains(comp);
                }

                if (!keep)
                {
                    continue;
                }

                int b = srcTris[i + 1];
                int c = srcTris[i + 2];
                tris.Add(MapVert(a, srcV, srcN, srcUv, srcT, srcC, hasN, hasUv, hasT, hasC, map, v, n, uv, tan, col));
                tris.Add(MapVert(b, srcV, srcN, srcUv, srcT, srcC, hasN, hasUv, hasT, hasC, map, v, n, uv, tan, col));
                tris.Add(MapVert(c, srcV, srcN, srcUv, srcT, srcC, hasN, hasUv, hasT, hasC, map, v, n, uv, tan, col));
            }

            if (tris.Count < 3)
            {
                return null;
            }

            Mesh mesh = new Mesh { name = src.name + (include != null ? "_Cargo" : "_Remain") };
            if (v.Count > 65000)
            {
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            mesh.SetVertices(v);
            if (hasN) mesh.SetNormals(n);
            if (hasUv) mesh.SetUVs(0, uv);
            if (hasT) mesh.SetTangents(tan);
            if (hasC) mesh.SetColors(col);
            mesh.SetTriangles(tris, 0);
            if (!hasN) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int MapVert(
            int idx,
            Vector3[] srcV, Vector3[] srcN, Vector2[] srcUv, Vector4[] srcT, Color[] srcC,
            bool hasN, bool hasUv, bool hasT, bool hasC,
            int[] map, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Vector4> tan, List<Color> col)
        {
            if (map[idx] >= 0)
            {
                return map[idx];
            }

            int ni = v.Count;
            map[idx] = ni;
            v.Add(srcV[idx]);
            if (hasN) n.Add(srcN[idx]);
            if (hasUv) uv.Add(srcUv[idx]);
            if (hasT) tan.Add(srcT[idx]);
            if (hasC) col.Add(srcC[idx]);
            return ni;
        }

        private static Bounds ComponentBounds(Vector3[] verts, int[] vertComp, int comp)
        {
            bool any = false;
            Bounds b = new Bounds();
            for (int i = 0; i < verts.Length; i++)
            {
                if (vertComp[i] != comp)
                {
                    continue;
                }

                if (!any)
                {
                    b = new Bounds(verts[i], Vector3.zero);
                    any = true;
                }
                else
                {
                    b.Encapsulate(verts[i]);
                }
            }

            return b;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }
    }
}
