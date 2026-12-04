#!/usr/bin/env python3
"""
Ground layers and forest openings for terrain v3 (numpy only, band-wise so the 4096^2 maps stay small in memory).

* plan_features(): natural glades, clear-cut areas, a trail network (Dijkstra on a 24 m cost grid) and the masks the tree
  sampler multiplies into the forest density (trees keep their 100,000 total, the scale is re-solved around the openings).
* build_ground_maps(): 8 terrain layers as two RGBA control maps (the 8-layer / 2-pass layout of world-map-design.md section 3.2)
  plus a 4-channel detail overlay (snow, scree, needle litter, moss patches) and a biome id map, all 4096 x 4096 (1.5 m / px).
* export_ground(): writes the PNGs and world_ground_layers.json (layers, channel mapping, documented rules).

Coordinates: world x = east, z = north, metres, origin = map centre. In memory row 0 = z -3072 (south); the PNG files are
flipped so that the top row is north (same as world_heightmap_16bit.png).
"""

import heapq
import json
import math
import os
import zlib

import numpy as np

from terrain_landmarks import _box_max, _box_mean, smoothstep

SPLAT_RES = 4096
HALF = 3072.0
SPLAT_M = 2.0 * HALF / SPLAT_RES
GRID_STEP = 2.0 * HALF / 2048.0

LAYERS = [
    dict(index=0, key="forest_floor", unity_layer="TerrainLayer_ForestFloor", texture="LP_Grass.png", rgb=(0.22, 0.40, 0.12),
         usage="forest grass: start clearing, lowland, hill country, plateaus"),
    dict(index=1, key="moss", unity_layer="TerrainLayer_Moss", texture="LP_GrassDark.png", rgb=(0.10, 0.27, 0.12),
         usage="deep moss: old-growth forest, wet shaded ground, shore moss"),
    dict(index=2, key="bare_earth_mud", unity_layer="TerrainLayer_BareEarth", texture="LP_Dirt.png", rgb=(0.34, 0.23, 0.14),
         usage="mud / bare earth: clear-cuts, landmark pads, trail fringes, muddy glade patches"),
    dict(index=3, key="packed_trail", unity_layer="TerrainLayer_PackedTrail", texture="LP_Path.png", rgb=(0.55, 0.45, 0.30),
         usage="packed trails: forest road, haul trails and footpaths, house apron"),
    dict(index=4, key="rock", unity_layer="TerrainLayer_Rock", texture="LP_Rock.png", rgb=(0.22, 0.21, 0.24),
         usage="steep slopes (> 22 deg), rock edge, high ground (> 128 m)"),
    dict(index=5, key="swamp_peat", unity_layer="TerrainLayer_SwampPeat", texture="LP_SwampPeat.png", rgb=(0.17, 0.20, 0.09),
         usage="moor / swamp wet peat"),
    dict(index=6, key="riverbed_gravel", unity_layer="TerrainLayer_Riverbed", texture="LP_Riverbed.png", rgb=(0.52, 0.48, 0.36),
         usage="river and lake banks, gravel bars, shallow beds"),
    dict(index=7, key="charred_ash", unity_layer="TerrainLayer_CharredAsh", texture="LP_CharredAsh.png", rgb=(0.14, 0.125, 0.12),
         usage="burnt forest scars 6A / 6B"),
]

DETAIL = [
    dict(channel="R", key="snow", rgb=(0.94, 0.96, 1.0), suggested_unity="extra TerrainLayer L8 or shader overlay, alpha = coverage"),
    dict(channel="G", key="scree", rgb=(0.40, 0.39, 0.40), suggested_unity="extra TerrainLayer L9 (rock chips) or Rock layer with lighter tint"),
    dict(channel="B", key="needle_litter", rgb=(0.42, 0.26, 0.11), suggested_unity="extra TerrainLayer L10 (brown needle floor) under conifers"),
    dict(channel="A", key="moss_patches", rgb=(0.12, 0.36, 0.10), suggested_unity="extra TerrainLayer L11 or Moss layer boost, alpha = coverage"),
]

BIOME_BASE = {
    1: {0: 1.00},
    2: {0: 0.82, 1: 0.18},
    3: {5: 0.70, 1: 0.15, 0: 0.15},
    4: {4: 0.40, 0: 0.60},
    5: {1: 0.78, 0: 0.22},
    6: {7: 0.66, 2: 0.18, 0: 0.10, 4: 0.06},
    7: {0: 0.90, 1: 0.10},
}

