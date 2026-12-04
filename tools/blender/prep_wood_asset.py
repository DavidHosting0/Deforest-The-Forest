"""Blender post-process for the Wood & Tree Economy log models (LogTrunk_<Species> / LogPiece_<Species>).

Takes one Tripo Smart Mesh GLB (already meshopt-decompressed, see below) and produces a game-ready asset folder:

    <root>/<Asset>/<Asset>.fbx                       exact metres, log along +Z, pivot = bottom of the log
    <root>/<Asset>/Variants/<Asset>_LOD1.fbx         same UVs / slots, ~30% of the triangles
    <root>/<Asset>/Textures/<Asset>_basecolor.png    bark atlas (top 75%) + procedural cut-end ring discs (bottom strip)
    <root>/<Asset>/Textures/<Asset>_Debarked_basecolor.png   same UV layout, gradient-mapped to the debarked wood palette
    <root>/<Asset>/<Asset>_collider.json             capsule along +Z, read by WoodAssetBuilder
    <root>/<Asset>/<Asset>.asset.json                Tripo provenance
    <root>/<Asset>/Source/<Asset>.glb                the decompressed Tripo GLB that was processed

What the pass does (all numbers are metres):
  1. PCA the mesh onto the Y axis, butt (thicker) end at -Y.
  2. Make the cross-section circular and straight: per-slab ellipse fit, re-centred on the axis.
  3. Scale to the catalog diameter D and stretch the length to the catalog length L. Branch stubs are kept at
     their original proportions (the stretch is applied between them) so they do not get long and thin.
  4. Flatten both end caps onto exact planes at y = +-L/2, dissolve coplanar faces, decimate into the poly budget.
  5. Material slot 0 = Bark, slot 1 = CutEnds (both end caps). Cap UVs are replanar-mapped onto crisp procedural
     ring discs that live in a strip along the bottom of the atlas, so the runtime debark only has to swap slot 0.
  6. Sharp edges above --sharp-angle, export FBX with Unity axes (Blender Y -> Unity Z, Blender Z -> Unity Y).

Run (Blender 4.x, headless):

    npx -y @gltf-transform/cli copy tripo_raw.glb tripo_decompressed.glb      # Tripo GLBs use EXT_meshopt_compression
    blender -b -P tools/blender/prep_wood_asset.py -- \\
        --kind trunk --species Softwood --glb tripo_decompressed.glb \\
        --root Assets/_Project/Art/Models/Environment/Wood \\
        --task-id <tripo task> --model-id <tripo model> --prompt "<text>" --ref-name Trunk_Softwood

The species table below mirrors WoodSpeciesCatalog.cs (length, piece length, diameter) plus the palette used to
paint the cut ends and the debarked texture.
"""
import argparse
import datetime
import hashlib
import json
import math
import os
import shutil
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix

SPECIES = {
    "CharredDead": dict(L=6.0, P=1.5, D=0.34, bark=0x262322, deb=0x6A635D, sap=0x8E8479, heart=0x4C423B, ring=0x342E2A),
    "Softwood": dict(L=7.2, P=1.8, D=0.40, bark=0x7B5436, deb=0xE2C69B, sap=0xE9CFA6, heart=0xC89D6C, ring=0x9B6E43),
    "ResinTree": dict(L=9.5, P=1.9, D=0.48, bark=0x8A4E2B, deb=0xDCA964, sap=0xF1D18A, heart=0xC9823C, ring=0x9A5622),
    "Hardwood": dict(L=10.0, P=2.0, D=0.56, bark=0x5C493A, deb=0xB98B57, sap=0xD4B483, heart=0x9C6D3F, ring=0x6E4826),
    "SwampCypress": dict(L=10.5, P=2.1, D=0.60, bark=0x463E34, deb=0xA66F52, sap=0xC9A482, heart=0x8A523B, ring=0x5C3424),
    "GoldenMaple": dict(L=12.0, P=2.0, D=0.64, bark=0x7C4128, deb=0xD98C3B, sap=0xF5CF7E, heart=0xD4722A, ring=0x9B4116),
    "AncientSequoia": dict(L=20.0, P=2.5, D=1.10, bark=0x7D3324, deb=0xB85138, sap=0xE2B595, heart=0xA83B28, ring=0x6E2016),
    "Ironwood": dict(L=15.0, P=2.5, D=0.88, bark=0x2B211E, deb=0x6E472B, sap=0xB99158, heart=0xD9A438, ring=0x3B2618),
}

