#!/usr/bin/env python3
"""
Offline world map texture baker for Deforest The Forest.

Reads the v3 6144m terrain exports (WorldHeightmap16.bytes, world_terrain_meta.json,
world_landmarks.json, world_forest_species.json) from a local directory or a git ref
(default: origin/cursor/world-terrain-heightmap) and bakes stylized topographic +
hillshaded + biome-forested PNG maps under Assets/_Project/Art/UI/Map/ plus
world_map_config.json under Assets/_Project/Resources/Map/.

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
# Pure-NumPy PNG reader / writer (RGBA / RGB, fast vectorized Sub filter)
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
    if c == 3:
        color_type = 2
    elif c == 4:
        color_type = 6
    else:
        raise ValueError(f"Unsupported channel count {c}")

    # Vectorized PNG Filter Type 1 (Sub) for fast compression & compact files
    sub = np.empty_like(img)
    sub[:, 0, :] = img[:, 0, :]
    sub[:, 1:, :] = (img[:, 1:, :].astype(np.int16) - img[:, :-1, :].astype(np.int16)) & 0xFF

    rows = np.empty((h, 1 + w * c), dtype=np.uint8)
    rows[:, 0] = 1  # filter type = Sub
    rows[:, 1:] = sub.reshape(h, w * c)

    raw = rows.tobytes()
    compressed = zlib.compress(raw, level=6)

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
    else:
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
            + v11 * wy * (1.0 - wx)
        )


def box_blur(arr: np.ndarray, radius: int, passes: int = 2) -> np.ndarray:
    """Separable box blur approximating Gaussian smoothing in pure NumPy."""
    out = arr.astype(np.float32, copy=True)
    k = 2 * radius + 1
    for _ in range(passes):
        # Horizontal
        pad_x = np.pad(out, ((0, 0), (radius, radius)) + (() if out.ndim == 2 else ((0, 0),)), mode="edge")
        csum = np.cumsum(pad_x, axis=1, dtype=np.float64)
        zeros = np.zeros((out.shape[0], 1) + out.shape[2:], dtype=np.float64)
        csum = np.concatenate([zeros, csum], axis=1)
        out = ((csum[:, k:] - csum[:, :-k]) / k).astype(np.float32)
        # Vertical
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
    """Update min signed-distance field to segment (x0,y0)-(x1,y1) minus radius_px."""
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
    # Approximate SDF in pixels
    norm = np.sqrt((lx / max(rx, 1.0)) ** 2 + (ly / max(rz, 1.0)) ** 2)
    sd = (norm - 1.0) * math.sqrt(max(rx * rz, 1.0))
    sub = sdf[min_y : max_y + 1, min_x : max_x + 1]
    np.minimum(sub, sd, out=sub)


# ---------------------------------------------------------------------------
# Stylized cartographic terrain + forest baker
# ---------------------------------------------------------------------------

def compute_hillshade(h: np.ndarray, step_m: float, azimuth_deg: float, altitude_deg: float) -> tuple[np.ndarray, np.ndarray]:
    dz, dx = np.gradient(h, step_m, step_m)
    # Note: image row 0 is North (+Z), so dz points South (-Z); flip sign for +Z north
    slope = np.arctan(np.sqrt(dx * dx + dz * dz))
    aspect = np.arctan2(dz, dx)
    az = np.radians(azimuth_deg)
    alt = np.radians(altitude_deg)
    hs = np.sin(alt) * np.cos(slope) + np.cos(alt) * np.sin(slope) * np.cos(az - aspect)
    return hs.astype(np.float32), np.degrees(slope).astype(np.float32)


def bake_maps(meta: dict, landmarks: dict, species_data: dict, h_raw: np.ndarray, out_size: int = 4096) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    size_m = float(meta["map_size_m"])
    half_m = float(meta["half_size_m"])
    water_y = float(meta["water_y_m"])

    # Flip so row 0 is North (+Z), col 0 is West (-X)
    h_2049 = np.flipud(h_raw.astype(np.float32))
    print(f"Heightfield 2049x2049 min={h_2049.min():.2f}m max={h_2049.max():.2f}m -> upsampling to {out_size}x{out_size}...")
    h = bilinear_resize(h_2049, out_size, out_size)
    px_per_m = (out_size - 1) / size_m
    step_m = size_m / (out_size - 1)

    # Multi-scale hillshade + slope + valley ambient occlusion
    hs_fine, slope_deg = compute_hillshade(h, step_m, 315.0, 40.0)
    h_med = box_blur(h, radius=4, passes=2)
    hs_med, _ = compute_hillshade(h_med, step_m, 312.0, 34.0)
    h_broad = box_blur(h, radius=14, passes=2)
    hs_broad, _ = compute_hillshade(h_broad, step_m, 308.0, 30.0)

    hs = np.clip(0.50 * hs_fine + 0.34 * hs_med + 0.16 * hs_broad, 0.0, 1.0)
    # Crevice ambient occlusion (darken concave valleys/cliff bases gently)
    local_diff = np.clip((h - h_med) / 14.0, -1.0, 1.0)
    ao = np.clip(1.0 + 0.14 * local_diff, 0.80, 1.10)
    shade = np.clip((0.52 + 0.66 * hs) * ao, 0.38, 1.20)

    # Coordinate grids in world meters (row 0 = +half_m, col 0 = -half_m)
    xs = np.linspace(-half_m, half_m, out_size, dtype=np.float32)
    zs = np.linspace(half_m, -half_m, out_size, dtype=np.float32)
    wx_grid = xs[None, :]
    wz_grid = zs[:, None]

    # Biome / zone masks from terrain metadata + cell grid (rows of digit strings)
    cell_grid = species_data["cell_grid"]
    biome_rows = np.array([[int(ch) for ch in row] for row in cell_grid["biome_id_rows"]], dtype=np.int32)  # row 0 = south (-3072)
    biome_top = np.flipud(biome_rows)  # row 0 = north
    # Nearest/smooth lookup on out_size
    by = np.clip(((half_m - wz_grid) / size_m * 95.999).astype(np.int32), 0, 95)
    bx = np.clip(((wx_grid + half_m) / size_m * 95.999).astype(np.int32), 0, 95)
    biome_id = biome_top[by, bx]

    # Smooth burnt patch weights & old-growth ellipse weight for organic ground transitions
    burnt_w = np.zeros((out_size, out_size), dtype=np.float32)
    for bp in species_data.get("burnt_patches", []):
        dist = np.sqrt((wx_grid - bp["x"]) ** 2 + (wz_grid - bp["z"]) ** 2)
        w = np.clip(1.0 - (dist - (bp["r"] - bp["soft"] * 0.5)) / max(bp["soft"], 1.0), 0.0, 1.0)
        burnt_w = np.maximum(burnt_w, w)

    og = species_data.get("old_growth_ellipse", {"cx": -800.0, "cz": -1100.0, "rx": 950.0, "rz": 900.0})
    og_r = np.sqrt(((wx_grid - og["cx"]) / og["rx"]) ** 2 + ((wz_grid - og["cz"]) / og["rz"]) ** 2)
    old_growth_w = np.clip(1.0 - (og_r - 0.80) / 0.35, 0.0, 1.0)

    moor_w = box_blur((biome_id == 3).astype(np.float32), radius=24, passes=2)

    # Base elevation ground ramp (rich forest palette inspired by reference style)
    # 0m..26m lowlands -> 26m..90m hills -> 90m..135m plateaus -> 135m..222m alpine rock/snow
    elev_stops = np.array([-4.5, -1.5, 4.0, 22.0, 48.0, 82.0, 108.0, 134.0, 165.0, 222.0], dtype=np.float32)
    elev_cols = np.array([
        [96, 92, 68],     # -4.5 wet shore silt
        [72, 82, 52],     # -1.5 coastal grass
        [44, 76, 40],     # 4.0 lowland moss
        [54, 86, 44],     # 22.0 upper lowland
        [66, 90, 46],     # 48.0 hill country
        [76, 88, 52],     # 82.0 upper hills
        [84, 92, 60],     # 108.0 plateau moss
        [78, 82, 74],     # 134.0 alpine scree
        [94, 98, 104],    # 165.0 high ridge stone
        [118, 124, 132],  # 222.0 summit rock
    ], dtype=np.float32)

    rgb = np.stack([
        np.interp(h, elev_stops, elev_cols[:, 0]),
        np.interp(h, elev_stops, elev_cols[:, 1]),
        np.interp(h, elev_stops, elev_cols[:, 2]),
    ], axis=-1)

    # Camp clearing warm meadow highlight
    cx, cz = meta["clearing_center"]
    clearing_d = np.sqrt((wx_grid - cx) ** 2 + (wz_grid - cz) ** 2)
    clearing_w = np.clip(1.0 - (clearing_d - 32.0) / 38.0, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - clearing_w * 0.65) + np.array([96, 114, 62], dtype=np.float32) * (clearing_w * 0.65)

    # Moor / swamp dark peat soil tint
    mw = moor_w[..., None]
    rgb = rgb * (1.0 - mw * 0.55) + np.array([42, 60, 44], dtype=np.float32) * (mw * 0.55)

    # Old-growth deep emerald floor
    ogw = old_growth_w[..., None]
    rgb = rgb * (1.0 - ogw * 0.50) + np.array([26, 62, 48], dtype=np.float32) * (ogw * 0.50)

    # Burnt ash scars (dark soot + warm cinder rim)
    bw = burnt_w[..., None]
    burnt_rim = np.clip(burnt_w * (1.0 - burnt_w) * 4.0, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - bw * 0.85) + np.array([34, 30, 30], dtype=np.float32) * (bw * 0.85)
    rgb = rgb * (1.0 - burnt_rim * 0.35) + np.array([72, 48, 34], dtype=np.float32) * (burnt_rim * 0.35)

    # Steep rock cliffs & ridges
    rock = np.maximum(
        np.clip((slope_deg - 21.0) / 13.0, 0.0, 1.0),
        np.clip((h - 126.0) / 26.0, 0.0, 1.0) * 0.88,
    )[..., None]
    rock_col = np.array([68, 73, 82], dtype=np.float32) + np.clip((h - 120.0) / 100.0, 0.0, 1.0)[..., None] * 24.0
    rgb = rgb * (1.0 - rock) + rock_col * rock

    # Splat the 100,000 actual forest trees into a lush canopy buffer
    print("Splatting 100,000 forest trees by species & crown radius...")
    trees = species_data["trees"]
    tx = np.asarray(trees["x"], dtype=np.float32)
    tz = np.asarray(trees["z"], dtype=np.float32)
    tspec = np.asarray(trees["species_id"], dtype=np.int32)
    tcr = np.asarray(trees["crown_radius_m"], dtype=np.float32)

    # Species canopy palette (harmonized dark-forest cartographic tones)
    species_palette = np.array([
        [0, 0, 0],        # 0 unused
        [44, 42, 45],     # 1 charred_dead (ashy charcoal)
        [25, 68, 31],     # 2 softwood (spruce green)
        [44, 72, 30],     # 3 resin_tree (warm pine-olive)
        [52, 82, 34],     # 4 hardwood (oak green)
        [42, 66, 40],     # 5 swamp_cypress (moor sage)
        [124, 102, 36],   # 6 golden_maple (warm autumn gold-ochre)
        [15, 56, 46],     # 7 ancient_sequoia (deep emerald-teal)
        [24, 64, 48],     # 8 ironwood (rich deep teal-green)
    ], dtype=np.float32)

    canopy_col = np.zeros((out_size, out_size, 3), dtype=np.float32)
    canopy_cov = np.zeros((out_size, out_size), dtype=np.float32)

    # Rasterize tree crowns using sub-pixel offsets within [-4..+4] px around each tree center
    px_f = ((tx + half_m) / size_m) * (out_size - 1)
    py_f = ((half_m - tz) / size_m) * (out_size - 1)
    px_i = np.round(px_f).astype(np.int32)
    py_i = np.round(py_f).astype(np.int32)
    rad_px = np.clip(tcr * px_per_m * 1.15, 1.8, 7.0)

    # Pre-tint slightly by crown radius / height so canopy has organic micro-variation
    t_col = species_palette[np.clip(tspec, 0, 8)]
    jitter = (((tx * 13.7 + tz * 7.3) % 1.0) - 0.5) * 14.0
    t_col = np.clip(t_col + jitter[:, None], 8, 220)

    for dy in range(-4, 5):
        for dx in range(-4, 5):
            d = math.sqrt(dx * dx + dy * dy)
            if d > 4.6:
                continue
            w = np.clip(1.0 - d / rad_px, 0.0, 1.0)
            # Micro NW sunlit highlight / SE canopy shadow
            sun_bias = (-dx - dy) * 0.045
            valid = w > 0.02
            ix = np.clip(px_i[valid] + dx, 0, out_size - 1)
            iy = np.clip(py_i[valid] + dy, 0, out_size - 1)
            wv = w[valid]
            cv = np.clip(t_col[valid] * (1.0 + sun_bias), 6, 235)
            # Soft maximum blend for lush continuous forest clusters
            cur = canopy_cov[iy, ix]
            take = wv > cur
            if np.any(take):
                iy_t = iy[take]
                ix_t = ix[take]
                canopy_cov[iy_t, ix_t] = wv[take]
                canopy_col[iy_t, ix_t] = cv[take]

    # Blend canopy only onto dry non-cliff ground
    land_mask = (h > water_y + 0.3) & (slope_deg < 36.0)
    cov = (np.clip(canopy_cov * 0.88, 0.0, 0.88) * land_mask)[..., None]
    rgb = rgb * (1.0 - cov) + canopy_col * cov

    # Alpine snow caps (applied AFTER trees so high peaks remain crisp snow-dusted)
    snow = (
        np.clip((h - 144.0) / 22.0, 0.0, 1.0)
        * (1.0 - np.clip((slope_deg - 43.0) / 14.0, 0.0, 1.0))
    )[..., None]
    # Add subtle blue-slate tint in snow shadows, crisp white on sunlit faces
    snow_lit = np.array([244, 250, 255], dtype=np.float32)
    snow_shd = np.array([148, 174, 198], dtype=np.float32)
    hs_norm = np.clip((hs - 0.18) / 0.62, 0.0, 1.0)[..., None]
    snow_col = snow_shd * (1.0 - hs_norm) + snow_lit * hs_norm
    rgb = rgb * (1.0 - snow) + snow_col * snow

    # Apply multi-scale hillshade to land before water/road overlays
    rgb = np.clip(rgb * shade[..., None], 0.0, 255.0)

    # -----------------------------------------------------------------------
    # Forest road (warm ochre dirt trail)
    # -----------------------------------------------------------------------
    road_pts = [world_to_px(x, z, half_m, size_m, out_size) for x, z in meta.get("forest_road", [])]
    if len(road_pts) >= 2:
        road_w = max(2.2, 5.5 * px_per_m)
        road_sdf = paint_polyline_sdf((out_size, out_size), road_pts, [road_w] * len(road_pts))
        road_edge = np.clip(1.0 - np.abs(road_sdf) / 1.8, 0.0, 1.0)[..., None]
        road_fill = np.clip(1.0 - road_sdf / 1.1, 0.0, 1.0)[..., None]
        rgb = rgb * (1.0 - road_edge * 0.55) + np.array([46, 38, 24], dtype=np.float32) * (road_edge * 0.55)
        rgb = rgb * (1.0 - road_fill * 0.80) + np.array([142, 114, 72], dtype=np.float32) * (road_fill * 0.80)

    # -----------------------------------------------------------------------
    # Sea, Lakes, Rivers & Waterfalls
    # -----------------------------------------------------------------------
    print("Rendering sea, lakes, rivers, and waterfalls...")
    sea_mask = h <= water_y
    sea_depth = np.clip((water_y - h) / 15.0, 0.0, 1.0)[..., None]
    sea_shallow = np.array([34, 108, 134], dtype=np.float32)
    sea_deep = np.array([11, 28, 42], dtype=np.float32)
    sea_col = sea_shallow * (1.0 - sea_depth) + sea_deep * sea_depth

    # Coastal shoreline rim around sea
    sea_f = sea_mask.astype(np.float32)
    sea_blur = box_blur(sea_f, radius=3, passes=1)
    coast_rim = np.clip((0.55 - np.abs(sea_blur - 0.5)) * 2.2, 0.0, 1.0)
    rgb = np.where(sea_mask[..., None], sea_col, rgb)
    # Crisp shoreline highlight + dark outer shore edge
    shore_inner = coast_rim * sea_f
    shore_outer = coast_rim * (1.0 - sea_f)
    rgb = rgb * (1.0 - shore_inner[..., None] * 0.55) + np.array([58, 152, 178], dtype=np.float32) * (shore_inner[..., None] * 0.55)
    rgb = rgb * (1.0 - shore_outer[..., None] * 0.50) + np.array([18, 36, 44], dtype=np.float32) * (shore_outer[..., None] * 0.50)

    # Vector lakes from world_terrain_meta.json
    lake_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for lk in meta.get("lakes", []):
        # [name, cx, cz, rx, rz, angle_deg, bed_y, surface_y]
        _, lcx, lcz, rx, rz, ang, _, _ = lk
        px, py = world_to_px(lcx, lcz, half_m, size_m, out_size)
        paint_ellipse_sdf(lake_sdf, px, py, rx * px_per_m, rz * px_per_m, -ang)

    # Vector rivers from world_terrain_meta.json
    river_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    upper_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for rname, rv in meta.get("rivers", {}).items():
        pts = [world_to_px(x, z, half_m, size_m, out_size) for x, z in rv["pts"]]
        n = len(pts)
        w0 = float(rv.get("w0", 10.0))
        w1 = float(rv.get("w1", 18.0))
        # Ensure minimum 2.5px width at 4096 so streams stay razor-crisp
        widths = [max(2.6, (w0 + (w1 - w0) * (i / max(1, n - 1))) * px_per_m * 0.85) for i in range(n)]
        rsdf = paint_polyline_sdf((out_size, out_size), pts, widths)
        np.minimum(river_sdf, rsdf, out=river_sdf)
        if rv.get("kind") == "upper":
            np.minimum(upper_sdf, rsdf, out=upper_sdf)

    water_sdf = np.minimum(lake_sdf, river_sdf)
    bank_alpha = np.clip(1.0 - np.abs(water_sdf) / 2.2, 0.0, 1.0) * (1.0 - sea_f)
    water_alpha = np.clip(1.0 - water_sdf / 1.2, 0.0, 1.0) * (1.0 - sea_f)
    upper_highlight = np.clip(1.0 - upper_sdf / 0.8, 0.0, 1.0) * (1.0 - sea_f)

    # Dark crisp bank rim, rich cerulean-teal river/lake fill, bright cyan highlight for upper cascade streams
    rgb = rgb * (1.0 - bank_alpha[..., None] * 0.65) + np.array([12, 32, 42], dtype=np.float32) * (bank_alpha[..., None] * 0.65)
    river_fill_col = np.array([34, 118, 152], dtype=np.float32)
    rgb = rgb * (1.0 - water_alpha[..., None] * 0.92) + river_fill_col * (water_alpha[..., None] * 0.92)
    rgb = rgb * (1.0 - upper_highlight[..., None] * 0.45) + np.array([94, 198, 224], dtype=np.float32) * (upper_highlight[..., None] * 0.45)

    # Waterfalls (lip -> pool white-cyan foam chute)
    wf_sdf = np.full((out_size, out_size), 1e6, dtype=np.float32)
    for wf in meta.get("waterfalls", []):
        p0 = world_to_px(wf["lip"][0], wf["lip"][1], half_m, size_m, out_size)
        p1 = world_to_px(wf["pool"][0], wf["pool"][1], half_m, size_m, out_size)
        paint_capsule(wf_sdf, p0[0], p0[1], p1[0], p1[1], max(3.5, 9.0 * px_per_m))
    wf_alpha = np.clip(1.0 - wf_sdf / 1.5, 0.0, 1.0)[..., None]
    rgb = rgb * (1.0 - wf_alpha * 0.88) + np.array([180, 242, 255], dtype=np.float32) * (wf_alpha * 0.88)

    # Subtle outer border vignette so map sits harmoniously inside dark UI frame
    u = np.linspace(-1.0, 1.0, out_size, dtype=np.float32)
    edge_r = np.maximum(np.abs(u[None, :]), np.abs(u[:, None]))
    vignette = 1.0 - np.clip((edge_r - 0.88) / 0.12, 0.0, 1.0) * 0.28
    rgb = rgb * vignette[..., None]

    img_4096 = np.clip(rgb, 0, 255).astype(np.uint8)

    # 2048x2048 clean downsample
    img_2048 = np.clip(downsample_block(rgb, 2), 0, 255).astype(np.uint8)

    # 512x512 minimap-friendly version (slightly brighter water & road for small-viewport legibility)
    mini_rgb = rgb.copy()
    mini_rgb = mini_rgb * (1.0 - water_alpha[..., None] * 0.20) + np.array([62, 168, 206], dtype=np.float32) * (water_alpha[..., None] * 0.20)
    if len(road_pts) >= 2:
        road_bold = np.clip(1.0 - (road_sdf - 2.0) / 2.0, 0.0, 1.0)[..., None]
        mini_rgb = mini_rgb * (1.0 - road_bold * 0.45) + np.array([175, 142, 92], dtype=np.float32) * (road_bold * 0.45)
    img_512 = np.clip(downsample_block(mini_rgb, 8), 0, 255).astype(np.uint8)

    # 2048x2048 transparent topographic contour overlay (20m minor, 100m major)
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
    # Thicken major contour by 1px for crisp readability
    c_major_thick = c_major | np.roll(c_major, 1, axis=0) | np.roll(c_major, 1, axis=1)

    contours = np.zeros((out_size // 2, out_size // 2, 4), dtype=np.uint8)
    contours[c_minor] = np.array([12, 22, 18, 120], dtype=np.uint8)
    contours[c_major_thick] = np.array([228, 200, 124, 180], dtype=np.uint8)

    return img_4096, img_2048, img_512, contours


# ---------------------------------------------------------------------------
# Unity .meta helpers (preserve existing GUIDs, generate valid metas for new files)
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
    guid = deterministic_guid(asset_path)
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
# Python mockup previews (so we can inspect baked map & UI layout visually)
# ---------------------------------------------------------------------------

def _draw_rect(img: np.ndarray, x0: int, y0: int, x1: int, y1: int, col, alpha: float = 1.0) -> None:
    h, w = img.shape[:2]
    xa, xb = max(0, x0), min(w, x1)
    ya, yb = max(0, y0), min(h, y1)
    if xb <= xa or yb <= ya:
        return
    c = np.array(col, dtype=np.float32)
    if alpha >= 0.999:
        img[ya:yb, xa:xb] = c
    else:
        img[ya:yb, xa:xb] = img[ya:yb, xa:xb] * (1.0 - alpha) + c * alpha


def _draw_border(img: np.ndarray, x0: int, y0: int, x1: int, y1: int, t: int, col) -> None:
    _draw_rect(img, x0, y0, x1, y0 + t, col)
    _draw_rect(img, x0, y1 - t, x1, y1, col)
    _draw_rect(img, x0, y0, x0 + t, y1, col)
    _draw_rect(img, x1 - t, y0, x1, y1, col)


def _draw_circle(img: np.ndarray, cx: float, cy: float, r: float, col, outline=None) -> None:
    h, w = img.shape[:2]
    min_x, max_x = max(0, int(cx - r - 2)), min(w - 1, int(cx + r + 2))
    min_y, max_y = max(0, int(cy - r - 2)), min(h - 1, int(cy + r + 2))
    if max_x < min_x or max_y < min_y:
        return
    yy, xx = np.mgrid[min_y : max_y + 1, min_x : max_x + 1]
    d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2)
    if outline is not None:
        m_out = (d <= r + 1.5) & (d > r - 0.5)
        img[min_y : max_y + 1, min_x : max_x + 1][m_out] = outline
    m_in = d <= r
    img[min_y : max_y + 1, min_x : max_x + 1][m_in] = col


def _draw_cone(img: np.ndarray, cx: float, cy: float, angle_deg: float, fov_deg: float, length: float, col, alpha: float) -> None:
    h, w = img.shape[:2]
    min_x, max_x = max(0, int(cx - length - 2)), min(w - 1, int(cx + length + 2))
    min_y, max_y = max(0, int(cy - length - 2)), min(h - 1, int(cy + length + 2))
    if max_x < min_x or max_y < min_y:
        return
    yy, xx = np.mgrid[min_y : max_y + 1, min_x : max_x + 1]
    dx = xx - cx
    dy = yy - cy
    dist = np.sqrt(dx * dx + dy * dy)
    ang = np.degrees(np.arctan2(dx, -dy))  # 0 = North (-y), 90 = East (+x)
    diff = ((ang - angle_deg + 180.0) % 360.0) - 180.0
    in_cone = (dist <= length) & (dist >= 4.0) & (np.abs(diff) <= fov_deg * 0.5)
    fade = np.clip(1.0 - dist / length, 0.0, 1.0) * alpha * in_cone
    sub = img[min_y : max_y + 1, min_x : max_x + 1].astype(np.float32)
    c = np.array(col, dtype=np.float32)
    sub = sub * (1.0 - fade[..., None]) + c * fade[..., None]
    img[min_y : max_y + 1, min_x : max_x + 1] = np.clip(sub, 0, 255).astype(np.uint8)


def _draw_arrow(img: np.ndarray, cx: float, cy: float, angle_deg: float, size: float, fill, outline) -> None:
    rad = math.radians(angle_deg)
    fx, fy = math.sin(rad), -math.cos(rad)
    rx, ry = math.cos(rad), math.sin(rad)
    tip = (cx + fx * size, cy + fy * size)
    left = (cx - fx * size * 0.65 - rx * size * 0.6, cy - fy * size * 0.65 - ry * size * 0.6)
    right = (cx - fx * size * 0.65 + rx * size * 0.6, cy - fy * size * 0.65 + ry * size * 0.6)
    h, w = img.shape[:2]
    min_x, max_x = max(0, int(cx - size - 3)), min(w - 1, int(cx + size + 3))
    min_y, max_y = max(0, int(cy - size - 3)), min(h - 1, int(cy + size + 3))
    yy, xx = np.mgrid[min_y : max_y + 1, min_x : max_x + 1]

    def edge(a, b):
        return (b[0] - a[0]) * (yy - a[1]) - (b[1] - a[1]) * (xx - a[0])

    e0 = edge(tip, right)
    e1 = edge(right, left)
    e2 = edge(left, tip)
    inside = (e0 >= 0) & (e1 >= 0) & (e2 >= 0)
    border = (e0 >= -1.8) & (e1 >= -1.8) & (e2 >= -1.8) & (~inside)
    sub = img[min_y : max_y + 1, min_x : max_x + 1]
    sub[border] = outline
    sub[inside] = fill


def generate_mockups(media_dir: str, img_4096: np.ndarray, contours: np.ndarray, meta: dict, landmarks: dict) -> None:
    os.makedirs(media_dir, exist_ok=True)
    # 1. Clean 1024 preview of baked 4096 map
    p1024 = np.clip(downsample_block(img_4096.astype(np.float32), 4), 0, 255).astype(np.uint8)
    write_png(os.path.join(media_dir, "map-bake-preview.png"), p1024)

    # 2. Preview with contours composited
    c1024 = downsample_block(contours.astype(np.float32), 2)
    alpha = c1024[..., 3:4] / 255.0
    comp = np.clip(p1024.astype(np.float32) * (1.0 - alpha) + c1024[..., :3] * alpha, 0, 255).astype(np.uint8)
    write_png(os.path.join(media_dir, "map-bake-contours-preview.png"), comp)

    # 3. 1920x1080 Map Screen UI mockup (GarageUiKit palette)
    screen = np.full((1080, 1920, 3), np.array([10, 16, 12], dtype=np.uint8), dtype=np.uint8)
    # Outer GarageUiKit frame
    _draw_rect(screen, 80, 44, 1840, 1036, (18, 30, 21))
    _draw_border(screen, 80, 44, 1840, 1036, 3, (120, 96, 52))
    # Header bar
    _draw_rect(screen, 92, 56, 1828, 124, (24, 42, 28))
    _draw_rect(screen, 92, 122, 1828, 125, (148, 120, 62))
    # Money pill in header
    _draw_rect(screen, 1460, 68, 1680, 112, (16, 28, 19))
    _draw_border(screen, 1460, 68, 1680, 112, 2, (216, 172, 66))
    # Close button
    _draw_rect(screen, 1700, 68, 1812, 112, (98, 42, 34))
    _draw_border(screen, 1700, 68, 1812, 112, 2, (168, 92, 68))

    # Map viewport (880x880 centered-left, plus side legend panel on right)
    vx0, vy0, vw, vh = 104, 140, 880, 880
    # Crop/scale 1024 preview to 880x880
    map_view = np.clip(bilinear_resize(comp.astype(np.float32), vh, vw), 0, 255).astype(np.uint8)
    screen[vy0 : vy0 + vh, vx0 : vx0 + vw] = map_view
    _draw_border(screen, vx0 - 2, vy0 - 2, vx0 + vw + 2, vy0 + vh + 2, 2, (132, 106, 58))

    # Sidebar legend/controls panel
    _draw_rect(screen, 1004, 140, 1824, 1020, (14, 24, 17))
    _draw_border(screen, 1004, 140, 1824, 1020, 2, (62, 92, 66))

    # Plot landmarks, waterfalls, vehicles, garage, and player cone on map viewport
    half_m = float(meta["half_size_m"])
    size_m = float(meta["map_size_m"])

    def m2s(wx, wz):
        return vx0 + ((wx + half_m) / size_m) * (vw - 1), vy0 + ((half_m - wz) / size_m) * (vh - 1)

    type_colors = {
        "lookout_tower": (245, 206, 86),
        "hunter_cabin": (212, 142, 74),
        "ruined_watchtower": (182, 164, 128),
        "charcoal_kiln_shed": (232, 118, 62),
        "stone_cairn": (186, 198, 212),
        "wooden_footbridge": (196, 152, 96),
        "stone_bridge": (176, 188, 200),
    }
    for lm in landmarks.get("landmarks", []):
        sx, sy = m2s(lm["x"], lm["z"])
        _draw_circle(screen, sx, sy, 6.0, type_colors.get(lm["type"], (240, 240, 240)), outline=(14, 20, 16))
    for wf in meta.get("waterfalls", []):
        sx, sy = m2s(wf["lip"][0], wf["lip"][1])
        _draw_circle(screen, sx, sy, 6.5, (72, 224, 250), outline=(10, 32, 46))
    # Garage at (22, -4)
    gx, gy = m2s(22, -4)
    _draw_rect(screen, int(gx - 6), int(gy - 6), int(gx + 6), int(gy + 6), (86, 208, 128))
    _draw_border(screen, int(gx - 7), int(gy - 7), int(gx + 7), int(gy + 7), 1, (14, 24, 18))
    # Sample vehicle
    vpx, vpy = m2s(180, -120)
    _draw_circle(screen, vpx, vpy, 5.5, (238, 178, 64), outline=(22, 18, 10))
    # Player at clearing with view cone
    plx, ply = m2s(3, -6)
    _draw_cone(screen, plx, ply, 35.0, 72.0, 56.0, (124, 236, 168), 0.36)
    _draw_arrow(screen, plx, ply, 35.0, 10.0, (242, 250, 244), (16, 28, 20))

    write_png(os.path.join(media_dir, "map-ui-screen-mockup.png"), screen)

    # 4. 1920x1080 Minimap HUD placement mockup (verifying no collision with CashCard)
    hud = np.full((1080, 1920, 3), np.array([34, 52, 36], dtype=np.uint8), dtype=np.uint8)
    # Existing CashCard at TopLeft (24, -20) size (416, 188) -> y: 20..208
    _draw_rect(hud, 24, 20, 440, 208, (20, 34, 24), 0.92)
    _draw_border(hud, 24, 20, 440, 208, 2, (132, 108, 60))
    # Existing ForestProgress at TopMid (x: 680..1240, y: 20..84)
    _draw_rect(hud, 680, 20, 1240, 84, (20, 34, 24), 0.92)
    # Existing SaveIndicator at TopRight (x: 1748..1896, y: 22..60)
    _draw_rect(hud, 1748, 22, 1896, 60, (20, 34, 24), 0.92)
    # Existing StaminaCard at BottomCenter (x: 740..1180, y: 988..1046)
    _draw_rect(hud, 740, 988, 1180, 1046, (20, 34, 24), 0.92)
    # Existing ToolCard at BottomRight (x: 1576..1896, y: 970..1052)
    _draw_rect(hud, 1576, 970, 1896, 1052, (20, 34, 24), 0.92)

    # New Minimap at TopLeft below CashCard: x: 24..260, y: 222..486 (236x264)
    _draw_rect(hud, 24, 222, 260, 486, (18, 30, 21))
    _draw_border(hud, 24, 222, 260, 486, 2, (132, 108, 60))
    # Minimap crop centered near camp clearing
    mini_src = np.clip(bilinear_resize(img_4096[1536:2560, 1536:2560].astype(np.float32), 216, 220), 0, 255).astype(np.uint8)
    hud[230:446, 32:252] = mini_src
    _draw_border(hud, 31, 229, 253, 447, 1, (76, 108, 80))
    _draw_cone(hud, 142, 338, 35.0, 72.0, 34.0, (124, 236, 168), 0.35)
    _draw_arrow(hud, 142, 338, 35.0, 8.0, (242, 250, 244), (16, 28, 20))
    # Footer bar inside minimap frame (N-UP toggle + coords)
    _draw_rect(hud, 32, 452, 252, 478, (14, 24, 17))
    _draw_rect(hud, 208, 454, 250, 476, (44, 78, 52))

    write_png(os.path.join(media_dir, "map-ui-minimap-mockup.png"), hud)
    print(f"Saved preview and UI mockups to {media_dir}")


# ---------------------------------------------------------------------------
# Config JSON output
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

    biomes_list = []
    for b in species_data.get("biomes", []):
        biomes_list.append({
            "id": b["id"],
            "name": b["name"],
        })

    return {
        "version": 1,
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
    parser = argparse.ArgumentParser(description="Bake stylized world map PNGs and world_map_config.json")
    parser.add_argument("--git-ref", default=DEFAULT_GIT_REF, help="Git ref containing terrain exports")
    parser.add_argument("--input-dir", default=None, help="Optional local folder override containing terrain exports")
    parser.add_argument("--media-dir", default=DEFAULT_MEDIA_DIR, help="Output folder for Python mockup previews")
    parser.add_argument("--skip-mockups", action="store_true", help="Skip rendering Python mockup PNGs")
    args = parser.parse_args()

    repo_root = subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip()

    meta = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_terrain_meta.json", args.git_ref, args.input_dir))
    landmarks = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_landmarks.json", args.git_ref, args.input_dir))
    species_data = json.loads(load_source_bytes(repo_root, "Art/Blender/Export/world_forest_species.json", args.git_ref, args.input_dir))
    h_bytes = load_source_bytes(repo_root, "Assets/_Project/Resources/Terrain/WorldHeightmap16.bytes", args.git_ref, args.input_dir)

    res = int(meta["grid_resolution"])
    u16 = np.frombuffer(h_bytes, dtype="<u2").reshape(res, res)
    h_raw = (u16.astype(np.float32) / 65535.0) * float(meta["height_range_m"]) - float(meta["base_offset_m"])

    img_4096, img_2048, img_512, contours = bake_maps(meta, landmarks, species_data, h_raw, out_size=4096)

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

    cfg = build_world_map_config(meta, landmarks, species_data)
    cfg_rel = "Assets/_Project/Resources/Map/world_map_config.json"
    cfg_abs = os.path.join(repo_root, cfg_rel)
    with open(cfg_abs, "w", encoding="utf-8", newline="\n") as f:
        json.dump(cfg, f, indent=2)
        f.write("\n")
    ensure_text_meta(cfg_rel)
    print(f"Wrote {cfg_rel} ({os.path.getsize(cfg_abs)} bytes)")

    if not args.skip_mockups:
        generate_mockups(args.media_dir, img_4096, contours, meta, landmarks)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
