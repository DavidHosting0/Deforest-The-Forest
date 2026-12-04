#!/usr/bin/env python3
"""
Landmark structures for terrain v3: site planning + terrain pads (numpy) and low-poly models (flat-shaded,
per-face colours, Blender optional). Imported by tools/generate_terrain_heightmap.py.

Model convention: local origin = centre of the terrain pad at pad height (z up), local +Y = "forward"
(door / ladder / bridge axis). world x = Blender x, world z = Blender y.
yaw_deg follows the Unity convention (clockwise seen from above, 0 = facing +z): Blender rotation_z = -yaw.
"""

import math

import numpy as np

try:
    import bpy
    HAVE_BPY = True
except ImportError:
    HAVE_BPY = False


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _box_max(a, r):
    out = a
    for axis in (0, 1):
        acc = out
        for s in range(1, r + 1):
            acc = np.maximum(acc, np.maximum(np.roll(out, s, axis=axis), np.roll(out, -s, axis=axis)))
        out = acc
    return out


def _box_mean(a, r):
    k = 2 * r + 1
    c = np.cumsum(np.cumsum(np.pad(a, ((r + 1, r), (r + 1, r)), mode="edge"), axis=0), axis=1)
    s = c[k:, k:] - c[:-k, k:] - c[k:, :-k] + c[:-k, :-k]
    return s / float(k * k)


def _sample(h, x, z, half, step):
    n = h.shape[0]
    fx = (x + half) / step
    fz = (z + half) / step
    ix = min(max(int(math.floor(fx)), 0), n - 2)
    iz = min(max(int(math.floor(fz)), 0), n - 2)
    tx, tz = fx - ix, fz - iz
    return float((h[iz, ix] * (1 - tx) + h[iz, ix + 1] * tx) * (1 - tz) + (h[iz + 1, ix] * (1 - tx) + h[iz + 1, ix + 1] * tx) * tz)


def _window(gx, x, z, r, half, step):
    n = gx.shape[0]
    c0 = max(0, int((x - r + half) / step) - 1)
    c1 = min(n, int((x + r + half) / step) + 3)
    r0 = max(0, int((z - r + half) / step) - 1)
    r1 = min(n, int((z + r + half) / step) + 3)
    return slice(r0, r1), slice(c0, c1)


def _pad_mean(h, gx, gz, x, z, r, half, step):
    sl = _window(gx, x, z, r, half, step)
    d = np.hypot(gx[sl] - x, gz[sl] - z)
    m = d <= r
    return float(h[sl][m].mean())


def _apply_pad(h, gx, gz, x, z, r_flat, r_blend, y, half, step):
    sl = _window(gx, x, z, r_blend + 2.0, half, step)
    d = np.hypot(gx[sl] - x, gz[sl] - z)
    m = 1.0 - smoothstep(r_flat, r_blend, d)
    h[sl] = h[sl] * (1.0 - m) + y * m


# ---------------------------------------------------------------------------
# Site planning
# ---------------------------------------------------------------------------
TYPE_STYLE = {
    "lookout_tower": dict(label="Lookout tower", color=(255, 140, 0), shape="triangle", prefix="T"),
    "hunter_cabin": dict(label="Hunter cabin", color=(255, 235, 60), shape="square", prefix="C"),
    "wooden_footbridge": dict(label="Wooden footbridge", color=(255, 255, 255), shape="diamond", prefix="W"),
    "stone_bridge": dict(label="Stone bridge", color=(200, 205, 215), shape="diamond", prefix="S"),
    "ruined_watchtower": dict(label="Ruined watchtower", color=(255, 70, 70), shape="hexagon", prefix="R"),
    "charcoal_kiln_shed": dict(label="Charcoal kiln + woodcutter shed", color=(255, 160, 200), shape="circle", prefix="K"),
    "stone_cairn": dict(label="Stone cairn / boundary marker", color=(190, 110, 255), shape="circle", prefix="M"),
}


def _yaw_toward(x, z, tx, tz):
    return math.degrees(math.atan2(tx - x, tz - z))