STUB_MAX_RATIO = 1.3
CAP_CUT = 0.3
MAX_RIM = 14
TRI_BUDGET = {"trunk": (900, 1800, 1500, 450), "piece": (350, 700, 600, 200)}  # min, max, target, lod1 target


def rgb(h):
    return np.array([(h >> 16) & 255, (h >> 8) & 255, h & 255], dtype=np.float32) / 255.0


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--kind", choices=["trunk", "piece"], required=True)
    p.add_argument("--species", choices=sorted(SPECIES), required=True)
    p.add_argument("--glb", required=True, help="decompressed Tripo GLB")
    p.add_argument("--root", required=True, help="Wood model root folder (contains one folder per asset)")
    p.add_argument("--task-id", default="")
    p.add_argument("--model-id", default="")
    p.add_argument("--prompt", default="")
    p.add_argument("--ref-name", default="")
    p.add_argument("--face-limit", type=int, default=0)
    p.add_argument("--texture-quality", default="detailed")
    p.add_argument("--delight", action="store_true")
    p.add_argument("--tex-size", type=int, default=2048)
    p.add_argument("--sharp-angle", type=float, default=20.0)
    p.add_argument("--cap-sides-hint", type=int, default=0)
    p.add_argument("--no-lod1", action="store_true")
    p.add_argument("--author", default="cursor-agent (wood-models-tripo)")
    p.add_argument("--created", default=datetime.date.today().isoformat())
    p.add_argument("--notes", default="")
    return p.parse_args(argv)


# ----------------------------------------------------------------------------------------------- mesh helpers