RULES = [
    "1 base: weights = sum over biomes of softBiome_k * BIOME_BASE_k (softBiome = biome one-hot box-blurred 9x9 samples = 27 m); "
    "the Moss weight is multiplied by (0.5 + noise18m), the Charred ash weight by (0.55 + 0.9 * noise18m) and the vector is renormalised",
    "2 shore moss (B1/B2/B7 only): lerp towards Moss by 0.45 * (1 - smoothstep(4, 30, distToWater)) * (0.5 + 0.5 * noise18m)",
    "3 rock: a = max(smoothstep(22, 34, slopeDeg), 0.9 * smoothstep(128, 160, heightM)) * clamp(0.85 + 0.3 * noise6m); lerp towards Rock by a",
    "4 river and lake banks: a = (1 - smoothstep(1.5, 9, distToWater)) * (1 - smoothstep(26, 40, slopeDeg)); lerp towards Riverbed gravel by a "
    "(distToWater < 0 inside water, so the bed is gravel)",
    "5 mud on landmark pads: lerp towards BareEarth by 0.85 * padMask; start house apron: lerp towards PackedTrail by "
    "0.7 * (1 - smoothstep(8, 16, distToHouse)); start clearing mud patches: lerp towards BareEarth by 0.3 * smoothstep(0.45, 0.75, noise18m) "
    "inside radius 48 m of the clearing centre",
    "6 clear-cuts: lerp towards BareEarth by 0.88 * cutMask (cutMask is 1 in the cut, soft edge 25 %); glades: lerp towards BareEarth by "
    "0.22 * gladeMask * smoothstep(0.4, 0.7, noise6m)",
    "7 trails: fringe = smoothstep(0.05, 0.55, trail) lerps towards BareEarth (mud) by 0.75 * fringe; core = smoothstep(0.55, 0.9, trail) "
    "lerps towards PackedTrail by 0.92 * core * (1 - 0.35 * softBiome_3) (wetter, muddier trails in the moor)",
    "8 final: clamp to >= 0 and renormalise so the 8 weights sum to 1; stored as uint8 with the 255 sum enforced on the largest channel",
    "detail snow = smoothstep(150, 176, h) * (1 - smoothstep(44, 60, slope)) * clamp(0.7 + 0.6 * noise6m)",
    "detail scree = [smoothstep(88, 120, h) * smoothstep(17, 26, slope) * (1 - smoothstep(36, 48, slope)) + 0.5 * softBiome_4 * "
    "smoothstep(20, 30, slope) * (1 - smoothstep(34, 46, slope))] * (1 - 0.9 * snow) * clamp(0.6 + 0.8 * noise6m)",
    "detail needle litter = (0.8 B1 + 0.9 B4 + 0.9 B7 + 0.5 B5 + 0.25 B2) * smoothstep(0.1, 0.5, forestDensity) * "
    "(1 - mud - trail - rock - gravel - peat weights) * (0.55 + 0.45 * noise18m)",
    "detail moss patches = (0.55 B5 + 0.45 B3 + 0.12 B2 + 0.04 B1) * (0.2 + 0.8 * smoothstep(0.45, 0.7, noise18m)) * (1 - rock - mud - trail weights)",
]


def water_distance(ctx):
    """Returns (distance in m to the nearest river/lake/coast edge, negative in water; open-sea mask). Rivers use the mean half width (w0 + w1) / 2."""
    h, gx, gz = ctx["h"], ctx["gx"], ctx["gz"]
    dist = ctx["dist_to_polyline"]
    dwater = np.full(h.shape, 1e9)
    for rv in ctx["rivers"].values():
        d, _ = dist(gx, gz, rv["pts"], max_r=260.0)
        dwater = np.minimum(dwater, d - 0.5 * (rv["w0"] + rv["w1"]))
    for _, lx, lz, rx, rz, ang, _, _ in ctx["lakes"]:
        a = math.radians(ang)
        ca, sa = math.cos(a), math.sin(a)
        ux = ((gx - lx) * ca + (gz - lz) * sa) / rx
        uz = (-(gx - lx) * sa + (gz - lz) * ca) / rz
        dwater = np.minimum(dwater, (np.sqrt(ux * ux + uz * uz) - 1.0) * min(rx, rz))
    sea_cell = h <= ctx["water_y"] + 0.3
    sea = sea_cell & (dwater > 40.0)
    coast = np.full(h.shape, 1e9)
    sea_f = sea.astype(np.float64)
    for r in range(1, 7):
        coast = np.where((_box_max(sea_f, r) > 0) & (coast > 1e8), r * GRID_STEP, coast)
    dwater = np.minimum(dwater, coast)
    dwater = np.where(sea_cell, np.minimum(dwater, -1.0), dwater)
    return dwater, sea


def _window(x, z, r, n):
    c0 = max(0, int((x - r + HALF) / GRID_STEP) - 1)
    c1 = min(n, int((x + r + HALF) / GRID_STEP) + 3)
    r0 = max(0, int((z - r + HALF) / GRID_STEP) - 1)
    r1 = min(n, int((z + r + HALF) / GRID_STEP) + 3)
    return slice(r0, r1), slice(c0, c1)


