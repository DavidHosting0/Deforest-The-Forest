using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Detaches mudguard / fender / dirt-shield geometry from spinning wheel transforms.
    /// Handles both named child transforms and disconnected mesh islands baked into Wheel_*_Geo
    /// (Tripo often merges a rectangular mudflap into the tire mesh).
    /// </summary>
    public static class VehicleWheelMudguardDetacher
    {
        private static readonly string[] WheelNames =
        {
            "Wheel_FL", "Wheel_FR",
            "Wheel_RL", "Wheel_RR",
            "Wheel_RL2", "Wheel_RR2",
            "Wheel_RL3", "Wheel_RR3",
            "Wheel_RL4", "Wheel_RR4",
            "Wheel_RL5", "Wheel_RR5"
        };

        private static readonly string[] StableParentNames =
        {
            "Chassis", "Body", "Cab", "VisualRoot", "Model"
        };

        public static int DetachAll(Transform vehicleRoot, List<string> report = null)
        {
            if (vehicleRoot == null)
            {
                return 0;
            }

            Transform stableRoot = FindStableParent(vehicleRoot);
            int moved = 0;

            // Pass 1: named mudguard / shield transforms anywhere under a wheel or its Geo.
            Transform[] all = vehicleRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null || t.parent == null)
                {
                    continue;
                }

                if (!IsUnderWheelSpinHierarchy(t, out Transform wheelBone))
                {
                    continue;
                }

                if (IsTireOrHubName(t.name, wheelBone != null ? wheelBone.name : t.parent.name)
                    && !LooksLikeMudguardOrShield(t.name))
                {
                    continue;
                }

                bool namedGuard = LooksLikeMudguardOrShield(t.name);
                bool meshChild = t.GetComponent<MeshFilter>() != null || t.GetComponent<Renderer>() != null;
                if (!namedGuard && !meshChild)
                {
                    continue;
                }

                // Keep the primary Wheel_*_Geo tire host; only peel off extras / named guards.
                if (!namedGuard && IsPrimaryWheelGeo(t, wheelBone))
                {
                    continue;
                }

                Transform dest = ResolveStableForWheel(wheelBone, stableRoot);
                if (t.parent == dest)
                {
                    continue;
                }

                string from = t.parent.name + "/" + t.name;
                t.SetParent(dest, true);
                moved++;
                report?.Add($"reparent {from} -> {dest.name}");
            }

            // Pass 2: split disconnected mudflap islands out of Wheel_* / Wheel_*_Geo meshes.
            for (int w = 0; w < WheelNames.Length; w++)
            {
                Transform wheel = FindDeep(vehicleRoot, WheelNames[w]);
                if (wheel == null)
                {
                    continue;
                }

                Transform meshHost = ResolveMeshHost(wheel);
                if (meshHost == null)
                {
                    continue;
                }

                MeshFilter mf = meshHost.GetComponent<MeshFilter>();
                MeshRenderer mr = meshHost.GetComponent<MeshRenderer>();
                if (mf == null || mf.sharedMesh == null || mr == null)
                {
                    continue;
                }

                int split = SplitMudguardIslands(meshHost, mf, mr, ResolveStableForWheel(wheel, stableRoot), report);
                moved += split;
            }

            return moved;
        }

        private static int SplitMudguardIslands(
            Transform meshHost,
            MeshFilter mf,
            MeshRenderer mr,
            Transform stableParent,
            List<string> report)
        {
            Mesh src = mf.sharedMesh;
            if (src == null || src.vertexCount < 12 || src.triangles == null || src.triangles.Length < 36)
            {
                return 0;
            }

            if (!src.isReadable)
            {
                report?.Add($"skip-unreadable {meshHost.name}/{src.name}");
                return 0;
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
                int a = tris[i];
                int b = tris[i + 1];
                int c = tris[i + 2];
                Union(parent, a, b);
                Union(parent, a, c);
            }

            Dictionary<int, int> rootToComp = new Dictionary<int, int>(16);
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
                return 0;
            }

            int[] triCount = new int[compCount];
            Vector3[] sum = new Vector3[compCount];
            int[] vertTally = new int[compCount];
            bool[] seenVert = new bool[vertCount];
            for (int i = 0; i < tris.Length; i += 3)
            {
                int comp = vertComp[tris[i]];
                triCount[comp]++;
            }

            for (int i = 0; i < vertCount; i++)
            {
                int comp = vertComp[i];
                if (seenVert[i])
                {
                    continue;
                }

                // Count unique verts per component via first visit.
                seenVert[i] = true;
                sum[comp] += verts[i];
                vertTally[comp]++;
            }

            int tireComp = 0;
            int bestTris = -1;
            for (int c = 0; c < compCount; c++)
            {
                if (triCount[c] > bestTris)
                {
                    bestTris = triCount[c];
                    tireComp = c;
                }
            }

            Bounds tireBounds = ComponentBounds(verts, vertComp, tireComp);
            Vector3 axle = tireBounds.center;
            int moved = 0;

            for (int c = 0; c < compCount; c++)
            {
                if (c == tireComp || triCount[c] < 2)
                {
                    continue;
                }

                Bounds b = ComponentBounds(verts, vertComp, c);
                // Mudflaps / dirt shields are smaller islands, typically hanging below the axle.
                bool smaller = triCount[c] < bestTris * 0.55f;
                bool hangsBelow = b.center.y < axle.y - tireBounds.extents.y * 0.15f;
                bool offsetBeside = Mathf.Abs(b.center.z - axle.z) > tireBounds.extents.z * 0.35f
                                    || Mathf.Abs(b.center.x - axle.x) > tireBounds.extents.x * 0.55f;
                if (!(smaller && (hangsBelow || offsetBeside || triCount[c] < bestTris * 0.25f)))
                {
                    continue;
                }

                Mesh island = BuildSubmesh(src, vertComp, c);
                if (island == null || island.vertexCount < 3)
                {
                    continue;
                }

                GameObject go = new GameObject(meshHost.name + "_Mudguard_" + c);
                // Inherit the tire host's local pose first, then reparent world-stable so spin no longer carries it.
                Transform poseParent = meshHost.parent != null ? meshHost.parent : stableParent;
                go.transform.SetParent(poseParent, false);
                go.transform.localPosition = meshHost.localPosition;
                go.transform.localRotation = meshHost.localRotation;
                go.transform.localScale = meshHost.localScale;
                go.transform.SetParent(stableParent, true);

                MeshFilter nmf = go.AddComponent<MeshFilter>();
                nmf.sharedMesh = island;
                MeshRenderer nmr = go.AddComponent<MeshRenderer>();
                nmr.sharedMaterials = mr.sharedMaterials;
                nmr.shadowCastingMode = mr.shadowCastingMode;
                nmr.receiveShadows = mr.receiveShadows;

                moved++;
                report?.Add($"split-island {meshHost.name} comp={c} tris={triCount[c]} -> {stableParent.name}/{go.name}");
            }

            if (moved > 0)
            {
                Mesh tireOnly = BuildSubmesh(src, vertComp, tireComp);
                if (tireOnly != null)
                {
                    tireOnly.name = src.name + "_TireOnly";
                    mf.sharedMesh = tireOnly;
                    report?.Add($"tire-mesh {meshHost.name} tris={triCount[tireComp]} (mudguards peeled)");
                }
            }

            return moved;
        }

        private static Mesh BuildSubmesh(Mesh src, int[] vertComp, int keepComp)
        {
            Vector3[] srcV = src.vertices;
            Vector3[] srcN = src.normals;
            Vector2[] srcUv = src.uv;
            Vector4[] srcT = src.tangents;
            Color[] srcC = src.colors;
            int[] srcTris = src.triangles;

            List<Vector3> v = new List<Vector3>(srcV.Length / 2);
            List<Vector3> n = new List<Vector3>(srcV.Length / 2);
            List<Vector2> uv = new List<Vector2>(srcV.Length / 2);
            List<Vector4> tan = new List<Vector4>(srcV.Length / 2);
            List<Color> col = new List<Color>(srcV.Length / 2);
            List<int> tris = new List<int>(srcTris.Length / 2);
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
                if (vertComp[a] != keepComp)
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

            Mesh mesh = new Mesh { name = src.name + "_part" };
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

        private static Transform ResolveMeshHost(Transform wheel)
        {
            Transform geo = wheel.Find(wheel.name + "_Geo");
            if (geo != null && geo.GetComponent<MeshFilter>() != null)
            {
                return geo;
            }

            if (wheel.GetComponent<MeshFilter>() != null)
            {
                return wheel;
            }

            for (int i = 0; i < wheel.childCount; i++)
            {
                Transform c = wheel.GetChild(i);
                if (c.GetComponent<MeshFilter>() != null && !LooksLikeMudguardOrShield(c.name))
                {
                    return c;
                }
            }

            MeshFilter any = wheel.GetComponentInChildren<MeshFilter>(true);
            return any != null ? any.transform : null;
        }

        private static bool IsUnderWheelSpinHierarchy(Transform t, out Transform wheelBone)
        {
            wheelBone = null;
            Transform p = t;
            while (p != null)
            {
                for (int i = 0; i < WheelNames.Length; i++)
                {
                    if (p.name == WheelNames[i])
                    {
                        wheelBone = p;
                        return t != p; // only descendants, not the bone itself
                    }
                }

                if (p.name.EndsWith("_Geo", System.StringComparison.Ordinal)
                    && p.name.StartsWith("Wheel_", System.StringComparison.Ordinal))
                {
                    // Descendant of a Geo under a wheel — keep walking for bone name.
                }

                p = p.parent;
            }

            return false;
        }

        private static bool IsPrimaryWheelGeo(Transform t, Transform wheelBone)
        {
            if (wheelBone == null)
            {
                return false;
            }

            return t.name == wheelBone.name + "_Geo" || t.name == "Wheel_Geo";
        }

        private static Transform ResolveStableForWheel(Transform wheelBone, Transform fallback)
        {
            if (wheelBone != null)
            {
                // Prefer WheelPivot parent so front mudguards still steer with the knuckle,
                // but never parent onto the spinning Wheel_* bone itself.
                Transform pivot = wheelBone.parent;
                if (pivot != null && pivot.name.StartsWith("WheelPivot_", System.StringComparison.Ordinal))
                {
                    return pivot;
                }

                if (pivot != null && pivot != wheelBone)
                {
                    return pivot;
                }
            }

            return fallback;
        }

        private static Transform FindStableParent(Transform root)
        {
            for (int i = 0; i < StableParentNames.Length; i++)
            {
                Transform t = FindDeep(root, StableParentNames[i]);
                if (t != null)
                {
                    return t;
                }
            }

            return root;
        }

        private static bool IsTireOrHubName(string childName, string wheelName)
        {
            if (string.IsNullOrEmpty(childName))
            {
                return false;
            }

            if (childName == wheelName + "_Geo" || childName == "Wheel_Geo" || childName.EndsWith("_Geo"))
            {
                return !LooksLikeMudguardOrShield(childName);
            }

            if (childName.EndsWith("_Tire") || childName.EndsWith("_Hub") || childName.EndsWith("_Rim")
                || childName.EndsWith("_Tire_Mesh") || childName.EndsWith("_Hub_Mesh"))
            {
                return !LooksLikeMudguardOrShield(childName);
            }

            string n = childName.ToLowerInvariant();
            return n.Contains("tire") || n.Contains("tyre") || n.Contains("rim") || n.Contains("hub");
        }

        public static bool LooksLikeMudguardOrShield(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            string n = name.ToLowerInvariant();
            return n.Contains("mud")
                   || n.Contains("fender")
                   || n.Contains("guard")
                   || n.Contains("shield")
                   || n.Contains("dirt")
                   || n.Contains("dreck")
                   || n.Contains("kot")
                   || n.Contains("schutz")
                   || n.Contains("flap")
                   || n.Contains("radkasten")
                   || n.Contains("radhaus")
                   || n.Contains("wheelarch")
                   || n.Contains("wheel_arch")
                   || (n.Contains("arch") && (n.Contains("wheel") || n.Contains("tire")))
                   || n.Contains("cover");
        }

        private static Transform FindDeep(Transform root, string exactName)
        {
            if (root.name == exactName)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), exactName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