def plan_and_flatten(ctx):
    """Chooses sites on the finished height field, flattens a pad per structure and returns (landmarks, new_h)."""
    h = ctx["h"].copy()
    gx, gz = ctx["gx"], ctx["gz"]
    half, step = ctx["half"], ctx["step"]
    water_y = ctx["water_y"]
    slope = ctx["slope"]
    forest = ctx["forest"]
    dist = ctx["dist_to_polyline"]
    pms = ctx["plateau_masks"]
    camp = ctx["camp"]
    n = h.shape[0]

    pm_any = np.maximum.reduce(pms)
    rim_all = ((pm_any > 0.02) & (pm_any < 0.98)).astype(np.float64)
    rims = [((pm > 0.02) & (pm < 0.98)).astype(np.float64) for pm in pms]

    dwater = np.full(h.shape, 1e9)
    for name, rv in ctx["rivers"].items():
        d, _ = dist(gx, gz, rv["pts"], max_r=260.0)
        dwater = np.minimum(dwater, d - 0.6 * (rv["w0"] + rv["w1"]))
    for _, lx, lz, rx, rz, ang, _, _ in ctx["lakes"]:
        a = math.radians(ang)
        ca, sa = math.cos(a), math.sin(a)
        ux = ((gx - lx) * ca + (gz - lz) * sa) / rx
        uz = (-(gx - lx) * sa + (gz - lz) * ca) / rz
        dwater = np.minimum(dwater, (np.sqrt(ux * ux + uz * uz) - 1.0) * min(rx, rz))
    sea_near = _box_max((h <= water_y + 0.3).astype(np.float64), 12) > 0
    dcamp = np.hypot(gx - camp[0], gz - camp[1])
    dwf = np.full(h.shape, 1e9)
    for wf in ctx["waterfalls"]:
        d, _ = dist(gx, gz, [wf["lip"], wf["pool"]], max_r=300.0)
        dwf = np.minimum(dwf, d)
    slope_max = _box_max(slope, 5)
    slope_mean = _box_mean(slope, 10)
    clear24 = _box_max(rim_all, 8) == 0
    forest_near_max = _box_max(forest, 6)
    forest_ring = _box_mean(forest, 27)

    base_ok = (h > water_y + 2.5) & ~sea_near & (dwater > 25.0) & (dcamp > 140.0) & (dwf > 110.0)
    ground_ok = base_ok & clear24

    placed = []

    def far_enough(mask, min_sep=90.0):
        m = mask.copy()
        for lm in placed:
            for px, pz in lm["_pts"]:
                m &= np.hypot(gx - px, gz - pz) > min_sep
        return m

    def best(mask, score):
        if not mask.any():
            return None
        s = np.where(mask, score, -1e18)
        idx = np.unravel_index(int(np.argmax(s)), s.shape)
        return float(gx[idx]), float(gz[idx])

    def nearest(mask, tx, tz):
        if not mask.any():
            return None
        d = np.where(mask, np.hypot(gx - tx, gz - tz), 1e18)
        idx = np.unravel_index(int(np.argmin(d)), d.shape)
        return float(gx[idx]), float(gz[idx])

    def water_dir(x, z):
        ix = min(max(int(round((x + half) / step)), 2), n - 3)
        iz = min(max(int(round((z + half) / step)), 2), n - 3)
        gxd = (dwater[iz, ix + 2] - dwater[iz, ix - 2])
        gzd = (dwater[iz + 2, ix] - dwater[iz - 2, ix])
        return math.degrees(math.atan2(-gxd, -gzd))

    def add_single(lm_id, ltype, name, variant, pos, yaw, r_flat, r_blend, model_h, footprint, height_offset=-0.15, extra=None):
        x, z = pos
        pad_y = _pad_mean(h, gx, gz, x, z, r_flat, half, step)
        _apply_pad(h, gx, gz, x, z, r_flat, r_blend, pad_y, half, step)
        lm = dict(id=lm_id, type=ltype, name=name, variant=variant, x=round(x, 2), z=round(z, 2),
                  ground_y_m=round(pad_y, 3), height_offset_m=height_offset, yaw_deg=round(yaw % 360.0, 1),
                  model_height_m=model_h, footprint_m=footprint,
                  pads=[dict(x=round(x, 2), z=round(z, 2), flat_radius_m=r_flat, blend_radius_m=r_blend, pad_y_m=round(pad_y, 3))],
                  _pts=[(x, z)])
        if extra:
            lm.update(extra)
        placed.append(lm)
        return lm

    # -- Lookout tower 1: highest hill country --------------------------------
    for slope_cap in (8.0, 11.0, 14.0):
        m = far_enough(ground_ok & (slope_max < slope_cap) & (h >= 58.0) & (h <= 88.0) & (slope_mean < 15.0)
                       & (np.abs(gx) < 2500) & (np.abs(gz) < 2500) & (forest_near_max < 0.9))
        pos = best(m, h)
        if pos:
            break
    add_single("T1", "lookout_tower", "Hill Country Lookout", "hill_top", pos,
               _yaw_toward(*pos, *camp), 7.0, 15.0, 16.0, 5.8)

    # -- Lookout tower 2: plateau rim (Cascade Highland) -----------------------
    rim_far = _box_max(rims[0], 16) > 0
    rim_near = _box_max(rims[0], 10) > 0
    m = far_enough((pms[0] > 0.995) & rim_far & ~rim_near & (slope_max < 7.0) & (dwater > 45.0) & (dwf > 160.0) & (dcamp > 140.0))
    pos = nearest(m, 1974.0, 1526.0)
    add_single("T2", "lookout_tower", "Cascade Plateau Rim Lookout", "plateau_rim", pos,
               _yaw_toward(*pos, *camp), 7.0, 15.0, 14.0, 5.8)

    # -- Lookout tower 3: summit spur (Skywall Horn spur) ----------------------
    region = (np.hypot(gx - 1110.0, gz - 260.0) < 320.0)
    pos = None
    for slope_cap in (14.0, 18.0, 22.0, 27.0, 32.0):
        m = far_enough(region & (h > 110.0) & (h < 195.0) & (slope_max < slope_cap) & (dwf > 110.0))
        pos = best(m, h)
        if pos:
            break
    add_single("T3", "lookout_tower", "Skywall Spur Lookout", "summit_spur", pos,
               _yaw_toward(*pos, *camp), 7.0, 16.0, 12.0, 5.8)

    # -- Hunter cabins in forest clearings near water --------------------------
    cabin_mask = (ground_ok & (slope_max < 7.0) & (h < 85.0) & (dwater > 28.0) & (dwater < 85.0)
                  & (forest_near_max < 0.18) & (forest_ring > 0.30) & (_box_max(rim_all, 20) == 0))
    for lid, nm, target in (("C1", "Moor River Hunter Cabin", (-870.0, 770.0)), ("C2", "Ember Brook Hunter Cabin", (820.0, -880.0))):
        m = far_enough(cabin_mask)
        pos = nearest(m, *target)
        add_single(lid, "hunter_cabin", nm, "log_cabin", pos, water_dir(*pos), 6.0, 13.0, 4.4, 8.0)

    # -- Ruined stone watchtower: South Timber Highland -----------------------
    m = far_enough((pms[2] > 0.999) & (_box_max(rims[2], 50) == 0) & (slope_max < 5.0) & (dwf > 300.0))
    pos = nearest(m, 140.0, -1650.0)
    add_single("R1", "ruined_watchtower", "Timbercrest Ruined Watchtower", "broken_round_tower", pos,
               _yaw_toward(*pos, *camp), 7.5, 15.0, 9.4, 11.0, extra=None)

    # -- Charcoal kiln + woodcutter shed near start (away from the house) ------
    pos = None
    for dmax, smax, fmax in ((280.0, 4.5, 0.45), (340.0, 6.0, 0.6), (420.0, 7.0, 0.75)):
        kiln_base = (base_ok & clear24 & (dcamp > 150.0) & (dcamp < dmax) & (slope_max < smax) & (dwater > 40.0)
                     & (h > 0.5) & (h < 28.0) & (forest_near_max < fmax))
        for sep in (300.0, 240.0, 180.0, 120.0):
            pos = nearest(far_enough(kiln_base, sep), -190.0, -90.0)
            if pos is not None:
                break
        if pos is not None:
            break
    if pos is None:
        raise RuntimeError("no kiln site")
    add_single("K1", "charcoal_kiln_shed", "Camp Charcoal Kiln & Woodcutter Shed", "kiln_with_shed", pos,
               _yaw_toward(*pos, *camp), 11.0, 21.0, 3.2, 14.0)

    # -- Two cairns on the moor edge ------------------------------------------
    mc = (-620.0, 560.0)
    cairn_mask = ground_ok & (slope_max < 9.0) & (dwater > 25.0) & (h < 40.0)
    for k, (lid, variant, ang) in enumerate((("M1", "pile", 148.0), ("M2", "marker_stone", -28.0))):
        tx, tz = mc[0] + 470.0 * math.cos(math.radians(ang)), mc[1] + 470.0 * math.sin(math.radians(ang))
        ring = (np.abs(np.hypot(gx - mc[0], gz - mc[1]) - 470.0) < 160.0)
        m = far_enough(cairn_mask & ring, 120.0)
        pos = nearest(m, tx, tz)
        add_single(lid, "stone_cairn", "Moor Edge Cairn" if variant == "pile" else "Moor Boundary Marker", variant, pos,
                   _yaw_toward(*pos, *mc) + 20.0 * k, 3.5, 8.0, 3.0 if variant == "pile" else 2.4, 3.0, extra=None)
        placed[-1]["model_height_m"] = 2.6 if variant == "pile" else 3.4

    # -- Bridges -----------------------------------------------------------------
    def plan_bridge(lm_id, ltype, name, variant, river, arc_range, wl_clear, margin, extra_mask=None, dcamp_range=None, pm=None):
        rv = ctx["rivers"][river]
        pts = rv["pts"]
        arcs = np.concatenate([[0.0], np.cumsum([math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]) for i in range(len(pts) - 1)])])
        parc = np.array([p[0] for p in rv["profile"]])
        pyy = np.array([p[1] for p in rv["profile"]])
        best_c = None
        for i in range(10, len(pts) - 10):
            arc = arcs[i]
            if not (arc_range[0] <= arc <= arc_range[1]):
                continue
            px, pz = pts[i]
            if dcamp_range is not None:
                dc = math.hypot(px - camp[0], pz - camp[1])
                if not (dcamp_range[0] <= dc <= dcamp_range[1]):
                    continue
            if min(math.hypot(px - lm["_pts"][0][0], pz - lm["_pts"][0][1]) for lm in placed) < 80.0:
                continue
            a = pts[i - 5]
            b = pts[i + 5]
            t0 = math.atan2(pts[i][1] - a[1], pts[i][0] - a[0])
            t1 = math.atan2(b[1] - pts[i][1], b[0] - pts[i][0])
            curv = abs(math.degrees((t1 - t0 + math.pi) % (2 * math.pi) - math.pi))
            if curv > 14.0:
                continue
            tx, tz = b[0] - a[0], b[1] - a[1]
            tl = math.hypot(tx, tz)
            tx, tz = tx / tl, tz / tl
            nx, nz = -tz, tx
            wl = float(np.interp(arc, parc, pyy))
            br = bl = None
            for o in np.arange(3.0, 90.0, 1.0):
                if br is None and _sample(h, px + nx * o, pz + nz * o, half, step) >= wl + 0.8:
                    br = float(o)
                if bl is None and _sample(h, px - nx * o, pz - nz * o, half, step) >= wl + 0.8:
                    bl = float(o)
                if br is not None and bl is not None:
                    break
            if br is None or bl is None:
                continue
            cxo = (br - bl) * 0.5
            span = bl + br
            if span < 8.0 or span > 60.0:
                continue
            cx_, cz_ = px + nx * cxo, pz + nz * cxo
            if pm is not None and not all(pm[min(max(int(round((q[1] + half) / step)), 0), n - 1), min(max(int(round((q[0] + half) / step)), 0), n - 1)] > 0.995
                                          for q in ((px + nx * (br + 4), pz + nz * (br + 4)), (px - nx * (bl + 4), pz - nz * (bl + 4)))):
                continue
            ends = [(px + nx * (br + 2.0), pz + nz * (br + 2.0)), (px - nx * (bl + 2.0), pz - nz * (bl + 2.0))]
            if any(_sample(h, e[0], e[1], half, step) <= water_y + 1.0 for e in ends):
                continue
            score = span + 1.5 * curv
            if best_c is None or score < best_c[0]:
                best_c = (score, i, px, pz, nx, nz, tx, tz, bl, br, wl, span, cx_, cz_, ends, arc)
        if best_c is None:
            raise RuntimeError("no bridge site for %s (river %s, %d pts, arc total %.0f, camp dist range %.0f..%.0f)" % (
                lm_id, river, len(pts), arcs[-1], min(math.hypot(q[0] - camp[0], q[1] - camp[1]) for q in pts),
                max(math.hypot(q[0] - camp[0], q[1] - camp[1]) for q in pts)))
        _, i, px, pz, nx, nz, tx, tz, bl, br, wl, span, cx_, cz_, ends, arc = best_c
        deck_y = max(wl + wl_clear, max(_sample(h, e[0], e[1], half, step) for e in ends) + 0.9)
        pad_y = deck_y - 0.35
        pads = []
        for e in ends:
            _apply_pad(h, gx, gz, e[0], e[1], margin[0], margin[1], pad_y, half, step)
            pads.append(dict(x=round(e[0], 2), z=round(e[1], 2), flat_radius_m=margin[0], blend_radius_m=margin[1], pad_y_m=round(pad_y, 3)))
        axis_yaw = math.degrees(math.atan2(nx, nz))
        lm = dict(id=lm_id, type=ltype, name=name, variant=variant, x=round(cx_, 2), z=round(cz_, 2),
                  ground_y_m=round(pad_y, 3), height_offset_m=0.0, yaw_deg=round(axis_yaw % 360.0, 1),
                  model_height_m=3.0, footprint_m=round(span + 8.0, 1), span_m=round(span, 1), deck_length_m=round(span + 8.0, 1),
                  deck_y_m=round(deck_y, 3), river=river, river_arc_m=round(arc, 1), river_water_y_m=round(wl, 2),
                  pads=pads, _pts=[(cx_, cz_)] + [(e[0], e[1]) for e in ends])
        placed.append(lm)

    plan_bridge("W1", "wooden_footbridge", "Cascade Plateau Footbridge", "plank_footbridge", "upper_timber", (650.0, 1700.0),
                3.0, (3.5, 11.0), pm=pms[0])
    plan_bridge("S1", "stone_bridge", "Ash Creek Stone Bridge", "arched_stone_bridge", "ash_creek", (60.0, 2600.0),
                4.0, (4.5, 12.0), dcamp_range=(150.0, 480.0))

    # -- forest clearing around pads -------------------------------------------------
    return placed, h