def _ellipse_r(gx, gz, cx, cz, rx, rz, ang_rad):
    ca, sa = math.cos(ang_rad), math.sin(ang_rad)
    ux = ((gx - cx) * ca + (gz - cz) * sa) / rx
    uz = (-(gx - cx) * sa + (gz - cz) * ca) / rz
    return np.sqrt(ux * ux + uz * uz)


def _chaikin(pts, rounds):
    for _ in range(rounds):
        out = [pts[0]]
        for i in range(len(pts) - 1):
            a, b = pts[i], pts[i + 1]
            out.append((0.75 * a[0] + 0.25 * b[0], 0.75 * a[1] + 0.25 * b[1]))
            out.append((0.25 * a[0] + 0.75 * b[0], 0.25 * a[1] + 0.75 * b[1]))
        out.append(pts[-1])
        pts = out
    return pts


def _resample(pts, spacing):
    out = [pts[0]]
    carry = 0.0
    for i in range(len(pts) - 1):
        ax, az = pts[i]
        bx, bz = pts[i + 1]
        seg = math.hypot(bx - ax, bz - az)
        if seg < 1e-9:
            continue
        t = spacing - carry
        while t <= seg:
            out.append((ax + (bx - ax) * t / seg, az + (bz - az) * t / seg))
            t += spacing
        carry = seg - (t - spacing)
    out.append(pts[-1])
    return out


class TrailPlanner:
    """Multi-source Dijkstra on a 24 m grid; every new target links to the closest part of the existing network."""

    def __init__(self, ctx, dwater, sea):
        sub = 8
        self.sub = sub
        self.n = (ctx["h"].shape[0] - 1) // sub + 1
        h, slope, forest = ctx["h"], ctx["slope"], ctx["forest"]
        sl = slope[::sub, ::sub]
        dw = dwater[::sub, ::sub]
        cost = 1.0 + 0.10 * np.maximum(sl - 5.0, 0.0) ** 1.6 + 0.35 * forest[::sub, ::sub]
        cost = cost + np.where(dw < 6.0, 34.0, 0.0)
        cost = np.where(sl > 27.0, 1e6, cost)
        cost = np.where(sea[::sub, ::sub], 1e6, cost)
        self.cost = cost.astype(np.float64)
        self.network = set()

    def node_of(self, x, z):
        i = int(round((z + HALF) / (GRID_STEP * self.sub)))
        j = int(round((x + HALF) / (GRID_STEP * self.sub)))
        return min(max(i, 0), self.n - 1), min(max(j, 0), self.n - 1)

    def xz_of(self, node):
        return (node[1] * GRID_STEP * self.sub - HALF, node[0] * GRID_STEP * self.sub - HALF)

    def connect(self, x, z):
        start = self.node_of(x, z)
        if self.cost[start] >= 1e5:
            return None
        n = self.n
        dist = {start: 0.0}
        prev = {}
        heap = [(0.0, start)]
        goal = None
        while heap:
            d, u = heapq.heappop(heap)
            if d > dist.get(u, 1e18):
                continue
            if u in self.network:
                goal = u
                break
            ui, uj = u
            for di in (-1, 0, 1):
                for dj in (-1, 0, 1):
                    if di == 0 and dj == 0:
                        continue
                    vi, vj = ui + di, uj + dj
                    if vi < 0 or vj < 0 or vi >= n or vj >= n:
                        continue
                    c = self.cost[vi, vj]
                    if c >= 1e5:
                        continue
                    nd = d + 0.5 * (c + self.cost[ui, uj]) * (1.4142 if di and dj else 1.0)
                    v = (vi, vj)
                    if nd < dist.get(v, 1e18):
                        dist[v] = nd
                        prev[v] = u
                        heapq.heappush(heap, (nd, v))
        if goal is None:
            return None
        path = [goal]
        while path[-1] != start:
            path.append(prev[path[-1]])
        # path runs goal -> start; add every node to the network
        for nd_ in path:
            self.network.add(nd_)
        return [self.xz_of(p) for p in path]


