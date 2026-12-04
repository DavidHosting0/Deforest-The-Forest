#!/usr/bin/env python3
"""
Offline world map texture baker & 3D relief data exporter for Deforest The Forest.

Reads the v3 6144m terrain exports (WorldHeightmap16.bytes, world_terrain_meta.json,
world_landmarks.json, world_forest_species.json) from a local directory or a git ref
(default: origin/cursor/world-terrain-heightmap) and generates:
  1. Stylized diorama-matched top-down PNG maps under Assets/_Project/Art/UI/Map/
     (WorldMap_4096.png, WorldMap_2048.png, WorldMap_Minimap_512.png, WorldMap_Contours_2048.png)
  2. Compact runtime 3D relief assets under Assets/_Project/Resources/Map/
     (world_map_config.json, world_relief_257.bytes, world_tree_clusters.bytes)
  3. Top-down minimap relief preview in media/map-ui/minimap-relief.png

Dependencies: Python 3.10+ and numpy (no Pillow required).
"""

import argparse
import json
import math
import os
import struct
import subprocess
import uuid
import zlib
import numpy as np


DEFAULT_GIT_REF = "origin/cursor/world-terrain-heightmap"
DEFAULT_MEDIA_DIR = "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/map-ui"


# ---------------------------------------------------------------------------
# Pure-NumPy PNG writer (RGBA / RGB, fast vectorized Sub filter)
# ---------------------------------------------------------------------------

def _png_chunk(tag: bytes, data: bytes) -> bytes:
    crc = zlib.crc32(tag + data) & 0xFFFFFFFF
    return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)


