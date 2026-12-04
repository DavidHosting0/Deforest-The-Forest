"""Blender 5.2 post-processing pipeline for the Garage (Werkstatt) 3D asset set.

Converts the 10 Tripo-generated / Tripo-textured GLBs into Unity-ready FBXs, LOD1 variants,
sharpened 2048px textures, emission maps, .asset.json provenance files, Unity .meta files,
and GarageFootprint.json under Assets/_Project/Art/Models/Environment/Garage/.

Coordinate convention (matches GarageLayout.cs, GarageVisualFactory.cs, and Vehicles/ pipeline):
  Blender: Z-up, +Y front (facing road/apron), -Y rear, +X left (Office when facing bays from +Y),
           -X right (Canopy/Silo when facing bays from +Y), grounded at Z = 0.
  FBX export: axis_forward="Z", axis_up="Y", bake_space_transform=False (matches LogTruck.fbx/Skycrane.fbx) ->
    Unity (x, y, z) = (x_b, z_b, y_b), so +Y in Blender maps directly to +Z front in Unity.
    Looking at the bays from +Z_unity (+Y_blender):
      LEFT  (+X) = Office wing + exterior stairs + Windsock + Bay1/Bay2
      RIGHT (-X) = Bay3/Bay4 + FuelCanopy + FuelPumps + DieselSilo
  All geometry is flat-shaded (use_smooth = False) to match the low-poly forest palette.

Usage:
  /tmp/blender52/blender -b -P tools/blender/prep_garage_assets.py -- \
      --tripo-dir /tmp/garage_work/tripo_raw \
      --redo-dir /tmp/garage_work/tripo_redo \
      --out-root Assets/_Project/Art/Models/Environment/Garage
"""
import argparse
import hashlib
import json
import math
import os
import re
import shutil
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Vector

AUTHOR = "cursor-agent (garage-models-tripo)"
CREATED = "2026-12-04"

# Exact Tripo provenance for all 10 selected models + interior/rooftop Tripo props
TRIPO_META = {
    "GarageBuilding": {
        "source_dir": "redo",
        "glb": "GarageBuilding_core.glb",
        "taskId": "01a242ac-c44d-7bdf-a494-29619fd0249f",
        "modelId": "01a242ad-67d9-7948-8682-cba77723d3c1",
        "importTaskId": "01a242ab-31a2-7025-8b62-02bff9c38ab3",
        "propTaskIds": [
            "01a242a9-e99b-7493-8a0e-76c20f5cb340",
            "01a242a9-eb8e-766f-b17e-1d2aef2a2041",
        ],
        "prompt": (
            "Low-poly stylized industrial forestry truck workshop and garage building matching the style reference, "
            "warm orange timber plank exterior siding panels, dark charcoal slate steel I-beams and columns and orange railings, "
            "yellow and black diagonal hazard warning stripes, grey concrete shop floor with bay lines, translucent office glass, "
            "plus Tripo WorkshopWorkbench and RooftopHVAC props"
        ),
        "model_version": "clean-palette-core + Nexus-v2.0-20260801 (props)",
        "target_tris": 10000,
        "lod1_tris": 3600,
        "emissive": True,
    },
    "GarageBayDoor": {
        "source_dir": "raw",
        "glb": "GarageBayDoor.glb",
        "taskId": "01a2427d-60b7-77ee-991b-d6d92df67eed",
        "modelId": "01a2427e-ecd2-7bf9-9629-e8aa0cbad463",
        "prompt": "Low-poly stylized industrial roller garage bay door with dark slate ribbed slats, yellow-black hazard stripe bottom edge, steel side guide rails and top roller housing",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 4200,
        "lod1_tris": 1400,
        "emissive": False,
    },
    "FuelCanopy": {
        "source_dir": "redo",
        "glb": "FuelCanopy_core.glb",
        "taskId": "01a242ab-6c46-73d7-a23a-cf8c29e8497c",
        "modelId": "01a242ac-838f-7977-bb86-550c83a5414b",
        "importTaskId": "01a242ab-366d-7508-9ebd-e7a375624444",
        "prompt": (
            "Low-poly stylized 2-lane truck diesel fuel station canopy, warm orange timber plank roof fascia and column wraps, "
            "dark charcoal slate steel frame and overhead fuel pipes, yellow and black hazard stripe column bumper guards and island curbs"
        ),
        "model_version": "clean-palette-core",
        "target_tris": 2400,
        "lod1_tris": 560,
        "emissive": True,
    },
    "FuelPump": {
        "source_dir": "raw",
        "glb": "FuelPump.glb",
        "taskId": "01a2427d-64b4-745b-a740-a24cbb77e1bd",
        "modelId": "01a2427e-e531-7388-9de8-e2673a0300d1",
        "prompt": "Low-poly stylized industrial diesel truck fuel dispenser pump, orange steel body, glowing cyan digital display screen, black hose and nozzle on side, hazard stripe base",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 4200,
        "lod1_tris": 1400,
        "emissive": True,
    },
    "DieselSilo": {
        "source_dir": "redo",
        "glb": "DieselSilo_lightgrey.glb",
        "taskId": "01a242c5-830d-7279-b8ff-fa441df7c9e6",
        "modelId": "01a242c6-a8b6-7c49-9f7e-1f2b2eb2cb5b",
        "prompt": "Low-poly stylized vertical cylindrical industrial diesel storage silo tank on dark steel legs, light silver-grey painted steel body with bold red teardrop fuel drop emblem on front white placard, orange top safety guardrail, exterior vertical steel ladder, front pipe manifold",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 8200,
        "lod1_tris": 2700,
        "emissive": False,
    },
    "HelipadDeck": {
        "source_dir": "redo",
        "glb": "HelipadDeck_core.glb",
        "taskId": "01a242ab-6a62-7238-9779-0fc91922a5cf",
        "modelId": "01a242ac-a01f-7cbb-8145-975992618b43",
        "importTaskId": "01a242ab-3493-7cd2-a158-5046369ebce2",
        "prompt": "Low-poly stylized rooftop helipad landing deck, dark charcoal asphalt landing pad surface, bright yellow hexagon ring and crisp white H marking in the center, yellow and black diagonal hazard stripe border rim, vivid orange perimeter corner safety railings",
        "model_version": "clean-palette-core",
        "target_tris": 3200,
        "lod1_tris": 1200,
        "emissive": False,
    },
    "HeliPumpUnit": {
        "source_dir": "raw",
        "glb": "HeliPumpUnit.glb",
        "taskId": "01a2427d-66c1-77ff-af87-8f2fdc3054f5",
        "modelId": "01a2427e-9c68-799a-801e-bcb2f2c31f21",
        "prompt": "Low-poly stylized compact rooftop helicopter refueling skid unit with circular black hose reel drum, red refueling nozzle, dark steel frame, orange accent panel, hazard base",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 4600,
        "lod1_tris": 1500,
        "emissive": False,
    },
    "Windsock": {
        "source_dir": "raw",
        "glb": "Windsock.glb",
        "taskId": "01a2427f-39b1-7bb6-a515-fdda9500ed71",
        "modelId": "01a24280-587f-7cb5-910b-f54dab849470",
        "prompt": "Low-poly stylized airfield windsock on dark steel mast pole with swivel arm and horizontal orange-red and white striped fabric cone",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 2400,
        "lod1_tris": 850,
        "emissive": False,
    },
    "Beacon": {
        "source_dir": "raw",
        "glb": "Beacon.glb",
        "taskId": "01a2427f-3de3-7f22-9b70-ae0f16239574",
        "modelId": "01a24280-f500-77c3-bcdb-b12fd2c653d8",
        "prompt": "Low-poly stylized rooftop aviation red warning beacon light with dark steel mounting flange, protective wire cage, and glowing red glass dome",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 2400,
        "lod1_tris": 850,
        "emissive": True,
    },
    "Bollard": {
        "source_dir": "raw",
        "glb": "Bollard.glb",
        "taskId": "01a2427f-3ff8-7f22-9d54-e6aa4b14f98f",
        "modelId": "01a24280-d861-7ccf-a250-61113b8aa039",
        "prompt": "Low-poly stylized industrial protective safety bollard post with yellow and black hazard stripes on square bolted dark steel base",
        "model_version": "Nexus-v2.0-20260801",
        "target_tris": 1800,
        "lod1_tris": 600,
        "emissive": False,
    },
}


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--tripo-dir", default="/tmp/garage_work/tripo_raw")
    p.add_argument("--redo-dir", default="/tmp/garage_work/tripo_redo")
    p.add_argument("--out-root", default="Assets/_Project/Art/Models/Environment/Garage")
    p.add_argument("--tex-size", type=int, default=2048)
    p.add_argument("--only", default="", help="Comma-separated subset of asset names")
    return p.parse_args(argv)


# --------------------------------------------------------------------------- image / texture helpers