def plan_features(ctx, seed=2468):
    """Glades, clear-cuts and trails. ctx: h, gx, gz, slope, forest, biome, landmarks, rivers, lakes, water_y, camp, noise,
    dist_to_polyline, road_pts, house_xz."""
    h, gx, gz, slope, forest, biome = ctx["h"], ctx["gx"], ctx["gz"], ctx["slope"], ctx["forest"], ctx["biome"]
    n = h.shape[0]
    rng = np.random.default_rng(seed)
    noise = ctx["noise"]
    camp = ctx["camp"]
    dwater, sea = water_distance(ctx)
    dcamp = np.hypot(gx - camp[0], gz - camp[1])

    pads = [(p["x"], p["z"], p["blend_radius_m"], p["flat_radius_m"]) for lm in ctx["landmarks"] for p in lm["pads"]]
    pad_w = np.zeros(h.shape)
    pad_near = np.zeros(h.shape, dtype=bool)
    for px, pz, rb, rf in pads:
        sl = _window(px, pz, rb + 12.0, n)
        d = np.hypot(gx[sl] - px, gz[sl] - pz)
        pad_w[sl] = np.maximum(pad_w[sl], 1.0 - smoothstep(rf * 0.85, rf * 1.45, d))
        pad_near[sl] |= d < rb + 25.0

    def pick_sites(allowed, count, min_sep, other, tries, order_key=None):
        iz, ix = np.where(allowed)
        if iz.size == 0:
            return []
        sel = rng.choice(iz.size, size=min(tries, iz.size), replace=False)
        cand = [(float(gx[iz[k], ix[k]]), float(gz[iz[k], ix[k]])) for k in sel]
        if order_key is not None:
            cand.sort(key=order_key)
        out = []
        for x, z in cand:
            if all(math.hypot(x - ox, z - oz) >= min_sep for ox, oz in out + other):
                out.append((x, z))
                if len(out) >= count:
                    break
        return out

    biome_ok_glade = np.isin(biome, (1, 2, 5, 7))
    allowed_glade = (forest > 0.6) & (slope < 9.0) & (dwater > 14.0) & (h > 1.0) & (dcamp > 180.0) & biome_ok_glade & ~pad_near
    pad_pts = [(p[0], p[1]) for p in pads]
    biome_ok_cut = np.isin(biome, (1, 2, 7))
    allowed_cut = (forest > 0.72) & (slope < 7.0) & (dwater > 40.0) & (dcamp > 260.0) & (dcamp < 2400.0) & biome_ok_cut & ~pad_near
    cut_sites = pick_sites(allowed_cut, 14, 330.0, pad_pts, 6000, order_key=lambda p: math.hypot(p[0] - camp[0], p[1] - camp[1]) + rng.uniform(0, 520))
    glade_sites = pick_sites(allowed_glade, 64, 115.0, pad_pts + cut_sites, 9000)

    glade_w = np.zeros(h.shape)
    glades = []
    for k, (x, z) in enumerate(glade_sites):
        rx = float(rng.uniform(20.0, 50.0))
        rz = rx * float(rng.uniform(0.62, 1.0))
        ang = float(rng.uniform(0.0, math.pi))
        sl = _window(x, z, max(rx, rz) * 1.7, n)
        r = _ellipse_r(gx[sl], gz[sl], x, z, rx, rz, ang)
        r = r * (1.0 + 0.18 * noise(gx[sl], gz[sl], 0.03, octaves=2, seed=3100 + k))
        glade_w[sl] = np.maximum(glade_w[sl], 1.0 - smoothstep(0.78, 1.05, r))
        glades.append(dict(id="GL%02d" % (k + 1), x=round(x, 1), z=round(z, 1), radius_x_m=round(rx, 1), radius_z_m=round(rz, 1),
                           angle_deg=round(math.degrees(ang), 1)))

    cut_w = np.zeros(h.shape)
    cuts = []
    for k, (x, z) in enumerate(cut_sites):
        lobes = [(x, z, float(rng.uniform(38.0, 72.0)))]
        for _ in range(int(rng.integers(1, 4))):
            a = rng.uniform(0.0, 2.0 * math.pi)
            off = rng.uniform(28.0, 58.0)
            lx, lz = x + math.cos(a) * off, z + math.sin(a) * off
            ix = min(max(int((lx + HALF) / GRID_STEP), 0), n - 1)
            iz = min(max(int((lz + HALF) / GRID_STEP), 0), n - 1)
            if dwater[iz, ix] > 22.0 and slope[iz, ix] < 12.0 and not pad_near[iz, ix]:
                lobes.append((lx, lz, float(rng.uniform(24.0, 44.0))))
        for li, (lx, lz, lr) in enumerate(lobes):
            sl = _window(lx, lz, lr * 1.6, n)
            r = np.hypot(gx[sl] - lx, gz[sl] - lz) / lr
            r = r * (1.0 + 0.22 * noise(gx[sl], gz[sl], 0.035, octaves=2, seed=3300 + k * 7 + li))
            cut_w[sl] = np.maximum(cut_w[sl], 1.0 - smoothstep(0.70, 1.0, r))
        area = float(sum(math.pi * l[2] ** 2 for l in lobes) * 0.8)
        cuts.append(dict(id="CC%02d" % (k + 1), x=round(x, 1), z=round(z, 1), radius_m=round(lobes[0][2], 1), lobes=len(lobes),
                         approx_area_m2=round(area), lobe_list=[[round(a, 1), round(b, 1), round(c, 1)] for a, b, c in lobes]))

    planner = TrailPlanner(ctx, dwater, sea)
    for px, pz in ctx["road_pts"]:
        planner.network.add(planner.node_of(px, pz))
    planner.network.add(planner.node_of(camp[0], camp[1]))
    targets = []
    for lm in ctx["landmarks"]:
        if lm["id"] in ("K1", "C1", "C2", "R1", "T1", "M2"):
            targets.append((lm["id"], lm["x"], lm["z"], 3.0, "footpath"))
    for c in cuts:
        targets.append((c["id"], c["x"], c["z"], 4.6, "haul_trail"))
    targets.sort(key=lambda t: math.hypot(t[1] - camp[0], t[2] - camp[1]))
    trails = []
    for tid, tx, tz, width, kind in targets:
        raw = planner.connect(tx, tz)
        if raw is None or len(raw) < 2:
            continue
        pts = [(tx, tz)] + raw[1:] if len(raw) > 2 else raw
        pts = _chaikin(pts, 3)
        s = np.cumsum([0.0] + [math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]) for i in range(len(pts) - 1)])
        wig = 2.2 * np.sin(s / 38.0 + zlib.crc32(tid.encode()) % 7) * np.minimum(1.0, s / 30.0)
        res = []
        for i, (x, z) in enumerate(pts):
            j = min(i + 1, len(pts) - 1)
            dx, dz = pts[j][0] - pts[max(i - 1, 0)][0], pts[j][1] - pts[max(i - 1, 0)][1]
            ln = math.hypot(dx, dz) + 1e-9
            res.append((x - dz / ln * wig[i], z + dx / ln * wig[i]))
        trails.append(dict(id="TR_" + tid, to=tid, kind=kind, width_m=width, pts=_resample(res, 1.2)))

    road = _resample(list(ctx["road_pts"]), 1.2)
    trails.append(dict(id="TR_FOREST_ROAD", to="forest_road", kind="road", width_m=5.2, pts=road))

    trail_w = np.zeros((SPLAT_RES, SPLAT_RES), dtype=np.uint8)
    for tr in trails:
        hw = tr["width_m"] * 0.5
        rad = int(math.ceil((hw + 2.0) / SPLAT_M)) + 1
        for x, z in tr["pts"]:
            ci = int((x + HALF) / SPLAT_M)
            ri = int((z + HALF) / SPLAT_M)
            r0, r1 = max(ri - rad, 0), min(ri + rad + 1, SPLAT_RES)
            c0, c1 = max(ci - rad, 0), min(ci + rad + 1, SPLAT_RES)
            if r0 >= r1 or c0 >= c1:
                continue
            xs = (np.arange(c0, c1) + 0.5) * SPLAT_M - HALF
            zs = (np.arange(r0, r1) + 0.5) * SPLAT_M - HALF
            d = np.hypot(xs[None, :] - x, zs[:, None] - z)
            v = ((1.0 - smoothstep(hw * 0.7, hw + 1.4, d)) * 255.0).astype(np.uint8)
            blk = trail_w[r0:r1, c0:c1]
            np.maximum(blk, v, out=blk)

    t2048 = trail_w[::2, ::2].astype(np.float32) / 255.0
    t2049 = np.pad(t2048, ((0, 1), (0, 1)), mode="edge")
    trail_clear = np.clip(_box_max(t2049, 1) * 1.15, 0.0, 1.0)
    tree_clear = np.clip(np.maximum(np.maximum(glade_w * 0.97, cut_w * 1.0), trail_clear), 0.0, 1.0)

    return dict(glade_w=glade_w, cut_w=cut_w, pad_w=pad_w, trail_w=trail_w, tree_clear=tree_clear, dwater=dwater, sea=sea,
                glades=glades, cuts=cuts, trails=trails)