def clear_forest(forest, gx, gz, landmarks, half, step):
    out = forest.copy()
    for lm in landmarks:
        for p in lm["pads"]:
            sl = _window(gx, p["x"], p["z"], p["blend_radius_m"] + 12.0, half, step)
            d = np.hypot(gx[sl] - p["x"], gz[sl] - p["z"])
            m = 1.0 - smoothstep(p["flat_radius_m"] + 1.0, p["blend_radius_m"] + 8.0, d)
            out[sl] = out[sl] * (1.0 - m)
    return out


def verify_landmarks(landmarks, h, slope, ctx):
    """Rule checks after flattening; returns list of per-landmark metrics."""
    half, step, water_y = ctx["half"], ctx["step"], ctx["water_y"]
    gx, gz = ctx["gx"], ctx["gz"]
    pm_any = np.maximum.reduce(ctx["plateau_masks"])
    rim_mask = (pm_any > 0.02) & (pm_any < 0.98)
    res = []
    for lm in landmarks:
        out = dict(id=lm["id"])
        mins, maxs = 1e9, 0.0
        for p in lm["pads"]:
            sl = _window(gx, p["x"], p["z"], p["flat_radius_m"], half, step)
            d = np.hypot(gx[sl] - p["x"], gz[sl] - p["z"])
            m = d <= p["flat_radius_m"]
            hv = h[sl][m]
            mins = min(mins, float(hv.min()) - water_y)
            maxs = max(maxs, float(hv.max() - hv.min()))
            sl2 = _window(gx, p["x"], p["z"], 40.0, half, step)
            d2 = np.hypot(gx[sl2] - p["x"], gz[sl2] - p["z"])
            rm = rim_mask[sl2] & (d2 < 40.0)
            out.setdefault("min_cliff_face_dist_m", 40.0)
            if rm.any():
                out["min_cliff_face_dist_m"] = min(out["min_cliff_face_dist_m"], float(d2[rm].min()))
        out["pad_min_above_water_m"] = round(mins, 2)
        out["pad_relief_m"] = round(maxs, 3)
        out["dist_to_camp_clearing_m"] = round(math.hypot(lm["x"] - ctx["camp"][0], lm["z"] - ctx["camp"][1]), 1)
        out["dist_to_waterfall_drop_m"] = round(min(
            _seg_dist(lm["x"], lm["z"], wf["lip"], wf["pool"]) for wf in ctx["waterfalls"]), 1)
        out["ok"] = bool(mins > 0.9 and out["dist_to_camp_clearing_m"] > 125.0 and out["dist_to_waterfall_drop_m"] > 100.0
                         and out["min_cliff_face_dist_m"] >= 20.0 and maxs < 0.6)
        res.append(out)
    return res