def load_glb(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("no mesh in " + path)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    world = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.transform(world)
    for o in list(bpy.context.scene.objects):
        if o is not obj:
            bpy.data.objects.remove(o, do_unlink=True)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    src_image = None
    for mat in obj.data.materials:
        if mat and mat.use_nodes:
            for n in mat.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image:
                    src_image = n.image
                    break
    if src_image is None:
        raise RuntimeError("GLB has no base color texture")
    return obj, src_image


def get_co(me):
    co = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    return co.reshape(-1, 3)


def set_co(me, co):
    me.vertices.foreach_set("co", co.astype(np.float32).ravel())
    me.update()


def smooth(a, passes=3):
    a = a.copy()
    for _ in range(passes):
        b = a.copy()
        b[1:-1] = 0.25 * a[:-2] + 0.5 * a[1:-1] + 0.25 * a[2:]
        a = b
    return a


def fill_nan(cen, arr):
    ok = ~np.isnan(arr)
    return np.interp(cen, cen[ok], arr[ok])


def align_axis(co):
    c = co.mean(axis=0)
    _, _, vt = np.linalg.svd(co - c, full_matrices=False)
    e1, e2 = vt[0], vt[1]
    e3 = np.cross(e2, e1)
    rot = np.stack([e2, e1, e3])
    out = (co - c) @ rot.T
    return out


def surface_samples(co, tris, n=120000, seed=1):
    """Area-weighted random points on the triangle surface (Tripo bodies are only a few rings of vertices)."""
    rng = np.random.default_rng(seed)
    a, b, c = co[tris[:, 0]], co[tris[:, 1]], co[tris[:, 2]]
    area = 0.5 * np.linalg.norm(np.cross(b - a, c - a), axis=1)
    idx = rng.choice(len(tris), size=n, p=area / area.sum())
    r1, r2 = rng.random(n), rng.random(n)
    flip = r1 + r2 > 1
    r1[flip], r2[flip] = 1 - r1[flip], 1 - r2[flip]
    return a[idx] + (b[idx] - a[idx]) * r1[:, None] + (c[idx] - a[idx]) * r2[:, None]


def slab_profile(co, k, tris):
    """Overlapping slab fit along Y: centre, ellipse semi-axes (x, z). Robust against branch stubs."""
    co = surface_samples(co, tris)
    y = co[:, 1]
    y0, y1 = y.min(), y.max()
    span = y1 - y0
    cen = np.linspace(y0, y1, k)
    half = max(0.5 * span / (k - 1) * 2.4, 1e-6)
    cx = np.full(k, np.nan)
    cz = np.full(k, np.nan)
    ra = np.full(k, np.nan)
    rb = np.full(k, np.nan)
    for i in range(k):
        m = np.abs(y - cen[i]) <= half
        if m.sum() < 40:
            continue
        pts = co[m][:, [0, 2]]
        c = np.median(pts, axis=0)
        keep = np.ones(len(pts), bool)
        for _ in range(4):
            d = pts - c
            r = np.hypot(d[:, 0], d[:, 1])
            keep = r <= 1.15 * np.median(r)
            if keep.sum() < 8:
                keep = np.ones(len(r), bool)
            c = 0.5 * (pts[keep].min(axis=0) + pts[keep].max(axis=0))
        d = pts[keep] - c
        r = np.hypot(d[:, 0], d[:, 1])
        r_med = float(np.median(r))
        cx[i], cz[i] = c
        if keep.sum() >= 200:
            a = math.sqrt(2.0) * d[:, 0].std()
            b = math.sqrt(2.0) * d[:, 1].std()
            g = math.sqrt(a * b)
            a = r_med * min(max(a / g, 0.8), 1.25)
            b = r_med * min(max(b / g, 0.8), 1.25)
        else:
            a = b = r_med
        ra[i], rb[i] = a, b
    cx, cz, ra, rb = [smooth(fill_nan(cen, v), 2) for v in (cx, cz, ra, rb)]
    return cen, cx, cz, ra, rb


def normalise_cross_section(co, tris, k=40):
    """Orient butt at -Y, make every cross-section a circle centred on the Y axis. Returns co and radius profile."""
    cen, cx, cz, ra, rb = slab_profile(co, k, tris)
    r_mean = np.sqrt(ra * rb)
    if r_mean[-3:].mean() > r_mean[:3].mean() * 1.02:
        co = co * np.array([-1.0, -1.0, 1.0])
        cen, cx, cz, ra, rb = slab_profile(co, k, tris)
        r_mean = np.sqrt(ra * rb)
    y = co[:, 1]
    out = co.copy()
    out[:, 0] = (co[:, 0] - np.interp(y, cen, cx)) * np.interp(y, cen, r_mean) / np.interp(y, cen, ra)
    out[:, 2] = (co[:, 2] - np.interp(y, cen, cz)) * np.interp(y, cen, r_mean) / np.interp(y, cen, rb)
    return out, cen, r_mean


def stub_windows(co, cen, r_body, d_ref):
    """y-intervals that contain branch stubs (vertices sticking out of the body radius)."""
    y = co[:, 1]
    r = np.hypot(co[:, 0], co[:, 2])
    rb = np.interp(y, cen, r_body)
    ys = np.sort(y[r > 1.15 * rb])
    if len(ys) == 0:
        return []
    span = y.max() - y.min()
    clusters = [[ys[0], ys[0]]]
    for v in ys[1:]:
        if v - clusters[-1][1] < 0.03 * span:
            clusters[-1][1] = v
        else:
            clusters.append([v, v])
    wins = []
    for a, b in clusters:
        pad = max(0.6 * (b - a), 0.12 * d_ref)
        wins.append([max(a - pad, y.min() + 0.04 * span), min(b + pad, y.max() - 0.04 * span)])
    wins.sort()
    merged = [wins[0]]
    for a, b in wins[1:]:
        if a <= merged[-1][1]:
            merged[-1][1] = max(merged[-1][1], b)
        else:
            merged.append([a, b])
    return [w for w in merged if w[1] > w[0]]


def stretch_map(y, windows, new_len):
    y0, y1 = y.min(), y.max()
    cur = y1 - y0
    wsum = sum(b - a for a, b in windows)
    if wsum > 0.6 * min(cur, new_len):
        windows, wsum = [], 0.0
    k = (new_len - wsum) / (cur - wsum)
    xs, ys = [y0], [0.0]
    pos, acc = y0, 0.0
    for a, b in windows:
        acc += (a - pos) * k
        xs.append(a)
        ys.append(acc)
        acc += b - a
        xs.append(b)
        ys.append(acc)
        pos = b
    acc += (y1 - pos) * k
    xs.append(y1)
    ys.append(acc)
    return np.interp(y, xs, ys) - 0.5 * new_len, k


def build_geometry(obj, sp, kind, sharp_angle):
    me = obj.data
    L = sp["L"] if kind == "trunk" else sp["P"]
    D = sp["D"]
    co = align_axis(get_co(me))
    me.calc_loop_triangles()
    tris = np.array([t.vertices[:] for t in me.loop_triangles], dtype=np.int64)
    co, cen, r_body = normalise_cross_section(co, tris)
    r_ref = float(np.percentile(r_body, 90))
    s = (D * 0.5) / r_ref
    co *= s
    r_body = r_body * s
    cw = CAP_CUT * D
    ymin, ymax = float(co[:, 1].min()), float(co[:, 1].max())
    rb = np.interp(co[:, 1], cen * s, r_body)
    r0 = np.hypot(co[:, 0], co[:, 2])
    zone = (co[:, 1] < ymin + cw + 0.1 * D) | (co[:, 1] > ymax - cw - 0.1 * D)
    flat = zone & (r0 > rb)
    co[flat, 0] *= rb[flat] / r0[flat]
    co[flat, 2] *= rb[flat] / r0[flat]
    windows = stub_windows(co, cen * s, r_body, D)
    windows = sorted(windows + [[ymin, ymin + cw], [ymax - cw, ymax]])
    merged = [windows[0]]
    for a, b in windows[1:]:
        if a <= merged[-1][1]:
            merged[-1][1] = max(merged[-1][1], b)
        else:
            merged.append([a, b])
    windows = merged
    rb = np.interp(co[:, 1], cen * s, r_body)
    co[:, 1], k = stretch_map(co[:, 1] * 1.0, windows, L + 2.0 * CAP_CUT * D)
    r = np.hypot(co[:, 0], co[:, 2])
    cap_r = rb * STUB_MAX_RATIO
    over = r > cap_r
    co[over, 0] *= cap_r[over] / r[over]
    co[over, 2] *= cap_r[over] / r[over]
    set_co(me, co)
    fill_small_holes(me, weld=0.04 * D)
    cut_ends(me, L, D)
    return L, D, k, windows


def fill_small_holes(me, sides=120, weld=0.0):
    """Close the holes of the raw Tripo mesh (hollow branch stubs, seam slits). Boundary vertices closer than `weld`
    are merged first so that pinched or slit-shaped loops become simple loops that can be filled."""
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=sides)
    if weld > 0:
        bverts = list({v for e in bm.edges if e.is_boundary for v in e.verts})
        if bverts:
            bmesh.ops.remove_doubles(bm, verts=bverts, dist=weld)
            bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=sides)
    bm.to_mesh(me)
    bm.free()
    me.update()


