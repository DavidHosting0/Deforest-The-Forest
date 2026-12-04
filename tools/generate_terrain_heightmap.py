#!/usr/bin/env python3
"""
Terrain & 16-bit heightmap generator (v3 - tiered open world + cliff waterfalls) for Deforest The Forest.

Height tiers (metres above the 0 m start clearing):
  - Lowland & basins near water ........ about -5 .. +14 m
  - Hill country ....................... about +30 .. +84 m
  - Highland plateaus (forested) ....... +100 m and more (cliff edges 40..60 m)
  - Mountain ranges (sharp ridges) ..... up to about +222 m

Two cliff waterfalls (upper river on a plateau -> 38..54 m drop -> plunge pool -> lower river), no
perimeter ring (open sea / moor / lowland plains fade into fog at the map edges), flat start clearing.

Modes:
  python3 tools/generate_terrain_heightmap.py --heightmap-only      (numpy only, fast iteration)
  blender -b -P tools/generate_terrain_heightmap.py -- [--skip-renders] [--samples N]
"""

import argparse
import json
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import terrain_landmarks as LM  # noqa: E402
import terrain_species as SP  # noqa: E402
import terrain_ground as GR  # noqa: E402
import terrain_understory as US  # noqa: E402

try:
    import bpy
    import bmesh
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    HAVE_BPY = True
except ImportError:
    HAVE_BPY = False

# ---------------------------------------------------------------------------
# World constants
# ---------------------------------------------------------------------------
MAP_SIZE = 6144.0
HALF_SIZE = MAP_SIZE * 0.5
HEIGHT_RANGE = 320.0
BASE_OFFSET = 40.0
WATER_Y = -4.5
GRID_RES = 2049
STEP = MAP_SIZE / (GRID_RES - 1)
PEAK_CAP = 222.0

CLEARING_CENTER = (3.0, -6.0)
CLEARING_FLAT_R = 38.0
CLEARING_BLEND_R = 120.0
STARTER_HOUSE_XZ = (-6.0, 4.0)
STARTER_HOUSE_Y = 0.9
STARTER_HOUSE_FLAT_R = 12.0
STARTER_HOUSE_BLEND_R = 30.0

FOREST_ROAD_PTS = [
    (-4.5, -3.0), (-14.0, -20.0), (-28.0, -42.0), (-44.0, -66.0),
    (-70.0, -100.0), (-100.0, -140.0), (-100.0, -188.0),
]

PLATEAU_W = 18.0   # half width of a plateau cliff face (face is 2*W metres wide)

# Plateaus with a waterfall. spine[0] is the "nose" end where the cliff and waterfall sit.
WATERFALLS = [
    dict(
        id="WF1", name="Great Cascade Falls", plateau_name="Cascade Highland Plateau",
        spine=[(1300.0, 1500.0), (1650.0, 1850.0), (1950.0, 2100.0)], radius=500.0,
        top_y=112.0, upper_water=107.5, pool_water=53.5, basin_y=57.5,
        half_w=22.0, pool_rx=52.0, pool_rz=56.0,
    ),
    dict(
        id="WF2", name="Moorfall Gorge", plateau_name="Moorhorn Forest Plateau",
        spine=[(-1750.0, 1650.0), (-2050.0, 1950.0)], radius=470.0,
        top_y=100.0, upper_water=95.0, pool_water=58.5, basin_y=62.5,
        half_w=17.0, pool_rx=48.0, pool_rz=50.0,
    ),
]

EXTRA_PLATEAUS = [
    dict(id="P3", name="South Timber Highland", spine=[(-250.0, -1720.0), (550.0, -1700.0)],
         radius=380.0, top_y=106.0),
]


def _waterfall_geometry(wf):
    s0 = np.array(wf["spine"][0], dtype=np.float64)
    s1 = np.array(wf["spine"][1], dtype=np.float64)
    u = (s1 - s0) / np.linalg.norm(s1 - s0)
    r = wf["radius"]
    lip = s0 - u * (r - PLATEAU_W - 2.0)
    pool = s0 - u * (r + PLATEAU_W + 48.0)
    wf["lip"] = (float(lip[0]), float(lip[1]))
    wf["pool"] = (float(pool[0]), float(pool[1]))
    wf["out_dir"] = (float(-u[0]), float(-u[1]))
    wf["drop_m"] = wf["upper_water"] - wf["pool_water"]
    wf["cliff_m"] = wf["top_y"] - wf["basin_y"]


for _wf in WATERFALLS:
    _waterfall_geometry(_wf)

WF1, WF2 = WATERFALLS

UPPER_TIMBER_CTRL = [
    (1930.0, 2120.0), (1790.0, 1990.0), (1650.0, 1830.0), (1500.0, 1710.0),
    (1360.0, 1540.0), (1230.0, 1420.0), (1100.0, 1290.0), WF1["lip"],
]
HIGHLAND_FEEDER_CTRL = [(2060.0, 1700.0), (1940.0, 1730.0), (1810.0, 1770.0), (1650.0, 1830.0)]

LOWER_TIMBER_CTRL = [
    WF1["pool"], (850.0, 1020.0), (740.0, 900.0), (640.0, 780.0), (520.0, 650.0), (420.0, 520.0),
    (330.0, 390.0), (270.0, 260.0), (205.0, 115.0), (175.0, -22.0), (112.0, -148.0), (12.0, -210.0),
    (-100.0, -188.0), (-245.0, -155.0), (-410.0, -275.0), (-580.0, -430.0), (-860.0, -640.0),
    (-1180.0, -910.0), (-1560.0, -1240.0), (-1960.0, -1620.0),
]

UPPER_MOOR_CTRL = [
    (-2230.0, 2150.0), (-2060.0, 1980.0), (-1900.0, 1790.0), (-1760.0, 1660.0),
    (-1620.0, 1500.0), (-1520.0, 1430.0), WF2["lip"],
]
LOWER_MOOR_CTRL = [
    WF2["pool"], (-1260.0, 1160.0), (-1140.0, 1040.0), (-1010.0, 910.0), (-870.0, 770.0),
    (-720.0, 640.0), (-580.0, 520.0), (-460.0, 420.0), (-360.0, 340.0), (-245.0, 245.0),
    (-145.0, 200.0), (-55.0, 178.0), (75.0, 150.0), (205.0, 115.0),
]

ASH_CREEK_CTRL = [
    (2180.0, -680.0), (1680.0, -540.0), (1180.0, -390.0), (760.0, -275.0),
    (410.0, -185.0), (255.0, -105.0), (175.0, -22.0),
]
EMBER_BROOK_CTRL = [
    (1420.0, -1820.0), (1120.0, -1340.0), (820.0, -880.0), (590.0, -490.0), (410.0, -185.0),
]

# name, ctrl, meander_amp, meander_freq, seed, lock_idx, w_start, w_end, bank_w, depth, seed_val, profile [(arc_m, water_y)], kind
RIVERS = [
    ("upper_timber", UPPER_TIMBER_CTRL, 58.0, 0.0042, 17, (7,), 14.0, 20.0, 62.0, 4.2, 301,
     [(0.0, 109.5), (1900.0, WF1["upper_water"])], "upper"),
    ("highland_feeder", HIGHLAND_FEEDER_CTRL, 34.0, 0.0052, 79, (3,), 9.0, 14.0, 42.0, 3.6, 311,
     [(0.0, 110.0), (450.0, WF1["upper_water"] + 0.1)], "upper"),
    ("upper_moor", UPPER_MOOR_CTRL, 42.0, 0.0048, 31, (6,), 11.0, 16.0, 52.0, 3.8, 321,
     [(0.0, 97.0), (1400.0, WF2["upper_water"])], "upper"),
    ("lower_timber", LOWER_TIMBER_CTRL, 65.0, 0.0038, 23, (0, 8, 9, 12), 18.0, 44.0, 95.0, 5.2, 331,
     [(0.0, WF1["pool_water"]), (140.0, WF1["pool_water"] - 1.1), (980.0, 8.0), (1250.0, WATER_Y)], "lower"),
    ("lower_moor", LOWER_MOOR_CTRL, 36.0, 0.0055, 37, (0, 9, 11, 13), 12.0, 18.0, 58.0, 3.8, 341,
     [(0.0, WF2["pool_water"]), (120.0, WF2["pool_water"] - 1.5), (820.0, 8.0), (1000.0, WATER_Y)], "lower"),
    ("ash_creek", ASH_CREEK_CTRL, 48.0, 0.0045, 53, (4, 6), 10.0, 16.0, 52.0, 3.4, 351,
     [(0.0, WATER_Y)], "lower"),
    ("ember_brook", EMBER_BROOK_CTRL, 38.0, 0.0050, 67, (4,), 8.0, 12.0, 42.0, 3.0, 361,
     [(0.0, WATER_Y)], "lower"),
]

# name, x, z, rx, rz, angle_deg, bed_y, water_y
LAKES = [
    ("Cascade Plunge Pool", WF1["pool"][0], WF1["pool"][1], WF1["pool_rx"], WF1["pool_rz"],
     math.degrees(math.atan2(WF1["out_dir"][1], WF1["out_dir"][0])), WF1["pool_water"] - 10.0, WF1["pool_water"]),
    ("Moorfall Plunge Lake", WF2["pool"][0], WF2["pool"][1], WF2["pool_rx"], WF2["pool_rz"],
     math.degrees(math.atan2(WF2["out_dir"][1], WF2["out_dir"][0])), WF2["pool_water"] - 9.0, WF2["pool_water"]),
    ("Delta Lagoon", -580.0, -430.0, 135.0, 95.0, 24.0, -10.0, WATER_Y),
    ("Moor Tarn", -620.0, 560.0, 110.0, 82.0, -18.0, -9.2, WATER_Y),
    ("South Oxbow Lake", 310.0, -590.0, 95.0, 68.0, 15.0, -9.0, WATER_Y),
]

# Lowland / valley capsules (polyline, radius): hub basin, valleys, coast plain, moor, east plain.
LOW_CAPS = [
    ([(0.0, 0.0), (1.0, 1.0)], 560.0),
    ([(175.0, -22.0), (112.0, -148.0), (-100.0, -188.0), (-410.0, -275.0), (-860.0, -640.0),
      (-1560.0, -1240.0), (-1960.0, -1620.0)], 360.0),
    ([(175.0, -22.0), (760.0, -275.0), (1180.0, -390.0), (1680.0, -540.0), (2180.0, -680.0),
      (2700.0, -800.0)], 430.0),
    ([(410.0, -185.0), (590.0, -490.0), (820.0, -880.0), (1120.0, -1340.0), (1420.0, -1820.0)], 330.0),
    ([(-560.0, 500.0), (-360.0, 340.0), (-100.0, 190.0)], 430.0),
    ([(-2500.0, 500.0), (-2700.0, 1300.0)], 520.0),
    ([(1500.0, -2600.0), (2400.0, -2400.0)], 480.0),
]

PLAYABLE_MESAS = [
    ("P1", "East Industrial Mesa", 320.0, 25.0, 58.0, 18.0, -1.0, -0.2),
    ("P2", "South Timber Mesa", -75.0, -460.0, 56.0, 22.0, 0.1, 1.0),
]