def _seg_dist(x, z, a, b):
    ax, az = a
    bx, bz = b
    dx, dz = bx - ax, bz - az
    t = max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz + 1e-9)))
    return math.hypot(x - (ax + t * dx), z - (az + t * dz))


# ---------------------------------------------------------------------------
# Low-poly model builder
# ---------------------------------------------------------------------------
class MB:
    def __init__(self, seed=0):
        self.v = []
        self.f = []
        self.c = []
        self.rng = np.random.default_rng(seed)

    def col(self, c, jit=0.07):
        k = 1.0 + (self.rng.random() - 0.5) * 2.0 * jit
        return tuple(float(x) for x in np.clip(np.array(c) * k, 0.0, 1.0))

    def face(self, pts, c, center):
        pts = [np.array(p, dtype=float) for p in pts]
        nrm = np.cross(pts[1] - pts[0], pts[2] - pts[0])
        if np.linalg.norm(nrm) < 1e-9:
            return
        cen = sum(pts) / len(pts)
        if np.dot(nrm, cen - center) < 0:
            pts = pts[::-1]
        base = len(self.v)
        self.v.extend(tuple(float(q) for q in p) for p in pts)
        self.f.append(tuple(range(base, base + len(pts))))
        self.c.append(self.col(c))

    def hexa(self, corners, c):
        pts = [np.array(p, dtype=float) for p in corners]
        center = sum(pts) / 8.0
        for idx in ((0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
            self.face([pts[i] for i in idx], c, center)

    def box(self, cx, cy, cz, sx, sy, sz, c, yaw=0.0):
        ca, sa = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
        pts = []
        for zz in (-1, 1):
            for (xx, yy) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                lx, ly = xx * sx / 2.0, yy * sy / 2.0
                pts.append((cx + lx * ca - ly * sa, cy + lx * sa + ly * ca, cz + zz * sz / 2.0))
        self.hexa(pts, c)

    def beam(self, p0, p1, ws, wt, c):
        p0 = np.array(p0, dtype=float)
        p1 = np.array(p1, dtype=float)
        d = p1 - p0
        L = np.linalg.norm(d)
        if L < 1e-6:
            return
        d = d / L
        up = np.array([0.0, 0.0, 1.0])
        if abs(np.dot(d, up)) > 0.98:
            up = np.array([1.0, 0.0, 0.0])
        s = np.cross(d, up)
        s = s / np.linalg.norm(s)
        t = np.cross(d, s)
        t = t / np.linalg.norm(t)
        pts = []
        for p in (p0, p1):
            for (a, b) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                pts.append(p + s * a * ws / 2.0 + t * b * wt / 2.0)
        self.hexa(pts, c)

    def frustum(self, cx, cy, z0, z1, r0, r1, sides, c, yaw=0.0, jit=0.0):
        ring0, ring1 = [], []
        for k in range(sides):
            a = math.radians(yaw) + 2.0 * math.pi * k / sides
            j = 1.0 + (self.rng.random() - 0.5) * 2.0 * jit
            ring0.append((cx + math.cos(a) * r0 * j, cy + math.sin(a) * r0 * j, z0))
            ring1.append((cx + math.cos(a) * r1 * j, cy + math.sin(a) * r1 * j, z1))
        center = np.array([cx, cy, (z0 + z1) * 0.5])
        self.face(ring0, c, center)
        apex = r1 <= 1e-6
        if not apex:
            self.face(ring1, c, center)
        for k in range(sides):
            k2 = (k + 1) % sides
            if apex:
                self.face([ring0[k], ring0[k2], (cx, cy, z1)], c, center)
            else:
                self.face([ring0[k], ring0[k2], ring1[k2], ring1[k]], c, center)

    def gable(self, cx, cy, z0, length, width, rise, c, c2, yaw=0.0):
        ca, sa = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))

        def T(x, y, z):
            return (cx + x * ca - y * sa, cy + x * sa + y * ca, z)
        w, l = width / 2.0, length / 2.0
        A, B, C, D = T(-w, -l, z0), T(w, -l, z0), T(w, l, z0), T(-w, l, z0)
        E, F = T(0, -l, z0 + rise), T(0, l, z0 + rise)
        center = np.array(T(0, 0, z0 + rise * 0.3))
        self.face([A, E, F, D], c, center)
        self.face([B, C, F, E], c2, center)
        self.face([A, B, E], c, center)
        self.face([D, C, F], c, center)
        self.face([A, B, C, D], c, center)

    def blob(self, cx, cy, z0, r, h, c, sides=7, top=0.62):
        self.frustum(cx, cy, z0, z0 + h, r, r * top, sides, c, yaw=self.rng.random() * 360.0, jit=0.2)