def _bilerp_band(field, r0, r1):
    n = field.shape[0]
    jr = np.clip((np.arange(r0, r1) + 0.5) * (SPLAT_M / GRID_STEP), 0, n - 1)
    jc = np.clip((np.arange(SPLAT_RES) + 0.5) * (SPLAT_M / GRID_STEP), 0, n - 1)
    ir = np.minimum(np.floor(jr).astype(int), n - 2)
    ic = np.minimum(np.floor(jc).astype(int), n - 2)
    tr = (jr - ir).astype(np.float32)[:, None]
    tc = (jc - ic).astype(np.float32)[None, :]
    f = field.astype(np.float32, copy=False)
    a = f[ir] * (1.0 - tr) + f[ir + 1] * tr
    return a[:, ic] * (1.0 - tc) + a[:, ic + 1] * tc


class _NoiseBank:
    def __init__(self, seed):
        self.seed = seed
        self.grids = {}

    def band(self, r0, r1, cell_m, salt):
        key = (cell_m, salt)
        if key not in self.grids:
            g = int(math.ceil(2.0 * HALF / cell_m)) + 3
            self.grids[key] = np.random.default_rng(self.seed * 1000 + salt).random((g, g)).astype(np.float32)
        grid = self.grids[key]
        g = grid.shape[0]
        sr = (np.arange(r0, r1) + 0.5) * SPLAT_M / cell_m
        sc = (np.arange(SPLAT_RES) + 0.5) * SPLAT_M / cell_m
        ir, ic = np.floor(sr).astype(int), np.floor(sc).astype(int)
        tr = (sr - ir).astype(np.float32)
        tc = (sc - ic).astype(np.float32)
        tr = (tr * tr * (3.0 - 2.0 * tr))[:, None]
        tc = (tc * tc * (3.0 - 2.0 * tc))[None, :]
        a = grid[ir] * (1.0 - tr) + grid[ir + 1] * tr
        return a[:, ic] * (1.0 - tc) + a[:, ic + 1] * tc