def write_png(path: str, img: np.ndarray) -> None:
    """Write uint8 (H, W, 3) or (H, W, 4) array to PNG using vectorized Sub filter."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if img.dtype != np.uint8:
        img = np.clip(img, 0, 255).astype(np.uint8)
    h, w, c = img.shape
    color_type = 2 if c == 3 else 6

    sub = np.empty_like(img)
    sub[:, 0, :] = img[:, 0, :]
    sub[:, 1:, :] = (img[:, 1:, :].astype(np.int16) - img[:, :-1, :].astype(np.int16)) & 0xFF

    rows = np.empty((h, 1 + w * c), dtype=np.uint8)
    rows[:, 0] = 1
    rows[:, 1:] = sub.reshape(h, w * c)

    compressed = zlib.compress(rows.tobytes(), level=6)
    ihdr = struct.pack(">IIBBBBB", w, h, 8, color_type, 0, 0, 0)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(_png_chunk(b"IHDR", ihdr))
        f.write(_png_chunk(b"IDAT", compressed))
        f.write(_png_chunk(b"IEND", b""))


# ---------------------------------------------------------------------------
# Asset loading (git ref or local disk)
# ---------------------------------------------------------------------------

def load_source_bytes(repo_root: str, rel_path: str, git_ref: str, input_dir: str | None) -> bytes:
    if input_dir:
        local = os.path.join(input_dir, rel_path)
        if os.path.exists(local):
            with open(local, "rb") as f:
                return f.read()
    local_repo = os.path.join(repo_root, rel_path)
    if not git_ref and os.path.exists(local_repo):
        with open(local_repo, "rb") as f:
            return f.read()
    try:
        return subprocess.check_output(
            ["git", "show", f"{git_ref}:{rel_path}"],
            cwd=repo_root,
            stderr=subprocess.PIPE,
        )
    except subprocess.CalledProcessError as exc:
        if os.path.exists(local_repo):
            with open(local_repo, "rb") as f:
                return f.read()
        raise RuntimeError(f"Could not read {rel_path} from {git_ref}: {exc.stderr.decode(errors='ignore')}")


# ---------------------------------------------------------------------------
# Resampling & filtering helpers (pure NumPy)
# ---------------------------------------------------------------------------

def bilinear_resize(arr: np.ndarray, out_h: int, out_w: int) -> np.ndarray:
    in_h, in_w = arr.shape[:2]
    y = np.linspace(0.0, in_h - 1.0, out_h, dtype=np.float32)
    x = np.linspace(0.0, in_w - 1.0, out_w, dtype=np.float32)
    y0 = np.floor(y).astype(np.int32)
    x0 = np.floor(x).astype(np.int32)
    y1 = np.minimum(y0 + 1, in_h - 1)
    x1 = np.minimum(x0 + 1, in_w - 1)
    wy = (y - y0)[:, None]
    wx = (x - x0)[None, :]

    if arr.ndim == 2:
        v00 = arr[y0[:, None], x0[None, :]]
        v01 = arr[y0[:, None], x1[None, :]]
        v10 = arr[y1[:, None], x0[None, :]]
        v11 = arr[y1[:, None], x1[None, :]]
        return (
            v00 * (1.0 - wy) * (1.0 - wx)
            + v01 * (1.0 - wy) * wx
            + v10 * wy * (1.0 - wx)
            + v11 * wy * wx
        )
    wy = wy[..., None]
    wx = wx[..., None]
    v00 = arr[y0[:, None], x0[None, :], :]
    v01 = arr[y0[:, None], x1[None, :], :]
    v10 = arr[y1[:, None], x0[None, :], :]
    v11 = arr[y1[:, None], x1[None, :], :]
    return (
        v00 * (1.0 - wy) * (1.0 - wx)
        + v01 * (1.0 - wy) * wx
        + v10 * wy * (1.0 - wx)
        + v11 * wy * wx
    )


def box_blur(arr: np.ndarray, radius: int, passes: int = 2) -> np.ndarray:
    """Separable box blur approximating Gaussian smoothing in pure NumPy."""
    if radius <= 0:
        return arr.astype(np.float32, copy=True)
    out = arr.astype(np.float32, copy=True)
    k = 2 * radius + 1
    for _ in range(passes):
        pad_x = np.pad(out, ((0, 0), (radius, radius)) + (() if out.ndim == 2 else ((0, 0),)), mode="edge")
        csum = np.cumsum(pad_x, axis=1, dtype=np.float64)
        zeros = np.zeros((out.shape[0], 1) + out.shape[2:], dtype=np.float64)
        csum = np.concatenate([zeros, csum], axis=1)
        out = ((csum[:, k:] - csum[:, :-k]) / k).astype(np.float32)

        pad_y = np.pad(out, ((radius, radius), (0, 0)) + (() if out.ndim == 2 else ((0, 0),)), mode="edge")
        csum = np.cumsum(pad_y, axis=0, dtype=np.float64)
        zeros = np.zeros((1, out.shape[1]) + out.shape[2:], dtype=np.float64)
        csum = np.concatenate([zeros, csum], axis=0)
        out = ((csum[k:, :] - csum[:-k, :]) / k).astype(np.float32)
    return out


def downsample_block(arr: np.ndarray, factor: int) -> np.ndarray:
    h, w = arr.shape[:2]
    nh, nw = h // factor, w // factor
    trimmed = arr[: nh * factor, : nw * factor]
    if arr.ndim == 2:
        return trimmed.reshape(nh, factor, nw, factor).mean(axis=(1, 3))
    return trimmed.reshape(nh, factor, nw, factor, arr.shape[2]).mean(axis=(1, 3))


# ---------------------------------------------------------------------------
# Vector rasterization helpers onto (H, W) grids (top-down North-up coords)
# ---------------------------------------------------------------------------

def world_to_px(wx: float, wz: float, half_size: float, size_m: float, px_size: int) -> tuple[float, float]:
    px = ((wx + half_size) / size_m) * (px_size - 1)
    py = ((half_size - wz) / size_m) * (px_size - 1)
    return px, py


def paint_capsule(dist_field: np.ndarray, x0: float, y0: float, x1: float, y1: float, radius_px: float) -> None:
    h, w = dist_field.shape
    pad = int(math.ceil(radius_px + 3))
    min_x = max(0, int(math.floor(min(x0, x1))) - pad)
    max_x = min(w - 1, int(math.ceil(max(x0, x1))) + pad)
    min_y = max(0, int(math.floor(min(y0, y1))) - pad)
    max_y = min(h - 1, int(math.ceil(max(y0, y1))) + pad)
    if max_x < min_x or max_y < min_y:
        return

    yy, xx = np.mgrid[min_y : max_y + 1, min_x : max_x + 1]
    vx = x1 - x0
    vy = y1 - y0
    seg_len2 = vx * vx + vy * vy
    if seg_len2 < 1e-6:
        d = np.sqrt((xx - x0) ** 2 + (yy - y0) ** 2)
    else:
        t = np.clip(((xx - x0) * vx + (yy - y0) * vy) / seg_len2, 0.0, 1.0)
        cx = x0 + t * vx
        cy = y0 + t * vy
        d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2)
    sd = d - radius_px
    sub = dist_field[min_y : max_y + 1, min_x : max_x + 1]
    np.minimum(sub, sd, out=sub)


def paint_polyline_sdf(shape: tuple[int, int], pts_px: list[tuple[float, float]], widths_px: list[float]) -> np.ndarray:
    sdf = np.full(shape, 1e6, dtype=np.float32)
    for i in range(len(pts_px) - 1):
        x0, y0 = pts_px[i]
        x1, y1 = pts_px[i + 1]
        r = 0.5 * (widths_px[i] + widths_px[i + 1])
        paint_capsule(sdf, x0, y0, x1, y1, r)
    return sdf


def paint_ellipse_sdf(sdf: np.ndarray, cx: float, cy: float, rx: float, rz: float, angle_deg: float) -> None:
    h, w = sdf.shape
    max_r = max(rx, rz) + 4.0
    min_x = max(0, int(math.floor(cx - max_r)))
    max_x = min(w - 1, int(math.ceil(cx + max_r)))
    min_y = max(0, int(math.floor(cy - max_r)))
    max_y = min(h - 1, int(math.ceil(cy + max_r)))
    if max_x < min_x or max_y < min_y:
        return
    yy, xx = np.mgrid[min_y : max_y + 1, min_x : max_x + 1]
    dx = xx - cx
    dy = yy - cy
    ang = math.radians(angle_deg)
    ca, sa = math.cos(ang), math.sin(ang)
    lx = dx * ca - dy * sa
    ly = dx * sa + dy * ca
    norm = np.sqrt((lx / max(rx, 1.0)) ** 2 + (ly / max(rz, 1.0)) ** 2)
    sd = (norm - 1.0) * math.sqrt(max(rx * rz, 1.0))
    sub = sdf[min_y : max_y + 1, min_x : max_x + 1]
    np.minimum(sub, sd, out=sub)


# ---------------------------------------------------------------------------
# Stylized Diorama Relief + Cast Shadow Top-Down Baker
# ---------------------------------------------------------------------------

def compute_hillshade(h: np.ndarray, step_m: float, azimuth_deg: float, altitude_deg: float, vert_exag: float = 1.0) -> tuple[np.ndarray, np.ndarray]:
    dz, dx = np.gradient(h * vert_exag, step_m, step_m)
    slope = np.arctan(np.sqrt(dx * dx + dz * dz))
    aspect = np.arctan2(dz, dx)
    az = np.radians(azimuth_deg)
    alt = np.radians(altitude_deg)
    hs = np.sin(alt) * np.cos(slope) + np.cos(alt) * np.sin(slope) * np.cos(az - aspect)

    # True un-exaggerated terrain slope in degrees for rock/snow masks
    dz0, dx0 = np.gradient(h, step_m, step_m)
    slope_true_deg = np.degrees(np.arctan(np.sqrt(dx0 * dx0 + dz0 * dz0)))
    return np.clip(hs, 0.0, 1.0).astype(np.float32), slope_true_deg.astype(np.float32)


def compute_cast_shadow(h: np.ndarray, step_m: float, azimuth_deg: float, sun_elev_deg: float, vert_exag: float) -> np.ndarray:
    """
    Fast vectorized directional ray-marched heightfield cast shadow.
    Returns visibility in [0.0 (deep cast shadow) .. 1.0 (fully lit)].
    """
    # Work on a 1024x1024 grid for crisp yet super-fast shadow casting, then upsample smoothly
    target = 1024
    factor = max(1, h.shape[0] // target)
    h_sub = downsample_block(h, factor) if factor > 1 else h
    sub_step = step_m * factor
    sh, sw = h_sub.shape

    az = math.radians(azimuth_deg)
    # Direction TOWARD the sun in image space (col=+X east, row=-Z south -> North is row=0)
    # Azimuth 310 deg = NW: toward sun is dx < 0 (West), dy < 0 (North)
    dir_x = math.sin(az)
    dir_y = -math.cos(az)
    tan_elev = math.tan(math.radians(sun_elev_deg))

    yy, xx = np.mgrid[0:sh, 0:sw].astype(np.float32)
    h_scaled = h_sub * vert_exag

    max_horizon = np.zeros_like(h_scaled)
    steps = 48
    max_dist_px = int(sh * 0.18)
    dists = np.linspace(1.5, float(max_dist_px), steps, dtype=np.float32)

    for d_px in dists:
        sx = np.clip(np.round(xx + dir_x * d_px).astype(np.int32), 0, sw - 1)
        sy = np.clip(np.round(yy + dir_y * d_px).astype(np.int32), 0, sh - 1)
        ray_h = h_scaled + (d_px * sub_step) * tan_elev
        blocker = h_scaled[sy, sx] - ray_h
        max_horizon = np.maximum(max_horizon, blocker)

    # Soft penumbra ramp in meters
    shadow_sub = 1.0 - np.clip(max_horizon / 26.0, 0.0, 1.0)
    shadow_sub = box_blur(shadow_sub, radius=2, passes=2)
    if factor > 1:
        return bilinear_resize(shadow_sub, h.shape[0], h.shape[1])
    return shadow_sub


def build_tree_clusters(species_data: dict, meta: dict, max_clusters: int = 4800) -> list[tuple[float, float, float, float, int]]:
    """
    Downsample the 100,000 trees into ~4,800 representative clustered canopy cones/dots
    using spatial grid binning so every forest zone keeps accurate species & density.
    Returns list of (x, z, y, crown_radius_m, species_id).
    """
    trees = species_data["trees"]
    tx = np.asarray(trees["x"], dtype=np.float32)
    tz = np.asarray(trees["z"], dtype=np.float32)
    ty = np.asarray(trees["y"], dtype=np.float32)
    ts = np.asarray(trees["species_id"], dtype=np.int32)
    tc = np.asarray(trees["crown_radius_m"], dtype=np.float32)

    half_m = float(meta["half_size_m"])
    size_m = float(meta["map_size_m"])
    grid = 96
    gx = np.clip(((tx + half_m) / size_m * grid).astype(np.int32), 0, grid - 1)
    gz = np.clip(((tz + half_m) / size_m * grid).astype(np.int32), 0, grid - 1)
    cell_id = gz * grid + gx

    # Sort deterministically by cell_id and crown radius (largest trees represent canopy clusters)
    order = np.lexsort((-tc, cell_id))
    cell_sorted = cell_id[order]

    # Pick up to 2..3 largest/well-spaced trees per populated cell
    clusters = []
    unique_cells, start_idx, counts = np.unique(cell_sorted, return_index=True, return_counts=True)
    # Target budget per cell proportional to tree count
    total = float(len(tx))
    for ci, st, cnt in zip(unique_cells, start_idx, counts):
        k = max(1, min(4, int(round((cnt / total) * max_clusters * 1.15))))
        pick_indices = np.linspace(0, cnt - 1, min(k, cnt), dtype=np.int32)
        for p in pick_indices:
            idx = order[st + p]
            # Cluster radius slightly broader than single tree crown so dots read crisply on map
            rad = float(np.clip(tc[idx] * 2.15, 7.0, 20.0))
            clusters.append((float(tx[idx]), float(tz[idx]), float(ty[idx]), rad, int(ts[idx])))

    return clusters


def bake_maps(
    meta: dict,
    landmarks: dict,
    species_data: dict,
    h_raw: np.ndarray,
    tree_clusters: list[tuple[float, float, float, float, int]],
    out_size: int = 4096,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """
    Bake stylized diorama-matched top-down maps:
      - Bright sunlit warm lime-olive grass so dark green tree clusters & cast shadows pop
      - Faceted low-poly 256-cell relief feel blended with crisp high-res ridge detail
      - Cool blue-grey slate mountain slopes & bright white-blue snow caps
      - Deep cerulean water with light turquoise coastal/river shoreline rims
    """
    size_m = float(meta["map_size_m"])
    half_m = float(meta["half_size_m"])
    water_y = float(meta["water_y_m"])

    # Flip so row 0 is North (+Z), col 0 is West (-X)
    h_2049 = np.flipud(h_raw.astype(np.float32))
    print(f"Heightfield 2049x2049 min={h_2049.min():.2f}m max={h_2049.max():.2f}m -> upsampling to {out_size}x{out_size}...")
    h = bilinear_resize(h_2049, out_size, out_size)
    px_per_m = (out_size - 1) / size_m
    step_m = size_m / (out_size - 1)

    # Blend subtle 256-cell faceted relief shading with high-res slope detail so top-down
    # minimap & fallback match the chunky low-poly 3D relief diorama aesthetic
    h_coarse = bilinear_resize(downsample_block(h, 16), out_size, out_size)
    h_faceted = 0.65 * h + 0.35 * h_coarse

    hs_fine, slope_deg = compute_hillshade(h_faceted, step_m, 310.0, 38.0, vert_exag=2.6)
    h_broad = box_blur(h, radius=10, passes=2)
    hs_broad, _ = compute_hillshade(h_broad, step_m, 308.0, 34.0, vert_exag=2.4)
    hs = np.clip(0.62 * hs_fine + 0.38 * hs_broad, 0.0, 1.0)

    print("Computing directional cast height shadows (2.6x relief exaggeration)...")
    cast_vis = compute_cast_shadow(h, step_m, azimuth_deg=310.0, sun_elev_deg=36.0, vert_exag=2.6)

    # Coordinate grids in world meters (row 0 = +half_m, col 0 = -half_m)
    xs = np.linspace(-half_m, half_m, out_size, dtype=np.float32)
    zs = np.linspace(half_m, -half_m, out_size, dtype=np.float32)
    wx_grid = xs[None, :]
    wz_grid = zs[:, None]

    # Biome masks
    cell_grid = species_data["cell_grid"]
    biome_rows = np.array([[int(ch) for ch in row] for row in cell_grid["biome_id_rows"]], dtype=np.int32)
    biome_top = np.flipud(biome_rows)
    by = np.clip(((half_m - wz_grid) / size_m * 95.999).astype(np.int32), 0, 95)
    bx = np.clip(((wx_grid + half_m) / size_m * 95.999).astype(np.int32), 0, 95)
    biome_id = biome_top[by, bx]

    burnt_w = np.zeros((out_size, out_size), dtype=np.float32)
    for bp in species_data.get("burnt_patches", []):
        dist = np.sqrt((wx_grid - bp["x"]) ** 2 + (wz_grid - bp["z"]) ** 2)
        w = np.clip(1.0 - (dist - (bp["r"] - bp["soft"] * 0.5)) / max(bp["soft"], 1.0), 0.0, 1.0)
        burnt_w = np.maximum(burnt_w, w)

    og = species_data.get("old_growth_ellipse", {"cx": -800.0, "cz": -1100.0, "rx": 950.0, "rz": 900.0})
    og_r = np.sqrt(((wx_grid - og["cx"]) / og["rx"]) ** 2 + ((wz_grid - og["cz"]) / og["rz"]) ** 2)
    old_growth_w = np.clip(1.0 - (og_r - 0.80) / 0.35, 0.0, 1.0)
    moor_w = box_blur((biome_id == 3).astype(np.float32), radius=22, passes=2)

    # Diorama-matched ground ramp (bright sunlit warm lime-olive grass -> blue-grey rock)
    elev_stops = np.array([-4.5, -1.5, 4.0, 28.0, 62.0, 96.0, 118.0, 145.0, 180.0, 222.0], dtype=np.float32)
    elev_cols = np.array([
        [184, 166, 120],  # -4.5 sandy-tan shore
        [134, 162, 92],   # -1.5 coastal grass
        [114, 164, 72],   # 4.0 sunlit lime-olive lowland
        [124, 172, 76],   # 28.0 bright meadow-grass
        [116, 158, 72],   # 62.0 hill grass
        [108, 144, 76],   # 96.0 upland meadow
        [102, 124, 108],  # 118.0 transition to slate
        [98, 120, 138],   # 145.0 blue-grey rock
        [122, 144, 162],  # 180.0 high blue-grey ridge
        [146, 166, 184],  # 222.0 summit stone
    ], dtype=np.float32)

    rgb = np.stack([
        np.interp(h, elev_stops, elev_cols[:, 0]),
        np.interp(h, elev_stops, elev_cols[:, 1]),
        np.interp(h, elev_stops, elev_cols[:, 2]),
    ], axis=-1)

    # Camp clearing warm meadow / sandy pad
    cx, cz = meta["clearing_center"]
    clearing_d = np.sqrt((wx_grid - cx) ** 2 + (wz_grid - cz) ** 2)
    clearing_w = np.clip(1.0 - (clearing_d - 34.0) / 42.0, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - clearing_w * 0.72) + np.array([196, 168, 114], dtype=np.float32) * (clearing_w * 0.72)

    # Moor / swamp muted sage floor (distinct, yet bright enough for dark trees to contrast)
    mw = moor_w[..., None]
    rgb = rgb * (1.0 - mw * 0.48) + np.array([86, 126, 78], dtype=np.float32) * (mw * 0.48)

    # Old-growth rich cool moss floor
    ogw = old_growth_w[..., None]
    rgb = rgb * (1.0 - ogw * 0.42) + np.array([76, 128, 76], dtype=np.float32) * (ogw * 0.42)

    # Burnt ash scars
    bw = burnt_w[..., None]
    burnt_rim = np.clip(burnt_w * (1.0 - burnt_w) * 4.0, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - bw * 0.80) + np.array([62, 58, 56], dtype=np.float32) * (bw * 0.80)
    rgb = rgb * (1.0 - burnt_rim * 0.35) + np.array([124, 90, 62], dtype=np.float32) * (burnt_rim * 0.35)

    # Crisp blue-grey rock on steep cliffs & high ridges (just like reference!)
    rock = np.maximum(
        np.clip((slope_deg - 19.0) / 11.0, 0.0, 1.0),
        np.clip((h - 112.0) / 22.0, 0.0, 1.0) * 0.90,
    )[..., None]
    rock_col = np.array([96, 118, 138], dtype=np.float32) + np.clip((h - 110.0) / 110.0, 0.0, 1.0)[..., None] * 28.0
    rgb = rgb * (1.0 - rock) + rock_col * rock

    # Snow caps on high peaks (cool shadow blue-grey -> bright crisp white lit)
    snow = (
        np.clip((h - 138.0) / 18.0, 0.0, 1.0)
        * (1.0 - np.clip((slope_deg - 45.0) / 12.0, 0.0, 1.0))
    )[..., None]
    snow_lit = np.array([242, 248, 255], dtype=np.float32)
    snow_shd = np.array([156, 182, 206], dtype=np.float32)
    lit_factor = np.clip(hs * 0.72 + cast_vis * 0.28, 0.0, 1.0)[..., None]
    snow_col = snow_shd * (1.0 - lit_factor) + snow_lit * lit_factor
    rgb = rgb * (1.0 - snow) + snow_col * snow

    # Apply directional lighting + cast terrain shadows to land BEFORE tree dots & water
    # Cool navy-slate ambient in shadows so shaded mountain faces look blue-grey like the reference
    sun_light = np.clip(0.32 + 0.88 * hs * (0.35 + 0.65 * cast_vis), 0.24, 1.18)[..., None]
    shadow_tint = np.array([0.74, 0.84, 0.98], dtype=np.float32)
    sun_tint = np.array([1.03, 1.00, 0.94], dtype=np.float32)
    light_rgb = shadow_tint * (1.0 - lit_factor) + sun_tint * lit_factor
    rgb = np.clip(rgb * sun_light * light_rgb, 0.0, 255.0)

    # -----------------------------------------------------------------------
    # Forest road (warm golden-tan trail on lit grass)
    # -----------------------------------------------------------------------
    road_pts = [world_to_px(x, z, half_m, size_m, out_size) for x, z in meta.get("forest_road", [])]
    if len(road_pts) >= 2:
        road_w = max(2.8, 6.5 * px_per_m)
        road_sdf = paint_polyline_sdf((out_size, out_size), road_pts, [road_w] * len(road_pts))
        road_edge = np.clip(1.0 - np.abs(road_sdf) / 1.8, 0.0, 1.0)[..., None]
        road_fill = np.clip(1.0 - road_sdf / 1.2, 0.0, 1.0)[..., None]
        rgb = rgb * (1.0 - road_edge * 0.45) + np.array([112, 92, 62], dtype=np.float32) * (road_edge * 0.45)
        rgb = rgb * (1.0 - road_fill * 0.86) + np.array([202, 172, 118], dtype=np.float32) * (road_fill * 0.86)

    # -----------------------------------------------------------------------
    # Clustered dark green tree dots with soft SE drop shadows (reference look!)
    # -----------------------------------------------------------------------
    print(f"Splatting {len(tree_clusters)} clustered tree canopies + soft directional shadows...")
    # Also draw subtle background density from all 100k trees + bold crisp cluster cones on top
    species_palette = np.array([
        [0, 0, 0],        # 0 unused
        [44, 42, 44],     # 1 charred_dead
        [24, 68, 32],     # 2 softwood (deep forest spruce)
        [34, 82, 36],     # 3 resin_tree
        [38, 86, 40],     # 4 hardwood
        [30, 72, 44],     # 5 swamp_cypress
        [136, 112, 38],   # 6 golden_maple
        [18, 58, 44],     # 7 ancient_sequoia
        [22, 66, 46],     # 8 ironwood
    ], dtype=np.float32)

    cx_arr = np.array([c[0] for c in tree_clusters], dtype=np.float32)
    cz_arr = np.array([c[1] for c in tree_clusters], dtype=np.float32)
    cr_arr = np.array([c[3] for c in tree_clusters], dtype=np.float32)
    cs_arr = np.array([c[4] for c in tree_clusters], dtype=np.int32)

    t_px = ((cx_arr + half_m) / size_m) * (out_size - 1)
    t_py = ((half_m - cz_arr) / size_m) * (out_size - 1)
    rad_px = np.clip(cr_arr * px_per_m * 1.05, 5.0, 14.0)
    t_col = species_palette[np.clip(cs_arr, 0, 8)]

    # 1) Soft directional SE shadow offset (+5px, +5px at 4096)
    sh_ox, sh_oy = 5, 5
    shadow_cov = np.zeros((out_size, out_size), dtype=np.float32)
    max_r = 14
    for dy in range(-max_r, max_r + 1, 2):
        for dx in range(-max_r, max_r + 1, 2):
            d = math.sqrt(dx * dx + dy * dy)
            if d > max_r:
                continue
            w = np.clip(1.0 - d / (rad_px * 1.05), 0.0, 1.0)
            valid = w > 0.05
            ix = np.clip(np.round(t_px[valid]).astype(np.int32) + dx + sh_ox, 0, out_size - 1)
            iy = np.clip(np.round(t_py[valid]).astype(np.int32) + dy + sh_oy, 0, out_size - 1)
            np.maximum.at(shadow_cov, (iy, ix), w[valid] * 0.45)

    # Fill 2px step gaps cleanly via small blur on shadow
    shadow_cov = box_blur(shadow_cov, radius=2, passes=1) * (h > water_y + 0.4)
    rgb = rgb * (1.0 - shadow_cov[..., None] * 0.52)

    # 2) Crisp dark green canopy cones/dots with NW highlight
    canopy_col = np.zeros((out_size, out_size, 3), dtype=np.float32)
    canopy_cov = np.zeros((out_size, out_size), dtype=np.float32)

    px_i = np.round(t_px).astype(np.int32)
    py_i = np.round(t_py).astype(np.int32)
    for dy in range(-12, 13):
        for dx in range(-12, 13):
            d = math.sqrt(dx * dx + dy * dy)
            if d > 12.2:
                continue
            w = np.clip((1.0 - d / rad_px) * 1.35, 0.0, 1.0)
            valid = w > 0.04
            ix = np.clip(px_i[valid] + dx, 0, out_size - 1)
            iy = np.clip(py_i[valid] + dy, 0, out_size - 1)
            # Subtle conical highlight toward NW (-dx, -dy)
            cone_lit = np.clip(0.92 + (-dx - dy) / np.maximum(rad_px[valid], 1.0) * 0.24, 0.65, 1.25)
            cv = np.clip(t_col[valid] * cone_lit[:, None], 8, 230)
            cur = canopy_cov[iy, ix]
            take = w[valid] > cur
            if np.any(take):
                iy_t = iy[take]
                ix_t = ix[take]
                canopy_cov[iy_t, ix_t] = w[valid][take]
                canopy_col[iy_t, ix_t] = cv[take]

    dry_ok = (h > water_y + 0.5) & (slope_deg < 36.0) & (h < 138.0)
    cov = (np.clip(canopy_cov, 0.0, 0.96) * dry_ok)[..., None]
    rgb = rgb * (1.0 - cov) + canopy_col * cov

    # -----------------------------------------------------------------------
    # Sea, Lakes, Rivers & Waterfalls (cerulean water + turquoise shoreline rim)
    # -----------------------------------------------------------------------
    print("Rendering sea, lakes, rivers, and waterfalls...")
    sea_mask = h <= water_y
    sea_depth = np.clip((water_y - h) / 14.0, 0.0, 1.0)[..., None]
    sea_shallow = np.array([78, 168, 194], dtype=np.float32)  # crisp turquoise coastal rim
    sea_deep = np.array([34, 88, 132], dtype=np.float32)      # calm cerulean sea
    sea_col = sea_shallow * (1.0 - sea_depth) + sea_deep * sea_depth

    sea_f = sea_mask.astype(np.float32)
    sea_blur = box_blur(sea_f, radius=4, passes=1)
    coast_rim = np.clip((0.55 - np.abs(sea_blur - 0.5)) * 2.2, 0.0, 1.0)
    rgb = np.where(sea_mask[..., None], sea_col, rgb)
    shore_inner = coast_rim * sea_f
    shore_outer = coast_rim * (1.0 - sea_f)
    rgb = rgb * (1.0 - shore_inner[..., None] * 0.62) + np.array([116, 208, 224], dtype=np.float32) * (shore_inner[..., None] * 0.62)
    rgb = rgb * (1.0 - shore_outer[..., None] * 0.40) + np.array([196, 182, 134], dtype=np.float32) * (shore_outer[..., None] * 0.40)

    lake_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for lk in meta.get("lakes", []):
        _, lcx, lcz, rx, rz, ang, _, _ = lk
        px, py = world_to_px(lcx, lcz, half_m, size_m, out_size)
        paint_ellipse_sdf(lake_sdf, px, py, rx * px_per_m, rz * px_per_m, -ang)

    river_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    upper_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for _, rv in meta.get("rivers", {}).items():
        pts = [world_to_px(x, z, half_m, size_m, out_size) for x, z in rv["pts"]]
        n = len(pts)
        w0 = float(rv.get("w0", 10.0))
        w1 = float(rv.get("w1", 18.0))
        widths = [max(3.0, (w0 + (w1 - w0) * (i / max(1, n - 1))) * px_per_m * 0.90) for i in range(n)]
        rsdf = paint_polyline_sdf((out_size, out_size), pts, widths)
        np.minimum(river_sdf, rsdf, out=river_sdf)
        if rv.get("kind") == "upper":
            np.minimum(upper_sdf, rsdf, out=upper_sdf)

    water_sdf = np.minimum(lake_sdf, river_sdf)
    bank_alpha = np.clip(1.0 - np.abs(water_sdf) / 2.6, 0.0, 1.0) * (1.0 - sea_f)
    water_alpha = np.clip(1.0 - water_sdf / 1.3, 0.0, 1.0) * (1.0 - sea_f)
    upper_highlight = np.clip(1.0 - upper_sdf / 0.9, 0.0, 1.0) * (1.0 - sea_f)

    rgb = rgb * (1.0 - bank_alpha[..., None] * 0.55) + np.array([108, 198, 214], dtype=np.float32) * (bank_alpha[..., None] * 0.55)
    river_fill_col = np.array([44, 128, 174], dtype=np.float32)
    rgb = rgb * (1.0 - water_alpha[..., None] * 0.94) + river_fill_col * (water_alpha[..., None] * 0.94)
    rgb = rgb * (1.0 - upper_highlight[..., None] * 0.45) + np.array([124, 216, 236], dtype=np.float32) * (upper_highlight[..., None] * 0.45)

    wf_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for wf in meta.get("waterfalls", []):
        p0 = world_to_px(wf["lip"][0], wf["lip"][1], half_m, size_m, out_size)
        p1 = world_to_px(wf["pool"][0], wf["pool"][1], half_m, size_m, out_size)
        paint_capsule(wf_sdf, p0[0], p0[1], p1[0], p1[1], max(4.0, 9.5 * px_per_m))
    wf_alpha = np.clip(1.0 - wf_sdf / 1.6, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - wf_alpha * 0.90) + np.array([218, 248, 255], dtype=np.float32) * (wf_alpha * 0.90)

    # Subtle outer diorama frame vignette matching dark navy void
    u = np.linspace(-1.0, 1.0, out_size, dtype=np.float32)
    edge_r = np.maximum(np.abs(u[None, :]), np.abs(u[:, None]))
    vignette = 1.0 - np.clip((edge_r - 0.91) / 0.09, 0.0, 1.0) * 0.34
    rgb = rgb * vignette[..., None]

    img_4096 = np.clip(rgb, 0, 255).astype(np.uint8)
    img_2048 = np.clip(downsample_block(rgb, 2), 0, 255).astype(np.uint8)

    # 512x512 minimap-friendly version (crisper contrast & slightly bolder road/water)
    mini_rgb = rgb.copy()
    mini_rgb = mini_rgb * (1.0 - water_alpha[..., None] * 0.22) + np.array([76, 178, 212], dtype=np.float32) * (water_alpha[..., None] * 0.22)
    if len(road_pts) >= 2:
        road_bold = np.clip(1.0 - (road_sdf - 2.4) / 2.2, 0.0, 1.0)[..., None]
        mini_rgb = mini_rgb * (1.0 - road_bold * 0.45) + np.array([216, 186, 128], dtype=np.float32) * (road_bold * 0.45)
    img_512 = np.clip(downsample_block(mini_rgb, 8), 0, 255).astype(np.uint8)

    # 2048x2048 transparent topographic contour overlay
    print("Generating 2048x2048 transparent contour overlay...")
    h_2048 = downsample_block(h, 2)
    h_smooth = box_blur(h_2048, radius=3, passes=2)
    above = h_smooth > (water_y + 0.6)

    fl_minor = np.floor(h_smooth / 20.0)
    c_minor = above & (
        (np.abs(np.diff(fl_minor, axis=0, prepend=fl_minor[:1, :])) > 0)
        | (np.abs(np.diff(fl_minor, axis=1, prepend=fl_minor[:, :1])) > 0)
    )
    fl_major = np.floor(h_smooth / 100.0)
    c_major = above & (
        (np.abs(np.diff(fl_major, axis=0, prepend=fl_major[:1, :])) > 0)
        | (np.abs(np.diff(fl_major, axis=1, prepend=fl_major[:, :1])) > 0)
    )
    c_major_thick = c_major | np.roll(c_major, 1, axis=0) | np.roll(c_major, 1, axis=1)

    contours = np.zeros((out_size // 2, out_size // 2, 4), dtype=np.uint8)
    contours[c_minor] = np.array([16, 28, 24, 105], dtype=np.uint8)
    contours[c_major_thick] = np.array([240, 212, 134, 185], dtype=np.uint8)

    return img_4096, img_2048, img_512, contours


# ---------------------------------------------------------------------------
# Compact Runtime 3D Relief + Tree Cluster Binary Exports
# ---------------------------------------------------------------------------

def export_relief_heightmap_bytes(out_path: str, h_raw: np.ndarray, meta: dict, res: int = 257) -> None:
    """
    Resample 2049x2049 float heights to 257x257 (256x256 quads) and write little-endian uint16
    using the exact WorldHeightmap16 encoding (row 0 = south -3072m, height_range=320, base_offset=40).
    """
    h_257 = bilinear_resize(h_raw.astype(np.float32), res, res)
    height_range = float(meta["height_range_m"])
    base_offset = float(meta["base_offset_m"])
    u16 = np.clip(np.round(((h_257 + base_offset) / height_range) * 65535.0), 0, 65535).astype("<u2")
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "wb") as f:
        f.write(u16.tobytes())
    ensure_text_meta(out_path)


def export_tree_clusters_bytes(out_path: str, clusters: list[tuple[float, float, float, float, int]], meta: dict) -> None:
    """
    Write compact binary tree cluster list:
      Header: b"WTCL" (4B) + uint32 version=1 + uint32 count
      Per cluster (8B): int16 x_m, int16 z_m, uint16 y_u16, uint8 radius_dm, uint8 species_id
    """
    height_range = float(meta["height_range_m"])
    base_offset = float(meta["base_offset_m"])
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "wb") as f:
        f.write(struct.pack("<4sII", b"WTCL", 1, len(clusters)))
        for x, z, y, rad, spec in clusters:
            xi = max(-32767, min(32767, int(round(x))))
            zi = max(-32767, min(32767, int(round(z))))
            yu = max(0, min(65535, int(round(((y + base_offset) / height_range) * 65535.0))))
            rdm = max(10, min(255, int(round(rad * 10.0))))
            sp = max(0, min(255, int(spec)))
            f.write(struct.pack("<hhHBB", xi, zi, yu, rdm, sp))
    ensure_text_meta(out_path)


# ---------------------------------------------------------------------------
# Unity .meta helpers (preserve existing GUIDs)
# ---------------------------------------------------------------------------

def deterministic_guid(key: str) -> str:
    return uuid.uuid5(uuid.NAMESPACE_URL, f"deforest-the-forest:{key}").hex


def ensure_folder_meta(folder_path: str) -> None:
    meta_path = folder_path.rstrip("/") + ".meta"
    if os.path.exists(meta_path):
        return
    guid = deterministic_guid(folder_path)
    content = (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "folderAsset: yes\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )
    with open(meta_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)


def ensure_text_meta(asset_path: str) -> None:
    meta_path = asset_path + ".meta"
    if os.path.exists(meta_path):
        return
    # Normalize relative path key if absolute was passed
    key = asset_path.replace("\\", "/")
    if "Assets/" in key:
        key = "Assets/" + key.split("Assets/", 1)[1]
    guid = deterministic_guid(key)
    content = (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "TextScriptImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )
    with open(meta_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)


def ensure_texture_meta(asset_path: str, max_size: int, alpha_is_transparency: bool = False) -> None:
    meta_path = asset_path + ".meta"
    if os.path.exists(meta_path):
        return
    guid = deterministic_guid(asset_path)
    alpha_val = 1 if alpha_is_transparency else 0
    content = (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "TextureImporter:\n"
        "  internalIDToNameTable: []\n"
        "  externalObjects: {}\n"
        "  serializedVersion: 13\n"
        "  mipmaps:\n"
        "    mipMapMode: 0\n"
        "    enableMipMap: 1\n"
        "    sRGBTexture: 1\n"
        "    linearTexture: 0\n"
        "    fadeOut: 0\n"
        "    borderMipMap: 0\n"
        "    mipMapsPreserveCoverage: 0\n"
        "    alphaTestReferenceValue: 0.5\n"
        "    mipMapFadeDistanceStart: 1\n"
        "    mipMapFadeDistanceEnd: 3\n"
        "  bumpmap:\n"
        "    convertToNormalMap: 0\n"
        "    externalNormalMap: 0\n"
        "    heightScale: 0.25\n"
        "    normalMapFilter: 0\n"
        "    flipGreenChannel: 0\n"
        "  isReadable: 0\n"
        "  streamingMipmaps: 0\n"
        "  streamingMipmapsPriority: 0\n"
        "  vTOnly: 0\n"
        "  ignoreMipmapLimit: 0\n"
        "  grayScaleToAlpha: 0\n"
        "  generateCubemap: 6\n"
        "  cubemapConvolution: 0\n"
        "  seamlessCubemap: 0\n"
        "  textureFormat: 1\n"
        f"  maxTextureSize: {max_size}\n"
        "  textureSettings:\n"
        "    serializedVersion: 2\n"
        "    filterMode: 1\n"
        "    aniso: 4\n"
        "    mipBias: 0\n"
        "    wrapU: 1\n"
        "    wrapV: 1\n"
        "    wrapW: 1\n"
        "  nPOTScale: 0\n"
        "  lightmap: 0\n"
        "  compressionQuality: 50\n"
        "  spriteMode: 0\n"
        "  spriteExtrude: 1\n"
        "  spriteMeshType: 1\n"
        "  alignment: 0\n"
        "  spritePivot: {x: 0.5, y: 0.5}\n"
        "  spritePixelsToUnits: 100\n"
        "  spriteBorder: {x: 0, y: 0, z: 0, w: 0}\n"
        "  spriteGenerateFallbackPhysicsShape: 1\n"
        "  alphaUsage: 1\n"
        f"  alphaIsTransparency: {alpha_val}\n"
        "  spriteTessellationMethod: 0\n"
        "  spriteTessellationDetail: -1\n"
        "  spriteGeometrySubdivision: -1\n"
        "  textureType: 0\n"
        "  textureShape: 1\n"
        "  singleChannelComponent: 0\n"
        "  flipbookRows: 1\n"
        "  flipbookColumns: 1\n"
        "  maxTextureSizeSet: 0\n"
        "  compressionQualitySet: 0\n"
        "  textureFormatSet: 0\n"
        "  ignorePngGamma: 0\n"
        "  applyGammaDecoding: 0\n"
        "  swizzle: 50462976\n"
        "  cookieLightType: 0\n"
        "  platformSettings:\n"
        "  - serializedVersion: 4\n"
        "    buildTarget: DefaultTexturePlatform\n"
        f"    maxTextureSize: {max_size}\n"
        "    resizeAlgorithm: 0\n"
        "    textureFormat: -1\n"
        "    textureCompression: 1\n"
        "    compressionQuality: 50\n"
        "    crunchedCompression: 0\n"
        "    allowsAlphaSplitting: 0\n"
        "    overridden: 0\n"
        "    ignorePlatformSupport: 0\n"
        "    androidETC2FallbackOverride: 0\n"
        "    forceMaximumCompressionQuality_BC6H_BC7: 0\n"
        "  - serializedVersion: 4\n"
        "    buildTarget: Standalone\n"
        f"    maxTextureSize: {max_size}\n"
        "    resizeAlgorithm: 0\n"
        "    textureFormat: -1\n"
        "    textureCompression: 1\n"
        "    compressionQuality: 50\n"
        "    crunchedCompression: 0\n"
        "    allowsAlphaSplitting: 0\n"
        "    overridden: 0\n"
        "    ignorePlatformSupport: 0\n"
        "    androidETC2FallbackOverride: 0\n"
        "    forceMaximumCompressionQuality_BC6H_BC7: 0\n"
        "  spriteSheet:\n"
        "    serializedVersion: 2\n"
        "    sprites: []\n"
        "    outline: []\n"
        "    customData: \n"
        "    physicsShape: []\n"
        "    bones: []\n"
        "    spriteID: \n"
        "    internalID: 0\n"
        "    vertices: []\n"
        "    indices: \n"
        "    edges: []\n"
        "    weights: []\n"
        "    secondaryTextures: []\n"
        "    spriteCustomMetadata:\n"
        "      entries: []\n"
        "    nameFileIdTable: {}\n"
        "  mipmapLimitGroupName: \n"
        "  pSDRemoveMatte: 0\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )
    with open(meta_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)


# ---------------------------------------------------------------------------
# Config JSON output (includes road/lakes/rivers for 3D relief shading)
# ---------------------------------------------------------------------------

def build_world_map_config(meta: dict, landmarks: dict, species_data: dict) -> dict:
    lm_list = []
    for lm in landmarks.get("landmarks", []):
        lm_list.append({
            "id": lm["id"],
            "type": lm["type"],
            "name": lm["name"],
            "variant": lm.get("variant", ""),
            "x": lm["x"],
            "z": lm["z"],
            "groundY": lm.get("ground_y_m", 0.0),
            "yawDeg": lm.get("yaw_deg", 0.0),
        })

    wf_list = []
    for wf in meta.get("waterfalls", []):
        wf_list.append({
            "id": wf["id"],
            "name": wf["name"],
            "x": wf["lip"][0],
            "z": wf["lip"][1],
            "poolX": wf["pool"][0],
            "poolZ": wf["pool"][1],
            "dropM": wf.get("drop_m", 0.0),
        })

    peak_list = []
    for pk in meta.get("landmarks", []):
        peak_list.append({
            "name": pk["name"],
            "x": pk["pos"][0],
            "z": pk["pos"][1],
            "peakM": pk["peak_m"],
        })

    biomes_list = [{"id": b["id"], "name": b["name"]} for b in species_data.get("biomes", [])]

    lakes_list = []
    for lk in meta.get("lakes", []):
        lakes_list.append({
            "name": lk[0],
            "cx": lk[1],
            "cz": lk[2],
            "rx": lk[3],
            "rz": lk[4],
            "angleDeg": lk[5],
            "surfaceY": lk[7],
        })

    rivers_list = []
    for rname, rv in meta.get("rivers", {}).items():
        pts = rv["pts"]
        # Decimate slightly to keep JSON compact (~180 pts total across all rivers)
        step = max(1, len(pts) // 24)
        dec = pts[::step]
        if dec[-1] != pts[-1]:
            dec.append(pts[-1])
        flat_pts = []
        for x, z in dec:
            flat_pts.append(round(float(x), 1))
            flat_pts.append(round(float(z), 1))
        rivers_list.append({
            "name": rname,
            "kind": rv.get("kind", "main"),
            "w0": float(rv.get("w0", 10.0)),
            "w1": float(rv.get("w1", 18.0)),
            "ptsXZ": flat_pts,
        })

    road_raw = meta.get("forest_road", [])
    road_step = max(1, len(road_raw) // 60)
    road_dec = road_raw[::road_step]
    if road_raw and road_dec[-1] != road_raw[-1]:
        road_dec.append(road_raw[-1])
    road_flat = []
    for x, z in road_dec:
        road_flat.append(round(float(x), 1))
        road_flat.append(round(float(z), 1))

    return {
        "version": 2,
        "bakedMap6144": {
            "worldSize": float(meta["map_size_m"]),
            "originX": -float(meta["half_size_m"]),
            "originZ": -float(meta["half_size_m"]),
            "waterY": float(meta["water_y_m"]),
            "minHeightM": float(meta["min_height_m"]),
            "maxHeightM": float(meta["max_height_m"]),
            "clearingCenterX": float(meta["clearing_center"][0]),
            "clearingCenterZ": float(meta["clearing_center"][1]),
            "starterHouseX": float(meta["starter_house_xz"][0]),
            "starterHouseZ": float(meta["starter_house_xz"][1]),
            "landmarks": lm_list,
            "waterfalls": wf_list,
            "peaks": peak_list,
            "biomes": biomes_list,
            "lakes": lakes_list,
            "rivers": rivers_list,
            "forestRoadXZ": road_flat,
        },
        "legacyMap1400": {
            "worldSize": 1400.0,
            "originX": -700.0,
            "originZ": -700.0,
            "waterY": -4.5,
            "clearingCenterX": 3.0,
            "clearingCenterZ": -6.0,
            "starterHouseX": -6.0,
            "starterHouseZ": 4.0,
        },
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Bake diorama-matched world map PNGs and 3D relief data")
    parser.add_argument("--git-ref", default=DEFAULT_GIT_REF, help="Git ref containing terrain exports")
    parser.add_argument("--input-dir", default=None, help="Optional local folder override containing terrain exports")
    parser.add_argument("--media-dir", default=DEFAULT_MEDIA_DIR, help="Output folder for minimap-relief preview")
    parser.add_argument("--skip-mockups", action="store_true", help="Skip saving media preview PNGs")
    args = parser.parse_args()

    repo_root = subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip()

    meta = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_terrain_meta.json", args.git_ref, args.input_dir))
    landmarks = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_landmarks.json", args.git_ref, args.input_dir))
    species_data = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_forest_species.json", args.git_ref, args.input_dir))
    h_bytes = load_source_bytes(repo_root, "Assets/_Project/Resources/Terrain/WorldHeightmap16.bytes", args.git_ref, args.input_dir)

    res = int(meta["grid_resolution"])
    u16 = np.frombuffer(h_bytes, dtype="<u2").reshape(res, res)
    h_raw = (u16.astype(np.float32) / 65535.0) * float(meta["height_range_m"]) - float(meta["base_offset_m"])

    clusters = build_tree_clusters(species_data, meta, max_clusters=4800)
    print(f"Built {len(clusters)} representative tree clusters from {len(species_data['trees']['x'])} trees")

    img_4096, img_2048, img_512, contours = bake_maps(meta, landmarks, species_data, h_raw, clusters, out_size=4096)

    art_map_dir = os.path.join(repo_root, "Assets/_Project/Art/UI/Map")
    res_map_dir = os.path.join(repo_root, "Assets/_Project/Resources/Map")
    os.makedirs(art_map_dir, exist_ok=True)
    os.makedirs(res_map_dir, exist_ok=True)

    ensure_folder_meta("Assets/_Project/Art/UI/Map")
    ensure_folder_meta("Assets/_Project/Resources/Map")

    outputs = [
        ("Assets/_Project/Art/UI/Map/WorldMap_4096.png", img_4096, 4096, False),
        ("Assets/_Project/Art/UI/Map/WorldMap_2048.png", img_2048, 2048, False),
        ("Assets/_Project/Art/UI/Map/WorldMap_Minimap_512.png", img_512, 512, False),
        ("Assets/_Project/Art/UI/Map/WorldMap_Contours_2048.png", contours, 2048, True),
    ]
    for rel_path, arr, max_sz, has_alpha in outputs:
        abs_path = os.path.join(repo_root, rel_path)
        write_png(abs_path, arr)
        ensure_texture_meta(rel_path, max_sz, alpha_is_transparency=has_alpha)
        print(f"Wrote {rel_path} ({os.path.getsize(abs_path) / (1024 * 1024):.2f} MB)")

    relief_rel = "Assets/_Project/Resources/Map/world_relief_257.bytes"
    export_relief_heightmap_bytes(os.path.join(repo_root, relief_rel), h_raw, meta, res=257)
    print(f"Wrote {relief_rel} ({os.path.getsize(os.path.join(repo_root, relief_rel)) / 1024:.1f} KB)")

    clusters_rel = "Assets/_Project/Resources/Map/world_tree_clusters.bytes"
    export_tree_clusters_bytes(os.path.join(repo_root, clusters_rel), clusters, meta)
    print(f"Wrote {clusters_rel} ({os.path.getsize(os.path.join(repo_root, clusters_rel)) / 1024:.1f} KB)")

    cfg = build_world_map_config(meta, landmarks, species_data)
    cfg_rel = "Assets/_Project/Resources/Map/world_map_config.json"
    cfg_abs = os.path.join(repo_root, cfg_rel)
    with open(cfg_abs, "w", encoding="utf-8", newline="\n") as f:
        json.dump(cfg, f, indent=2)
        f.write("\n")
    ensure_text_meta(cfg_rel)
    print(f"Wrote {cfg_rel} ({os.path.getsize(cfg_abs)} bytes)")

    if not args.skip_mockups:
        os.makedirs(args.media_dir, exist_ok=True)
        write_png(os.path.join(args.media_dir, "minimap-relief.png"), img_512)
        p1024 = np.clip(downsample_block(img_4096.astype(np.float32), 4), 0, 255).astype(np.uint8)
        write_png(os.path.join(args.media_dir, "map-bake-preview.png"), p1024)
        print(f"Wrote minimap-relief.png & map-bake-preview.png to {args.media_dir}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