def cut_ends(me, L, D):
    """Slice the over-long mesh at y = +-L/2. This removes the dished / uneven Tripo end faces and leaves two clean,
    exactly planar rims that add_caps() fills with flat n-gon caps."""
    bm = bmesh.new()
    bm.from_mesh(me)
    for plane_co, plane_no in (((0.0, L * 0.5, 0.0), (0.0, 1.0, 0.0)), ((0.0, -L * 0.5, 0.0), (0.0, -1.0, 0.0))):
        geom = list(bm.verts) + list(bm.edges) + list(bm.faces)
        bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=plane_co, plane_no=plane_no, clear_outer=True, clear_inner=False)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(me)
    bm.free()
    me.update()


def _rim_edges(bm, y, tol):
    return [e for e in bm.edges if e.is_boundary and abs(e.verts[0].co.y - y) < tol and abs(e.verts[1].co.y - y) < tol]


def _collapse_rim(bm, y, tol, max_edges):
    edges = _rim_edges(bm, y, tol)
    guard = 0
    while len(edges) > max_edges and guard < 400:
        e = min(edges, key=lambda ed: ed.calc_length())
        bmesh.ops.collapse(bm, edges=[e], uvs=True)
        edges = _rim_edges(bm, y, tol)
        guard += 1
    return edges


