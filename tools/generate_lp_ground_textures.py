#!/usr/bin/env python3
"""Generate Kenney-like low-poly LP_* TerrainLayer albedos + soft facet normals.

Overwrites LP_*.png bytes in place (preserves Unity GUIDs). Companion LP_*_N.png
normals are rewritten with the same stable GUIDs as Phase-1.

Style goals (Madajo playtest):
  - flat / faceted color blocks (Voronoi cells)
  - soft stylized LP palette
  - NO photoreal grass/dirt noise, NO AmbientCG structure bleed
  - matte look (normals nearly flat; TerrainLayer smoothness stays 0)
"""

from __future__ import annotations

import hashlib
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
GROUND = ROOT / "Assets/_Project/Art/Textures/Ground"
SIZE = 256  # coarser texels read as bigger facets when tiled

# Target LP solid palette (sRGB 0-255) — soft Kenney-adjacent forestry hues.
PALETTE = {
    "LP_Grass": np.array([89, 158, 71], dtype=np.float32),
    "LP_GrassDark": np.array([56, 122, 51], dtype=np.float32),
    "LP_Dirt": np.array([194, 158, 107], dtype=np.float32),
    "LP_Path": np.array([209, 179, 122], dtype=np.float32),
    "LP_Rock": np.array([105, 115, 128], dtype=np.float32),
    "LP_SwampPeat": np.array([59, 62, 40], dtype=np.float32),
    "LP_Riverbed": np.array([141, 134, 114], dtype=np.float32),
    "LP_CharredAsh": np.array([43, 41, 40], dtype=np.float32),
}

# Per-layer facet density + brightness swing (fraction of base color).
LAYER_STYLE = {
    "LP_Grass": {"cells": 28, "swing": 0.10, "sat": 1.05, "edge": 0.018},
    "LP_GrassDark": {"cells": 24, "swing": 0.09, "sat": 1.0, "edge": 0.016},
    "LP_Dirt": {"cells": 32, "swing": 0.11, "sat": 0.95, "edge": 0.02},
    "LP_Path": {"cells": 36, "swing": 0.08, "sat": 0.9, "edge": 0.014},
    "LP_Rock": {"cells": 22, "swing": 0.14, "sat": 0.85, "edge": 0.022},
    "LP_SwampPeat": {"cells": 26, "swing": 0.08, "sat": 0.8, "edge": 0.016},
    "LP_Riverbed": {"cells": 30, "swing": 0.10, "sat": 0.75, "edge": 0.018},
    "LP_CharredAsh": {"cells": 34, "swing": 0.12, "sat": 0.4, "edge": 0.02},
}

# Extra accent colors blended into a minority of facets (soft variety, still flat).
ACCENTS = {
    "LP_Grass": [np.array([110, 168, 78], dtype=np.float32), np.array([72, 140, 60], dtype=np.float32)],
    "LP_GrassDark": [np.array([42, 98, 44], dtype=np.float32), np.array([70, 130, 58], dtype=np.float32)],
    "LP_Dirt": [np.array([176, 138, 92], dtype=np.float32), np.array([210, 175, 125], dtype=np.float32)],
    "LP_Path": [np.array([198, 168, 112], dtype=np.float32), np.array([220, 192, 138], dtype=np.float32)],
    "LP_Rock": [np.array([90, 98, 110], dtype=np.float32), np.array([128, 136, 148], dtype=np.float32)],
    "LP_SwampPeat": [np.array([48, 54, 36], dtype=np.float32), np.array([72, 70, 48], dtype=np.float32)],
    "LP_Riverbed": [np.array([120, 116, 100], dtype=np.float32), np.array([156, 148, 128], dtype=np.float32)],
    "LP_CharredAsh": [np.array([32, 30, 30], dtype=np.float32), np.array([58, 54, 52], dtype=np.float32)],
}


def toroidal_delta(a: np.ndarray, b: np.ndarray, period: float) -> np.ndarray:
    d = a - b
    return d - period * np.round(d / period)


def make_sites(n: int, seed: int, size: float) -> np.ndarray:
    rng = np.random.default_rng(seed)
    # Jittered grid → more even facets than pure random (Kenney / poly ground feel).
    side = int(np.ceil(np.sqrt(n)))
    xs, ys = np.meshgrid(
        (np.arange(side) + 0.5) / side,
        (np.arange(side) + 0.5) / side,
    )
    pts = np.stack([xs.ravel(), ys.ravel()], axis=1)[:n].astype(np.float64)
    jitter = 0.32 / side
    pts += rng.uniform(-jitter, jitter, size=pts.shape)
    pts = np.mod(pts, 1.0) * size
    return pts