# ---------------------------------------------------------------------------
# Noise / math helpers (numpy)
# ---------------------------------------------------------------------------
def _hash2(ix, iz, seed):
    h = (ix.astype(np.int64) * 374761393 + iz.astype(np.int64) * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    h = (h ^ (h >> 13)) * 1274126177 & 0xFFFFFFFF
    h = h ^ (h >> 16)
    return (h & 0xFFFFFF).astype(np.float64) / float(0x1000000)


def value_noise_2d(x, z, freq, seed=1):
    px = x * freq
    pz = z * freq
    ix = np.floor(px).astype(np.int64)
    iz = np.floor(pz).astype(np.int64)
    fx = px - ix
    fz = pz - iz
    ux = fx * fx * fx * (fx * (fx * 6.0 - 15.0) + 10.0)
    uz = fz * fz * fz * (fz * (fz * 6.0 - 15.0) + 10.0)
    a = _hash2(ix, iz, seed)
    b = _hash2(ix + 1, iz, seed)
    c = _hash2(ix, iz + 1, seed)
    d = _hash2(ix + 1, iz + 1, seed)
    return (a * (1.0 - ux) + b * ux) * (1.0 - uz) + (c * (1.0 - ux) + d * ux) * uz


def fbm_2d(x, z, base_freq, octaves=5, lacunarity=2.03, gain=0.5, seed=10):
    total = np.zeros_like(x, dtype=np.float64)
    amp = 1.0
    norm = 0.0
    freq = base_freq
    for i in range(octaves):
        n = value_noise_2d(x, z, freq, seed + i * 37) * 2.0 - 1.0
        total += n * amp
        norm += amp
        amp *= gain
        freq *= lacunarity
    return total / norm


def ridged_fbm_2d(x, z, base_freq, octaves=5, lacunarity=2.07, gain=0.52, seed=100):
    total = np.zeros_like(x, dtype=np.float64)
    amp = 1.0
    weight = np.ones_like(x, dtype=np.float64)
    norm = 0.0
    freq = base_freq
    for i in range(octaves):
        n = value_noise_2d(x, z, freq, seed + i * 53) * 2.0 - 1.0
        signal = 1.0 - np.sqrt(n * n + 0.004)
        signal = np.maximum(0.0, signal)
        signal = signal * signal * weight
        weight = np.clip(signal * 1.85, 0.15, 1.0)
        total += signal * amp
        norm += amp
        amp *= gain
        freq *= lacunarity
    return total / norm


def smoothstep(edge0, edge1, x):
    t = np.clip((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def smin(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0.0, 1.0)
    return b * (1.0 - h) + a * h - k * h * (1.0 - h)


def smax(a, b, k):
    return -smin(-a, -b, k)


def scalar_fbm_1d(s, freq, octaves=3, seed=7):
    total = 0.0
    amp = 1.0
    norm = 0.0
    f = freq
    for i in range(octaves):
        u = s * f
        i0 = math.floor(u)
        t = u - i0
        t = t * t * (3.0 - 2.0 * t)
        h0 = (((i0 * 374761393 + (seed + i * 19) * 1442695041) & 0xFFFFFFFF) * 2654435761 & 0xFFFFFFFF) / 4294967296.0
        h1 = ((((i0 + 1) * 374761393 + (seed + i * 19) * 1442695041) & 0xFFFFFFFF) * 2654435761 & 0xFFFFFFFF) / 4294967296.0
        total += ((h0 * (1.0 - t) + h1 * t) * 2.0 - 1.0) * amp
        norm += amp
        amp *= 0.5
        f *= 2.05
    return total / norm


def _catmull(p0, p1, p2, p3, t):
    t2 = t * t
    t3 = t2 * t
    return tuple(
        0.5 * ((2.0 * p1[i]) + (-p0[i] + p2[i]) * t
               + (2.0 * p0[i] - 5.0 * p1[i] + 4.0 * p2[i] - p3[i]) * t2
               + (-p0[i] + 3.0 * p1[i] - 3.0 * p2[i] + p3[i]) * t3)
        for i in (0, 1)
    )


def densify_meandering_river(ctrl_pts, meander_amp=45.0, meander_freq=0.0048, seed=17, samples_per_seg=22, lock_indices=()):
    n = len(ctrl_pts)
    base_pts = []
    lock_arcs = []
    cum = 0.0
    for k in range(n - 1):
        p0 = ctrl_pts[max(0, k - 1)]
        p1 = ctrl_pts[k]
        p2 = ctrl_pts[k + 1]
        p3 = ctrl_pts[min(n - 1, k + 2)]
        for j in range(samples_per_seg):
            pos = _catmull(p0, p1, p2, p3, j / float(samples_per_seg))
            if base_pts:
                cum += math.hypot(pos[0] - base_pts[-1][0], pos[1] - base_pts[-1][1])
            base_pts.append(pos)
            if j == 0 and k in lock_indices:
                lock_arcs.append(cum)
    last = tuple(ctrl_pts[-1])
    cum += math.hypot(last[0] - base_pts[-1][0], last[1] - base_pts[-1][1])
    base_pts.append(last)
    if (n - 1) in lock_indices:
        lock_arcs.append(cum)

    total_len = cum
    arc = 0.0
    out_pts = []
    for i, p in enumerate(base_pts):
        if i > 0:
            arc += math.hypot(p[0] - base_pts[i - 1][0], p[1] - base_pts[i - 1][1])
        pp = base_pts[max(0, i - 1)]
        pn = base_pts[min(len(base_pts) - 1, i + 1)]
        tx, ty = pn[0] - pp[0], pn[1] - pp[1]
        tl = math.hypot(tx, ty)
        if tl < 1e-6:
            tx, ty = 1.0, 0.0
        else:
            tx, ty = tx / tl, ty / tl
        nx, ny = -ty, tx
        pin = min(1.0, arc / 110.0, (total_len - arc) / 110.0)
        for la in lock_arcs:
            pin = min(pin, min(1.0, abs(arc - la) / 100.0))
        dc_clear = math.hypot(p[0] - CLEARING_CENTER[0], p[1] - CLEARING_CENTER[1])
        pin *= min(1.0, max(0.0, (dc_clear - 95.0) / 95.0))
        wave = 0.58 * math.sin(arc * meander_freq + seed * 1.3) + 0.42 * scalar_fbm_1d(arc, meander_freq * 1.55, octaves=3, seed=seed)
        off = meander_amp * wave * pin
        out_pts.append((p[0] + nx * off, p[1] + ny * off))
    return out_pts


def polyline_length(pts):
    return float(sum(math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]) for i in range(len(pts) - 1)))


def dist_to_polyline(gx, gz, pts, max_r=None):
    """Distance to polyline and arc length (metres) of the closest point. Windowed when max_r is set."""
    n = gx.shape[0]
    d2 = np.full(gx.shape, 1e18, dtype=np.float64)
    arc_u = np.zeros(gx.shape, dtype=np.float64)
    cum = 0.0
    for i in range(len(pts) - 1):
        ax, az = pts[i]
        bx, bz = pts[i + 1]
        dx = bx - ax
        dz = bz - az
        seg_len = math.hypot(dx, dz)
        len2 = seg_len * seg_len + 1e-12
        if max_r is None:
            sl = (slice(None), slice(None))
        else:
            c0 = max(0, int((min(ax, bx) - max_r + HALF_SIZE) / STEP))
            c1 = min(n, int((max(ax, bx) + max_r + HALF_SIZE) / STEP) + 2)
            r0 = max(0, int((min(az, bz) - max_r + HALF_SIZE) / STEP))
            r1 = min(n, int((max(az, bz) + max_r + HALF_SIZE) / STEP) + 2)
            if c0 >= c1 or r0 >= r1:
                cum += seg_len
                continue
            sl = (slice(r0, r1), slice(c0, c1))
        sx = gx[sl]
        sz = gz[sl]
        t = np.clip(((sx - ax) * dx + (sz - az) * dz) / len2, 0.0, 1.0)
        px = ax + t * dx
        pz = az + t * dz
        dd = (sx - px) ** 2 + (sz - pz) ** 2
        cur = d2[sl]
        mask = dd < cur
        d2[sl] = np.where(mask, dd, cur)
        arc_u[sl] = np.where(mask, cum + t * seg_len, arc_u[sl])
        cum += seg_len
    return np.sqrt(d2), arc_u


# ---------------------------------------------------------------------------
# Mountain building blocks
# ---------------------------------------------------------------------------
def build_asymmetric_horn(gx, gz, cx, cz, height, steep_dir_deg, r_steep, r_gentle):
    r_steep *= 1.3
    r_gentle *= 1.3
    ang = math.radians(steep_dir_deg)
    ca, sa = math.cos(ang), math.sin(ang)
    dx = gx - cx
    dz = gz - cz
    u = dx * ca + dz * sa
    v = -dx * sa + dz * ca
    ru = np.where(u >= 0.0, r_steep, r_gentle)
    rv = r_steep * 1.15
    d_norm = np.sqrt((u / ru) ** 2 + (v / rv) ** 2)
    return height * np.maximum(0.0, 1.0 - d_norm) ** 1.25


def build_ridge_segment(gx, gz, a, b, ha, hb, w_left, w_right):
    ax, az = a
    bx, bz = b
    dx = bx - ax
    dz = bz - az
    seg_len = math.hypot(dx, dz) + 1e-9
    tx, tz = dx / seg_len, dz / seg_len
    nx, nz = -tz, tx
    rx = gx - ax
    rz = gz - az
    along = np.clip(rx * tx + rz * tz, 0.0, seg_len)
    t = along / seg_len
    vx = gx - (ax + along * tx)
    vz = gz - (az + along * tz)
    signed_lat = vx * nx + vz * nz
    lat_w = np.where(signed_lat >= 0.0, w_left, w_right)
    eff_d = np.sqrt((vx * tx + vz * tz) ** 2 / (0.5 * (w_left + w_right)) ** 2 + (signed_lat / lat_w) ** 2)
    core = np.maximum(0.0, 1.0 - eff_d)
    return (ha * (1.0 - t) + hb * t) * (core ** 1.2)


def build_saddle_ridge(gx, gz, pts, peak_heights, widths_left, widths_right):
    acc = np.zeros_like(gx, dtype=np.float64)
    for i in range(len(pts) - 1):
        seg = build_ridge_segment(gx, gz, pts[i], pts[i + 1], peak_heights[i], peak_heights[i + 1], widths_left[i] * 1.3, widths_right[i] * 1.3)
        acc = smax(acc, seg, 16.0)
    return acc


# ---------------------------------------------------------------------------
# Heightmap synthesis
# ---------------------------------------------------------------------------
def compute_forest_density(gx, gz, h, river_ban):
    dz_, dx_ = np.gradient(h, STEP)
    slope = np.degrees(np.arctan(np.hypot(dx_, dz_)))
    d = smoothstep(-3.2, -0.6, h)
    d = d * (1.0 - river_ban)
    d = d * (1.0 - smoothstep(24.0, 36.0, slope))
    d = d * (1.0 - smoothstep(122.0, 150.0, h))
    cl = fbm_2d(gx, gz, 0.0030, octaves=3, seed=1301)
    d = d * (1.0 - smoothstep(0.20, 0.32, cl))
    var = np.clip(0.80 + 0.45 * fbm_2d(gx, gz, 0.011, octaves=2, seed=1337), 0.45, 1.0)
    d = d * var
    moor_w = np.clip(1.0 - np.hypot(gx + 700.0, gz - 700.0) / 1300.0, 0.0, 1.0)
    d = d * (1.0 - 0.5 * moor_w)
    dc = np.hypot(gx - CLEARING_CENTER[0], gz - CLEARING_CENTER[1])
    d = d * smoothstep(60.0, 115.0, dc)
    dr, _ = dist_to_polyline(gx, gz, FOREST_ROAD_PTS, max_r=40.0)
    d = d * smoothstep(8.0, 20.0, dr)
    return np.clip(d, 0.0, 1.0), slope


def build_height_grid():
    coords = np.linspace(-HALF_SIZE, HALF_SIZE, GRID_RES, dtype=np.float64)
    gx, gz = np.meshgrid(coords, coords)

    warp_x = gx + fbm_2d(gx, gz, 0.00065, octaves=3, seed=11) * 195.0
    warp_z = gz + fbm_2d(gx, gz, 0.00065, octaves=3, seed=29) * 195.0
    fine_wx = gx + fbm_2d(gx, gz, 0.0024, octaves=2, seed=43) * 45.0
    fine_wz = gz + fbm_2d(gx, gz, 0.0024, octaves=2, seed=59) * 45.0

    macro = fbm_2d(warp_x, warp_z, 0.00055, octaves=4, seed=41)
    med = fbm_2d(warp_x, warp_z, 0.0018, octaves=4, seed=67)
    ridged = ridged_fbm_2d(fine_wx, fine_wz, 0.0018, octaves=5, seed=91)
    crag = ridged_fbm_2d(fine_wx, fine_wz, 0.0055, octaves=3, seed=131)
    edge_noise = fbm_2d(gx, gz, 0.0032, octaves=3, seed=777)

    coast_warp = fbm_2d(gx, gz, 0.00085, octaves=3, seed=601) * 320.0 + fbm_2d(gx, gz, 0.0028, octaves=2, seed=617) * 95.0
    coast_metric = (gx + gz) * 0.7071 + np.minimum(0.0, gx + 1550.0) * 0.45 + coast_warp

    # ---- Tier 1: lowland basins & valleys (near water) -------------------
    h_low = 4.5 + macro * 4.5 + med * 3.0 + (ridged - 0.4) * 2.5
    h_low = smax(h_low, -1.0, 2.0)

    # ---- Tier 2: hill country 30..84 m -----------------------------------
    hill_h = 56.0 + macro * 36.0 + med * 20.0 + (ridged - 0.4) * 18.0
    hill_h = smin(smax(hill_h, 31.0, 10.0), 84.0, 10.0)

    se = ((np.abs(warp_x) / 3300.0) ** 4 + (np.abs(warp_z) / 3300.0) ** 4) ** 0.25
    hill_outer = 1.0 - smoothstep(0.80, 1.0, se)

    low_m = np.zeros_like(h_low)
    for pts, rad in LOW_CAPS:
        dcap, _ = dist_to_polyline(gx, gz, pts, max_r=rad + 260.0)
        low_m = np.maximum(low_m, smoothstep(-52.0, 52.0, rad - dcap + edge_noise * 70.0))
    low_m = np.maximum(low_m, 1.0 - smoothstep(-1250.0, -720.0, coast_metric))
    hill_m = hill_outer * (1.0 - low_m)
    h = h_low * (1.0 - hill_m) + hill_h * hill_m

    # ---- Basins below the waterfall cliffs (forested bowl, ~55-62 m) -----
    for wf in WATERFALLS:
        bd = np.hypot(gx - wf["pool"][0], gz - wf["pool"][1])
        bm = 1.0 - smoothstep(170.0, 430.0, bd)
        h = h * (1.0 - bm) + (wf["basin_y"] + med * 2.0) * bm

    # ---- Tier 3: highland plateaus (100 m+) with steep cliff rims --------
    plateau_masks = []
    for pdef in WATERFALLS + EXTRA_PLATEAUS:
        dsp, _ = dist_to_polyline(gx, gz, pdef["spine"], max_r=pdef["radius"] + 250.0)
        amp = 58.0
        if "lip" in pdef:
            fade = smoothstep(130.0, 380.0, np.hypot(gx - pdef["lip"][0], gz - pdef["lip"][1]))
            amp = amp * fade
        s = pdef["radius"] - dsp + edge_noise * amp
        pm = smoothstep(-PLATEAU_W, PLATEAU_W, s)
        top = pdef["top_y"] + 2.0 + 7.0 * fbm_2d(gx, gz, 0.0021, octaves=3, seed=1401 + len(plateau_masks)) + 2.5 * ridged_fbm_2d(gx, gz, 0.006, octaves=2, seed=1451 + len(plateau_masks))
        h = h * (1.0 - pm) + top * pm
        plateau_masks.append(pm)
    plat_any = np.maximum.reduce(plateau_masks)

    # ---- Tier 4: interior mountain ranges with sharp arêtes --------------
    iron_s = build_saddle_ridge(
        warp_x, warp_z,
        [(-760.0, 1180.0), (-360.0, 1260.0), (-20.0, 1180.0), (310.0, 1340.0)],
        [200.0, 228.0, 178.0, 215.0], [150.0, 170.0, 140.0, 165.0], [170.0, 185.0, 150.0, 175.0])
    iron_n = build_saddle_ridge(
        warp_x, warp_z,
        [(-640.0, 1740.0), (-220.0, 1840.0), (140.0, 1780.0), (490.0, 1920.0)],
        [190.0, 230.0, 170.0, 214.0], [170.0, 185.0, 150.0, 165.0], [150.0, 170.0, 140.0, 160.0])
    massif = smax(iron_s, iron_n, 20.0)

    sky_main = build_asymmetric_horn(warp_x, warp_z, 1340.0, 220.0, 238.0, 165.0, 230.0, 400.0)
    sky_north = build_asymmetric_horn(warp_x, warp_z, 1680.0, 610.0, 205.0, 150.0, 210.0, 340.0)
    sky_south = build_asymmetric_horn(warp_x, warp_z, 1180.0, -180.0, 172.0, 175.0, 190.0, 300.0)
    sky_spur = build_ridge_segment(warp_x, warp_z, (1340.0, 220.0), (880.0, 240.0), 178.0, 70.0, 150.0, 170.0)
    massif = smax(massif, smax(smax(sky_main, sky_north, 20.0), smax(sky_south, sky_spur, 18.0), 18.0), 18.0)

    ne_range = build_saddle_ridge(
        warp_x, warp_z,
        [(1560.0, 2440.0), (2060.0, 2420.0), (2480.0, 2060.0), (2700.0, 1560.0)],
        [190.0, 224.0, 202.0, 172.0], [170.0, 200.0, 180.0, 160.0], [190.0, 210.0, 190.0, 170.0])
    massif = smax(massif, ne_range, 18.0)

    timbercrest = build_saddle_ridge(
        warp_x, warp_z,
        [(-580.0, -1380.0), (-120.0, -1280.0), (290.0, -1340.0), (740.0, -1180.0)],
        [182.0, 216.0, 152.0, 202.0], [250.0, 260.0, 210.0, 240.0], [160.0, 170.0, 140.0, 160.0])
    massif = smax(massif, timbercrest, 18.0)

    mh1 = build_asymmetric_horn(warp_x, warp_z, -1680.0, 520.0, 192.0, -25.0, 200.0, 300.0)
    mh2 = build_asymmetric_horn(warp_x, warp_z, -1240.0, 340.0, 152.0, -45.0, 180.0, 260.0)
    se_peak = build_asymmetric_horn(warp_x, warp_z, 2180.0, -1950.0, 205.0, 135.0, 220.0, 340.0)
    massif = smax(massif, smax(smax(mh1, mh2, 16.0), se_peak, 16.0), 16.0)

    rel = np.clip(massif / 232.0, 0.0, 1.2)
    m1 = 232.0 * rel ** 1.12
    arete = ridged_fbm_2d(fine_wx, fine_wz, 0.0046, octaves=4, seed=1117)
    arete_n = np.clip(arete / max(np.percentile(arete, 97.0), 1e-6), 0.0, 1.0)
    upper = smoothstep(35.0, 130.0, m1)
    m2 = m1 * (1.0 - upper * 0.40 * (1.0 - arete_n ** 0.8))
    crag_n = np.clip(crag / max(np.percentile(crag, 97.0), 1e-6), 0.0, 1.0)
    spikes = smoothstep(120.0, 190.0, m2) * (crag_n ** 2.0) * 36.0
    m3 = smin(m2 + spikes, PEAK_CAP, 10.0)
    h = smax(h, m3, 12.0)

    # ---- Open-world borders: sea (SW/W), moor flats (NW), lowland fog plains (E/S/N)
    sea_t = 1.0 - smoothstep(-2150.0, -1580.0, coast_metric)
    beach_t = 1.0 - smoothstep(-1680.0, -1260.0, coast_metric)
    sea_floor = -4.5 - 16.0 * smoothstep(-1650.0, -2450.0, coast_metric) + fbm_2d(gx, gz, 0.004, octaves=2, seed=631) * 1.6
    h = h * (1.0 - beach_t * 0.65) + 3.5 * (beach_t * 0.65)
    h = h * (1.0 - sea_t) + sea_floor * sea_t

    moor_d = np.sqrt((warp_x + 620.0) ** 2 + (warp_z - 560.0) ** 2)
    moor_basin_m = 1.0 - smoothstep(190.0, 520.0, moor_d)
    h = h * (1.0 - moor_basin_m * 0.75) + (-0.5 + fbm_2d(gx, gz, 0.01, octaves=3, seed=223) * 3.5) * (moor_basin_m * 0.75)

    edge_t = smoothstep(2650.0, 3060.0, np.maximum(np.abs(gx), np.abs(gz)) + coast_warp * 0.25)
    edge_t = edge_t * (1.0 - smoothstep(110.0, 190.0, m3)) * (1.0 - plat_any)
    lowland_horizon = 6.0 + fbm_2d(gx, gz, 0.002, octaves=3, seed=719) * 6.0
    h = np.where(h > -3.0, h * (1.0 - edge_t * 0.8) + lowland_horizon * (edge_t * 0.8), h)

    # ---- Rivers, waterfall notches, lakes --------------------------------
    river_ban = np.zeros_like(h)
    rivers_out = {}

    def carve_river(cur_h, pts, w0, w1, bank_w, profile, depth, seed_val, gate=None):
        nonlocal river_ban
        d, u = dist_to_polyline(gx, gz, pts, max_r=430.0)
        total = polyline_length(pts)
        t = np.clip(u / total, 0.0, 1.0)
        arcs = np.array([p[0] for p in profile], dtype=np.float64)
        ys = np.array([p[1] for p in profile], dtype=np.float64)
        wl = np.interp(u, arcs, ys)
        w_var = 1.0 + 0.35 * fbm_2d(gx, gz, 0.005, octaves=2, seed=seed_val)
        wobble = fbm_2d(gx, gz, 0.012, octaves=2, seed=seed_val + 13) * 4.5
        dw = np.maximum(0.0, d + wobble)
        half_w = (w0 * (1.0 - t) + w1 * t) * w_var
        bed = wl - depth
        bank_var = bank_w * (0.75 + 0.55 * value_noise_2d(gx, gz, 0.003, seed=seed_val + 29))
        outer = half_w + bank_var
        if float(np.max(ys)) > 12.0:
            elev = smoothstep(2.0, 12.0, wl)
            floor_surface = wl + 4.0 + smoothstep(half_w, outer * 1.6, dw) * 16.0
            fm = elev * (1.0 - smoothstep(outer * 1.1, outer * 2.3, dw))
            cur_h = cur_h * (1.0 - fm) + smax(cur_h, floor_surface, 5.0) * fm
        excess = np.maximum(0.0, dw - outer)
        valley_profile = bed + (smoothstep(half_w * 0.45, outer, dw) ** 1.35) * 28.0 + excess * 0.65
        corridor_m = 1.0 - smoothstep(outer * 0.95, outer * 1.95, dw)
        blended = cur_h * (1.0 - corridor_m) + smin(cur_h, valley_profile, 10.0) * corridor_m
        channel_mask = 1.0 - smoothstep(half_w * 0.55, half_w * 1.15, dw)
        channel_target = bed + 1.4 * smoothstep(half_w * 0.35, half_w * 1.1, dw)
        river_ban = np.maximum(river_ban, 1.0 - smoothstep(half_w * 0.9, half_w * 1.8, dw))
        out = blended * (1.0 - channel_mask) + np.minimum(blended, channel_target) * channel_mask
        if gate is not None:
            out = cur_h * (1.0 - gate) + out * gate
        return out

    for name, ctrl, amp, freq, seed, locks, w0, w1, bank, depth, seed_val, profile, kind in RIVERS:
        pts = densify_meandering_river(ctrl, meander_amp=amp, meander_freq=freq, seed=seed, lock_indices=locks)
        gate_map = {"lower_timber": 0, "lower_moor": 1}
        gate = (1.0 - plateau_masks[gate_map[name]]) if name in gate_map else None
        h = carve_river(h, pts, w0, w1, bank, profile, depth, seed_val, gate)
        rivers_out[name] = dict(pts=pts, profile=[list(p) for p in profile], w0=w0, w1=w1, kind=kind,
                                length_m=polyline_length(pts))

    for lake_i, (_, lx, lz, rx, rz, ang_deg, bed_y, water_y) in enumerate(LAKES):
        gate = (1.0 - plateau_masks[lake_i]) if lake_i < len(WATERFALLS) else 1.0
        h_before = h
        rad_a = math.radians(ang_deg)
        ca, sa = math.cos(rad_a), math.sin(rad_a)
        dx = gx - lx
        dz = gz - lz
        ux = (dx * ca + dz * sa) / rx
        uz = (-dx * sa + dz * ca) / rz
        ell = np.sqrt(ux * ux + uz * uz) + fbm_2d(gx, gz, 0.012, octaves=2, seed=409) * 0.16
        lake_m = 1.0 - smoothstep(0.62, 1.25, ell)
        shore_band = 1.0 - smoothstep(1.35, 2.55, ell)
        shore_profile = bed_y + smoothstep(0.75, 2.0, ell) * 18.0 + np.maximum(0.0, ell - 1.4) * 55.0
        h = h * (1.0 - shore_band) + smin(h, shore_profile, 7.0) * shore_band
        h = h * (1.0 - lake_m) + np.minimum(h, bed_y) * lake_m
        h = h_before * (1.0 - gate) + h * gate
        river_ban = np.maximum(river_ban, 1.0 - smoothstep(1.0, 1.35, ell))

    for wf in WATERFALLS:
        lx, lz = wf["lip"]
        px, pz = wf["pool"]
        dn, tn = dist_to_polyline(gx, gz, [(lx, lz), (px, pz)], max_r=160.0)
        frac = np.clip(tn / max(1.0, math.hypot(px - lx, pz - lz)), 0.0, 1.0)
        notch = (1.0 - smoothstep(wf["half_w"] * 0.55, wf["half_w"] * 1.35, dn)) * smoothstep(0.03, 0.14, frac) * (1.0 - smoothstep(0.55, 0.85, frac))
        h = h - notch * 5.0

    # ---- Playable mesas, flat start clearing, graded road -----------------
    for _, _, px, pz, prad, ptop, rdx, rdz in PLAYABLE_MESAS:
        dx = gx - px
        dz = gz - pz
        d = np.sqrt(dx * dx + dz * dz) + fbm_2d(gx, gz, 0.018, octaves=2, seed=503) * 4.5
        top_m = 1.0 - smoothstep(prad * 0.72, prad * 1.38, d)
        r_len = math.hypot(rdx, rdz) + 1e-6
        ndx, ndz = rdx / r_len, rdz / r_len
        proj = dx * ndx + dz * ndz
        perp = np.abs(-dx * ndz + dz * ndx)
        in_ramp = (proj > prad * 0.55) & (proj < prad * 2.40) & (perp < 24.0)
        ramp_t = np.clip((proj - prad * 0.55) / (prad * 1.85), 0.0, 1.0)
        ramp_edge = 1.0 - smoothstep(11.0, 24.0, perp)
        ramp_m = np.where(in_ramp, (1.0 - ramp_t) * ramp_edge, 0.0)
        mesa_m = np.maximum(top_m, ramp_m)
        h = h * (1.0 - mesa_m) + np.maximum(h * 0.25 + ptop * 0.75, ptop) * mesa_m
        flat_top = 1.0 - smoothstep(prad * 0.62, prad * 0.78, d)
        h = h * (1.0 - flat_top) + ptop * flat_top

    cx, cz = CLEARING_CENTER
    dc = np.sqrt((gx - cx) ** 2 + (gz - cz) ** 2)
    hub_m = 1.0 - smoothstep(110.0, 280.0, dc)
    hub_cap = 2.0 + 18.0 * smoothstep(85.0, 280.0, dc)
    h = np.where(h > -2.5, h * (1.0 - hub_m * 0.78) + smin(h, hub_cap, 6.0) * (hub_m * 0.78), h)
    clear_m = 1.0 - smoothstep(CLEARING_FLAT_R, CLEARING_BLEND_R, dc)
    h = h * (1.0 - clear_m) + 0.0 * clear_m
    hx, hz = STARTER_HOUSE_XZ
    dh = np.sqrt((gx - hx) ** 2 + (gz - hz) ** 2)
    house_m = 1.0 - smoothstep(STARTER_HOUSE_FLAT_R, STARTER_HOUSE_BLEND_R, dh)
    h = h * (1.0 - house_m) + STARTER_HOUSE_Y * house_m
    d_road, t_road = dist_to_polyline(gx, gz, FOREST_ROAD_PTS, max_r=60.0)
    road_m = 1.0 - smoothstep(6.0, 22.0, d_road)
    road_t = np.clip(t_road / polyline_length(FOREST_ROAD_PTS), 0.0, 1.0)
    road_profile = (-3.2) * smoothstep(0.80, 1.0, road_t)
    h = h * (1.0 - road_m * 0.90) + road_profile * (road_m * 0.90)

    h_smooth = (
        0.52 * h
        + 0.10 * np.roll(h, 1, axis=0) + 0.10 * np.roll(h, -1, axis=0)
        + 0.10 * np.roll(h, 1, axis=1) + 0.10 * np.roll(h, -1, axis=1)
        + 0.02 * np.roll(np.roll(h, 1, axis=0), 1, axis=1) + 0.02 * np.roll(np.roll(h, 1, axis=0), -1, axis=1)
        + 0.02 * np.roll(np.roll(h, -1, axis=0), 1, axis=1) + 0.02 * np.roll(np.roll(h, -1, axis=0), -1, axis=1)
    )
    inner_mask = np.ones_like(h)
    inner_mask[0, :] = inner_mask[-1, :] = inner_mask[:, 0] = inner_mask[:, -1] = 0.0
    h = np.where(inner_mask > 0.5, h_smooth, h)
    h = np.clip(h, -BASE_OFFSET + 0.2, HEIGHT_RANGE - BASE_OFFSET - 0.5)

    forest, slope = compute_forest_density(gx, gz, h, river_ban)
    ctx = dict(h=h, gx=gx, gz=gz, half=HALF_SIZE, step=STEP, water_y=WATER_Y, slope=slope, forest=forest,
               dist_to_polyline=dist_to_polyline, plateau_masks=plateau_masks, camp=CLEARING_CENTER,
               rivers=rivers_out, lakes=LAKES, waterfalls=WATERFALLS)
    landmarks, h = LM.plan_and_flatten(ctx)
    forest, slope = compute_forest_density(gx, gz, h, river_ban)
    forest = LM.clear_forest(forest, gx, gz, landmarks, HALF_SIZE, STEP)
    ctx.update(h=h, slope=slope, forest=forest)
    checks = LM.verify_landmarks(landmarks, h, slope, ctx)
    biome, bfields = SP.build_biome_map(dict(h=h, gx=gx, gz=gz, slope=slope, plateau_masks=plateau_masks, moor_basin=moor_basin_m,
                                             mesas=PLAYABLE_MESAS, noise=fbm_2d))
    return gx, gz, h, rivers_out, forest, slope, (landmarks, checks), (biome, bfields)


def sample_forest_instances(h, forest, spacing=15.0, seed=4242):
    """Simple cone placeholders: dense forest on lowland/hills/plateaus, none on steep rock, ridges, summits."""
    rng = np.random.default_rng(seed)
    xs = np.arange(-HALF_SIZE + spacing * 0.5, HALF_SIZE, spacing)
    gx, gz = np.meshgrid(xs, xs)
    jx = (rng.random(gx.shape) - 0.5) * spacing * 0.85
    jz = (rng.random(gx.shape) - 0.5) * spacing * 0.85
    px = np.clip(gx + jx, -HALF_SIZE + 4.0, HALF_SIZE - 4.0).ravel()
    pz = np.clip(gz + jz, -HALF_SIZE + 4.0, HALF_SIZE - 4.0).ravel()
    ix = np.clip(np.round((px + HALF_SIZE) / STEP).astype(int), 0, GRID_RES - 1)
    iz = np.clip(np.round((pz + HALF_SIZE) / STEP).astype(int), 0, GRID_RES - 1)
    dens = forest[iz, ix]
    keep = rng.random(px.shape) < dens * 0.92
    px, pz, ix, iz = px[keep], pz[keep], ix[keep], iz[keep]
    py = h[iz, ix]
    n = px.shape[0]
    high = smoothstep(45.0, 100.0, py)
    height = (13.0 + rng.random(n) * 8.0) * (1.0 - high) + (19.0 + rng.random(n) * 10.0) * high
    radius = height * (0.40 * (1.0 - high) + 0.31 * high)
    return dict(x=px, z=pz, y=py, height=height, radius=radius, high=high, rot=rng.random(n) * 6.2831853)


# ---------------------------------------------------------------------------
# Export
# ---------------------------------------------------------------------------
def export_heightmaps(h, rivers_out, forest, trees, out_png_path, out_bytes_path, out_meta_path):
    from PIL import Image
    norm = np.clip((h + BASE_OFFSET) / HEIGHT_RANGE, 0.0, 1.0)
    u16 = np.round(norm * 65535.0).astype("<u2")

    os.makedirs(os.path.dirname(out_bytes_path), exist_ok=True)
    with open(out_bytes_path, "wb") as f:
        f.write(u16.tobytes())

    os.makedirs(os.path.dirname(out_png_path), exist_ok=True)
    Image.fromarray(np.ascontiguousarray(np.flipud(u16)).astype(np.uint16)).save(out_png_path)

    land = h > WATER_Y + 0.3
    n_land = float(np.count_nonzero(land))
    tiers = {
        "lowland_pct": float(np.count_nonzero(land & (h < 22.0)) / n_land * 100.0),
        "hill_country_pct": float(np.count_nonzero((h >= 22.0) & (h < 92.0)) / n_land * 100.0),
        "highland_plateau_pct": float(np.count_nonzero((h >= 92.0) & (h < 150.0)) / n_land * 100.0),
        "mountain_pct": float(np.count_nonzero(h >= 150.0) / n_land * 100.0),
        "sea_pct_of_map": float(np.count_nonzero(h <= WATER_Y + 0.3) / h.size * 100.0),
    }
    def local_peak(x, z, r=260.0):
        c0, c1 = int((x - r + HALF_SIZE) / STEP), int((x + r + HALF_SIZE) / STEP)
        r0, r1 = int((z - r + HALF_SIZE) / STEP), int((z + r + HALF_SIZE) / STEP)
        return float(np.max(h[max(0, r0):r1, max(0, c0):c1]))

    meta = {
        "version": 3,
        "map_size_m": MAP_SIZE,
        "half_size_m": HALF_SIZE,
        "height_range_m": HEIGHT_RANGE,
        "base_offset_m": BASE_OFFSET,
        "water_y_m": WATER_Y,
        "grid_resolution": GRID_RES,
        "meters_per_sample": MAP_SIZE / (GRID_RES - 1),
        "min_height_m": float(np.min(h)),
        "max_height_m": float(np.max(h)),
        "clearing_center": CLEARING_CENTER,
        "starter_house_xz": STARTER_HOUSE_XZ,
        "plateaus": PLAYABLE_MESAS,
        "tiers": tiers,
        "forest_placeholders": {"tree_count": int(trees["x"].shape[0]),
                                "forest_cover_pct_of_land": float(np.mean(forest[land] > 0.5) * 100.0)},
        "waterfalls": [
            {
                "id": wf["id"], "name": wf["name"], "plateau_name": wf["plateau_name"],
                "lip": wf["lip"], "pool": wf["pool"], "out_dir": wf["out_dir"],
                "upper_water_m": wf["upper_water"], "pool_water_m": wf["pool_water"],
                "plateau_top_m": wf["top_y"], "basin_floor_m": wf["basin_y"],
                "drop_m": wf["drop_m"], "cliff_height_m": wf["cliff_m"],
                "spine": wf["spine"], "plateau_radius_m": wf["radius"],
            }
            for wf in WATERFALLS
        ],
        "extra_plateaus": EXTRA_PLATEAUS,
        "landmarks": [
            {"name": n, "pos": [x, z], "peak_m": local_peak(x, z)}
            for n, x, z in [("Skywall Horn", 1340.0, 220.0), ("Ironback Twin-Spine", -220.0, 1840.0),
                            ("NE Alpine Range", 2060.0, 2420.0), ("SE Isolated Peak", 2180.0, -1950.0),
                            ("Timbercrest Escarpment", -120.0, -1280.0), ("Moorhorn Ridge", -1680.0, 520.0)]
        ],
        "rivers": rivers_out,
        "lakes": LAKES,
        "forest_road": FOREST_ROAD_PTS,
    }
    os.makedirs(os.path.dirname(out_meta_path), exist_ok=True)
    with open(out_meta_path, "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=1)
    return meta


# ---------------------------------------------------------------------------
# Blender: flat-shaded low-poly terrain, water, waterfalls, forest placeholders, renders
# ---------------------------------------------------------------------------
def _mk_mat(name, color, rough=0.85, emission=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (*color, 1.0)
    b.inputs["Roughness"].default_value = rough
    if emission > 0.0:
        b.inputs["Emission Color"].default_value = (*color, 1.0)
        b.inputs["Emission Strength"].default_value = emission
    return mat


def _attr_mat(name, attr, rough=0.9, emission=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = rough
    an = nt.nodes.new("ShaderNodeAttribute")
    an.attribute_name = attr
    nt.links.new(an.outputs["Color"], bsdf.inputs["Base Color"])
    if emission > 0.0:
        nt.links.new(an.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = emission
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def _ground_mat(tex_rgb):
    """Terrain material: ground splat composite (generated coords = world xy / 6144) x faceted brightness attribute."""
    n = tex_rgb.shape[0]
    img = bpy.data.images.new("GroundSplatColor", n, n, alpha=False, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    rgba = np.concatenate([tex_rgb, np.ones(tex_rgb.shape[:2] + (1,), dtype=np.float32)], axis=2)
    img.pixels.foreach_set(rgba.ravel())
    img.pack()
    mat = bpy.data.materials.new("LowPolyFacetedTerrainMat")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.92
    tc = nt.nodes.new("ShaderNodeTexCoord")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.interpolation = "Linear"
    tex.extension = "EXTEND"
    an = nt.nodes.new("ShaderNodeAttribute")
    an.attribute_name = "TerrainFacetColor"
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.blend_type = "MULTIPLY"
    mix.inputs[0].default_value = 1.0
    nt.links.new(tc.outputs["Generated"], tex.inputs["Vector"])
    nt.links.new(tex.outputs["Color"], mix.inputs[6])
    nt.links.new(an.outputs["Color"], mix.inputs[7])
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def _flat_mesh(name, verts, faces, mat, scene, colors=None):
    m = bpy.data.meshes.new(name + "Mesh")
    m.from_pydata(verts, [], faces)
    m.polygons.foreach_set("use_smooth", [False] * len(m.polygons))
    if colors is not None:
        attr = m.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        loop_cols = np.empty((len(m.loops), 4), dtype=np.float32)
        for pi, poly in enumerate(m.polygons):
            for li in poly.loop_indices:
                loop_cols[li] = colors[pi]
        attr.data.foreach_set("color", loop_cols.ravel())
    m.materials.append(mat)
    o = bpy.data.objects.new(name, m)
    scene.collection.objects.link(o)
    return o


def add_water_ribbon(scene, name, pts, y_of_arc, half_w, mat, z_off=0.3, skip_below=None):
    verts = []
    faces = []
    arc = 0.0
    prev_ok = False
    for i, (px, pz) in enumerate(pts):
        if i > 0:
            arc += math.hypot(px - pts[i - 1][0], pz - pts[i - 1][1])
        a = pts[max(0, i - 1)]
        b = pts[min(len(pts) - 1, i + 1)]
        tx, tz = b[0] - a[0], b[1] - a[1]
        tl = math.hypot(tx, tz) + 1e-9
        nx, nz = -tz / tl * half_w, tx / tl * half_w
        wy = y_of_arc(arc) + z_off
        ok = skip_below is None or wy > skip_below
        verts.append((px - nx, pz - nz, wy))
        verts.append((px + nx, pz + nz, wy))
        if i > 0 and ok and prev_ok:
            bidx = (i - 1) * 2
            faces.append((bidx, bidx + 1, bidx + 3, bidx + 2))
        prev_ok = ok
    if faces:
        _flat_mesh(name, verts, faces, mat, scene)


def add_ellipse_disc(scene, name, cx, cz, rx, rz, ang_deg, z, mat, segs=22, jitter=0.0, seed=1):
    rng = np.random.default_rng(seed)
    a = math.radians(ang_deg)
    ca, sa = math.cos(a), math.sin(a)
    verts = [(cx, cz, z)]
    for k in range(segs):
        th = 2.0 * math.pi * k / segs
        rr = 1.0 + (rng.random() - 0.5) * jitter
        ex, ez = math.cos(th) * rx * rr, math.sin(th) * rz * rr
        verts.append((cx + ex * ca - ez * sa, cz + ex * sa + ez * ca, z))
    faces = [(0, 1 + k, 1 + (k + 1) % segs) for k in range(segs)]
    return _flat_mesh(name, verts, faces, mat, scene)


def build_waterfall(scene, wf, surf_z, mats):
    """Faceted curtain that hugs the real cliff face + white foam lip + foam pile + plunge pool."""
    lx, lz = wf["lip"]
    ox, oz = wf["out_dir"]
    px_, nz_ = -oz, ox
    hw = wf["half_w"]
    top_y = wf["upper_water"]
    pool_y = wf["pool_water"]
    rng = np.random.default_rng(hash(wf["id"]) & 0xFFFF)

    rows = []
    foot_s = None
    s = 0.0
    while s <= 150.0:
        cxr, czr = lx + ox * s, lz + oz * s
        zc = surf_z(cxr, czr, top_y)
        if s > 4.0 and zc <= pool_y + 0.6:
            foot_s = s
            break
        rows.append(s)
        s += 4.0
    if foot_s is None:
        foot_s = rows[-1]
    rows.append(foot_s)

    n_cols = 9
    verts = []
    cols_idx = []
    prev_z = [top_y] * n_cols
    for ri, s in enumerate(rows):
        for ci in range(n_cols):
            lat = (ci / (n_cols - 1) * 2.0 - 1.0) * hw * (1.0 + 0.06 * ri)
            x = lx + ox * s + px_ * lat
            y = lz + oz * s + nz_ * lat
            if ri == 0:
                z = top_y
            elif ri == len(rows) - 1:
                z = pool_y + 0.35
            else:
                z = min(prev_z[ci] - 0.5, surf_z(x, y, top_y) + 1.5)
                z = max(z, pool_y + 0.5)
            prev_z[ci] = z
            verts.append((x, y, z))
    faces = []
    colors = []
    for ri in range(len(rows) - 1):
        for ci in range(n_cols - 1):
            a = ri * n_cols + ci
            faces.append((a, a + 1, a + 1 + n_cols, a + n_cols))
            white = rng.random() < 0.74
            c = (0.96, 0.98, 1.0, 1.0) if white else (0.55, 0.82, 0.97, 1.0)
            colors.append(c)
    _flat_mesh("Curtain_" + wf["id"], verts, faces, mats["curtain"], scene, colors=colors)

    # White foam lip band at the edge (abbruchkante)
    band = []
    bf = []
    for ci in range(n_cols):
        lat = (ci / (n_cols - 1) * 2.0 - 1.0) * hw * 1.12
        for off in (-9.0, 3.0):
            band.append((lx + ox * off + px_ * lat, lz + oz * off + nz_ * lat, top_y + 0.45))
    for ci in range(n_cols - 1):
        a = ci * 2
        bf.append((a, a + 1, a + 3, a + 2))
    _flat_mesh("LipFoam_" + wf["id"], band, bf, mats["foam"], scene)
    for k in range(6):
        back = 14.0 + k * 9.0 + rng.random() * 4.0
        lat = (rng.random() - 0.5) * hw * 1.2
        add_ellipse_disc(scene, "LipFoamBlob_%s_%d" % (wf["id"], k), lx - ox * back + px_ * lat, lz - oz * back + nz_ * lat,
                         5.0 + rng.random() * 3.0, 3.2 + rng.random() * 2.0, rng.random() * 180.0, top_y + 0.4,
                         mats["foam"], segs=9, jitter=0.35, seed=k + 3)

    # Foam pile at the foot (in the plunge pool)
    fx, fz = lx + ox * foot_s, lz + oz * foot_s
    add_ellipse_disc(scene, "FootFoam_" + wf["id"], fx + ox * 6.0, fz + oz * 6.0, hw * 1.9, hw * 1.35,
                     math.degrees(math.atan2(oz, ox)), pool_y + 0.55, mats["foam"], segs=18, jitter=0.3, seed=9)
    for k in range(9):
        ang = rng.random() * 6.283
        rr = hw * (1.6 + rng.random() * 1.6)
        add_ellipse_disc(scene, "FootFoamBlob_%s_%d" % (wf["id"], k), fx + ox * 10.0 + math.cos(ang) * rr,
                         fz + oz * 10.0 + math.sin(ang) * rr, 4.0 + rng.random() * 4.0, 3.0 + rng.random() * 3.0,
                         rng.random() * 180.0, pool_y + 0.45, mats["foam"], segs=9, jitter=0.4, seed=k + 20)


def add_camp_marker_buildings(scene):
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=True, radius=38.0, segments=28)
    pad_mesh = bpy.data.meshes.new("ClearingPadMesh")
    bm.to_mesh(pad_mesh)
    bm.free()
    pad_obj = bpy.data.objects.new("StarterClearingPad", pad_mesh)
    pad_obj.location = (CLEARING_CENTER[0], CLEARING_CENTER[1], 0.18)
    scene.collection.objects.link(pad_obj)
    pad_mesh.materials.append(_mk_mat("ClearingPadMat", (0.55, 0.43, 0.25), 0.92))

    def make_box(name, loc, size, color):
        b = bmesh.new()
        bmesh.ops.create_cube(b, size=1.0)
        m = bpy.data.meshes.new(name + "Mesh")
        b.to_mesh(m)
        b.free()
        m.polygons.foreach_set("use_smooth", [False] * len(m.polygons))
        o = bpy.data.objects.new(name, m)
        o.location = loc
        o.scale = size
        scene.collection.objects.link(o)
        m.materials.append(_mk_mat(name + "Mat", color, 0.8))

    make_box("StarterHouseBody", (-6.0, 4.0, 4.0), (22.0, 18.0, 6.5), (0.72, 0.46, 0.22))
    make_box("StarterHouseRoof", (-6.0, 4.0, 8.2), (24.0, 20.0, 2.8), (0.92, 0.34, 0.10))
    make_box("CampGarage", (22.0, -8.0, 3.0), (14.0, 12.0, 5.5), (0.82, 0.58, 0.22))
    make_box("SellZoneBooth", (12.0, 9.0, 2.4), (9.0, 8.0, 4.4), (0.88, 0.28, 0.14))


def add_forest_placeholders(scene, trees, surf_z):
    n = trees["x"].shape[0]
    rng = np.random.default_rng(55)
    zs = np.empty(n, dtype=np.float64)
    for i in range(n):
        zs[i] = surf_z(float(trees["x"][i]), float(trees["z"][i]), float(trees["y"][i]))
    sides = 5
    ang = np.arange(sides) * (2.0 * math.pi / sides)
    base_x = trees["x"][:, None] + np.cos(ang[None, :] + trees["rot"][:, None]) * trees["radius"][:, None]
    base_y = trees["z"][:, None] + np.sin(ang[None, :] + trees["rot"][:, None]) * trees["radius"][:, None]
    base_z = np.repeat((zs - 1.4)[:, None], sides, axis=1)
    verts = np.empty((n, sides + 1, 3), dtype=np.float32)
    verts[:, :sides, 0] = base_x
    verts[:, :sides, 1] = base_y
    verts[:, :sides, 2] = base_z
    verts[:, sides, 0] = trees["x"]
    verts[:, sides, 1] = trees["z"]
    verts[:, sides, 2] = zs - 1.4 + trees["height"]
    verts = verts.reshape(-1, 3)
    ids = (np.arange(n) * (sides + 1))[:, None, None]
    k = np.arange(sides)
    tri = np.stack([k, (k + 1) % sides, np.full(sides, sides)], axis=1)[None, :, :]
    faces = (ids + tri).reshape(-1, 3)

    cols = SP.species_colors_array(trees["species"])
    cols = np.clip(cols * 0.62 * (0.84 + 0.30 * rng.random((n, 1))), 0.0, 1.0)
    vcols = np.repeat(cols, sides + 1, axis=0)
    vcols = np.concatenate([vcols, np.ones((vcols.shape[0], 1))], axis=1).astype(np.float32)

    m = bpy.data.meshes.new("ForestPlaceholdersMesh")
    m.from_pydata(verts.tolist(), [], faces.tolist())
    m.polygons.foreach_set("use_smooth", [False] * len(m.polygons))
    attr = m.color_attributes.new(name="TreeCol", type="FLOAT_COLOR", domain="POINT")
    attr.data.foreach_set("color", vcols.ravel())
    m.materials.append(_attr_mat("ForestPlaceholderMat", "TreeCol", 0.95))
    o = bpy.data.objects.new("ForestPlaceholders", m)
    scene.collection.objects.link(o)


def build_blender_terrain(gx, gz, h, rivers_out, trees, preview_dir, blend_out_path, render_3d=True, samples=24, res_scale=1.0,
                          landmarks=(), only_landmark_renders=False, ground_maps=None, understory=None, only_ground_renders=False):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    stride = 4
    bx = gx[::stride, ::stride].copy()
    by = gz[::stride, ::stride].copy()
    bz = h[::stride, ::stride].copy()
    ny, nx = bx.shape
    step_m = MAP_SIZE / (nx - 1)
    jx = fbm_2d(bx, by, 0.09, octaves=2, seed=901) * (step_m * 0.28)
    jy = fbm_2d(bx, by, 0.09, octaves=2, seed=907) * (step_m * 0.28)
    dist_clear = np.sqrt((bx - CLEARING_CENTER[0]) ** 2 + (by - CLEARING_CENTER[1]) ** 2)
    mask_int = np.ones_like(bx)
    mask_int[0, :] = mask_int[-1, :] = mask_int[:, 0] = mask_int[:, -1] = 0.0
    mask_int *= smoothstep(50.0, 140.0, dist_clear)
    bx += jx * mask_int
    by += jy * mask_int

    verts = np.column_stack((bx.ravel(), by.ravel(), bz.ravel())).astype(np.float32)
    idx = np.arange(ny * nx, dtype=np.int32).reshape(ny, nx)
    v0, v1, v2, v3 = idx[:-1, :-1].ravel(), idx[:-1, 1:].ravel(), idx[1:, 1:].ravel(), idx[1:, :-1].ravel()
    ii, jj = np.meshgrid(np.arange(ny - 1), np.arange(nx - 1), indexing="ij")
    alt_diag = ((ii + jj) % 2 == 0).ravel()
    f1 = np.where(alt_diag[:, None], np.column_stack((v0, v1, v2)), np.column_stack((v0, v1, v3)))
    f2 = np.where(alt_diag[:, None], np.column_stack((v0, v2, v3)), np.column_stack((v1, v2, v3)))
    faces = np.vstack((f1, f2))

    mesh = bpy.data.meshes.new("WorldTerrainMesh")
    mesh.from_pydata(verts.tolist(), [], faces.tolist())
    mesh.update()
    obj = bpy.data.objects.new("WorldTerrain", mesh)
    scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    dec = obj.modifiers.new(name="LowPolyFacets", type="DECIMATE")
    dec.decimate_type = "COLLAPSE"
    dec.ratio = 0.26
    dec.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=dec.name)

    mesh = obj.data
    mesh.polygons.foreach_set("use_smooth", [False] * len(mesh.polygons))
    mesh.update()

    npoly = len(mesh.polygons)
    cen = np.empty(npoly * 3, dtype=np.float32)
    nor = np.empty(npoly * 3, dtype=np.float32)
    mesh.polygons.foreach_get("center", cen)
    mesh.polygons.foreach_get("normal", nor)
    cen = cen.reshape(-1, 3).astype(np.float64)
    nor = nor.reshape(-1, 3).astype(np.float64)
    alt = cen[:, 2]
    slope = np.degrees(np.arccos(np.clip(np.abs(nor[:, 2]), 0.0, 1.0)))
    wx, wy = cen[:, 0], cen[:, 1]
    rng = np.random.default_rng(77)

    col = np.repeat(np.clip(1.0 + rng.normal(0.0, 0.045, size=(npoly, 1)), 0.8, 1.2), 3, axis=1)

    loop_total = np.empty(npoly, dtype=np.int32)
    mesh.polygons.foreach_get("loop_total", loop_total)
    corner = np.repeat(np.concatenate([col, np.ones((npoly, 1))], axis=1), loop_total, axis=0).astype(np.float32)
    col_attr = mesh.color_attributes.new(name="TerrainFacetColor", type="FLOAT_COLOR", domain="CORNER")
    col_attr.data.foreach_set("color", corner.ravel())
    mesh.materials.append(_ground_mat(GR.render_texture(ground_maps, GROUND_CTX["h"])))

    bvh = BVHTree.FromObject(obj, bpy.context.evaluated_depsgraph_get())

    def surf_z(x, y, fallback):
        hit = bvh.ray_cast(Vector((x, y, 600.0)), Vector((0.0, 0.0, -1.0)), 900.0)
        return hit[0].z if hit[0] is not None else fallback

    mats = {
        "water": _mk_mat("WaterMat", (0.05, 0.40, 0.58), 0.12),
        "pool": _mk_mat("PoolMat", (0.03, 0.46, 0.62), 0.10, emission=0.10),
        "foam": _mk_mat("FoamMat", (1.0, 1.0, 1.0), 0.6, emission=0.55),
        "curtain": _attr_mat("CurtainMat", "Col", 0.18, emission=0.30),
    }

    s = HALF_SIZE * 0.998
    wm = bpy.data.meshes.new("SeaPlaneMesh")
    wm.from_pydata([(-s, -s, WATER_Y), (s, -s, WATER_Y), (s, s, WATER_Y), (-s, s, WATER_Y)], [], [(0, 1, 2, 3)])
    wm.materials.append(mats["water"])
    scene.collection.objects.link(bpy.data.objects.new("SeaPlane", wm))

    for name, rv in rivers_out.items():
        arcs = np.array([p[0] for p in rv["profile"]])
        ys = np.array([p[1] for p in rv["profile"]])
        hw = 0.5 * (rv["w0"] + rv["w1"]) * 1.0
        skip = None if rv["kind"] == "upper" else WATER_Y + 0.2
        add_water_ribbon(scene, "Water_" + name, rv["pts"], lambda a, arcs=arcs, ys=ys: float(np.interp(a, arcs, ys)),
                         hw, mats["water"], z_off=0.3, skip_below=skip)

    for _, lx, lz, rx, rz, ang, _, water_y in LAKES:
        if water_y > 0.0:
            add_ellipse_disc(scene, "Pool_%d" % int(lx), lx, lz, rx * 0.95, rz * 0.95, ang, water_y + 0.15, mats["pool"], segs=24, jitter=0.08)

    for wf in WATERFALLS:
        build_waterfall(scene, wf, surf_z, mats)

    add_camp_marker_buildings(scene)
    add_forest_placeholders(scene, trees, surf_z)
    if understory is not None:
        uz = np.array([surf_z(float(x), float(z), float(y)) for x, z, y in zip(understory["x"], understory["z"], understory["y"])])
        US.add_understory_to_scene(scene, understory, uz, _attr_mat("UnderstoryMat", "UnderCol", 0.95))
    lm_objs = LM.add_landmarks_to_scene(scene, landmarks, _attr_mat("LandmarkMat", "Col", 0.9)) if landmarks else {}

    world = bpy.data.worlds.new("AlpineSky")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = (0.55, 0.74, 0.95, 1.0)
    bg.inputs["Strength"].default_value = 0.9

    sun_data = bpy.data.lights.new("Sun", type="SUN")
    sun_data.energy = 4.2
    sun_data.angle = math.radians(1.5)
    sun_obj = bpy.data.objects.new("Sun", sun_data)
    sun_obj.rotation_euler = (math.radians(48.0), math.radians(10.0), math.radians(-125.0))
    scene.collection.objects.link(sun_obj)
    fill_data = bpy.data.lights.new("FillSun", type="SUN")
    fill_data.energy = 0.45
    fill_data.color = (0.72, 0.84, 1.0)
    fill_obj = bpy.data.objects.new("FillSun", fill_data)
    fill_obj.rotation_euler = (math.radians(55.0), 0.0, math.radians(55.0))
    scene.collection.objects.link(fill_obj)

    os.makedirs(os.path.dirname(blend_out_path), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=blend_out_path, compress=True)
    if not render_3d:
        return

    os.makedirs(preview_dir, exist_ok=True)
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    scene.cycles.samples = samples
    scene.render.resolution_x = int(1440 * res_scale)
    scene.render.resolution_y = int(810 * res_scale)
    scene.view_settings.view_transform = "Standard"

    def render_cam(name, loc, target, lens_mm, out_file):
        cam_data = bpy.data.cameras.new(name)
        cam_data.lens = lens_mm
        cam_data.clip_start = 1.5
        cam_data.clip_end = 14000.0
        cam_obj = bpy.data.objects.new(name, cam_data)
        cam_obj.location = loc
        direction = Vector(target) - Vector(loc)
        cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(cam_obj)
        scene.camera = cam_obj
        scene.render.filepath = os.path.join(preview_dir, out_file)
        bpy.ops.render.render(write_still=True)

    if only_ground_renders:
        render_ground_shots(trees, understory, render_cam, surf_z, sun_obj, landmarks)
    elif only_landmark_renders:
        render_cam("CamAerialSW", (-1750.0, -1900.0, 700.0), (350.0, 650.0, 60.0), 28.0, "terrain-species-render-aerial-sw.png")
        render_cam("CamAerialNE", (2850.0, 2000.0, 820.0), (500.0, 650.0, 60.0), 28.0, "terrain-species-render-aerial-ne.png")
        render_cam("CamHubLookNE", (-30.0, -110.0, 17.0), (650.0, 1000.0, 60.0), 24.0, "terrain-species-render-ground-hub.png")
        render_biome_shots(trees, render_cam, surf_z, sun_obj)
    else:
        render_cam("CamAerialSW", (-1750.0, -1900.0, 700.0), (350.0, 650.0, 60.0), 28.0, "terrain-render-aerial-sw.png")
        render_cam("CamAerialNE", (2850.0, 2000.0, 820.0), (500.0, 650.0, 60.0), 28.0, "terrain-render-aerial-ne.png")
        render_cam("CamHubLookNE", (-30.0, -110.0, 17.0), (650.0, 1000.0, 60.0), 24.0, "terrain-render-ground-hub.png")

        wf_files = {"WF1": "terrain-render-waterfall-1-great-cascade", "WF2": "terrain-render-waterfall-2-moorfall"}
        for wf in WATERFALLS:
            ox, oz = wf["out_dir"]
            mid = ((wf["lip"][0] + wf["pool"][0]) * 0.5, (wf["lip"][1] + wf["pool"][1]) * 0.5)
            mid_z = (wf["upper_water"] + wf["pool_water"]) * 0.5 + 8.0
            pool_z = wf["pool_water"]
            render_cam("CamWF_" + wf["id"], (wf["pool"][0] + ox * 330.0, wf["pool"][1] + oz * 330.0, pool_z + 125.0),
                       (mid[0] - ox * 40.0, mid[1] - oz * 40.0, mid_z), 30.0, wf_files[wf["id"]] + ".png")
            render_cam("CamWFClose_" + wf["id"], (wf["pool"][0] + ox * 170.0, wf["pool"][1] + oz * 170.0, pool_z + 62.0),
                       (mid[0] - ox * 30.0, mid[1] - oz * 30.0, mid_z - 4.0), 28.0, wf_files[wf["id"]] + "-close.png")

    if landmarks and not only_ground_renders:
        render_landmark_closeups(scene, landmarks, render_cam, surf_z, sun_obj, trees)


GROUND_CTX = {}


def render_ground_shots(trees, us, render_cam, surf_z, sun_obj, landmarks):
    """Renders for the ground / forest-detail task (new filenames terrain-ground-* and terrain-forest-detail-*)."""
    feats, hg, rivers, maps = GROUND_CTX["feats"], GROUND_CTX["h"], GROUND_CTX["rivers"], GROUND_CTX["maps"]
    ld = Vector((0.0, 0.0, -1.0))
    ld.rotate(sun_obj.rotation_euler)
    sun_az = math.atan2(-ld.y, -ld.x)

    def gh(x, z):
        i = min(max(int(round((x + HALF_SIZE) / STEP)), 0), hg.shape[0] - 1)
        j = min(max(int(round((z + HALF_SIZE) / STEP)), 0), hg.shape[0] - 1)
        return float(hg[j, i])

    def blockers(cx, cz, lx, lz, clearance=1.5):
        mx, mz = 0.5 * (cx + lx), 0.5 * (cz + lz)
        rad = 0.5 * math.hypot(cx - lx, cz - lz) + 12.0
        near = np.where((np.abs(trees["x"] - mx) < rad) & (np.abs(trees["z"] - mz) < rad))[0]
        vx, vz = cx - lx, cz - lz
        vl2 = vx * vx + vz * vz + 1e-9
        t = np.clip(((trees["x"][near] - lx) * vx + (trees["z"][near] - lz) * vz) / vl2, 0.0, 1.0)
        dd = np.hypot(trees["x"][near] - (lx + t * vx), trees["z"][near] - (lz + t * vz))
        return int(np.count_nonzero((dd < trees["radius"][near] * 0.9 + clearance) & (t > 0.03)))

    def shot(tag, cx, cz, dist, up, az0, lens=32.0, tz=1.0, offsets=(0, 25, -25, 50, -50, 80, -80, 120, -120, 160, 180)):
        z0 = surf_z(cx, cz, gh(cx, cz))
        best = None
        for da in offsets:
            az = az0 + math.radians(da)
            lx, lz = cx + math.cos(az) * dist, cz + math.sin(az) * dist
            score = blockers(cx, cz, lx, lz) * 10.0 + abs(da) * 0.05
            if best is None or score < best[0]:
                best = (score, lx, lz)
        _, lx, lz = best
        lh = max(surf_z(lx, lz, gh(lx, lz)) + up, z0 + up * 0.6)
        render_cam("CamGround_" + tag, (lx, lz, lh), (cx, cz, z0 + tz), lens, "%s.png" % tag)

    render_cam("CamGroundAerialSW", (-1750.0, -1900.0, 700.0), (350.0, 650.0, 60.0), 28.0, "terrain-ground-aerial-sw.png")
    render_cam("CamGroundAerialNE", (2850.0, 2000.0, 820.0), (500.0, 650.0, 60.0), 28.0, "terrain-ground-aerial-ne.png")
    render_cam("CamGroundHub", (-30.0, -110.0, 17.0), (650.0, 1000.0, 60.0), 24.0, "terrain-ground-hub-look.png")
    render_cam("CamGroundCampAerial", (-260.0, -330.0, 210.0), (60.0, 40.0, 10.0), 30.0, "terrain-ground-camp-area-aerial.png")

    cuts = sorted(feats["cuts"], key=lambda c: -c["approx_area_m2"])
    for k, c in enumerate(cuts[:2]):
        shot("terrain-forest-detail-clearcut" + ("" if k == 0 else "-2"), c["x"], c["z"], 80.0 if k == 0 else 62.0, 22.0, sun_az + math.radians(40.0 + 70.0 * k), 30.0, 1.0)
    if feats["glades"]:
        counts = []
        for g in feats["glades"]:
            d = np.hypot(us["x"] - g["x"], us["z"] - g["z"])
            counts.append(int(np.count_nonzero(d < max(g["radius_x_m"], g["radius_z_m"]) * 1.3)))
        g = feats["glades"][int(np.argmax(counts))]
        shot("terrain-forest-detail-glade", g["x"], g["z"], 50.0, 12.0, sun_az + math.radians(35.0), 30.0, 1.0)
    trails = [t for t in feats["trails"] if t["kind"] == "haul_trail"]
    if trails:
        t = max(trails, key=lambda t: len(t["pts"]))
        pts = t["pts"]
        k = len(pts) // 2
        p0, p1 = pts[max(k - 10, 0)], pts[min(k + 10, len(pts) - 1)]
        az = math.atan2(p0[1] - p1[1], p0[0] - p1[0])
        shot("terrain-forest-detail-trail", pts[k][0], pts[k][1], 46.0, 7.0, az, 38.0, 1.0, offsets=(0, 6, -6, 12, -12, 180, 174, 186))
    best = None
    for name, rv in rivers.items():
        if rv["kind"] == "upper":
            continue
        pts = rv["pts"]
        for frac in np.linspace(0.3, 0.85, 12):
            k = int(len(pts) * frac)
            x, z = pts[k][0], pts[k][1]
            if gh(x, z) > 3.0 and (best is None or rv["w0"] > best[0]):
                best = (rv["w0"], pts, k)
    if best is not None:
        _, pts, k = best
        p0, p1 = pts[max(k - 3, 0)], pts[min(k + 3, len(pts) - 1)]
        tx, tz_ = p1[0] - p0[0], p1[1] - p0[1]
        tl = math.hypot(tx, tz_) + 1e-9
        tx, tz_ = tx / tl, tz_ / tl
        half_w = 0.5 * best[0]
        sides = []
        for sgn in (1.0, -1.0):
            nx, nz = -tz_ * sgn, tx * sgn
            sides.append((gh(pts[k][0] + nx * (half_w + 30.0), pts[k][1] + nz * (half_w + 30.0)), nx, nz))
        _, nx, nz = max(sides)
        bx, bz = pts[k][0] + nx * (half_w + 5.0), pts[k][1] + nz * (half_w + 5.0)
        az = math.atan2(nz * 38.0 + tz_ * 26.0, nx * 38.0 + tx * 26.0)
        shot("terrain-forest-detail-riverbank", bx, bz, 46.0, 7.0, az, 32.0, 0.0, offsets=(0, 15, -15, 30, -30, 45, -45))

    snow = maps["detail"][..., 0].astype(np.float32)
    blk = 64
    sb = snow[:snow.shape[0] // blk * blk, :snow.shape[1] // blk * blk].reshape(snow.shape[0] // blk, blk, snow.shape[1] // blk, blk).mean(axis=(1, 3))
    bi, bj = np.unravel_index(int(np.argmax(sb)), sb.shape)
    sx, sz = -HALF_SIZE + (bj + 0.5) * blk * 1.5, -HALF_SIZE + (bi + 0.5) * blk * 1.5
    ii, jj = int((sz + HALF_SIZE) / STEP), int((sx + HALF_SIZE) / STEP)
    gy, gxx = np.gradient(hg[max(ii - 6, 0):ii + 7, max(jj - 6, 0):jj + 7])
    down = math.atan2(-gy.mean(), -gxx.mean())
    shot("terrain-ground-highland-scree-snow", sx, sz, 230.0, 80.0, down, 30.0, 6.0, offsets=(0, 30, -30, 60, -60))

    targets = [("b2-hill-hardwood-maple", 2), ("b3-moor-cypress", 3), ("b5-oldgrowth-sequoia", 5), ("b6-burnt-forest", 6),
               ("b7-plateau-softwood", 7), ("b1-lowland-softwood", 1), ("b4-rock-edge-softwood-resin", 4)]
    for tag, biome_id in targets:
        open_map = np.maximum(feats["cut_w"], feats["glade_w"])
        oi = np.clip(((us["z"] + HALF_SIZE) / 1.5).astype(np.int64), 0, open_map.shape[0] - 1)
        oj = np.clip(((us["x"] + HALF_SIZE) / 1.5).astype(np.int64), 0, open_map.shape[1] - 1)
        in_open = open_map[oi, oj] > 4
        sel = np.where((us["biome_id"] == biome_id) & (us["species_id"] != 4) & ~in_open)[0]
        if sel.size < 30:
            continue
        cell = 45.0
        ci = np.floor((us["x"][sel] + HALF_SIZE) / cell).astype(np.int64) * 100000 + np.floor((us["z"][sel] + HALF_SIZE) / cell).astype(np.int64)
        uniq, inv, cnt = np.unique(ci, return_inverse=True, return_counts=True)
        sc = np.zeros(uniq.shape[0])
        for u_i in range(uniq.shape[0]):
            m = sel[inv == u_i]
            cxm, czm = float(np.mean(us["x"][m])), float(np.mean(us["z"][m]))
            nt = np.count_nonzero((np.abs(trees["x"] - cxm) < 28.0) & (np.abs(trees["z"] - czm) < 28.0))
            sc[u_i] = cnt[u_i] - 0.8 * nt if cnt[u_i] > 8 else -1e9
        members = sel[inv == int(np.argmax(sc))]
        cx, cz = float(np.mean(us["x"][members])), float(np.mean(us["z"][members]))
        shot("terrain-ground-biome-" + tag, cx, cz, 34.0, 8.0, sun_az + math.radians(30.0), 34.0, 0.6)


def render_biome_shots(trees, render_cam, surf_z, sun_obj):
    """One ground shot per biome, aimed at the densest stand of the biome's signature species."""
    targets = [("b2-hill-hardwood-maple", 2, 6, 150.0), ("b3-moor-cypress", 3, 5, 150.0), ("b5-oldgrowth-sequoia", 5, 7, 170.0),
               ("b6-burnt-forest", 6, 1, 130.0), ("b7-plateau-softwood", 7, 2, 150.0), ("b1-lowland-softwood", 1, 2, 130.0),
               ("b4-rock-edge-softwood-resin", 4, 3, 150.0)]
    ld = Vector((0.0, 0.0, -1.0))
    ld.rotate(sun_obj.rotation_euler)
    sun_az = math.atan2(-ld.y, -ld.x)
    for tag, biome_id, sig, dist in targets:
        sel = np.where((trees["biome"] == biome_id) & (trees["species"] == sig))[0]
        if sel.size == 0:
            continue
        cell = 120.0
        ci = np.floor((trees["x"][sel] + HALF_SIZE) / cell).astype(np.int64) * 100000 + np.floor((trees["z"][sel] + HALF_SIZE) / cell).astype(np.int64)
        uniq, inv, cnt = np.unique(ci, return_inverse=True, return_counts=True)
        k = int(np.argmax(cnt))
        members = sel[inv == k]
        cx, cz = float(np.mean(trees["x"][members])), float(np.mean(trees["z"][members]))
        gz0 = surf_z(cx, cz, float(np.mean(trees["y"][members])))
        az = sun_az + math.radians(25.0)
        lx, lz = cx + math.cos(az) * dist, cz + math.sin(az) * dist
        lh = max(surf_z(lx, lz, gz0) + 26.0, gz0 + 30.0)
        render_cam("CamBiome_" + tag, (lx, lz, lh), (cx, cz, gz0 + 6.0), 30.0, "terrain-species-biome-%s.png" % tag)


LANDMARK_SHOT = {
    # type: (camera distance, camera height above pad, target height above pad, lens, azimuth offset deg)
    "lookout_tower": (46.0, 13.0, 8.5, 30.0, 38.0),
    "hunter_cabin": (21.0, 5.5, 2.0, 32.0, 35.0),
    "wooden_footbridge": (62.0, 20.0, 1.0, 30.0, 0.0),
    "stone_bridge": (66.0, 20.0, -1.5, 30.0, 0.0),
    "ruined_watchtower": (26.0, 7.5, 4.2, 32.0, 35.0),
    "charcoal_kiln_shed": (24.0, 7.5, 1.4, 30.0, 35.0),
    "stone_cairn": (9.5, 2.6, 1.3, 32.0, 35.0),
}
LANDMARK_FILES = {
    "lookout_tower": "terrain-landmark-lookout-tower",
    "hunter_cabin": "terrain-landmark-hunter-cabin",
    "wooden_footbridge": "terrain-landmark-wooden-footbridge",
    "stone_bridge": "terrain-landmark-stone-bridge",
    "ruined_watchtower": "terrain-landmark-ruined-watchtower",
    "charcoal_kiln_shed": "terrain-landmark-charcoal-kiln-shed",
    "stone_cairn": "terrain-landmark-stone-cairn",
}


def render_landmark_closeups(scene, landmarks, render_cam, surf_z, sun_obj, trees):
    ld = Vector((0.0, 0.0, -1.0))
    ld.rotate(sun_obj.rotation_euler)
    sun_az = math.atan2(-ld.y, -ld.x)
    shots = []
    seen = set()
    for lm in landmarks:
        if lm["type"] not in seen:
            seen.add(lm["type"])
            shots.append((lm, LANDMARK_FILES[lm["type"]] + ".png"))
    extra = {"T1": "terrain-landmark-lookout-tower-hill-top.png", "T3": "terrain-landmark-lookout-tower-summit-spur.png",
             "C2": "terrain-landmark-hunter-cabin-2.png", "M2": "terrain-landmark-stone-cairn-marker.png"}
    for lm in landmarks:
        if lm["id"] in extra:
            shots.append((lm, extra[lm["id"]]))
    for lm, fname in shots:
        dist, hgt, thgt, lens, az_off = LANDMARK_SHOT[lm["type"]]
        if lm["type"] in ("wooden_footbridge", "stone_bridge"):
            axis = math.radians(lm["yaw_deg"])
            ax_dir = (math.sin(axis), math.cos(axis))
            n1 = (-ax_dir[1], ax_dir[0])
            side = n1 if (n1[0] * -math.cos(sun_az) + n1[1] * -math.sin(sun_az)) < 0 else (-n1[0], -n1[1])
            az = math.atan2(side[1], side[0])
        else:
            best_az, best_score = None, 1e9
            for da in (0.0, 30.0, -30.0, 60.0, -60.0, 90.0, -90.0, 120.0, -120.0, 150.0, 180.0):
                a = sun_az + math.radians(az_off + da)
                cxp, czp = lm["x"] + math.cos(a) * dist, lm["z"] + math.sin(a) * dist
                near = np.where((np.abs(trees["x"] - 0.5 * (cxp + lm["x"])) < dist) & (np.abs(trees["z"] - 0.5 * (czp + lm["z"])) < dist))[0]
                vx, vz = lm["x"] - cxp, lm["z"] - czp
                vl2 = vx * vx + vz * vz
                t = np.clip(((trees["x"][near] - cxp) * vx + (trees["z"][near] - czp) * vz) / vl2, 0.0, 1.0)
                dd = np.hypot(trees["x"][near] - (cxp + t * vx), trees["z"][near] - (czp + t * vz))
                blockers = int(np.count_nonzero((dd < trees["radius"][near] + 1.5) & (t < 0.97)))
                score = blockers * 10.0 + abs(da) * 0.05
                if score < best_score:
                    best_az, best_score = a, score
            az = best_az
        base_z = lm["ground_y_m"]
        loc = (lm["x"] + math.cos(az) * dist, lm["z"] + math.sin(az) * dist, base_z + hgt)
        loc = (loc[0], loc[1], max(loc[2], surf_z(loc[0], loc[1], base_z) + 3.0))
        render_cam("CamLM_" + lm["id"], loc, (lm["x"], lm["z"], base_z + thgt), lens, fname)


def write_species_outputs(trees, biome, counts, path):
    SP.export_species_json(path, trees, biome, counts, STEP, HALF_SIZE)
    tot = {i: sum(counts[b][i] for b in counts) for i in SP.SPECIES}
    print("[TerrainGen v3] Tree species per biome (trees):")
    for b, bn in SP.BIOMES.items():
        row = ", ".join("%s %d" % (SP.SPECIES[i]["key"], c) for i, c in counts[b].items() if c)
        print("  B%d %-14s %6d  %s" % (b, bn["short"], sum(counts[b].values()), row))
    print("  total: " + ", ".join("%s %d" % (SP.SPECIES[i]["key"], c) for i, c in tot.items()))


def write_landmarks_json(landmarks, checks, path):
    chk = {c["id"]: c for c in checks}
    out = []
    for lm in landmarks:
        item = {k: v for k, v in lm.items() if not k.startswith("_")}
        item["checks"] = chk[lm["id"]]
        out.append(item)
    data = {
        "version": 1,
        "coordinate_system": "Same as world_terrain_meta.json: x = east, z = north in metres, origin = map centre "
                             "(range -3072..+3072), y = height in metres (0 m = start clearing). Blender: x = x, y = z.",
        "yaw_convention": "yaw_deg is the Unity convention: clockwise seen from above, 0 = model forward (+Y in Blender / +Z in Unity) points to +z. "
                          "Blender rotation_z = -yaw_deg.",
        "height_convention": "World y of the model origin = ground_y_m (flattened pad height) + height_offset_m. "
                             "Bridges: model origin on the abutment plane, deck top = ground_y_m + 0.35.",
        "model_orientation": "Models are authored in the Blender file (collection 'Landmarks', one object per id, origin at pad centre).",
        "pad_rule": "Every pad is terrain-flattened to pad_y_m inside flat_radius_m and blended out to blend_radius_m "
                    "(already baked into world_heightmap_16bit.png / WorldHeightmap16.bytes). Forest placeholders are cleared on pads.",
        "landmarks": out,
    }
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, indent=1)
    print("[TerrainGen v3] Landmarks:")
    for it in out:
        print("  %s %-18s x=%8.1f z=%8.1f y=%6.1f yaw=%5.1f ok=%s" % (it["id"], it["type"], it["x"], it["z"], it["ground_y_m"], it["yaw_deg"], it["checks"]["ok"]))


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else argv[1:]
    p = argparse.ArgumentParser()
    p.add_argument("--preview-dir", default="/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/terrain")
    p.add_argument("--skip-renders", action="store_true")
    p.add_argument("--only-landmark-renders", action="store_true")
    p.add_argument("--only-ground-renders", action="store_true")
    p.add_argument("--heightmap-only", action="store_true")
    p.add_argument("--samples", type=int, default=24)
    p.add_argument("--res-scale", type=float, default=1.0)
    return p.parse_args(argv)


def main():
    args = parse_args()
    repo_root = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    out_png = os.path.join(repo_root, "Art", "Blender", "Export", "world_heightmap_16bit.png")
    out_bytes = os.path.join(repo_root, "Assets", "_Project", "Resources", "Terrain", "WorldHeightmap16.bytes")
    out_meta = os.path.join(repo_root, "Art", "Blender", "Export", "world_terrain_meta.json")
    blend_path = os.path.join(repo_root, "Art", "Blender", "world_terrain.blend")

    print("[TerrainGen v3] Synthesizing tiered 2049x2049 open-world heightmap (6144 m)...")
    gx, gz, h, rivers_out, forest, slope, (landmarks, lm_checks), (biome, bfields) = build_height_grid()
    print("[TerrainGen v3] Height stats: min=%.2f max=%.2f mean=%.2f" % (h.min(), h.max(), h.mean()))
    export_dir = os.path.join(repo_root, "Art", "Blender", "Export")
    ctx = dict(h=h, gx=gx, gz=gz, slope=slope, forest=forest, biome=biome, landmarks=landmarks, rivers=rivers_out, lakes=LAKES,
               water_y=WATER_Y, camp=CLEARING_CENTER, noise=fbm_2d, dist_to_polyline=dist_to_polyline, road_pts=FOREST_ROAD_PTS,
               house_xz=STARTER_HOUSE_XZ)
    feats = GR.plan_features(ctx)
    print("[TerrainGen v3] Openings: %d glades, %d clear-cuts, %d trails" % (len(feats["glades"]), len(feats["cuts"]), len(feats["trails"])))
    forest = np.clip(forest * (1.0 - feats["tree_clear"]), 0.0, 1.0)
    ctx["forest"] = forest
    trees = SP.densify_forest(h, forest, biome, STEP, HALF_SIZE)
    print("[TerrainGen v3] Forest placeholders:", trees["x"].shape[0])
    sp_counts = SP.assign_species(trees, biome, bfields, STEP, HALF_SIZE)
    write_species_outputs(trees, biome, sp_counts, os.path.join(export_dir, "world_forest_species.json"))

    ctx["forest"] = np.clip(ctx["forest"], 0.0, 1.0)
    ground_maps = GR.build_ground_maps(ctx, feats)
    g_info = GR.export_ground(ground_maps, feats, export_dir, int(trees["x"].shape[0]))
    print("[TerrainGen v3] Ground export:", json.dumps(g_info)[:600])
    understory = US.place_understory(h, forest, slope, biome, bfields, feats, trees, STEP, HALF_SIZE)
    u_tot, u_biome, u_peak, u_cuts = US.export_understory_json(os.path.join(export_dir, "world_forest_understory.json"), understory, feats, biome, STEP, HALF_SIZE, trees["x"].shape[0])
    print("[TerrainGen v3] Understory items:", sum(u_tot.values()), json.dumps(u_tot), "peak per 64 m cell:", u_peak)
    for c in u_cuts:
        print("   clear-cut", c["id"], "area m2", c["approx_area_m2"], "stumps", c["stump_count"])
    GROUND_CTX.update(feats=feats, h=h, rivers=rivers_out, maps=ground_maps)

    meta = export_heightmaps(h, rivers_out, forest, trees, out_png, out_bytes, out_meta)
    print("[TerrainGen v3] Tiers:", json.dumps(meta["tiers"]))
    os.makedirs(args.preview_dir, exist_ok=True)
    with open(out_png, "rb") as src, open(os.path.join(args.preview_dir, "terrain-heightmap-16bit.png"), "wb") as dst:
        dst.write(src.read())
    write_landmarks_json(landmarks, lm_checks, os.path.join(repo_root, "Art", "Blender", "Export", "world_landmarks.json"))
    np.save("/tmp/world_height_grid.npy", h.astype(np.float32))
    np.save("/tmp/world_forest_density.npy", forest.astype(np.float16))
    np.save("/tmp/world_forest_clear.npy", feats["tree_clear"].astype(np.float16))
    np.save("/tmp/world_biome_map.npy", biome)

    if args.heightmap_only or not HAVE_BPY:
        print("[TerrainGen v3] Heightmap-only done.")
        return
    build_blender_terrain(gx, gz, h, rivers_out, trees, args.preview_dir, blend_path,
                          render_3d=not args.skip_renders, samples=args.samples, res_scale=args.res_scale,
                          landmarks=landmarks, only_landmark_renders=args.only_landmark_renders,
                          ground_maps=ground_maps, understory=understory, only_ground_renders=args.only_ground_renders)
    print("[TerrainGen v3] Done.")


if __name__ == "__main__":
    main()