def simplify_rims(me, L):
    """Reduce the two freshly cut rims (exactly planar) to MAX_RIM edges before the body is decimated."""
    bm = bmesh.new()
    bm.from_mesh(me)
    for sign in (-1.0, 1.0):
        _collapse_rim(bm, sign * L * 0.5, 1e-4, MAX_RIM)
    bm.to_mesh(me)
    bm.free()
    me.update()


def add_caps(me, L, D):
    """After decimation: snap the rim back onto each end plane and close it with a centre-vertex fan (slot 1)."""
    bm = bmesh.new()
    bm.from_mesh(me)
    tol = 0.08 * D
    for sign in (-1.0, 1.0):
        y = sign * L * 0.5
        edges = _rim_edges(bm, y, tol)
        for v in {v for e in edges for v in e.verts}:
            v.co.y = y
        edges = _collapse_rim(bm, y, 1e-4, MAX_RIM)
        if len(edges) < 3:
            continue
        centre = bm.verts.new((0.0, y, 0.0))
        for e in edges:
            try:
                f = bm.faces.new((centre, e.verts[0], e.verts[1]))
            except ValueError:
                continue
            f.normal_update()
            if f.normal.y * sign < 0:
                f.normal_flip()
            f.material_index = 1
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    me.update()


def open_edge_count(me):
    bm = bmesh.new()
    bm.from_mesh(me)
    n = sum(1 for e in bm.edges if len(e.link_faces) != 2)
    if os.environ.get("WOOD_DEBUG") and n:
        print("OPEN_EDGES", sorted((round(e.verts[0].co.y, 2), len(e.link_faces)) for e in bm.edges if len(e.link_faces) != 2))
    bm.free()
    return n


def dissolve_and_triangulate(me, angle_deg=2.0):
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(angle_deg), verts=bm.verts, edges=bm.edges,
                             use_dissolve_boundaries=False, delimit={"UV", "MATERIAL"})
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    me.update()


def tri_count(me):
    me.calc_loop_triangles()
    return len(me.loop_triangles)


def decimate(obj, target):
    me = obj.data
    bpy.context.view_layer.objects.active = obj
    for _ in range(3):
        cur = tri_count(me)
        if cur <= target * 1.04:
            break
        mod = obj.modifiers.new("dec", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = max(0.05, target / cur)
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier="dec")


def apply_shading(obj, angle_deg):
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    lim = math.radians(angle_deg)
    for f in bm.faces:
        f.smooth = True
    for e in bm.edges:
        if len(e.link_faces) == 2:
            sharp = e.calc_face_angle(0.0) > lim or e.link_faces[0].material_index != e.link_faces[1].material_index
            e.smooth = not sharp
        else:
            e.smooth = False
    bm.to_mesh(me)
    bm.free()
    if hasattr(me, "use_auto_smooth"):
        me.use_auto_smooth = True
        me.auto_smooth_angle = lim


# ----------------------------------------------------------------------------------------------- UV + textures

def squeeze_uv(me):
    strip = 0.25
    uv = me.uv_layers[0].data
    arr = np.empty(len(me.loops) * 2, dtype=np.float32)
    uv.foreach_get("uv", arr)
    arr = np.clip(arr.reshape(-1, 2), 0.0, 1.0)
    arr[:, 1] = strip + (1.0 - strip) * arr[:, 1]
    uv.foreach_set("uv", arr.ravel())