WOOD = (0.46, 0.31, 0.17)
WOOD_DARK = (0.30, 0.20, 0.12)
WOOD_LIGHT = (0.64, 0.48, 0.27)
ROOF = (0.26, 0.16, 0.11)
ROOF2 = (0.34, 0.20, 0.13)
STONE = (0.52, 0.52, 0.54)
STONE_DARK = (0.38, 0.38, 0.42)
STONE_LIGHT = (0.64, 0.63, 0.62)
MOSS = (0.30, 0.38, 0.24)


def build_tower(H, seed):
    mb = MB(seed)
    base, top = 5.6, 3.6
    zp = H - 3.4
    corners = [(-1, -1), (1, -1), (1, 1), (-1, 1)]

    def leg(z, sx, sy):
        hh = (base + (top - base) * min(z, zp) / zp) / 2.0
        return (sx * hh, sy * hh, z)

    for sx, sy in corners:
        mb.beam(leg(-1.4, sx, sy), leg(zp, sx, sy), 0.4, 0.4, WOOD)
        mb.beam(leg(zp, sx, sy), (sx * top / 2.0, sy * top / 2.0, zp + 2.4), 0.3, 0.3, WOOD)
    levels = [0.0, zp * 0.34, zp * 0.67, zp]
    for lv in levels[1:]:
        for i in range(4):
            a, b = corners[i], corners[(i + 1) % 4]
            mb.beam(leg(lv, *a), leg(lv, *b), 0.24, 0.24, WOOD_DARK)
    for k in range(3):
        for i in range(4):
            a, b = corners[i], corners[(i + 1) % 4]
            if (k + i) % 2 == 0:
                mb.beam(leg(levels[k], *a), leg(levels[k + 1], *b), 0.18, 0.18, WOOD_DARK)
            else:
                mb.beam(leg(levels[k], *b), leg(levels[k + 1], *a), 0.18, 0.18, WOOD_DARK)
    mb.box(0, 0, zp - 0.16, 4.7, 4.7, 0.32, WOOD_LIGHT)
    for k in range(-2, 3):
        mb.box(k * 0.9, 0, zp - 0.5, 0.22, 4.6, 0.3, WOOD_DARK)
    rh = 2.3
    for sx, sy in corners:
        mb.beam((sx * rh, sy * rh, zp), (sx * rh, sy * rh, zp + 1.1), 0.14, 0.14, WOOD)
    for (a, b, gap) in (((-rh, -rh), (rh, -rh), False), ((-rh, rh), (-0.62, rh), True), ((0.62, rh), (rh, rh), True),
                        ((-rh, -rh), (-rh, rh), False), ((rh, -rh), (rh, rh), False)):
        for zz in (zp + 1.05, zp + 0.55):
            mb.beam((a[0], a[1], zz), (b[0], b[1], zz), 0.1, 0.1, WOOD)
    for sx, sy in corners:
        mb.beam((sx * 1.95, sy * 1.95, zp), (sx * 1.95, sy * 1.95, zp + 2.4), 0.16, 0.16, WOOD)
    mb.frustum(0, 0, zp + 2.4, H, 3.7, 0.0, 4, ROOF, yaw=45.0)
    mb.frustum(0, 0, zp + 2.3, zp + 2.45, 3.9, 3.75, 4, ROOF2, yaw=45.0)
    yf = lambda z: (base + (top - base) * min(z, zp) / zp) / 2.0 + 0.14
    top_z = zp + 1.15
    for sx in (-0.4, 0.4):
        mb.beam((sx, yf(0.0), -0.4), (sx, yf(top_z) + 0.02, top_z), 0.1, 0.09, WOOD_LIGHT)
    z = 0.4
    while z < top_z:
        mb.box(0, yf(z), z, 0.82, 0.07, 0.07, WOOD_LIGHT)
        z += 0.5
    return mb