def _box_blur(a, r, axis):
    n = a.shape[axis]
    pad = [(0, 0)] * a.ndim
    pad[axis] = (r + 1, r)
    c = np.cumsum(np.pad(a, pad, mode="edge"), axis=axis, dtype=np.float64)
    hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
    lo = np.take(c, np.arange(0, n), axis=axis)
    return ((hi - lo) / (2 * r + 1)).astype(np.float32)


def sharpen_albedo(arr, strength=1.10, sat_boost=1.08):
    """Crisp up Tripo de-lit texture so low-poly panels & hazard stripes pop from forest distance."""
    r = max(2, arr.shape[1] // 256)
    blur = arr
    for _ in range(2):
        blur = _box_blur(_box_blur(blur, r, 0), r, 1)
    mean = arr.mean(axis=(0, 1), keepdims=True)
    out = arr + strength * (arr - blur)
    out = mean + (out - mean) * sat_boost
    return np.clip(out, 0.0, 1.0).astype(np.float32)


def image_to_rgb(img):
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(h, w, 4)[..., :3]


def save_rgb_png(arr, path, name):
    h, w = arr.shape[:2]
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = np.clip(arr, 0.0, 1.0)
    img = bpy.data.images.new(name, w, h, alpha=False)
    img.colorspace_settings.name = "sRGB"
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return img


def build_asset_textures(src_img, asset_name, tex_dir, size):
    os.makedirs(tex_dir, exist_ok=True)
    cp = src_img.copy()
    cp.scale(size, size)
    rgb_arr = sharpen_albedo(image_to_rgb(cp))
    bc_path = os.path.join(tex_dir, f"{asset_name}_basecolor.png")
    bc_img = save_rgb_png(rgb_arr, bc_path, f"{asset_name}_bc")

    em_path = None
    if TRIPO_META[asset_name]["emissive"]:
        em = np.zeros_like(rgb_arr)
        r, g, b = rgb_arr[..., 0], rgb_arr[..., 1], rgb_arr[..., 2]
        if asset_name == "Beacon":
            mask = (r > 0.42) & (g < 0.28) & (b < 0.28)
            em[mask] = np.stack([np.clip(r[mask] * 1.4, 0.4, 1.0), g[mask] * 0.15, b[mask] * 0.15], axis=-1)
        elif asset_name in ("FuelPump", "DieselSilo"):
            mask = (b > 0.45) & (g > 0.42) & (r < 0.42)
            em[mask] = rgb_arr[mask] * 1.15
        em_path = os.path.join(tex_dir, f"{asset_name}_emission.png")
        save_rgb_png(np.clip(em, 0.0, 1.0), em_path, f"{asset_name}_em")
    return bc_path, bc_img, em_path


def _clean_pascal_key(raw_name):
    s = re.sub(r"^Mat_", "", raw_name)
    s = re.sub(r"[^A-Za-z0-9]", "", s)
    if not s:
        s = "Default"
    if not s[0].isupper():
        s = s[0].upper() + s[1:]
    return s


def export_multimat_textures(obj, asset_name, tex_dir, max_size=2048):
    """Export sharpened textures for every material on a multi-material Tripo GLB, matching <Asset>_<Key>_basecolor.png."""
    os.makedirs(tex_dir, exist_ok=True)
    mat_map = {}
    for mat in list(obj.data.materials):
        if mat is None:
            continue
        key = _clean_pascal_key(mat.name)
        src_img = None
        if mat.use_nodes:
            for n in mat.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image and n.image.size[0] > 0:
                    src_img = n.image
                    break
        if src_img is None:
            continue
        target_sz = min(max_size, max(256, src_img.size[0]))
        cp = src_img.copy()
        if cp.size[0] != target_sz or cp.size[1] != target_sz:
            cp.scale(target_sz, target_sz)
        rgb = sharpen_albedo(image_to_rgb(cp), strength=0.45, sat_boost=1.04)
        bc_path = os.path.join(tex_dir, f"{asset_name}_{key}_basecolor.png")
        save_rgb_png(rgb, bc_path, f"{asset_name}_{key}_bc")

        em_path = None
        if key in ("ShopLight", "CanopyLight"):
            em_arr = np.clip(rgb * 1.2 + 0.15, 0.0, 1.0)
            em_path = os.path.join(tex_dir, f"{asset_name}_{key}_emission.png")
            save_rgb_png(em_arr, em_path, f"{asset_name}_{key}_em")

        # Rebuild clean Principled BSDF referencing the exported PNG
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        out_node = nt.nodes.new("ShaderNodeOutputMaterial")
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        nt.links.new(bsdf.outputs["BSDF"], out_node.inputs["Surface"])

        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(bc_path, check_existing=True)
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

        if "Steel" in key:
            bsdf.inputs["Metallic"].default_value = 0.42
            bsdf.inputs["Roughness"].default_value = 0.62
        elif "Concrete" in key or "Asphalt" in key:
            bsdf.inputs["Metallic"].default_value = 0.0
            bsdf.inputs["Roughness"].default_value = 0.90
        elif "Timber" in key or "Wood" in key or "Orange" in key:
            bsdf.inputs["Metallic"].default_value = 0.04
            bsdf.inputs["Roughness"].default_value = 0.80
        else:
            bsdf.inputs["Metallic"].default_value = 0.08
            bsdf.inputs["Roughness"].default_value = 0.76

        if em_path and "Emission Color" in bsdf.inputs:
            em_tex = nt.nodes.new("ShaderNodeTexImage")
            em_tex.image = bpy.data.images.load(em_path, check_existing=True)
            nt.links.new(em_tex.outputs["Color"], bsdf.inputs["Emission Color"])
            bsdf.inputs["Emission Strength"].default_value = 2.0

        mat_map[mat.name] = mat
    return mat_map


# --------------------------------------------------------------------------- mesh / material helpers

def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def _find_first_image(obj):
    src_img = next((i for i in bpy.data.images if i.name.startswith("Color_") and i.size[0] > 0), None)
    if src_img is None:
        for m in obj.data.materials:
            if m and m.use_nodes:
                for n in m.node_tree.nodes:
                    if n.type == "TEX_IMAGE" and n.image and n.image.size[0] > 0:
                        return n.image
    return src_img


def load_glb_welded(path):
    clear_scene()
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No mesh in {path}")
    bpy.context.view_layer.update()
    # Bake each mesh's world matrix into its geometry BEFORE joining
    for o in meshes:
        world = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(world)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    for o in list(bpy.context.scene.objects):
        if o is not obj:
            bpy.data.objects.remove(o, do_unlink=True)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    src_img = _find_first_image(obj)
    if src_img is None:
        raise RuntimeError(f"No base color texture in {path}")
    return obj, src_img


def load_glb_preserve_materials(path):
    """Import a multi-material GLB, bake transforms, weld per-material, and join while preserving material slots."""
    clear_scene()
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No mesh in {path}")
    bpy.context.view_layer.update()
    for o in meshes:
        world = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(world)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    for o in list(bpy.context.scene.objects):
        if o is not obj:
            bpy.data.objects.remove(o, do_unlink=True)
    flat_shade(obj.data)
    return obj


def import_tripo_prop(glb_path, prop_key, parent_asset_name, tex_dir, target_tris, target_height_m, tex_size=1024):
    """Import a standalone Tripo prop GLB into the current scene, decimate cleanly, and export its texture."""
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=glb_path)
    added = [o for o in bpy.context.scene.objects if o not in before]
    meshes = [o for o in added if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No mesh in prop {glb_path}")
    bpy.context.view_layer.update()
    for o in meshes:
        world = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(world)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    prop_obj = bpy.context.view_layer.objects.active
    for o in added:
        if o is not prop_obj and o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)

    # Locate its Color image and export as <ParentAsset>_<PropKey>_basecolor.png
    src_img = None
    for m in prop_obj.data.materials:
        if m and m.use_nodes:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image and "Color" in n.image.name:
                    src_img = n.image
                    break
        if src_img:
            break
    if src_img is None:
        src_img = _find_first_image(prop_obj)

    cp = src_img.copy()
    cp.scale(tex_size, tex_size)
    rgb = sharpen_albedo(image_to_rgb(cp), strength=0.95, sat_boost=1.06)
    bc_path = os.path.join(tex_dir, f"{parent_asset_name}_{prop_key}_basecolor.png")
    save_rgb_png(rgb, bc_path, f"{parent_asset_name}_{prop_key}_bc")

    mat = make_textured_mat(f"Mat_{parent_asset_name}_{prop_key}", bc_path, roughness=0.72, metallic=0.18)
    assign_mat(prop_obj, mat)
    transform_center_ground(prop_obj, 0.0, (None, None, target_height_m))
    decimate_obj(prop_obj, target_tris, weld_dist=1.5e-3)
    return prop_obj


def get_co(me):
    co = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    return co.reshape(-1, 3)


def set_co(me, co):
    me.vertices.foreach_set("co", co.astype(np.float32).ravel())
    me.update()


