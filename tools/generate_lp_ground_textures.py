#!/usr/bin/env python3
"""Generate stylized tiled LP_* TerrainLayer albedos + light normals from AmbientCG sources.

Preserves existing LP_*.png asset GUIDs by overwriting file bytes in place.
Writes companion LP_*_N.png normals (new assets). Stylization = LP palette remap
+ mild posterize so ground stays readable next to low-poly trees.
"""

from __future__ import annotations

import hashlib
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
GROUND = ROOT / "Assets/_Project/Art/Textures/Ground"
SIZE = 512

# Target LP solid palette (sRGB 0-255) from the previous 8x8 solids.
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

# Source AmbientCG / authored maps → each LP layer.
SOURCES = {
    "LP_Grass": ("Ground037_1K-JPG_Color.jpg", "Ground037_1K-JPG_NormalGL.jpg"),
    "LP_GrassDark": ("Moss002_1K-JPG_Color.jpg", "Moss002_1K-JPG_NormalGL.jpg"),
    "LP_Dirt": ("Ground071_1K-JPG_Color.jpg", "Ground071_1K-JPG_NormalGL.jpg"),
    "LP_Path": ("Ground071_1K-JPG_Color.jpg", "Ground071_1K-JPG_NormalGL.jpg"),
    "LP_Rock": ("Rock030_1K-JPG_Color.jpg", "Rock030_1K-JPG_NormalGL.jpg"),
    "LP_SwampPeat": ("Moss002_1K-JPG_Color.jpg", "Moss002_1K-JPG_NormalGL.jpg"),
    "LP_Riverbed": ("Rock030_1K-JPG_Color.jpg", "Rock030_1K-JPG_NormalGL.jpg"),
    "LP_CharredAsh": ("Rock030_1K-JPG_Color.jpg", "Rock030_1K-JPG_NormalGL.jpg"),
}

# Extra per-layer contrast / brightness bias after luminance remap.
LAYER_BIAS = {
    "LP_Grass": {"contrast": 1.15, "sat": 1.05, "path_lift": 0.0},
    "LP_GrassDark": {"contrast": 1.05, "sat": 1.0, "path_lift": 0.0},
    "LP_Dirt": {"contrast": 1.1, "sat": 0.95, "path_lift": 0.0},
    "LP_Path": {"contrast": 0.95, "sat": 0.85, "path_lift": 0.08},
    "LP_Rock": {"contrast": 1.2, "sat": 0.9, "path_lift": 0.0},
    "LP_SwampPeat": {"contrast": 1.0, "sat": 0.85, "path_lift": -0.04},
    "LP_Riverbed": {"contrast": 1.05, "sat": 0.75, "path_lift": 0.02},
    "LP_CharredAsh": {"contrast": 1.25, "sat": 0.35, "path_lift": -0.06},
}

NORMAL_SOFTEN = 0.45  # lerp toward flat (0.5,0.5,1); keep light normals


def load_rgb(path: Path, size: int) -> np.ndarray:
    im = Image.open(path).convert("RGB").resize((size, size), Image.Resampling.LANCZOS)
    return np.asarray(im, dtype=np.float32)


def load_normal(path: Path, size: int) -> np.ndarray:
    im = Image.open(path).convert("RGB").resize((size, size), Image.Resampling.LANCZOS)
    return np.asarray(im, dtype=np.float32)


def luminance(rgb: np.ndarray) -> np.ndarray:
    return rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722


def stylize_albedo(src: np.ndarray, target: np.ndarray, bias: dict) -> np.ndarray:
    lum = luminance(src) / 255.0
    # Center luminance and apply contrast.
    contrast = float(bias["contrast"])
    centered = (lum - 0.5) * contrast + 0.5 + float(bias["path_lift"])
    centered = np.clip(centered, 0.05, 0.95)

    # Mild facet noise (low-poly feel) via quantized luminance bands.
    levels = 18.0
    faceted = np.round(centered * levels) / levels

    # Mix structure from source chroma lightly so mud/rock keep grit.
    src_n = src / 255.0
    src_mean = src_n.mean(axis=(0, 1), keepdims=True)
    structure = src_n - src_mean

    base = target[None, None, :] / 255.0
    # Brightness from faceted luma around target.
    lit = base * (0.55 + 0.9 * faceted[..., None])
    sat = float(bias["sat"])
    gray = lit.mean(axis=2, keepdims=True)
    lit = gray + (lit - gray) * sat
    lit = lit + structure * 0.18
    lit = np.clip(lit, 0.0, 1.0)

    # Soft posterize RGB for stylized look.
    q = 28.0
    lit = np.round(lit * q) / q
    return (lit * 255.0).astype(np.uint8)


def soften_normal(nrm: np.ndarray, amount: float) -> np.ndarray:
    flat = np.array([127.5, 127.5, 255.0], dtype=np.float32)
    out = nrm * (1.0 - amount) + flat * amount
    return np.clip(out, 0, 255).astype(np.uint8)


def write_png(path: Path, rgb: np.ndarray) -> None:
    Image.fromarray(rgb, mode="RGB").save(path, format="PNG", optimize=True)


def patch_diffuse_meta(meta_path: Path) -> None:
    text = meta_path.read_text()
    text = text.replace("enableMipMap: 0", "enableMipMap: 1")
    # Point (0) → Bilinear (1) for tiled ground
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
    digest = hashlib.md5(f"deforest-lp-normal-{name}".encode("utf-8")).hexdigest()
    return digest


def main() -> None:
    guids = {}
    for name, (color_file, normal_file) in SOURCES.items():
        color_path = GROUND / color_file
        normal_path = GROUND / normal_file
        if not color_path.exists() or not normal_path.exists():
            raise SystemExit(f"Missing source for {name}: {color_path} / {normal_path}")

        src = load_rgb(color_path, SIZE)
        # Path gets a slight ForestRoots grit blend when available.
        if name == "LP_Path":
            roots = GROUND / "ForestRoots_Color.png"
            if roots.exists():
                r = load_rgb(roots, SIZE)
                src = src * 0.72 + r * 0.28
        if name == "LP_SwampPeat":
            dirt = load_rgb(GROUND / "Ground071_1K-JPG_Color.jpg", SIZE)
            src = src * 0.55 + dirt * 0.45
        if name == "LP_Riverbed":
            dirt = load_rgb(GROUND / "Ground071_1K-JPG_Color.jpg", SIZE)
            src = src * 0.65 + dirt * 0.35
        if name == "LP_CharredAsh":
            # Crush chroma toward ash by mixing with luma gray.
            lum = luminance(src)[..., None]
            src = src * 0.25 + lum * 0.75

        albedo = stylize_albedo(src, PALETTE[name], LAYER_BIAS[name])
        out_color = GROUND / f"{name}.png"
        write_png(out_color, albedo)
        patch_diffuse_meta(Path(str(out_color) + ".meta"))

        nrm = soften_normal(load_normal(normal_path, SIZE), NORMAL_SOFTEN)
        out_n = GROUND / f"{name}_N.png"
        write_png(out_n, nrm)
        guid = stable_guid(name)
        guids[name] = guid
        meta = GROUND / f"{name}_N.png.meta"
        meta.write_text(NORMAL_META_TEMPLATE.format(guid=guid))
        print(f"{name}: albedo={out_color.stat().st_size}B normal_guid={guid}")

    print("done", len(guids), "layers")
    for name, guid in guids.items():
        print(f"  {name}_N.png guid={guid}")


if __name__ == "__main__":
    main()