def build_cabin(seed):
    mb = MB(seed)
    W, D, layers, lh = 6.6, 4.8, 6, 0.42
    mb.box(0, 0, 1.2, W - 0.5, D - 0.5, 2.4, WOOD_DARK)
    for i in range(layers):
        z = (i + 0.5) * lh
        c1 = WOOD if i % 2 == 0 else (0.40, 0.27, 0.15)
        ex, ey = 0.5 * (i % 2), 0.5 * ((i + 1) % 2)
        for sy in (-1, 1):
            mb.box(0, sy * D / 2.0, z, W + ex, lh * 0.96, lh * 0.96, c1)
        for sx in (-1, 1):
            mb.box(sx * W / 2.0, 0, z, lh * 0.96, D + ey, lh * 0.96, c1)
    gz0 = layers * lh
    mb.gable(0, 0, gz0 - 0.05, W + 1.5, D + 1.7, 1.7, ROOF, ROOF2, yaw=90.0)
    mb.box(-1.1, D / 2.0 + 0.06, 0.98, 1.0, 0.14, 1.95, (0.22, 0.14, 0.09))
    mb.box(1.5, D / 2.0 + 0.06, 1.5, 1.1, 0.14, 0.9, (0.22, 0.30, 0.36))
    mb.box(-1.1, D / 2.0 + 0.55, 0.1, 1.8, 0.9, 0.22, STONE_DARK)
    mb.box(W / 2.0 + 0.45, 0.2, 2.2, 0.9, 1.1, 4.4, STONE)
    mb.box(W / 2.0 + 0.45, 0.2, 4.45, 1.1, 1.3, 0.2, STONE_DARK)
    for r in range(3):
        for k in range(4 - r):
            mb.beam((-W / 2.0 - 1.0, -1.4 + k * 0.62 + r * 0.31, 0.2 + r * 0.3), (-W / 2.0 - 0.15, -1.4 + k * 0.62 + r * 0.31, 0.2 + r * 0.3), 0.3, 0.3, WOOD)
    return mb


def build_footbridge(L, seed):
    mb = MB(seed)
    wd = 2.2
    n = max(4, int(L / 0.62))
    pl = L / n
    for i in range(n):
        y = -L / 2.0 + (i + 0.5) * pl
        mb.box(0, y, 0.28, wd, pl * 0.9, 0.14, WOOD_LIGHT if i % 2 == 0 else WOOD)
    for sx in (-0.8, 0.8):
        mb.beam((sx, -L / 2.0, -0.02), (sx, L / 2.0, -0.02), 0.24, 0.32, WOOD_DARK)
    for sx in (-1.0, 1.0):
        ny = max(2, int(L / 2.8))
        ys = [-L / 2.0 + 0.3 + (L - 0.6) * k / ny for k in range(ny + 1)]
        for y in ys:
            mb.beam((sx, y, 0.1), (sx, y, 1.3), 0.15, 0.15, WOOD)
        for a, b in zip(ys[:-1], ys[1:]):
            for zz in (1.15, 0.7):
                mb.beam((sx, a, zz), (sx, b, zz), 0.1, 0.1, WOOD)
    for sy in (-1, 1):
        y = sy * (L / 2.0 - 0.9)
        for sx in (-1.0, 1.0):
            mb.beam((sx, y, -2.8), (sx, y, 0.1), 0.34, 0.34, WOOD_DARK)
        mb.beam((-1.0, y, -0.9), (1.0, y, -0.9), 0.22, 0.22, WOOD_DARK)
        mb.beam((-1.0, y, -0.5), (1.0, y, 0.0), 0.14, 0.14, WOOD_DARK)
    return mb