def tri_count(obj):
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def flat_shade(me):
    for p in me.polygons:
        p.use_smooth = False
    me.update()


def decimate_obj(obj, target_tris, weld_dist=5e-4):
    bpy.context.view_layer.objects.active = obj
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=weld_dist)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    for _ in range(6):
        cur = tri_count(obj)
        if cur <= target_tris * 1.05 or cur < 60:
            break
        mod = obj.modifiers.new("dec", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = max(0.05, min(0.95, target_tris / cur))
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier="dec")
    flat_shade(obj.data)


def make_textured_mat(name, bc_img_path, em_img_path=None, em_strength=1.0, roughness=0.82, metallic=0.08):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    img = bpy.data.images.load(bc_img_path, check_existing=True)
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if em_img_path and "Emission Color" in bsdf.inputs:
        em_img = bpy.data.images.load(em_img_path, check_existing=True)
        em_tex = nt.nodes.new("ShaderNodeTexImage")
        em_tex.image = em_img
        nt.links.new(em_tex.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = em_strength
    return mat


def make_solid_mat(name, rgba, roughness=0.82, metallic=0.05, em_rgba=None, em_strength=0.0, alpha=1.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if alpha < 0.99 and "Alpha" in bsdf.inputs:
        bsdf.inputs["Alpha"].default_value = alpha
        if hasattr(mat, "blend_method"):
            mat.blend_method = "BLEND"
        if hasattr(mat, "surface_render_method"):
            mat.surface_render_method = "BLENDED"
    if em_rgba is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = em_rgba
        bsdf.inputs["Emission Strength"].default_value = em_strength
    return mat


def assign_mat(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)


def add_empty(name, parent, loc):
    e = bpy.data.objects.new(name, None)
    e.empty_display_type = "PLAIN_AXES"
    e.empty_display_size = 0.35
    e.location = loc
    bpy.context.scene.collection.objects.link(e)
    if parent is not None:
        e.parent = parent
    return e


def make_box_mesh(name, size, mat, center=(0, 0, 0)):
    sx, sy, sz = size[0] * 0.5, size[1] * 0.5, size[2] * 0.5
    cx, cy, cz = center
    verts = [
        (cx - sx, cy - sy, cz - sz), (cx + sx, cy - sy, cz - sz),
        (cx + sx, cy + sy, cz - sz), (cx - sx, cy + sy, cz - sz),
        (cx - sx, cy - sy, cz + sz), (cx + sx, cy - sy, cz + sz),
        (cx + sx, cy + sy, cz + sz), (cx - sx, cy + sy, cz + sz),
    ]
    faces = [
        (0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
        (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7),
    ]
    me = bpy.data.meshes.new(name + "_Mesh")
    me.from_pydata(verts, [], faces)
    me.update()
    flat_shade(me)
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def make_cyl_mesh(name, radius, length, axis, mat, segs=12, center=(0, 0, 0)):
    me = bpy.data.meshes.new(name + "_Mesh")
    bm = bmesh.new()
    bmesh.ops.create_cone(
        bm, cap_ends=True, cap_tris=False, segments=segs,
        radius1=radius, radius2=radius, depth=length,
    )
    if axis == "X":
        bmesh.ops.rotate(bm, verts=bm.verts, matrix=Matrix.Rotation(math.pi / 2, 3, "Y"))
    elif axis == "Y":
        bmesh.ops.rotate(bm, verts=bm.verts, matrix=Matrix.Rotation(math.pi / 2, 3, "X"))
    bmesh.ops.translate(bm, verts=bm.verts, vec=center)
    bm.to_mesh(me)
    bm.free()
    flat_shade(me)
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def transform_center_ground(obj, rot_z_deg, target_size_xyz):
    """Rotate around Z, center XY at 0, ground minZ = 0, and scale to target (X, Y, Z) metres."""
    if rot_z_deg:
        obj.data.transform(Matrix.Rotation(math.radians(rot_z_deg), 4, "Z"))
    co = get_co(obj.data)
    mn, mx = co.min(0), co.max(0)
    sz = mx - mn
    cx, cy = 0.5 * (mn[0] + mx[0]), 0.5 * (mn[1] + mx[1])
    co -= np.array([cx, cy, mn[2]])
    sx = (target_size_xyz[0] / sz[0]) if target_size_xyz[0] else None
    sy = (target_size_xyz[1] / sz[1]) if target_size_xyz[1] else None
    szf = (target_size_xyz[2] / sz[2]) if target_size_xyz[2] else None
    given = [v for v in (sx, sy, szf) if v is not None]
    u = float(np.mean(given))
    co *= np.array([sx or u, sy or u, szf or u])
    set_co(obj.data, co)
    return obj


def separate_faces_by_mask(parent_obj, child_name, poly_mask_fn, pivot_world=None, child_mat=None):
    """Split polygons matching poly_mask_fn(poly) into a new child mesh object under parent_obj."""
    me = parent_obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    selected = [f for f in bm.faces if poly_mask_fn(f)]
    if not selected or len(selected) == len(bm.faces):
        bm.free()
        return None

    bm_child = bmesh.new()
    uv_src = bm.loops.layers.uv.active
    uv_dst = bm_child.loops.layers.uv.new(uv_src.name) if uv_src else None
    vmap = {}
    for f in selected:
        nverts = []
        for v in f.verts:
            if v.index not in vmap:
                vmap[v.index] = bm_child.verts.new(v.co)
            nverts.append(vmap[v.index])
        try:
            nf = bm_child.faces.new(nverts)
            nf.smooth = False
            nf.material_index = f.material_index
            if uv_src and uv_dst:
                for l_src, l_dst in zip(f.loops, nf.loops):
                    l_dst[uv_dst].uv = l_src[uv_src].uv
        except ValueError:
            pass

    bmesh.ops.delete(bm, geom=selected, context="FACES")
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    me.update()

    child_me = bpy.data.meshes.new(child_name + "_Mesh")
    bm_child.normal_update()
    bm_child.to_mesh(child_me)
    bm_child.free()
    flat_shade(child_me)

    child = bpy.data.objects.new(child_name, child_me)
    bpy.context.scene.collection.objects.link(child)
    if pivot_world is not None:
        child_me.transform(Matrix.Translation((-pivot_world[0], -pivot_world[1], -pivot_world[2])))
        child.location = pivot_world
    child.parent = parent_obj
    if child_mat is not None:
        assign_mat(child, child_mat)
    else:
        for m in parent_obj.data.materials:
            child.data.materials.append(m)
    return child


def sample_face_colors(obj, bc_img):
    """Return per-polygon RGB color array sampled from bc_img at polygon UV centers."""
    w, h = bc_img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    bc_img.pixels.foreach_get(px)
    px = px.reshape(h, w, 4)[..., :3]
    me = obj.data
    if not me.uv_layers:
        return np.zeros((len(me.polygons), 3), dtype=np.float32)
    uv = me.uv_layers.active.data
    out = np.zeros((len(me.polygons), 3), dtype=np.float32)
    for i, p in enumerate(me.polygons):
        u = sum(uv[li].uv.x for li in p.loop_indices) / len(p.loop_indices)
        v = sum(uv[li].uv.y for li in p.loop_indices) / len(p.loop_indices)
        ix = int(np.clip((u % 1.0) * (w - 1), 0, w - 1))
        iy = int(np.clip((v % 1.0) * (h - 1), 0, h - 1))
        out[i] = px[iy, ix]
    return out


# --------------------------------------------------------------------------- per-asset builders

def build_garage_building(obj, tex_dir, redo_dir):
    """4-bay workshop + left office + exterior stairs + Tripo props + Bay1..4 + OfficeLaptop/LaptopScreen."""
    export_multimat_textures(obj, "GarageBuilding", tex_dir, max_size=2048)

    # Replace opaque painted OfficeGlass with true translucent architectural glass so office desk & laptop shine through
    for idx, mat in enumerate(obj.data.materials):
        if mat and "OfficeGlass" in mat.name:
            glass = make_solid_mat(
                "Mat_OfficeGlass",
                (0.22, 0.56, 0.74, 0.30),
                roughness=0.08,
                metallic=0.12,
                em_rgba=(0.18, 0.48, 0.68, 1.0),
                em_strength=0.18,
                alpha=0.30,
            )
            obj.data.materials[idx] = glass

    # Import & place Tripo interior/rooftop props (Workbench + RooftopHVAC)
    wb_glb = os.path.join(redo_dir, "WorkshopWorkbench.glb")
    if os.path.exists(wb_glb):
        wb1 = import_tripo_prop(wb_glb, "Workbench", "GarageBuilding", tex_dir, target_tris=1800, target_height_m=1.75, tex_size=1024)
        wb1.data.transform(Matrix.Rotation(math.radians(-90.0), 4, "Z"))
        # Place two workbenches along workshop rear wall inside Bay 1 & Bay 3
        co = get_co(wb1.data)
        mn, mx = co.min(0), co.max(0)
        co -= np.array([0.5 * (mn[0] + mx[0]), 0.5 * (mn[1] + mx[1]), mn[2]])
        set_co(wb1.data, co)

        wb2 = wb1.copy()
        wb2.data = wb1.data.copy()
        bpy.context.scene.collection.objects.link(wb2)

        wb1.location = (7.5, -12.4, 0.12)
        wb2.location = (-2.5, -12.4, 0.12)
        bpy.context.view_layer.update()
        for w in (wb1, wb2):
            mw = w.matrix_world.copy()
            w.matrix_world = Matrix.Identity(4)
            w.data.transform(mw)

        bpy.ops.object.select_all(action="DESELECT")
        wb1.select_set(True)
        wb2.select_set(True)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.join()

    hvac_glb = os.path.join(redo_dir, "RooftopHVAC.glb")
    if os.path.exists(hvac_glb):
        hvac = import_tripo_prop(hvac_glb, "HVAC", "GarageBuilding", tex_dir, target_tris=1400, target_height_m=1.35, tex_size=1024)
        hvac.location = (-7.9, -11.8, 6.90)
        bpy.context.view_layer.update()
        mw = hvac.matrix_world.copy()
        hvac.matrix_world = Matrix.Identity(4)
        hvac.data.transform(mw)
        bpy.ops.object.select_all(action="DESELECT")
        hvac.select_set(True)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.join()

    flat_shade(obj.data)

    # Exact bay centers (5.0m spacing, front openings at Y = 0 facing +Y; Bay1 left next to office -> Bay4 right next to canopy)
    bay_xs = [7.5, 2.5, -2.5, -7.5]
    bay_front_y = -0.35
    roof_z = 6.90
    for i, bx in enumerate(bay_xs):
        add_empty(f"Bay{i+1}", obj, (bx, bay_front_y, 0.0))

    # OfficeLaptop -> LaptopScreen placed squarely on the left office desk (+X) behind front glass window
    laptop_loc = (13.6, -4.6, 0.88)
    laptop_mat = make_solid_mat("Mat_LaptopBody", (0.15, 0.17, 0.20, 1.0), roughness=0.45, metallic=0.4)
    screen_mat = make_solid_mat(
        "Mat_LaptopScreen", (0.15, 0.85, 0.98, 1.0), roughness=0.2,
        em_rgba=(0.15, 0.88, 1.0, 1.0), em_strength=2.5,
    )
    laptop = make_box_mesh("OfficeLaptop", (0.48, 0.34, 0.03), laptop_mat, center=(0, 0, 0.015))
    laptop.location = laptop_loc
    laptop.parent = obj

    screen = make_box_mesh("LaptopScreen", (0.46, 0.025, 0.30), screen_mat, center=(0, 0, 0.15))
    screen.location = (0.0, -0.15, 0.025)
    screen.rotation_euler = Euler((math.radians(18.0), 0.0, 0.0), "XYZ")
    screen.parent = laptop

    return {
        "bay_centers_x": bay_xs,
        "bay_front_y": bay_front_y,
        "bay_clear_size": [4.35, 13.4, 4.95],
        "roof_deck_z": roof_z,
        "office_laptop_loc": list(laptop_loc),
    }


def build_garage_bay_door(obj, bc_img, bc_path, em_path):
    """4.35m W x 0.45m D x 4.95m H roller door facing +Y front, with animated DoorPanel child."""
    mat = make_textured_mat("Mat_GarageBayDoor", bc_path)
    assign_mat(obj, mat)

    # +90 deg Z rotates raw door front to +Y (Blender) -> +Z (Unity)
    transform_center_ground(obj, 90.0, (4.35, 1.8, 4.95))
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    co = get_co(obj.data)
    y_med = float(np.median(co[:, 1]))
    bm.faces.ensure_lookup_table()
    bad = [f for f in bm.faces if abs(f.calc_center_median().y - y_med) > 0.42]
    if bad and len(bad) < len(bm.faces) * 0.5:
        bmesh.ops.delete(bm, geom=bad, context="FACES")
    bm.normal_update()
    bm.to_mesh(obj.data)
    bm.free()

    transform_center_ground(obj, 0.0, (4.35, 0.45, 4.95))
    decimate_obj(obj, TRIPO_META["GarageBayDoor"]["target_tris"])

    panel = separate_faces_by_mask(
        obj,
        "DoorPanel",
        lambda f: abs(f.calc_center_median().x) <= 1.98 and f.calc_center_median().z <= 4.55,
        pivot_world=(0.0, 0.0, 0.0),
    )
    if panel is None:
        panel_mat = make_solid_mat("Mat_BayDoorPanel", (0.20, 0.22, 0.26, 1.0), roughness=0.75, metallic=0.3)
        panel = make_box_mesh("DoorPanel", (3.95, 0.14, 4.50), panel_mat, center=(0, 0, 2.25))
        panel.parent = obj

    return {"door_size": [4.35, 0.45, 4.95], "panel_travel_z": 4.45}


def build_fuel_canopy(obj, tex_dir, redo_dir):
    """Symmetric 2-lane canopy (11.4m W x 14.0m D x 5.60m H) with CanopyLight_1..3 and PumpSlot_1..4."""
    export_multimat_textures(obj, "FuelCanopy", tex_dir, max_size=2048)

    # Separate CanopyLight faces into child mesh CanopyLight_1 so GarageAnimator finds n.StartsWith("CanopyLight")
    light_mat_idx = next((i for i, m in enumerate(obj.data.materials) if m and "CanopyLight" in m.name), None)
    if light_mat_idx is not None:
        light_mat = obj.data.materials[light_mat_idx]
        separate_faces_by_mask(
            obj,
            "CanopyLight_1",
            lambda f: f.material_index == light_mat_idx,
            pivot_world=(0.0, 0.0, 5.15),
            child_mat=light_mat,
        )

    flat_shade(obj.data)

    # Central concrete island top is at Z = 0.22m, X in [-0.85, +0.85]
    # 4 slots: 2 facing -X (Lane 1) and 2 facing +X (Lane 2)
    island_top_z = 0.22
    slots = {
        "PumpSlot_1": (-0.36, -1.65, island_top_z),
        "PumpSlot_2": (-0.36, 1.65, island_top_z),
        "PumpSlot_3": (0.36, -1.65, island_top_z),
        "PumpSlot_4": (0.36, 1.65, island_top_z),
    }
    for sname, sloc in slots.items():
        add_empty(sname, obj, sloc)

    return {
        "canopy_size": [11.4, 14.0, 5.60],
        "pump_slots": {k: list(v) for k, v in slots.items()},
        "lane_x": [-2.90, 2.90],
    }


def build_fuel_pump(obj, bc_img, bc_path, em_path):
    """1.20m W x 0.62m D x 2.10m H dispenser facing +Y front with Display, HoseReel, HoseNozzle -> Nozzle."""
    mat = make_textured_mat("Mat_FuelPump", bc_path, em_path, em_strength=1.8)
    assign_mat(obj, mat)
    # +90 deg Z faces display front to +Y (Blender) -> +Z (Unity)
    transform_center_ground(obj, 90.0, (1.20, 0.62, 2.10))
    decimate_obj(obj, TRIPO_META["FuelPump"]["target_tris"])

    fcols = sample_face_colors(obj, bc_img)
    obj.data.polygons.foreach_set("material_index", [0] * len(obj.data.polygons))

    cyan_indices = set(np.where((fcols[:, 2] > 0.50) & (fcols[:, 1] > 0.48) & (fcols[:, 0] < 0.42))[0].tolist())
    disp_mat = make_textured_mat("Mat_FuelPumpDisplay", bc_path, em_path, em_strength=2.4)
    disp = separate_faces_by_mask(
        obj,
        "Display",
        lambda f: f.index in cyan_indices or (abs(f.calc_center_median().x) < 0.28 and 1.12 < f.calc_center_median().z < 1.62 and f.calc_center_median().y > 0.15),
        pivot_world=(0.0, 0.22, 1.38),
        child_mat=disp_mat,
    )

    # Separate left-side hose/nozzle (after +90 flip, side nozzle is at x < -0.34)
    hose_nozzle = add_empty("HoseNozzle", obj, (-0.45, 0.0, 1.22))
    nozzle = separate_faces_by_mask(
        obj,
        "Nozzle",
        lambda f: f.calc_center_median().x < -0.34 and f.calc_center_median().z > 0.35,
        pivot_world=(-0.45, 0.0, 1.22),
    )
    if nozzle is not None:
        nozzle.location = (0.0, 0.0, 0.0)
        nozzle.parent = hose_nozzle

    if disp is None:
        dmat = make_solid_mat("Mat_PumpDispFallback", (0.12, 0.85, 0.95, 1.0), em_rgba=(0.12, 0.85, 0.95, 1.0), em_strength=2.2)
        disp = make_box_mesh("Display", (0.40, 0.04, 0.28), dmat, center=(0, 0, 0))
        disp.location = (0.0, 0.24, 1.38)
        disp.parent = obj
    if nozzle is None:
        nmat = make_solid_mat("Mat_PumpNozzleFallback", (0.85, 0.22, 0.10, 1.0))
        nozzle = make_box_mesh("Nozzle", (0.14, 0.24, 0.32), nmat, center=(0, 0, 0))
        nozzle.location = (0.0, 0.0, 0.0)
        nozzle.parent = hose_nozzle

    # Add side HoseReel drum so GarageAnimator rotates it cleanly while fueling
    rmat = make_solid_mat("Mat_PumpHoseReel", (0.12, 0.13, 0.15, 1.0), roughness=0.75, metallic=0.2)
    reel = make_cyl_mesh("HoseReel", 0.18, 0.16, "X", rmat, segs=12, center=(0, 0, 0))
    reel.location = (-0.42, -0.05, 0.95)
    reel.parent = obj

    return {"pump_size": [1.20, 0.62, 2.10]}


def build_diesel_silo(obj, bc_img, bc_path, em_path):
    """5.40m diameter x 10.80m tall light-grey silo with red fuel-drop emblem facing +Y front, SiloGauge -> GaugeFill, and +X pipes toward FuelCanopy."""
    mat = make_textured_mat("Mat_DieselSilo", bc_path, em_path, em_strength=1.0)
    assign_mat(obj, mat)
    # +7.4 deg Z centers the red teardrop fuel-drop placard directly facing +Y (Blender) -> +Z (Unity)
    transform_center_ground(obj, 7.4, (5.40, 5.40, 10.80))
    decimate_obj(obj, TRIPO_META["DieselSilo"]["target_tris"])

    # Add clean pipe flange stubs on +X side (aligned at Y=+1.0, Z=5.72 to meet FuelCanopy at Y_world=7.0, X_world=-24.5..-23.2)
    steel_mat = make_solid_mat("Mat_SiloPipeSteel", (0.20, 0.22, 0.25, 1.0), roughness=0.58, metallic=0.48)
    p1 = make_cyl_mesh("SiloOutPipeLower", 0.16, 2.2, "X", steel_mat, segs=10, center=(2.6, 0.0, 1.2))
    p2 = make_cyl_mesh("SiloOutPipeUpper", 0.14, 2.4, "X", steel_mat, segs=10, center=(3.1, 1.0, 5.72))
    p3 = make_cyl_mesh("SiloOutPipeElbow", 0.14, 1.1, "Y", steel_mat, segs=10, center=(2.0, 0.5, 5.72))
    p4 = make_cyl_mesh("SiloOutPipeRiser", 0.14, 1.2, "Z", steel_mat, segs=10, center=(2.0, 0.0, 5.20))
    bpy.ops.object.select_all(action="DESELECT")
    for p in (p1, p2, p3, p4):
        p.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.join()
    flat_shade(obj.data)

    # Place SiloGauge on +X (canopy-facing / front-left) side clear of the +Y front red fuel-drop emblem
    co = get_co(obj.data)
    right_x = float(np.percentile(co[(np.abs(co[:, 1]) < 0.7) & (co[:, 2] > 2.5) & (co[:, 2] < 8.0), 0], 97))

    gauge_housing_mat = make_solid_mat("Mat_SiloGaugeHousing", (0.12, 0.14, 0.16, 1.0), roughness=0.4, metallic=0.5)
    gauge = make_box_mesh("SiloGauge", (0.18, 0.34, 5.00), gauge_housing_mat, center=(0.0, 0.0, 2.50))
    gauge.location = (right_x + 0.12, 0.0, 2.40)
    gauge.parent = obj

    # Bottom-pivoted GaugeFill child (GarageAnimator scales GaugeFill.localScale.y in Unity == Z in Blender)
    fill_mat = make_solid_mat(
        "Mat_SiloGaugeFill", (0.15, 0.94, 0.58, 1.0), roughness=0.25,
        em_rgba=(0.15, 0.96, 0.58, 1.0), em_strength=2.4,
    )
    fill = make_box_mesh("GaugeFill", (0.10, 0.22, 4.70), fill_mat, center=(0.0, 0.0, 2.35))
    fill.location = (0.06, 0.0, 0.15)
    fill.parent = gauge

    return {"silo_size": [5.40, 5.40, 10.80], "gauge_pivot_loc": [round(right_x + 0.12, 3), 0.0, 2.40]}


def build_helipad_deck(obj, tex_dir, redo_dir):
    """Flat horizontal 13.6m x 11.6m x 1.03m rooftop helipad deck with HeliPumpAnchor Empty on -X rear-right."""
    export_multimat_textures(obj, "HelipadDeck", tex_dir, max_size=2048)
    flat_shade(obj.data)

    co = get_co(obj.data)
    cm = (np.abs(co[:, 0]) < 2.5) & (np.abs(co[:, 1]) < 2.5)
    deck_z = float(np.percentile(co[cm, 2], 95))
    add_empty("HeliPumpAnchor", obj, (-5.55, -4.45, deck_z))
    return {"helipad_size": [13.6, 11.6, 1.03], "deck_surface_z": round(deck_z, 3), "heli_pump_anchor": [-5.55, -4.45, round(deck_z, 3)]}


def build_heli_pump_unit(obj, bc_img, bc_path, em_path):
    """1.35m x 1.45m x 1.65m helicopter fuel skid facing +Y front with HoseReel and HoseNozzle -> Nozzle."""
    mat = make_textured_mat("Mat_HeliPumpUnit", bc_path)
    assign_mat(obj, mat)
    # 180 deg Z faces front accent/reel to +Y (Blender) -> +Z (Unity)
    transform_center_ground(obj, 180.0, (1.35, 1.45, 1.65))
    decimate_obj(obj, TRIPO_META["HeliPumpUnit"]["target_tris"])

    fcols = sample_face_colors(obj, bc_img)
    red_indices = set(np.where((fcols[:, 0] > 0.45) & (fcols[:, 1] < 0.28) & (fcols[:, 2] < 0.25))[0].tolist())

    hose_nozzle = add_empty("HoseNozzle", obj, (-0.35, 0.35, 1.05))
    nozzle = separate_faces_by_mask(
        obj,
        "Nozzle",
        lambda f: f.index in red_indices and f.calc_center_median().z > 0.45,
        pivot_world=(-0.35, 0.35, 1.05),
    )
    if nozzle is not None:
        nozzle.location = (0.0, 0.0, 0.0)
        nozzle.parent = hose_nozzle

    reel = separate_faces_by_mask(
        obj,
        "HoseReel",
        lambda f: 0.55 < f.calc_center_median().z < 1.48 and abs(f.calc_center_median().x) < 0.36 and f.calc_center_median().y < 0.35,
        pivot_world=(0.0, -0.05, 1.02),
    )
    if reel is None:
        rmat = make_solid_mat("Mat_HeliHoseReel", (0.12, 0.12, 0.13, 1.0), roughness=0.8)
        reel = make_cyl_mesh("HoseReel", 0.34, 0.46, "X", rmat, segs=14, center=(0, 0, 0))
        reel.location = (0.0, -0.05, 1.02)
        reel.parent = obj
    if nozzle is None:
        nmat = make_solid_mat("Mat_HeliNozzle", (0.85, 0.16, 0.12, 1.0), roughness=0.5)
        nozzle = make_box_mesh("Nozzle", (0.14, 0.28, 0.22), nmat, center=(0, 0, 0))
        nozzle.location = (0.0, 0.0, 0.0)
        nozzle.parent = hose_nozzle

    return {"heli_pump_size": [1.35, 1.45, 1.65]}


def build_windsock(obj, bc_img, bc_path, em_path):
    """3.80m tall windsock mast grounded at (0,0,0) with swivel-pivoted Sock extending +Y (+Z Unity)."""
    mat = make_textured_mat("Mat_Windsock", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (None, None, 3.80))
    decimate_obj(obj, TRIPO_META["Windsock"]["target_tris"])

    co = get_co(obj.data)
    mast = co[co[:, 2] < 2.2]
    mx_mast, my_mast = float(np.median(mast[:, 0])), float(np.median(mast[:, 1]))
    co[:, 0] -= mx_mast
    co[:, 1] -= my_mast
    set_co(obj.data, co)

    sock_z = 3.00
    co = get_co(obj.data)
    smask = (co[:, 1] > 0.25) & (co[:, 2] > 2.4)
    if smask.any():
        sock_z = float(np.median(co[smask, 2]))
    sock = separate_faces_by_mask(
        obj,
        "Sock",
        lambda f: f.calc_center_median().y > 0.22 and f.calc_center_median().z > 2.4,
        pivot_world=(0.0, 0.22, sock_z),
    )
    if sock is None:
        smat = make_solid_mat("Mat_SockFallback", (0.92, 0.34, 0.08, 1.0))
        sock = make_cyl_mesh("Sock", 0.24, 1.8, "Y", smat, segs=10, center=(0, 0.9, 0))
        sock.location = (0.0, 0.22, sock_z)
        sock.parent = obj

    return {"windsock_height": 3.80, "sock_pivot": [0.0, 0.22, round(sock_z, 3)]}


def build_beacon(obj, bc_img, bc_path, em_path):
    """0.48m x 0.48m x 0.62m red aviation beacon with emissive Lamp child node."""
    mat = make_textured_mat("Mat_Beacon", bc_path, em_path, em_strength=0.35)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (None, None, 0.62))
    decimate_obj(obj, TRIPO_META["Beacon"]["target_tris"])

    fcols = sample_face_colors(obj, bc_img)
    red_indices = set(np.where((fcols[:, 0] > 0.44) & (fcols[:, 1] < 0.26) & (fcols[:, 2] < 0.26))[0].tolist())
    lamp_mat = make_textured_mat("Mat_BeaconLamp", bc_path, em_path, em_strength=3.5)

    lamp = separate_faces_by_mask(
        obj,
        "Lamp",
        lambda f: (f.index in red_indices or (math.hypot(f.calc_center_median().x, f.calc_center_median().y) < 0.165 and 0.16 < f.calc_center_median().z < 0.52)),
        pivot_world=(0.0, 0.0, 0.31),
        child_mat=lamp_mat,
    )
    if lamp is None:
        lmat = make_solid_mat("Mat_BeaconLampFallback", (0.95, 0.08, 0.08, 1.0), em_rgba=(1.0, 0.08, 0.06, 1.0), em_strength=3.5)
        lamp = make_cyl_mesh("Lamp", 0.12, 0.26, "Z", lmat, segs=12, center=(0, 0, 0))
        lamp.location = (0.0, 0.0, 0.31)
        lamp.parent = obj

    return {"beacon_size": [0.50, 0.52, 0.62]}


def build_bollard(obj, bc_img, bc_path, em_path):
    """0.48m x 0.48m x 1.05m hazard safety bollard."""
    mat = make_textured_mat("Mat_Bollard", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (0.48, 0.48, 1.05))
    decimate_obj(obj, TRIPO_META["Bollard"]["target_tris"], weld_dist=2.5e-3)
    return {"bollard_size": [0.48, 0.48, 1.05]}


SINGLE_MAT_BUILDERS = {
    "GarageBayDoor": build_garage_bay_door,
    "FuelPump": build_fuel_pump,
    "DieselSilo": build_diesel_silo,
    "HeliPumpUnit": build_heli_pump_unit,
    "Windsock": build_windsock,
    "Beacon": build_beacon,
    "Bollard": build_bollard,
}

MULTI_MAT_BUILDERS = {
    "GarageBuilding": build_garage_building,
    "FuelCanopy": build_fuel_canopy,
    "HelipadDeck": build_helipad_deck,
}


# --------------------------------------------------------------------------- Unity .meta generators

def deterministic_guid(rel_path):
    return hashlib.md5(("deforest_garage_meta::" + rel_path).encode("utf-8")).hexdigest()


def meta_folder(guid):
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "folderAsset: yes\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def meta_default(guid):
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def meta_texture(guid, srgb=True):
    srgb_val = 1 if srgb else 0
    lin_val = 0 if srgb else 1
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "TextureImporter:\n"
        "  internalIDToNameTable: []\n"
        "  externalObjects: {}\n"
        "  serializedVersion: 13\n"
        "  mipmaps:\n"
        "    mipMapMode: 0\n"
        "    enableMipMap: 1\n"
        f"    sRGBTexture: {srgb_val}\n"
        f"    linearTexture: {lin_val}\n"
        "    fadeOut: 0\n"
        "    borderMipMap: 0\n"
        "    mipMapsPreserveCoverage: 0\n"
        "    alphaTestReferenceValue: 0.5\n"
        "    mipMapFadeDistanceStart: 1\n"
        "    mipMapFadeDistanceEnd: 3\n"
        "  isReadable: 0\n"
        "  streamingMipmaps: 0\n"
        "  textureFormat: 1\n"
        "  maxTextureSize: 2048\n"
        "  textureSettings:\n"
        "    serializedVersion: 2\n"
        "    filterMode: 1\n"
        "    aniso: 4\n"
        "    mipBias: 0\n"
        "    wrapU: 0\n"
        "    wrapV: 0\n"
        "    wrapW: 0\n"
        "  nPOTScale: 0\n"
        "  textureType: 0\n"
        "  textureShape: 1\n"
        "  platformSettings:\n"
        "  - serializedVersion: 4\n"
        "    buildTarget: DefaultTexturePlatform\n"
        "    maxTextureSize: 2048\n"
        "    resizeAlgorithm: 0\n"
        "    textureFormat: -1\n"
        "    textureCompression: 2\n"
        "    compressionQuality: 100\n"
        "    crunchedCompression: 0\n"
        "    allowsAlphaSplitting: 0\n"
        "    overridden: 0\n"
        "    ignorePlatformSupport: 0\n"
        "    androidETC2FallbackOverride: 0\n"
        "    forceMaximumCompressionQuality_BC6H_BC7: 0\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def meta_fbx(guid):
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "ModelImporter:\n"
        "  serializedVersion: 24600\n"
        "  internalIDToNameTable: []\n"
        "  externalObjects: {}\n"
        "  materials:\n"
        "    materialImportMode: 0\n"
        "    materialName: 0\n"
        "    materialSearch: 1\n"
        "    materialLocation: 1\n"
        "    searchTexturesGlobally: 0\n"
        "  animations:\n"
        "    legacyGenerateAnimations: 4\n"
        "    bakeSimulation: 0\n"
        "    resampleCurves: 1\n"
        "    optimizeGameObjects: 0\n"
        "    removeConstantScaleCurves: 0\n"
        "    motionNodeName: \n"
        "    animationImportErrors: \n"
        "    animationImportWarnings: \n"
        "    animationRetargetingWarnings: \n"
        "    animationDoRetargetingWarnings: 0\n"
        "    importAnimatedCustomProperties: 0\n"
        "    importConstraints: 0\n"
        "    animationCompression: 1\n"
        "    animationRotationError: 0.5\n"
        "    animationPositionError: 0.5\n"
        "    animationScaleError: 0.5\n"
        "    animationWrapMode: 0\n"
        "    extraExposedTransformPaths: []\n"
        "    extraUserProperties: []\n"
        "    clipAnimations: []\n"
        "    isReadable: 1\n"
        "  meshes:\n"
        "    lODScreenPercentages: []\n"
        "    globalScale: 1\n"
        "    meshCompression: 0\n"
        "    addColliders: 0\n"
        "    useSRGBMaterialColor: 1\n"
        "    sortHierarchyByName: 0\n"
        "    preBakeConvexCollisionMesh: 0\n"
        "    preBakeTriangleCollisionMesh: 0\n"
        "    importPhysicalCameras: 1\n"
        "    importVisibility: 1\n"
        "    importBlendShapes: 1\n"
        "    importCameras: 0\n"
        "    importLights: 0\n"
        "    nodeNameCollisionStrategy: 1\n"
        "    fileIdsGeneration: 2\n"
        "    swapUVChannels: 0\n"
        "    generateSecondaryUV: 0\n"
        "    useFileUnits: 1\n"
        "    keepQuads: 0\n"
        "    weldVertices: 1\n"
        "    bakeAxisConversion: 0\n"
        "    preserveHierarchy: 1\n"
        "    skinWeightsMode: 0\n"
        "    maxBonesPerVertex: 4\n"
        "    minBoneWeight: 0.001\n"
        "    optimizeBones: 1\n"
        "    generateMeshLods: 0\n"
        "    meshLodGenerationFlags: 0\n"
        "    maximumMeshLod: -1\n"
        "    importUVs: -1\n"
        "    importVertexColors: 1\n"
        "    meshOptimizationFlags: -1\n"
        "    indexFormat: 0\n"
        "    secondaryUVAngleDistortion: 8\n"
        "    secondaryUVAreaDistortion: 15.000001\n"
        "    secondaryUVHardAngle: 88\n"
        "    secondaryUVMarginMethod: 1\n"
        "    secondaryUVMinLightmapResolution: 40\n"
        "    secondaryUVMinObjectScale: 1\n"
        "    secondaryUVPackMargin: 4\n"
        "    useFileScale: 1\n"
        "    strictVertexDataChecks: 0\n"
        "  tangentSpace:\n"
        "    normalSmoothAngle: 60\n"
        "    normalImportMode: 0\n"
        "    tangentImportMode: 3\n"
        "    normalCalculationMode: 4\n"
        "    legacyComputeAllNormalsFromSmoothingGroupsWhenMeshHasBlendShapes: 0\n"
        "    blendShapeNormalImportMode: 1\n"
        "    normalSmoothingSource: 0\n"
        "    calculateBlendshapeNormalsDeltaFromImportedNormals: 0\n"
        "  referencedClips: []\n"
        "  importAnimation: 0\n"
        "  humanDescription:\n"
        "    serializedVersion: 3\n"
        "    human: []\n"
        "    skeleton: []\n"
        "    armTwist: 0.5\n"
        "    foreArmTwist: 0.5\n"
        "    upperLegTwist: 0.5\n"
        "    legTwist: 0.5\n"
        "    armStretch: 0.05\n"
        "    legStretch: 0.05\n"
        "    feetSpacing: 0\n"
        "    globalScale: 1\n"
        "    rootMotionBoneName: \n"
        "    hasTranslationDoF: 0\n"
        "    hasExtraRoot: 0\n"
        "    skeletonHasParents: 1\n"
        "  lastHumanDescriptionAvatarSource: {instanceID: 0}\n"
        "  autoGenerateAvatarMappingIfUnspecified: 1\n"
        "  animationType: 0\n"
        "  humanoidOversampling: 1\n"
        "  avatarSetup: 0\n"
        "  addHumanoidExtraRootOnlyWhenUsingAvatar: 1\n"
        "  importBlendShapeDeformPercent: 1\n"
        "  remapMaterialsIfMaterialImportModeIsNone: 0\n"
        "  additionalBone: 0\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def ensure_meta_tree(out_root):
    """Write deterministic non-existing .meta files and prune orphan .meta files whose asset was removed."""
    parent_meta = out_root.rstrip("/\\") + ".meta"
    if not os.path.exists(parent_meta):
        with open(parent_meta, "w") as f:
            f.write(meta_folder(deterministic_guid(out_root)))

    for dirpath, dirnames, filenames in os.walk(out_root):
        for fn in sorted(filenames):
            if fn.endswith(".meta"):
                asset_fp = os.path.join(dirpath, fn[:-5])
                if not os.path.exists(asset_fp):
                    os.remove(os.path.join(dirpath, fn))

    for dirpath, dirnames, filenames in os.walk(out_root):
        for d in sorted(dirnames):
            dp = os.path.join(dirpath, d)
            mp = dp + ".meta"
            if not os.path.exists(mp):
                with open(mp, "w") as f:
                    f.write(meta_folder(deterministic_guid(dp)))
        for fn in sorted(filenames):
            if fn.endswith(".meta"):
                continue
            fp = os.path.join(dirpath, fn)
            mp = fp + ".meta"
            if os.path.exists(mp):
                continue
            ext = os.path.splitext(fn)[1].lower()
            guid = deterministic_guid(fp)
            if ext == ".fbx":
                txt = meta_fbx(guid)
            elif ext == ".png":
                txt = meta_texture(guid, srgb=True)
            else:
                txt = meta_default(guid)
            with open(mp, "w") as f:
                f.write(txt)


# --------------------------------------------------------------------------- export & main

def select_tree(root_obj):
    objs = [root_obj]
    def walk(p):
        for c in p.children:
            objs.append(c)
            walk(c)
    walk(root_obj)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root_obj
    return objs


def export_fbx_hierarchy(root_obj, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    select_tree(root_obj)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="Z",
        axis_up="Y",
        bake_space_transform=False,
        mesh_smooth_type="FACE",
        use_tspace=False,
        add_leaf_bones=False,
        path_mode="STRIP",
        use_mesh_modifiers=True,
        bake_anim=False,
    )


def hierarchy_tris(root_obj):
    total = 0
    for o in [root_obj] + list(root_obj.children_recursive):
        if o.type == "MESH":
            total += tri_count(o)
    return total


def hierarchy_bounds_blender(root_obj):
    pts = []
    for o in [root_obj] + list(root_obj.children_recursive):
        if o.type == "MESH" and len(o.data.vertices) > 0:
            mw = o.matrix_world
            for v in o.data.vertices:
                p = mw @ v.co
                pts.append((p.x, p.y, p.z))
    arr = np.array(pts)
    return arr.min(0), arr.max(0)


def process_asset(asset_name, tripo_dir, redo_dir, out_root, tex_size):
    meta = TRIPO_META[asset_name]
    src_base = redo_dir if meta.get("source_dir") == "redo" else tripo_dir
    glb_src = os.path.join(src_base, meta["glb"])

    folder = os.path.join(out_root, asset_name)
    tex_dir = os.path.join(folder, "Textures")
    var_dir = os.path.join(folder, "Variants")
    src_dir = os.path.join(folder, "Source")

    # Clean stale textures in tex_dir so renamed / multi-mat PNGs stay clean
    if os.path.exists(tex_dir):
        for fn in os.listdir(tex_dir):
            if fn.endswith(".png") or fn.endswith(".png.meta"):
                os.remove(os.path.join(tex_dir, fn))

    os.makedirs(tex_dir, exist_ok=True)
    os.makedirs(var_dir, exist_ok=True)
    os.makedirs(src_dir, exist_ok=True)

    if asset_name in MULTI_MAT_BUILDERS:
        obj = load_glb_preserve_materials(glb_src)
        obj.name = asset_name
        obj.data.name = asset_name
        src_tris = tri_count(obj)
        extra_meta = MULTI_MAT_BUILDERS[asset_name](obj, tex_dir, redo_dir)
    else:
        obj, src_img = load_glb_welded(glb_src)
        obj.name = asset_name
        obj.data.name = asset_name
        src_tris = tri_count(obj)
        bc_path, bc_img, em_path = build_asset_textures(src_img, asset_name, tex_dir, tex_size)
        extra_meta = SINGLE_MAT_BUILDERS[asset_name](obj, bc_img, bc_path, em_path)

    bpy.context.view_layer.update()
    lod0_tris = hierarchy_tris(obj)
    mn, mx = hierarchy_bounds_blender(obj)
    size_b = (mx - mn).tolist()

    fbx_path = os.path.join(folder, f"{asset_name}.fbx")
    export_fbx_hierarchy(obj, fbx_path)

    # Build LOD1 by decimating all child meshes proportionally while keeping node names intact
    total_cur = max(1, lod0_tris)
    ratio = meta["lod1_tris"] / total_cur
    weld_d = 2.5e-3 if asset_name == "Bollard" else 5e-4
    for o in [obj] + list(obj.children_recursive):
        if o.type == "MESH":
            ct = tri_count(o)
            if ct > 120:
                decimate_obj(o, max(24, int(round(ct * ratio))), weld_dist=weld_d)
            else:
                flat_shade(o.data)
    lod1_tris = hierarchy_tris(obj)
    lod1_path = os.path.join(var_dir, f"{asset_name}_LOD1.fbx")
    export_fbx_hierarchy(obj, lod1_path)

    shutil.copyfile(glb_src, os.path.join(src_dir, f"{asset_name}.glb"))

    child_nodes = [c.name for c in obj.children_recursive]
    tripo_block = {
        "taskId": meta["taskId"],
        "modelId": meta["modelId"],
        "prompt": meta["prompt"],
        "model_version": meta["model_version"],
        "texture_quality": "detailed",
        "delight": True,
        "pbr": True,
        "quad": False,
    }
    if "importTaskId" in meta:
        tripo_block["importTaskId"] = meta["importTaskId"]
    if "propTaskIds" in meta:
        tripo_block["propTaskIds"] = meta["propTaskIds"]

    prov = {
        "assetName": asset_name,
        "source": "tripo",
        "tripo": tripo_block,
        "author": AUTHOR,
        "created": CREATED,
        "license": "Project Generated",
        "notes": f"Post-processed by tools/blender/prep_garage_assets.py: flat low-poly, {lod0_tris} tris (LOD1 {lod1_tris} tris), +Z front Unity-oriented matching GarageLayout.cs.",
        "prep": {
            "source_triangles": src_tris,
            "final_triangles": lod0_tris,
            "lod1_triangles": lod1_tris,
            "size_m_xyz_blender": [round(float(x), 3) for x in size_b],
            "size_m_xyz_unity": [round(float(size_b[0]), 3), round(float(size_b[2]), 3), round(float(size_b[1]), 3)],
            "child_nodes": child_nodes,
            "texture_px": tex_size,
            "details": extra_meta,
        },
    }
    with open(os.path.join(folder, f"{asset_name}.asset.json"), "w") as f:
        json.dump(prov, f, indent=2)
        f.write("\n")

    print(
        f"GARAGE_ASSET {asset_name}: src={src_tris} lod0={lod0_tris} lod1={lod1_tris} "
        f"size_unity={[round(float(size_b[0]),2), round(float(size_b[2]),2), round(float(size_b[1]),2)]} "
        f"nodes={child_nodes}"
    )
    return prov


def write_footprint_json(out_root, results):
    """Write GarageFootprint.json aligned 1:1 with GarageLayout.cs (Unity +Z front, +Y up, +X right)."""
    # Remove legacy snake_case garage_footprint.json if present (violates AssetCatalogBuilder BAD_NAME)
    for old_fn in ("garage_footprint.json", "garage_footprint.json.meta"):
        old_p = os.path.join(out_root, old_fn)
        if os.path.exists(old_p):
            os.remove(old_p)

    b_info = results["GarageBuilding"]["prep"]["details"]
    c_info = results["FuelCanopy"]["prep"]["details"]
    h_info = results["HelipadDeck"]["prep"]["details"]

    # World placement (Unity +Z front, +Y up; standing at +Z looking toward bays: LEFT=+X Office, RIGHT=-X Canopy/Silo)
    bldg_pos_b = [0.0, 0.0, 0.0]           # Workshop X[-10..+10], Y[-14..0]; Office X[+10..+17.2], Y[-12..-2]
    canopy_pos_b = [-17.5, 7.0, 0.0]       # X[-23.2..-11.8], Y[0..14]
    silo_pos_b = [-27.5, 6.0, 0.0]         # SiloCenter = (-27.5, 0, 6)
    heli_pos_b = [0.0, -7.0, b_info["roof_deck_z"]]  # HeliPadCenter = (0, 6.9, -7)

    def to_unity(p):
        return [round(p[0], 3), round(p[2], 3), round(p[1], 3)]

    def add_b(a, b):
        return [a[0] + b[0], a[1] + b[1], a[2] + b[2]]

    bay_xs = b_info["bay_centers_x"]
    bay_front_y = b_info["bay_front_y"]
    laptop_local = b_info["office_laptop_loc"]

    footprint = {
        "schemaVersion": 3,
        "coordinateSystem": "Unity left-handed Y-up metres (+Z front facing apron/road; looking at bays from +Z: +X left Office/stairs, -X right Canopy/Silo; origin at workshop front center)",
        "overallFootprint": {
            "width_x_m": 47.6,
            "depth_z_m": 28.5,
            "max_height_y_m": 10.8,
            "boundsMin_unity": [-30.2, 0.0, -14.4],
            "boundsMax_unity": [17.4, 10.8, 14.1],
        },
        "placements": {
            "GarageBuilding": {"position_unity": to_unity(bldg_pos_b), "rotationY_deg": 0.0},
            "GarageBayDoors": [
                {"slot": f"Bay{i+1}", "position_unity": to_unity(add_b(bldg_pos_b, [bx, bay_front_y, 0.0])), "rotationY_deg": 0.0}
                for i, bx in enumerate(bay_xs)
            ],
            "FuelCanopy": {"position_unity": to_unity(canopy_pos_b), "rotationY_deg": 0.0},
            "FuelPumps": [
                {"slot": k, "position_unity": to_unity(add_b(canopy_pos_b, v)), "rotationY_deg": -90.0 if v[0] < 0 else 90.0}
                for k, v in c_info["pump_slots"].items()
            ],
            "DieselSilo": {"position_unity": to_unity(silo_pos_b), "rotationY_deg": 0.0},
            "HelipadDeck": {"position_unity": to_unity(heli_pos_b), "rotationY_deg": 0.0},
            "HeliPumpUnit": {
                "position_unity": to_unity(add_b(heli_pos_b, h_info["heli_pump_anchor"])),
                "rotationY_deg": 0.0,
            },
            "Windsock": {"position_unity": to_unity(add_b(bldg_pos_b, [9.2, -1.6, b_info["roof_deck_z"]])), "rotationY_deg": 0.0},
            "Beacons": [
                {"location": "BuildingRoofFrontLeft", "position_unity": to_unity(add_b(bldg_pos_b, [9.8, -0.4, 8.00]))},
                {"location": "BuildingRoofFrontRight", "position_unity": to_unity(add_b(bldg_pos_b, [-9.8, -0.4, 8.00]))},
                {"location": "BuildingRoofRearLeft", "position_unity": to_unity(add_b(bldg_pos_b, [9.8, -13.6, 8.00]))},
                {"location": "BuildingRoofRearRight", "position_unity": to_unity(add_b(bldg_pos_b, [-9.8, -13.6, 8.00]))},
                {"location": "DieselSiloTop", "position_unity": to_unity(add_b(silo_pos_b, [0.0, 0.0, 10.80]))},
            ],
            "Bollards": [
                {"location": "CanopyFrontLeft", "position_unity": to_unity(add_b(canopy_pos_b, [5.2, 7.1, 0.0]))},
                {"location": "CanopyFrontRight", "position_unity": to_unity(add_b(canopy_pos_b, [-5.2, 7.1, 0.0]))},
                {"location": "CanopyRearLeft", "position_unity": to_unity(add_b(canopy_pos_b, [5.2, -7.1, 0.0]))},
                {"location": "CanopyRearRight", "position_unity": to_unity(add_b(canopy_pos_b, [-5.2, -7.1, 0.0]))},
                {"location": "SiloGuardFront", "position_unity": to_unity(add_b(silo_pos_b, [3.1, 2.5, 0.0]))},
                {"location": "SiloGuardRear", "position_unity": to_unity(add_b(silo_pos_b, [3.1, -2.5, 0.0]))},
            ],
        },
        "truckEntryPoints": [
            {
                "id": f"Bay{i+1}_Entry",
                "type": "workshop_bay",
                "approach_unity": to_unity(add_b(bldg_pos_b, [bx, 5.5, 0.0])),
                "threshold_unity": to_unity(add_b(bldg_pos_b, [bx, bay_front_y, 0.0])),
                "park_unity": to_unity(add_b(bldg_pos_b, [bx, -7.0, 0.0])),
                "clearWidth_m": b_info["bay_clear_size"][0],
                "clearHeight_m": b_info["bay_clear_size"][2],
            }
            for i, bx in enumerate(bay_xs)
        ] + [
            {
                "id": f"FuelLane_{idx+1}",
                "type": "fuel_drive_through",
                "entryFront_unity": to_unity(add_b(canopy_pos_b, [lx, 8.5, 0.0])),
                "stopCenter_unity": to_unity(add_b(canopy_pos_b, [lx, 0.0, 0.0])),
                "exitRear_unity": to_unity(add_b(canopy_pos_b, [lx, -8.5, 0.0])),
                "clearWidth_m": 4.1,
                "clearHeight_m": 5.0,
            }
            for idx, lx in enumerate(c_info["lane_x"])
        ],
        "interactionPoints": {
            "officeLaptop": {
                "nodePath": "GarageBuilding/OfficeLaptop",
                "screenNodePath": "GarageBuilding/OfficeLaptop/LaptopScreen",
                "world_unity": to_unity(add_b(bldg_pos_b, laptop_local)),
                "playerStand_unity": to_unity(add_b(bldg_pos_b, [laptop_local[0], laptop_local[1] + 2.8, 0.0])),
                "radius_m": 2.4,
            },
            "fuelPumps": [
                {
                    "slot": k,
                    "nodePath": f"FuelCanopy/{k}",
                    "world_unity": to_unity(add_b(canopy_pos_b, v)),
                    "radius_m": 3.2,
                }
                for k, v in c_info["pump_slots"].items()
            ],
            "dieselSilo": {
                "gaugeNodePath": "DieselSilo/SiloGauge",
                "gaugeFillNodePath": "DieselSilo/SiloGauge/GaugeFill",
                "world_unity": to_unity(silo_pos_b),
                "radius_m": 4.2,
            },
            "heliPad": {
                "touchdown_unity": to_unity(add_b(heli_pos_b, [0.0, 0.0, h_info["deck_surface_z"]])),
                "landingDiameter_m": 9.8,
            },
            "heliPump": {
                "anchorNodePath": "HelipadDeck/HeliPumpAnchor",
                "world_unity": to_unity(add_b(heli_pos_b, h_info["heli_pump_anchor"])),
                "radius_m": 3.5,
            },
        },
        "partSizes": {
            name: {
                "size_m_xyz_unity": info["prep"]["size_m_xyz_unity"],
                "triangles_lod0": info["prep"]["final_triangles"],
                "triangles_lod1": info["prep"]["lod1_triangles"],
                "childNodes": info["prep"]["child_nodes"],
            }
            for name, info in results.items()
        },
    }
    fp_path = os.path.join(out_root, "GarageFootprint.json")
    with open(fp_path, "w") as f:
        json.dump(footprint, f, indent=2)
        f.write("\n")
    return fp_path


def main():
    args = parse_args()
    names = [x.strip() for x in args.only.split(",") if x.strip()] if args.only else list(TRIPO_META.keys())
    os.makedirs(args.out_root, exist_ok=True)
    results = {}
    for n in names:
        results[n] = process_asset(n, args.tripo_dir, args.redo_dir, args.out_root, args.tex_size)
    if len(results) == len(TRIPO_META):
        write_footprint_json(args.out_root, results)
    ensure_meta_tree(args.out_root)
    print("GARAGE_PREP_COMPLETE", len(results), "assets")


if __name__ == "__main__":
    main()