def map_cap_uv(me):
    """Planar-map the material-slot-1 faces onto the two ring discs in the bottom strip of the atlas."""
    strip = 0.25
    uv = me.uv_layers[0].data
    arr = np.empty(len(me.loops) * 2, dtype=np.float32)
    uv.foreach_get("uv", arr)
    arr = arr.reshape(-1, 2)
    verts = get_co(me)
    count = 0
    for end, sign in ((0, -1.0), (1, 1.0)):
        polys = [p for p in me.polygons if p.material_index == 1 and p.center.y * sign > 0]
        if not polys:
            continue
        count += len(polys)
        ids = {v for p in polys for v in p.vertices}
        rc = max(math.hypot(verts[v][0], verts[v][2]) for v in ids)
        for p in polys:
            for li in p.loop_indices:
                v = verts[me.loops[li].vertex_index]
                arr[li, 0] = end * strip + (v[0] / rc * 0.9 + 1.0) * 0.5 * strip
                arr[li, 1] = (v[2] / rc * 0.9 + 1.0) * 0.5 * strip
    uv.foreach_set("uv", arr.ravel())
    return count


def make_disc(size, sp, seed, n_rings, ss=2):
    n = size * ss
    yy, xx = np.mgrid[0:n, 0:n]
    u = (xx + 0.5) / n * 2 - 1
    v = (yy + 0.5) / n * 2 - 1
    rng = np.random.default_rng(seed)
    cu, cv = rng.uniform(-0.05, 0.05, 2)
    du, dv = u - cu, v - cv
    r = np.hypot(du, dv)
    th = np.arctan2(dv, du)
    wob = (1 + 0.04 * np.sin(3 * th + rng.uniform(0, 6.28)) + 0.025 * np.sin(5 * th + rng.uniform(0, 6.28))
           + 0.012 * np.sin(8 * th + rng.uniform(0, 6.28)))
    rho = r / (0.9 * wob)
    heart, sap, ring, bark = rgb(sp["heart"]), rgb(sp["sap"]), rgb(sp["ring"]), rgb(sp["bark"])
    t = np.clip((rho - 0.30) / 0.55, 0, 1)
    t = t * t * (3 - 2 * t)
    col = heart[None, None, :] * (1 - t[..., None]) + sap[None, None, :] * t[..., None]
    phase = (rho ** 0.92) * n_rings + 0.18 * np.sin(2 * th + rng.uniform(0, 6.28)) + 0.1 * np.sin(7 * th)
    frac = np.abs(phase - np.round(phase))
    line = np.exp(-(frac / 0.085) ** 2) * np.clip(1.25 - 0.55 * t, 0.3, 1.0)
    band = 0.5 + 0.5 * np.cos(2 * math.pi * phase)
    col = col * (0.94 + 0.06 * band[..., None])
    col = col * (1 - 0.6 * line[..., None]) + ring[None, None, :] * (0.6 * line[..., None])
    for _ in range(4):
        a = rng.uniform(0, 6.28)
        ln = rng.uniform(0.3, 0.8)
        perp = np.abs(np.sin(th - a)) * r
        along = np.cos(th - a) > 0
        crack = np.exp(-(perp / 0.011) ** 2) * (r < ln * 0.9) * along * (rho > 0.05)
        col = col * (1 - 0.55 * crack[..., None]) + ring[None, None, :] * 0.55 * 0.6 * crack[..., None]
    pith = np.exp(-(r / 0.03) ** 2)
    col = col * (1 - 0.7 * pith[..., None]) + ring[None, None, :] * 0.7 * pith[..., None]
    cam = np.clip((rho - 0.93) / 0.03, 0, 1)
    col = col * (1 - cam[..., None]) + (ring * 0.7 + bark * 0.3)[None, None, :] * cam[..., None]
    outer = np.clip((rho - 1.0) / 0.03, 0, 1)
    col = col * (1 - outer[..., None]) + bark[None, None, :] * outer[..., None]
    col = col * (1 + rng.normal(0, 0.012, (n, n, 1)))
    col = col.reshape(size, ss, size, ss, 3).mean(axis=(1, 3))
    return np.clip(col, 0, 1).astype(np.float32)


def image_to_array(img):
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(h, w, 4)


def array_to_png(arr, path, name):
    h, w = arr.shape[:2]
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = np.clip(arr, 0, 1)
    img = bpy.data.images.new(name, w, h, alpha=False)
    img.colorspace_settings.name = "sRGB"
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return img