def build_stone_bridge(span, seed):
    mb = MB(seed)
    wd = 4.6
    L = span + 8.0
    nb = max(4, int(L / 2.2))
    bl = L / nb
    for i in range(nb):
        y = -L / 2.0 + (i + 0.5) * bl
        c = STONE if i % 2 == 0 else STONE_LIGHT
        mb.box(0, y, -0.325, wd, bl * 0.97, 1.35, c)
        for sx in (-1, 1):
            mb.box(sx * (wd / 2.0 - 0.3), y, 0.8, 0.6, bl * 0.97, 0.9, STONE_DARK if i % 2 == 0 else STONE)
            mb.box(sx * (wd / 2.0 - 0.3), y, 1.3, 0.8, bl * 0.97, 0.14, STONE_LIGHT)
    for sy in (-1, 1):
        yc = sy * (span / 2.0 + 2.0)
        mb.box(0, yc, -3.8, wd - 0.2, 4.0, 6.4, STONE_DARK)
        mb.box(0, yc + sy * 1.2, -3.8, wd + 0.5, 1.6, 6.4, STONE)
    rise = float(np.clip(span * 0.2, 2.0, 4.5))
    Ri = (span * span / 4.0 + rise * rise) / (2.0 * rise)
    Cz = -1.0 - Ri
    phi = math.asin(min(1.0, (span / 2.0) / Ri))
    N = max(9, int(span / 2.2) | 1)
    angs = [-phi + 2.0 * phi * (k + 0.5) / N for k in range(N)]
    thick = 0.95
    for k, a in enumerate(angs):
        pi = (0.0, Ri * math.sin(a), Cz + Ri * math.cos(a))
        po = (0.0, (Ri + thick) * math.sin(a), Cz + (Ri + thick) * math.cos(a))
        mb.beam(pi, po, wd - 0.5, 2.0 * Ri * phi / N * 1.03, STONE_LIGHT if k % 2 == 0 else STONE)
    edges = [-phi + 2.0 * phi * k / N for k in range(N + 1)]
    for sx in (-1, 1):
        for k in range(N):
            a0, a1 = edges[k], edges[k + 1]
            p0 = ((Ri + thick) * math.sin(a0), Cz + (Ri + thick) * math.cos(a0))
            p1 = ((Ri + thick) * math.sin(a1), Cz + (Ri + thick) * math.cos(a1))
            top_z = -0.65
            if top_z - max(p0[1], p1[1]) < 0.05:
                continue
            x0, x1 = sx * (wd / 2.0 - 0.45), sx * (wd / 2.0 - 0.15)
            corners = [(x0, p0[0], p0[1]), (x1, p0[0], p0[1]), (x1, p1[0], p1[1]), (x0, p1[0], p1[1]),
                       (x0, p0[0], top_z), (x1, p0[0], top_z), (x1, p1[0], top_z), (x0, p1[0], top_z)]
            mb.hexa(corners, STONE_DARK)
    return mb


def build_ruined_tower(seed):
    mb = MB(seed)
    R, n, t = 3.4, 10, 1.0
    hv = [9.6, 8.7, 7.4, 5.6, 4.0, 3.2, 4.4, 6.8, 8.4, 9.2]
    ang = [2.0 * math.pi * k / n for k in range(n)]
    outer = [(R * math.cos(a), R * math.sin(a)) for a in ang]
    inner = [((R - t) * math.cos(a), (R - t) * math.sin(a)) for a in ang]
    wall_c = (0.50, 0.49, 0.50)
    for k in range(n):
        k2 = (k + 1) % n
        for sub in range(2):
            f0, f1 = sub / 2.0, (sub + 1) / 2.0

            def lerp(p, q, f):
                return (p[0] + (q[0] - p[0]) * f, p[1] + (q[1] - p[1]) * f)
            o0, o1 = lerp(outer[k], outer[k2], f0), lerp(outer[k], outer[k2], f1)
            i0, i1 = lerp(inner[k], inner[k2], f0), lerp(inner[k], inner[k2], f1)
            h0 = hv[k] + (hv[k2] - hv[k]) * f0 + (mb.rng.random() - 0.5) * 1.3
            h1 = hv[k] + (hv[k2] - hv[k]) * f1 + (mb.rng.random() - 0.5) * 1.3
            zb = -0.7
            if k == 2:
                zb = 2.5
                h0, h1 = max(h0, 3.3), max(h1, 3.3)
            c = MOSS if mb.rng.random() < 0.16 else (wall_c if (k + sub) % 2 == 0 else (0.43, 0.43, 0.45))
            corners = [(o0[0], o0[1], zb), (o1[0], o1[1], zb), (i1[0], i1[1], zb), (i0[0], i0[1], zb),
                       (o0[0], o0[1], h0), (o1[0], o1[1], h1), (i1[0], i1[1], h1), (i0[0], i0[1], h0)]
            mb.hexa(corners, c)
    mb.frustum(0, 0, 0.0, 0.25, 2.5, 2.5, 10, STONE_DARK)
    for k in range(11):
        a = mb.rng.random() * 2.0 * math.pi
        r = 4.3 + mb.rng.random() * 2.2
        sz = 0.5 + mb.rng.random() * 0.9
        mb.box(r * math.cos(a), r * math.sin(a), sz * 0.3, sz * 1.4, sz, sz * 0.7, STONE if k % 3 else MOSS, yaw=mb.rng.random() * 90.0)
    mb.beam((-2.0, 4.6, 0.6), (1.2, 5.8, 0.3), 1.0, 1.1, STONE_DARK)
    return mb