def voronoi_labels(size: int, sites: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Return (label HxW, second-nearest distance gap for soft edges)."""
    yy, xx = np.mgrid[0:size, 0:size]
    coords = np.stack([xx.astype(np.float64) + 0.5, yy.astype(np.float64) + 0.5], axis=-1)
    # Chunked distance to keep memory modest.
    best = np.full((size, size), np.inf, dtype=np.float64)
    second = np.full((size, size), np.inf, dtype=np.float64)
    labels = np.zeros((size, size), dtype=np.int32)
    for i, site in enumerate(sites):
        dx = toroidal_delta(coords[..., 0], site[0], float(size))
        dy = toroidal_delta(coords[..., 1], site[1], float(size))
        dist = dx * dx + dy * dy
        closer = dist < best
        second = np.where(closer, best, np.minimum(second, dist))
        labels = np.where(closer, i, labels)
        best = np.where(closer, dist, best)
        # Update second for non-closer that still beat second.
        mid = (~closer) & (dist < second)
        second = np.where(mid, dist, second)
    gap = np.sqrt(np.maximum(second, 0.0)) - np.sqrt(np.maximum(best, 0.0))
    return labels, gap


def facet_colors(name: str, n: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed + 17)
    base = PALETTE[name]
    accents = ACCENTS[name]
    style = LAYER_STYLE[name]
    swing = float(style["swing"])
    colors = np.empty((n, 3), dtype=np.float32)
    for i in range(n):
        pick = rng.random()
        if pick < 0.18:
            c = accents[0]
        elif pick < 0.32:
            c = accents[1]
        else:
            c = base
        # Flat brightness offset per facet (no micro noise).
        lit = 1.0 + rng.uniform(-swing, swing)
        colors[i] = np.clip(c * lit, 0, 255)
    # Mild saturation pull toward palette mean.
    sat = float(style["sat"])
    mean = colors.mean(axis=1, keepdims=True)
    colors = mean + (colors - mean) * sat
    return np.clip(colors, 0, 255).astype(np.float32)


def soft_edge_blend(labels: np.ndarray, gap: np.ndarray, colors: np.ndarray, edge: float, size: int) -> np.ndarray:
    """Flat fill with a thin soft blend only near cell borders (still blocky, not noisy)."""
    rgb = colors[labels]
    # Edge factor: 0 deep inside cell, 1 at boundary.
    edge_px = max(1.0, edge * size)
    t = np.clip(gap / edge_px, 0.0, 1.0)
    # Mix slightly toward a darker seam so facets read as low-poly plates.
    seam = rgb * 0.88
    # Only the outer ~35% of the edge band darkens — interior stays solid.
    w = np.clip((1.0 - t) * 1.4, 0.0, 1.0)[..., None]
    out = rgb * (1.0 - 0.22 * w) + seam * (0.22 * w)
    return np.clip(out, 0, 255).astype(np.uint8)


def facet_normals(labels: np.ndarray, n: int, seed: int, strength: float = 0.22) -> np.ndarray:
    """Soft per-facet tilt normals (nearly flat — matte, not PBR shiny)."""
    rng = np.random.default_rng(seed + 99)
    # Random gentle slopes in tangent space.
    nx = rng.uniform(-1.0, 1.0, size=n).astype(np.float32)
    ny = rng.uniform(-1.0, 1.0, size=n).astype(np.float32)
    # Flatten toward up.
    nx *= strength
    ny *= strength
    nz = np.sqrt(np.maximum(1.0 - nx * nx - ny * ny, 1e-4))
    # Encode to [0,255] Unity-style (OpenGL Y+).
    enc = np.stack(
        [
            (nx * 0.5 + 0.5) * 255.0,
            (ny * 0.5 + 0.5) * 255.0,
            (nz * 0.5 + 0.5) * 255.0,
        ],
        axis=-1,
    )
    return np.clip(enc[labels], 0, 255).astype(np.uint8)


def write_png(path: Path, rgb: np.ndarray) -> None:
    Image.fromarray(rgb, mode="RGB").save(path, format="PNG", optimize=True)


def patch_diffuse_meta(meta_path: Path) -> None:
    if not meta_path.exists():
        return
    text = meta_path.read_text()
    text = text.replace("enableMipMap: 0", "enableMipMap: 1")
    text = text.replace("filterMode: 0", "filterMode: 1")
    text = text.replace("aniso: 1", "aniso: 4")
    meta_path.write_text(text)


NORMAL_META_TEMPLATE = """fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: 0
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 4
    mipBias: 0
    wrapU: 0
    wrapV: 0
    wrapW: 0
  nPOTScale: 1
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 0
  spriteTessellationMethod: 0
  spriteTessellationDetail: -1
  spriteGeometrySubdivision: -1
  textureType: 1
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Standalone
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData: 
    physicsShape: []
    bones: []
    spriteID: 
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName: 
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def stable_guid(name: str) -> str:
    return hashlib.md5(f"deforest-lp-normal-{name}".encode("utf-8")).hexdigest()


def generate_layer(name: str) -> None:
    style = LAYER_STYLE[name]
    n = int(style["cells"])
    seed = int(hashlib.md5(name.encode("utf-8")).hexdigest()[:8], 16)
    sites = make_sites(n, seed, float(SIZE))
    # Actual site count may equal n from jittered grid.
    n = len(sites)
    labels, gap = voronoi_labels(SIZE, sites)
    colors = facet_colors(name, n, seed)
    albedo = soft_edge_blend(labels, gap, colors, float(style["edge"]), SIZE)
    normals = facet_normals(labels, n, seed, strength=0.18)

    out_color = GROUND / f"{name}.png"
    write_png(out_color, albedo)
    patch_diffuse_meta(Path(str(out_color) + ".meta"))

    out_n = GROUND / f"{name}_N.png"
    write_png(out_n, normals)
    guid = stable_guid(name)
    meta = GROUND / f"{name}_N.png.meta"
    # Preserve existing GUID if meta already present (Phase-1 assets).
    if meta.exists():
        existing = meta.read_text()
        for line in existing.splitlines():
            if line.startswith("guid: "):
                guid = line.split(":", 1)[1].strip()
                break
    meta.write_text(NORMAL_META_TEMPLATE.format(guid=guid))
    print(f"{name}: albedo={out_color.stat().st_size}B cells={n} normal_guid={guid}")


def main() -> None:
    for name in PALETTE:
        generate_layer(name)
    print("done", len(PALETTE), "low-poly facet layers")


if __name__ == "__main__":
    main()