def _box_blur(a, r, axis):
    n = a.shape[axis]
    pad = [(0, 0)] * a.ndim
    pad[axis] = (r + 1, r)
    c = np.cumsum(np.pad(a, pad, mode="edge"), axis=axis, dtype=np.float64)
    hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
    lo = np.take(c, np.arange(0, n), axis=axis)
    return ((hi - lo) / (2 * r + 1)).astype(np.float32)


def sharpen_bark(arr):
    """Tripo's de-lit bark is soft; add local contrast so the low-poly faces read crisply."""
    r = max(2, arr.shape[1] // 200)
    blur = arr
    for _ in range(3):
        blur = _box_blur(_box_blur(blur, r, 0), r, 1)
    mean = arr.mean(axis=(0, 1), keepdims=True)
    out = arr + 1.4 * (arr - blur)
    out = mean + (out - mean) * 1.18
    return np.clip(out, 0.0, 1.0).astype(np.float32)


def build_textures(src_image, sp, asset, tex_dir, size, seed, n_rings):
    strip = size // 4
    src = src_image.copy()
    src.scale(size, size * 3 // 4)
    bark_arr = sharpen_bark(image_to_array(src)[..., :3])
    atlas = np.zeros((size, size, 3), dtype=np.float32)
    atlas[:] = rgb(sp["bark"])
    atlas[strip:, :, :] = bark_arr
    atlas[:strip, 0:strip, :] = make_disc(strip, sp, seed, n_rings)
    atlas[:strip, strip:2 * strip, :] = make_disc(strip, sp, seed + 7919, n_rings)

    deb = np.array(atlas)
    lum = 0.299 * bark_arr[..., 0] + 0.587 * bark_arr[..., 1] + 0.114 * bark_arr[..., 2]
    lum = lum / (np.median(lum) + 1e-5)
    shade = np.clip(1.0 + (lum - 1.0) * 0.55, 0.62, 1.30)
    deb_col = rgb(sp["deb"])
    deb[strip:, :, :] = np.clip(deb_col[None, None, :] * shade[..., None], 0, 1)
    deb[:strip, 2 * strip:, :] = deb_col

    os.makedirs(tex_dir, exist_ok=True)
    p1 = os.path.join(tex_dir, asset + "_basecolor.png")
    p2 = os.path.join(tex_dir, asset + "_Debarked_basecolor.png")
    array_to_png(atlas, p1, asset + "_bc")
    array_to_png(deb, p2, asset + "_dbc")
    return p1, p2


def make_materials(tex_path):
    img = bpy.data.images.load(tex_path, check_existing=False)
    mats = []
    for name in ("Bark", "CutEnds"):
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        bsdf = m.node_tree.nodes["Principled BSDF"]
        tex = m.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = img
        m.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        bsdf.inputs["Roughness"].default_value = 0.9
        mats.append(m)
    return mats


# ----------------------------------------------------------------------------------------------- export

def export_fbx(obj, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"MESH"}, global_scale=1.0,
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        mesh_smooth_type="EDGE", use_tspace=False, add_leaf_bones=False,
        path_mode="STRIP", use_mesh_modifiers=True, bake_anim=False,
    )


def main():
    a = parse_args()
    sp = SPECIES[a.species]
    asset = ("LogTrunk_" if a.kind == "trunk" else "LogPiece_") + a.species
    folder = os.path.join(a.root, asset)
    os.makedirs(folder, exist_ok=True)
    seed = int(hashlib.md5(asset.encode()).hexdigest()[:8], 16)

    obj, src_image = load_glb(a.glb)
    obj.name = asset
    obj.data.name = asset
    src_tris = tri_count(obj.data)

    n_rings = int(round(7 + 10 * sp["D"]))
    tex_dir = os.path.join(folder, "Textures")
    bark_png, deb_png = build_textures(src_image, sp, asset, tex_dir, a.tex_size, seed, n_rings)
    mats = make_materials(bark_png)

    L, D, stretch_k, windows = build_geometry(obj, sp, a.kind, a.sharp_angle)
    lo, hi, target, lod1_target = TRI_BUDGET[a.kind]
    squeeze_uv(obj.data)
    obj.data.materials.clear()
    for mat in mats:
        obj.data.materials.append(mat)
    simplify_rims(obj.data, L)
    dissolve_and_triangulate(obj.data)
    cap_tris = 2 * MAX_RIM
    if tri_count(obj.data) > hi - cap_tris:
        decimate(obj, target - cap_tris)

    lod = None
    if not a.no_lod1:
        lod = obj.copy()
        lod.data = obj.data.copy()
        lod.name = asset + "_LOD1"
        lod.data.name = asset + "_LOD1"
        bpy.context.scene.collection.objects.link(lod)
        decimate(lod, lod1_target - cap_tris)

    pivot = Matrix.Translation((0.0, 0.0, D * 0.5))
    cap_count = 0
    results = {}
    for o, path in ((obj, os.path.join(folder, asset + ".fbx")), (lod, os.path.join(folder, "Variants", asset + "_LOD1.fbx"))):
        if o is None:
            continue
        m = o.data
        add_caps(m, L, D)
        cap_count = map_cap_uv(m)
        apply_shading(o, a.sharp_angle)
        m.transform(pivot)
        o.location = (0, 0, 0)
        results[o.name] = tri_count(m)
        export_fbx(o, path)
    me = obj.data
    final_tris = results[obj.name]
    lod1_tris = results.get(asset + "_LOD1", 0)

    os.makedirs(os.path.join(folder, "Source"), exist_ok=True)
    shutil.copyfile(a.glb, os.path.join(folder, "Source", asset + ".glb"))

    vco = get_co(me)
    size_m = (vco.max(0) - vco.min(0)).tolist()
    radius = D * 0.5 * (0.88 if a.kind == "trunk" else 0.9)
    collider = {
        "asset_name": asset,
        "coordinate_note": "Unity model space after FBX import: log axis runs along Z, centred at x=0 / z=0 with the axis "
                           "at y = D/2 (pivot at the bottom of the log). Metres.",
        "axis_offset": [0.0, round(D * 0.5, 4), 0.0],
        "axis": "z",
        "length_m": round(L, 4),
        "diameter_m": round(D, 4),
        "final": {"triangle_count": final_tris, "lod1_triangle_count": lod1_tris, "size_m_xyz_blender": [round(x, 4) for x in size_m]},
        "colliders": [
            {"type": "capsule", "center": [0.0, round(D * 0.5, 4), 0.0], "radius": round(radius, 4), "height": round(L, 4)}
        ],
    }
    with open(os.path.join(folder, asset + "_collider.json"), "w") as f:
        json.dump(collider, f, indent=2)
        f.write("\n")

    prov = {
        "assetName": asset,
        "source": "tripo",
        "tripo": {
            "taskId": a.task_id,
            "modelId": a.model_id,
            "prompt": a.prompt,
            "referenceImage": a.ref_name,
            "model_version": "Nexus-v2.0-20260801",
            "family": "smart_mesh",
            "face_limit": a.face_limit,
            "texture_quality": a.texture_quality,
            "delight": bool(a.delight),
            "pbr": False,
            "quad": False,
        },
        "author": a.author,
        "created": a.created,
        "license": "own (Tripo generated)",
        "notes": a.notes or ("Tripo Smart Mesh GLB post-processed by tools/blender/prep_wood_asset.py: circular straightened cross-section, "
                              "exact %.2f x %.2f m, stubs preserved, flat end caps, Bark/CutEnds slots, procedural cut-end ring discs." % (L, D)),
        "prep": {
            "source_triangles": src_tris,
            "final_triangles": final_tris,
            "lod1_triangles": lod1_tris,
            "stretch_factor_between_stubs": round(float(stretch_k), 3),
            "stub_windows": len(windows),
            "texture_px": a.tex_size,
        },
    }
    with open(os.path.join(folder, asset + ".asset.json"), "w") as f:
        json.dump(prov, f, indent=2)
        f.write("\n")

    print("PREP_STATS " + json.dumps({"asset": asset, "src_tris": src_tris, "tris": final_tris, "lod1": lod1_tris,
                                       "stretch": round(float(stretch_k), 3), "stubs": len(windows), "caps": cap_count, "open_edges": open_edge_count(me),
                                       "size": [round(x, 3) for x in size_m]}))


if __name__ == "__main__":
    main()