def _sm(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def build_ground_maps(ctx, feats, seed=77, bands=8):
    """Returns dict(ctrl0, ctrl1, detail uint8 (4096,4096,4), biome_id uint8 (4096,4096), row 0 = south)."""
    h, slope, forest, biome = ctx["h"], ctx["slope"], ctx["forest"], ctx["biome"]
    gx, gz = ctx["gx"], ctx["gz"]
    camp = ctx["camp"]
    hx, hz = ctx["house_xz"]
    forest_eff = np.clip(forest * (1.0 - feats["tree_clear"]), 0.0, 1.0)
    soft = [None] + [_box_mean((biome == k).astype(np.float32), 4) for k in range(1, 8)]
    dwater = np.clip(feats["dwater"], -60.0, 400.0)
    dist_house = np.hypot(gx - hx, gz - hz)
    dist_camp = np.hypot(gx - camp[0], gz - camp[1])
    noise = _NoiseBank(seed)
    ctrl = np.zeros((SPLAT_RES, SPLAT_RES, 8), dtype=np.uint8)
    detail = np.zeros((SPLAT_RES, SPLAT_RES, 4), dtype=np.uint8)
    bid = np.zeros((SPLAT_RES, SPLAT_RES), dtype=np.uint8)
    rows = SPLAT_RES // bands
    for b in range(bands):
        r0, r1 = b * rows, (b + 1) * rows
        S = lambda f: _bilerp_band(f, r0, r1)
        hh, sl, fo = S(h), S(slope), S(forest_eff)
        bs = [None] + [S(soft[k]) for k in range(1, 8)]
        dw = S(dwater)
        cut, gl, pad = S(feats["cut_w"]), S(feats["glade_w"]), S(feats["pad_w"])
        trail = feats["trail_w"][r0:r1].astype(np.float32) / 255.0
        n18 = 0.65 * noise.band(r0, r1, 18.0, 1) + 0.35 * noise.band(r0, r1, 9.0, 2)
        n6 = 0.6 * noise.band(r0, r1, 6.0, 3) + 0.4 * noise.band(r0, r1, 3.0, 4)
        dhouse, dcamp = S(dist_house), S(dist_camp)

        w = np.zeros((8,) + hh.shape, dtype=np.float32)
        for k, mix in BIOME_BASE.items():
            for layer, val in mix.items():
                w[layer] += bs[k] * val
        w[1] *= (0.5 + n18)
        w[7] *= (0.55 + 0.9 * n18)
        tot = w.sum(axis=0) + 1e-6
        w /= tot

        def lerp_to(layer, a):
            a = np.clip(a, 0.0, 1.0)
            np.multiply(w, (1.0 - a)[None], out=w)
            w[layer] += a

        shore = (bs[1] + bs[2] + bs[7])
        lerp_to(1, 0.45 * (1.0 - _sm(4.0, 30.0, dw)) * (0.5 + 0.5 * n18) * np.clip(shore, 0.0, 1.0))
        a_rock = np.maximum(_sm(22.0, 34.0, sl), 0.9 * _sm(128.0, 160.0, hh)) * np.clip(0.85 + 0.3 * n6, 0.0, 1.0)
        lerp_to(4, a_rock)
        lerp_to(6, (1.0 - _sm(1.5, 9.0, dw)) * (1.0 - _sm(26.0, 40.0, sl)))
        lerp_to(2, 0.85 * pad)
        lerp_to(3, 0.7 * (1.0 - _sm(8.0, 16.0, dhouse)))
        lerp_to(2, 0.3 * _sm(0.45, 0.75, n18) * (1.0 - _sm(40.0, 56.0, dcamp)))
        lerp_to(2, 0.88 * cut)
        lerp_to(2, 0.22 * gl * _sm(0.4, 0.7, n6))
        lerp_to(2, 0.75 * _sm(0.05, 0.55, trail))
        lerp_to(3, 0.92 * _sm(0.55, 0.9, trail) * (1.0 - 0.35 * bs[3]))
        w = np.maximum(w, 0.0)
        w /= (w.sum(axis=0) + 1e-6)[None]

        q = np.floor(w * 255.0 + 0.5).astype(np.int16)
        diff = 255 - q.sum(axis=0)
        top = np.argmax(w, axis=0)
        ii, jj = np.indices(top.shape)
        q[top, ii, jj] += diff
        ctrl[r0:r1] = np.clip(q, 0, 255).astype(np.uint8).transpose(1, 2, 0)

        snow = _sm(150.0, 176.0, hh) * (1.0 - _sm(44.0, 60.0, sl)) * np.clip(0.7 + 0.6 * n6, 0.0, 1.0)
        scree = (_sm(88.0, 120.0, hh) * _sm(17.0, 26.0, sl) * (1.0 - _sm(36.0, 48.0, sl))
                 + 0.5 * bs[4] * _sm(20.0, 30.0, sl) * (1.0 - _sm(34.0, 46.0, sl)))
        scree = scree * (1.0 - 0.9 * snow) * np.clip(0.6 + 0.8 * n6, 0.0, 1.0)
        conifer = 0.8 * bs[1] + 0.9 * bs[4] + 0.9 * bs[7] + 0.5 * bs[5] + 0.25 * bs[2]
        free = np.clip(1.0 - w[2] - w[3] - w[4] - w[6] - w[5], 0.0, 1.0)
        needle = conifer * _sm(0.1, 0.5, fo) * free * (0.55 + 0.45 * n18)
        mossy = (0.55 * bs[5] + 0.45 * bs[3] + 0.12 * bs[2] + 0.04 * bs[1]) * (0.2 + 0.8 * _sm(0.45, 0.7, n18))
        mossy = mossy * np.clip(1.0 - w[4] - w[2] - w[3], 0.0, 1.0)
        det = np.stack([snow, np.clip(scree, 0, 1), np.clip(needle, 0, 1), np.clip(mossy, 0, 1)], axis=-1)
        detail[r0:r1] = np.clip(det * 255.0 + 0.5, 0, 255).astype(np.uint8)

        jr = np.clip(((np.arange(r0, r1) + 0.5) * (SPLAT_M / GRID_STEP)).astype(int), 0, biome.shape[0] - 1)
        jc = np.clip(((np.arange(SPLAT_RES) + 0.5) * (SPLAT_M / GRID_STEP)).astype(int), 0, biome.shape[0] - 1)
        bb = biome[jr][:, jc].astype(np.uint8)
        wet = feats["sea"][jr][:, jc]
        bid[r0:r1] = np.where(wet, 0, bb)
    return dict(ctrl0=ctrl[..., :4], ctrl1=ctrl[..., 4:], detail=detail, biome_id=bid)


def composite_rgb(ctrl0, ctrl1, detail, alt=None):
    """Weighted layer colour (float32 RGB 0..1) for already-downsampled maps; detail overlays blended on top."""
    rgbs = np.array([l["rgb"] for l in LAYERS], dtype=np.float32)
    col = np.zeros(ctrl0.shape[:2] + (3,), dtype=np.float32)
    for k in range(4):
        col += ctrl0[..., k:k + 1].astype(np.float32) / 255.0 * rgbs[k]
        col += ctrl1[..., k:k + 1].astype(np.float32) / 255.0 * rgbs[4 + k]
    d = detail.astype(np.float32) / 255.0
    drgb = np.array([x["rgb"] for x in DETAIL], dtype=np.float32)
    for k, a in ((1, 0.75), (2, 0.45), (3, 0.40), (0, 1.0)):
        col = col * (1.0 - d[..., k:k + 1] * a) + drgb[k] * d[..., k:k + 1] * a
    return np.clip(col, 0.0, 1.0)


def downsample_maps(maps, factor):
    out = {}
    for key in ("ctrl0", "ctrl1", "detail"):
        a = maps[key].astype(np.float32)
        r = a.shape[0] // factor
        out[key] = a[:r * factor, :r * factor].reshape(r, factor, r, factor, a.shape[2]).mean(axis=(1, 3))
    return out


def export_ground(maps, feats, export_dir, trees_count):
    from PIL import Image
    os.makedirs(export_dir, exist_ok=True)
    files = {
        "control0": "world_ground_splat0_4096.png",
        "control1": "world_ground_splat1_4096.png",
        "detail": "world_ground_detail_4096.png",
        "biome_id": "world_biome_id_4096.png",
    }
    for key, name in (("control0", "ctrl0"), ("control1", "ctrl1"), ("detail", "detail")):
        arr = np.ascontiguousarray(np.flipud(maps[name]))
        Image.fromarray(arr, "RGBA").save(os.path.join(export_dir, files[key]), compress_level=6)
    Image.fromarray(np.ascontiguousarray(np.flipud(maps["biome_id"])), "L").save(os.path.join(export_dir, files["biome_id"]), compress_level=6)
    meta = {
        "version": 1,
        "coordinate_system": "world x = east, z = north in metres, origin = map centre (range -3072..+3072); y = height in metres. "
                             "Same frame as world_terrain_meta.json.",
        "resolution": SPLAT_RES,
        "metres_per_pixel": SPLAT_M,
        "pixel_to_world": "x = -3072 + (col + 0.5) * 1.5 ; z = +3072 - (row + 0.5) * 1.5 for the PNG files (row 0 = north edge). "
                          "Unity TerrainData alphamaps use (x, z) = (col, 4095 - row).",
        "files": {
            "control0": dict(file=files["control0"], channels={"R": 0, "G": 1, "B": 2, "A": 3},
                             meaning="RGBA = weights of terrain layers 0..3 (uint8, 0..255). Import with alpha-is-transparency OFF, sRGB OFF."),
            "control1": dict(file=files["control1"], channels={"R": 4, "G": 5, "B": 6, "A": 7},
                             meaning="RGBA = weights of terrain layers 4..7. All 8 weights of a pixel sum to exactly 255."),
            "detail": dict(file=files["detail"], channels={d["channel"]: d["key"] for d in DETAIL},
                           meaning="independent 0..255 coverage overlays, they do NOT sum with the 8 layers"),
            "biome_id": dict(file=files["biome_id"], meaning="R8 index: 0 = open sea, 1..7 = biome id of world_forest_species.json"),
        },
        "layers": [dict(index=l["index"], key=l["key"], unity_layer=l["unity_layer"], texture=l["texture"],
                        base_color_rgb=list(l["rgb"]), usage=l["usage"]) for l in LAYERS],
        "detail_layers": [dict(channel=d["channel"], key=d["key"], base_color_rgb=list(d["rgb"]), suggested_unity=d["suggested_unity"])
                          for d in DETAIL],
        "biome_base_mix": {str(k): {LAYERS[i]["key"]: v for i, v in mix.items()} for k, mix in BIOME_BASE.items()},
        "rules_in_order": RULES,
        "inputs": "heightM and slopeDeg come from world_heightmap_16bit.png (3 m grid, slope = atan(|grad h|)); biome from "
                  "world_biome_id_4096.png; distToWater is the distance to the river/lake polylines minus their half width (negative "
                  "in water); trail, cutMask, gladeMask and padMask are baked into the control maps; noise terms (noiseNm) are value noise "
                  "with N metre cells and are baked, they do not need to be reproduced.",
        "unity_notes": [
            "Built-in Terrain shows 4 layers per RGBA control texture: control0 + control1 = 8 layers = 2 passes (world-map-design.md section 3.2).",
            "4096 px = 1.5 m per pixel. Downsample to 2048 (3 m) or 1024 (6 m, the design alphamap size) when baking into TerrainData; box filter is fine.",
            "Dynamic wear: TerrainWearSystem keeps shifting L0/L1 -> L2 (cleared exposure) and any ground -> L3 (trail wear) at runtime on top of this baseline.",
        ],
        "forest_openings": {"glades": len(feats["glades"]), "clear_cuts": len(feats["cuts"]), "trails": len(feats["trails"]),
                            "tree_count": int(trees_count)},
    }
    with open(os.path.join(export_dir, "world_ground_layers.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=1)
    return files


def render_texture(maps, h, seed=5):
    """Float32 RGB (4096, 4096, 3), row 0 = south, for the Blender terrain material (same maps Unity gets, altitude tinted grass)."""
    rng = np.random.default_rng(seed)
    rgbs = np.array([l["rgb"] for l in LAYERS], dtype=np.float32)
    drgb = np.array([x["rgb"] for x in DETAIL], dtype=np.float32)
    stops = [0.0, 30.0, 60.0, 100.0, 130.0]
    pal = np.array([[0.16, 0.40, 0.12], [0.21, 0.40, 0.12], [0.26, 0.39, 0.12], [0.20, 0.35, 0.11], [0.27, 0.32, 0.14]], dtype=np.float32)
    out = np.empty((SPLAT_RES, SPLAT_RES, 3), dtype=np.float32)
    rows = SPLAT_RES // 8
    for b in range(8):
        r0, r1 = b * rows, (b + 1) * rows
        alt = _bilerp_band(h, r0, r1)
        c0 = maps["ctrl0"][r0:r1].astype(np.float32) / 255.0
        c1 = maps["ctrl1"][r0:r1].astype(np.float32) / 255.0
        d = maps["detail"][r0:r1].astype(np.float32) / 255.0
        grass = np.stack([np.interp(alt, stops, pal[:, c]) for c in range(3)], axis=-1).astype(np.float32)
        col = c0[..., 0:1] * grass
        for k in range(1, 4):
            col += c0[..., k:k + 1] * rgbs[k]
        for k in range(4):
            col += c1[..., k:k + 1] * rgbs[4 + k]
        for k, a in ((1, 0.7), (2, 0.5), (3, 0.45), (0, 1.0)):
            col = col * (1.0 - d[..., k:k + 1] * a) + drgb[k] * d[..., k:k + 1] * a
        col *= (1.0 + rng.normal(0.0, 0.035, size=col.shape[:2] + (1,))).astype(np.float32)
        out[r0:r1] = np.clip(col, 0.0, 1.0)
    return out