def build_kiln_shed(seed):
    mb = MB(seed)
    earth, soot = (0.30, 0.22, 0.15), (0.10, 0.09, 0.09)
    rings = [(0.0, 0.75, 3.5, 3.25), (0.75, 1.5, 3.25, 2.65), (1.5, 2.1, 2.65, 1.7), (2.1, 2.55, 1.7, 0.85)]
    for i, (z0, z1, r0, r1) in enumerate(rings):
        mb.frustum(0, 0, z0, z1, r0, r1, 10, earth if i % 2 == 0 else (0.25, 0.18, 0.12), yaw=18.0 * i, jit=0.04)
    mb.frustum(0, 0, 2.5, 3.2, 0.55, 0.42, 8, soot)
    for k in range(10):
        a = 2.0 * math.pi * k / 10
        mb.box(3.75 * math.cos(a), 3.75 * math.sin(a), 0.22, 1.1, 0.6, 0.44, STONE, yaw=math.degrees(a) + 90.0)
    for a in (40.0, 160.0, 280.0):
        mb.box(2.95 * math.cos(math.radians(a)), 2.95 * math.sin(math.radians(a)), 0.45, 0.5, 0.5, 0.35, soot, yaw=a)
    sx0 = 8.2
    mb.box(sx0, -1.7, 1.3, 4.6, 0.25, 2.6, WOOD_DARK)
    for sg in (-1, 1):
        mb.box(sx0 + sg * 2.2, 0.0, 1.0, 0.25, 3.4, 2.0, WOOD)
    for sg in (-1, 1):
        mb.beam((sx0 + sg * 2.25, -1.7, -0.3), (sx0 + sg * 2.25, -1.7, 2.7), 0.3, 0.3, WOOD)
        mb.beam((sx0 + sg * 2.25, 1.7, -0.3), (sx0 + sg * 2.25, 1.7, 2.0), 0.3, 0.3, WOOD)
    mb.hexa([(sx0 - 2.8, -2.1, 2.65), (sx0 + 2.8, -2.1, 2.65), (sx0 + 2.8, 2.3, 1.95), (sx0 - 2.8, 2.3, 1.95),
             (sx0 - 2.8, -2.1, 2.9), (sx0 + 2.8, -2.1, 2.9), (sx0 + 2.8, 2.3, 2.2), (sx0 - 2.8, 2.3, 2.2)], ROOF)
    mb.frustum(sx0 - 1.0, 3.5, 0.0, 0.6, 0.42, 0.38, 7, WOOD_LIGHT)
    mb.box(sx0 - 1.0, 3.5, 0.62, 0.9, 0.12, 0.08, WOOD_DARK, yaw=15.0)
    for r in range(3):
        for k in range(4 - r):
            mb.beam((sx0 + 3.2, -1.5 + k * 0.7 + r * 0.35, 0.22 + r * 0.38), (sx0 + 4.8, -1.5 + k * 0.7 + r * 0.35, 0.22 + r * 0.38), 0.34, 0.34, WOOD)
    return mb


def build_cairn(variant, seed):
    mb = MB(seed)
    stones = [(1.25, 0.6), (1.0, 0.52), (0.8, 0.48), (0.6, 0.42), (0.4, 0.36)] if variant == "pile" else [(1.2, 0.5), (0.95, 0.45), (0.7, 0.4)]
    z = 0.0
    for i, (r, hh) in enumerate(stones):
        mb.blob(mb.rng.uniform(-0.12, 0.12), mb.rng.uniform(-0.12, 0.12), z, r, hh, STONE if i % 2 == 0 else STONE_DARK)
        z += hh * 0.92
    for k in range(7):
        a = 2.0 * math.pi * k / 7 + mb.rng.random() * 0.3
        mb.blob(math.cos(a) * 1.65, math.sin(a) * 1.65, 0.0, 0.5, 0.38, STONE_DARK if k % 2 else MOSS)
    if variant != "pile":
        mb.box(0, 0, z + 0.85, 0.55, 0.34, 1.7, STONE_LIGHT, yaw=8.0)
        mb.box(0, 0, z + 1.0, 0.58, 0.37, 0.24, (0.75, 0.12, 0.10), yaw=8.0)
        mb.box(0, 0, z + 1.35, 0.58, 0.37, 0.24, (0.95, 0.93, 0.88), yaw=8.0)
    return mb


def build_model(lm, seed):
    t = lm["type"]
    if t == "lookout_tower":
        return build_tower(lm["model_height_m"], seed)
    if t == "hunter_cabin":
        return build_cabin(seed)
    if t == "wooden_footbridge":
        return build_footbridge(lm["deck_length_m"], seed)
    if t == "stone_bridge":
        return build_stone_bridge(lm["span_m"], seed)
    if t == "ruined_watchtower":
        return build_ruined_tower(seed)
    if t == "charcoal_kiln_shed":
        return build_kiln_shed(seed)
    return build_cairn(lm["variant"], seed)


def add_landmarks_to_scene(scene, landmarks, mat):
    coll = bpy.data.collections.new("Landmarks")
    scene.collection.children.link(coll)
    objs = {}
    for k, lm in enumerate(landmarks):
        mb = build_model(lm, 1000 + k * 17)
        mesh = bpy.data.meshes.new(lm["id"] + "_Mesh")
        mesh.from_pydata(mb.v, [], mb.f)
        mesh.polygons.foreach_set("use_smooth", [False] * len(mesh.polygons))
        attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        loop_cols = np.empty((len(mesh.loops), 4), dtype=np.float32)
        for pi, poly in enumerate(mesh.polygons):
            c = mb.c[pi]
            for li in poly.loop_indices:
                loop_cols[li] = (c[0], c[1], c[2], 1.0)
        attr.data.foreach_set("color", loop_cols.ravel())
        mesh.materials.append(mat)
        obj = bpy.data.objects.new("Landmark_%s_%s" % (lm["id"], lm["type"]), mesh)
        obj.location = (lm["x"], lm["z"], lm["ground_y_m"] + lm["height_offset_m"])
        obj.rotation_euler = (0.0, 0.0, -math.radians(lm["yaw_deg"]))
        coll.objects.link(obj)
        objs[lm["id"]] = obj
    return objs
