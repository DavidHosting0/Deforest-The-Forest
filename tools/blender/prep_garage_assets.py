"""Blender 5.2 post-processing pipeline for the Garage (Werkstatt) 3D asset set.

Converts the 10 decompressed Tripo Smart Mesh GLBs into Unity-ready FBXs, LOD1 variants,
sharpened 2048px textures, emission maps, .asset.json provenance files, Unity .meta files,
and garage_footprint.json under Assets/_Project/Art/Models/Environment/Garage/.

Coordinate convention (matches existing Vehicles/ and Wood/ pipelines):
  Blender: Z-up, +Y forward (into bays / through lanes), -Y front (facing road), grounded at Z = 0.
  FBX export: axis_forward="-Z", axis_up="Y", bake_space_transform=True -> Unity (x, y, z) = (x_b, z_b, y_b).
  All geometry is flat-shaded (use_smooth = False) to match the low-poly forest palette.

Usage:
  /tmp/blender52/blender -b -P tools/blender/prep_garage_assets.py -- \
      --tripo-dir /tmp/garage_work/tripo_raw \
      --out-root Assets/_Project/Art/Models/Environment/Garage
"""
import argparse
import datetime
import hashlib
import json
import math
import os
import shutil
import sys
import uuid

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Vector

AUTHOR = "cursor-agent (garage-models-tripo)"
CREATED = "2026-12-04"

# Exact Tripo provenance for all 10 selected models
TRIPO_META = {
    "GarageBuilding": {
        "glb": "GarageBuilding.glb",
        "taskId": "01a2427e-24cc-73a0-8ed7-588c4abef181",
        "modelId": "01a2427f-af09-7b58-8b4c-eaa7d824e31c",
        "prompt": "Image-to-model from garage-building-reference building crop (low-poly flat-shaded 4-bay timber & steel workshop with left office, stairs, roof deck railings)",
        "target_tris": 12000,
        "lod1_tris": 4000,
        "emissive": True,
    },
    "GarageBayDoor": {
        "glb": "GarageBayDoor.glb",
        "taskId": "01a2427d-60b7-77ee-991b-d6d92df67eed",
        "modelId": "01a2427e-ecd2-7bf9-9629-e8aa0cbad463",
        "prompt": "Low-poly stylized industrial roller garage bay door with dark slate ribbed slats, yellow-black hazard stripe bottom edge, steel side guide rails and top roller housing",
        "target_tris": 4200,
        "lod1_tris": 1400,
        "emissive": False,
    },
    "FuelCanopy": {
        "glb": "FuelCanopy_v2.glb",
        "taskId": "01a24282-d6e7-79b6-83bf-67fa8f8003e5",
        "modelId": "01a24284-e27e-708c-8da7-731f6c58417d",
        "prompt": "Low-poly stylized empty 2-lane truck diesel fuel station canopy structure, orange wood and dark steel roof fascia, yellow-black hazard edge, 4 steel pillars on concrete islands, overhead pipes, no pumps",
        "target_tris": 9500,
        "lod1_tris": 3200,
        "emissive": False,
    },
    "FuelPump": {
        "glb": "FuelPump.glb",
        "taskId": "01a2427d-64b4-745b-a740-a24cbb77e1bd",
        "modelId": "01a2427e-e531-7388-9de8-e2673a0300d1",
        "prompt": "Low-poly stylized industrial diesel truck fuel dispenser pump, orange steel body, glowing cyan digital display screen, black hose and nozzle on side, hazard stripe base",
        "target_tris": 4200,
        "lod1_tris": 1400,
        "emissive": True,
    },
    "DieselSilo": {
        "glb": "DieselSilo_v2.glb",
        "taskId": "01a24282-d106-73a9-82c5-ea7fa0be31c2",
        "modelId": "01a24283-cf0f-732b-b826-64f10032a8f7",
        "prompt": "Low-poly stylized vertical cylindrical industrial diesel storage silo tank on steel legs, dark steel body with orange warning band, exterior vertical side ladder, front gauge strip and pipe manifold",
        "target_tris": 8200,
        "lod1_tris": 2700,
        "emissive": True,
    },
    "HelipadDeck": {
        "glb": "HelipadDeck.glb",
        "taskId": "01a2427f-1ecf-7cd1-9b05-ea84fd3817d",
        "modelId": "01a24280-6a86-7177-9a6c-74090ff1d7bc",
        "prompt": "Low-poly stylized rooftop helipad landing deck platform with crisp white circle and H marking, dark asphalt surface, yellow-black hazard rim, steel perimeter safety railings",
        "target_tris": 7000,
        "lod1_tris": 2400,
        "emissive": False,
    },
    "HeliPumpUnit": {
        "glb": "HeliPumpUnit.glb",
        "taskId": "01a2427d-66c1-77ff-af87-8f2fdc3054f5",
        "modelId": "01a2427e-9c68-799a-801e-bcb2f2c31f21",
        "prompt": "Low-poly stylized compact rooftop helicopter refueling skid unit with circular black hose reel drum, red refueling nozzle, dark steel frame, orange accent panel, hazard base",
        "target_tris": 4600,
        "lod1_tris": 1500,
        "emissive": False,
    },
    "Windsock": {
        "glb": "Windsock.glb",
        "taskId": "01a2427f-39b1-7bb6-a515-fdda9500ed71",
        "modelId": "01a24280-587f-7cb5-910b-f54dab849470",
        "prompt": "Low-poly stylized airfield windsock on dark steel mast pole with swivel arm and horizontal orange-red and white striped fabric cone",
        "target_tris": 2400,
        "lod1_tris": 850,
        "emissive": False,
    },
    "Beacon": {
        "glb": "Beacon.glb",
        "taskId": "01a2427f-3de3-7f22-9b70-ae0f16239574",
        "modelId": "01a24280-f500-77c3-bcdb-b12fd2c653d8",
        "prompt": "Low-poly stylized rooftop aviation red warning beacon light with dark steel mounting flange, protective wire cage, and glowing red glass dome",
        "target_tris": 2400,
        "lod1_tris": 850,
        "emissive": True,
    },
    "Bollard": {
        "glb": "Bollard.glb",
        "taskId": "01a2427f-3ff8-7f22-9d54-e6aa4b14f98f",
        "modelId": "01a24280-d861-7ccf-a250-61113b8aa039",
        "prompt": "Low-poly stylized industrial protective safety bollard post with yellow and black hazard stripes on square bolted dark steel base",
        "target_tris": 1800,
        "lod1_tris": 600,
        "emissive": False,
    },
}


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--tripo-dir", default="/tmp/garage_work/tripo_raw")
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


def sharpen_albedo(arr):
    """Crisp up Tripo de-lit texture so low-poly panels & hazard stripes pop from forest distance."""
    r = max(2, arr.shape[1] // 256)
    blur = arr
    for _ in range(2):
        blur = _box_blur(_box_blur(blur, r, 0), r, 1)
    mean = arr.mean(axis=(0, 1), keepdims=True)
    out = arr + 1.15 * (arr - blur)
    out = mean + (out - mean) * 1.12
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
        elif asset_name == "GarageBuilding":
            # Soft cyan-blue glow on office windows
            mask = (b > 0.48) & (g > 0.38) & (r < 0.42)
            em[mask] = rgb_arr[mask] * 0.45
        em_path = os.path.join(tex_dir, f"{asset_name}_emission.png")
        save_rgb_png(np.clip(em, 0.0, 1.0), em_path, f"{asset_name}_em")
    return bc_path, bc_img, em_path


# --------------------------------------------------------------------------- mesh / material helpers

def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def load_glb_welded(path):
    clear_scene()
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No mesh in {path}")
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
    src_img = next((i for i in bpy.data.images if i.name.startswith("Color_") and i.size[0] > 0), None)
    if src_img is None:
        for m in obj.data.materials:
            if m and m.use_nodes:
                for n in m.node_tree.nodes:
                    if n.type == "TEX_IMAGE" and n.image:
                        src_img = n.image
                        break
    if src_img is None:
        raise RuntimeError(f"No base color texture in {path}")
    return obj, src_img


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


def decimate_obj(obj, target_tris):
    bpy.context.view_layer.objects.active = obj
    # Pre-merge tiny near-duplicate vertices that block collapse decimation on dense Tripo meshes
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=5e-4)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    for _ in range(5):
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
    # Fill any None axis using uniform average of specified axes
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

    # Duplicate selected faces into child bmesh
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
            if uv_src and uv_dst:
                for l_src, l_dst in zip(f.loops, nf.loops):
                    l_dst[uv_dst].uv = l_src[uv_src].uv
        except ValueError:
            pass

    # Delete moved faces from parent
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


def bool_diff(obj, cutter_obj):
    bpy.context.view_layer.objects.active = obj
    mod = obj.modifiers.new("bool_cut", "BOOLEAN")
    mod.operation = "DIFFERENCE"
    mod.solver = "EXACT" if hasattr(mod, "solver") else "FLOAT"
    mod.object = cutter_obj
    try:
        bpy.ops.object.modifier_apply(modifier="bool_cut")
    except Exception:
        # Fallback without solver override
        obj.modifiers.remove(mod)
        mod = obj.modifiers.new("bool_cut", "BOOLEAN")
        mod.operation = "DIFFERENCE"
        mod.object = cutter_obj
        bpy.ops.object.modifier_apply(modifier="bool_cut")
    bpy.data.objects.remove(cutter_obj, do_unlink=True)
    flat_shade(obj.data)


# --------------------------------------------------------------------------- per-asset builders

def build_garage_building(obj, bc_img, bc_path, em_path):
    """4-bay workshop + left stairs + left glass office with OfficeLaptop/LaptopScreen + flat roof deck."""
    main_mat = make_textured_mat("Mat_GarageBuilding", bc_path, em_path, em_strength=0.65)
    assign_mat(obj, main_mat)

    # Rotate -94 deg Z so front bay wall runs dead parallel to X-axis; scale to 29.0m W x 14.8m D x 11.5m pre-trim H
    transform_center_ground(obj, -94.0, (29.0, 14.8, 11.5))

    # 1. Cleanly remove ALL jagged Tripo roof elements above roof_z (6.80) across the workshop wing (X > -8.4)
    #    and any stray spires above 8.45 on the left stair/office wing, then replace roof rim with crisp steel railings.
    roof_z = 6.80
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    to_del = [
        f for f in bm.faces
        if (f.calc_center_median().z > roof_z + 0.04 and f.calc_center_median().x > -8.4)
        or f.calc_center_median().z > 8.45
    ]
    if to_del:
        bmesh.ops.delete(bm, geom=to_del, context="FACES")
    bm.normal_update()
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()

    # 2. Carve 4 clean open bays into the front wall (-Y) centered cleanly within the workshop facade
    #    Bay pitch = 4.80m -> centers at -6.20, -1.40, +3.40, +8.20 (clear opening 4.45m W x 5.70m H)
    bay_xs = [-6.20, -1.40, 3.40, 8.20]
    bay_w, bay_h, bay_depth = 4.45, 5.70, 10.60
    bay_front_y = -4.25
    steel_mat = make_solid_mat("Mat_GarageSteelDark", (0.14, 0.16, 0.19, 1.0), roughness=0.72, metallic=0.35)
    concrete_mat = make_solid_mat("Mat_GarageConcrete", (0.28, 0.29, 0.31, 1.0), roughness=0.92, metallic=0.0)
    orange_mat = make_solid_mat("Mat_GarageWoodOrange", (0.78, 0.36, 0.10, 1.0), roughness=0.82, metallic=0.05)

    for bx in bay_xs:
        cutter = make_box_mesh(
            "BayCutter",
            (bay_w, bay_depth, bay_h),
            steel_mat,
            center=(bx, bay_front_y + bay_depth * 0.5 - 1.2, bay_h * 0.5 + 0.04),
        )
        bool_diff(obj, cutter)

    # Also carve clean ground-floor office window pocket so OfficeLaptop is visible inside left office
    office_cut = make_box_mesh("OfficeCut", (3.8, 3.6, 2.5), steel_mat, center=(-11.4, -4.6, 1.45))
    bool_diff(obj, office_cut)

    decimate_obj(obj, TRIPO_META["GarageBuilding"]["target_tris"])

    # 3. Add crisp flat roof deck slab + perimeter safety railings + bay interior floor/walls/frames + office desk/glass
    extras = []
    # Flat roof deck slab + crisp orange roof fascia edge across workshop roof
    rx_min, rx_max, ry_min, ry_max = -8.4, 12.2, -5.6, 6.4
    rcx, rcy = 0.5 * (rx_min + rx_max), 0.5 * (ry_min + ry_max)
    rw, rd = rx_max - rx_min, ry_max - ry_min
    extras.append(make_box_mesh("RoofDeckSlab", (rw, rd, 0.24), concrete_mat, center=(rcx, rcy, roof_z - 0.12)))
    extras.append(make_box_mesh("RoofFasciaFront", (rw + 0.2, 0.28, 0.42), orange_mat, center=(rcx, ry_min - 0.05, roof_z - 0.14)))
    extras.append(make_box_mesh("RoofFasciaRight", (0.28, rd + 0.2, 0.42), orange_mat, center=(rx_max + 0.05, rcy, roof_z - 0.14)))

    # Clean perimeter safety railings on roof deck (top at Z = roof_z + 1.15 = 7.95m)
    rail_h = 1.15
    for y_rail in (ry_min + 0.12, ry_max - 0.12):
        extras.append(make_box_mesh(f"RoofRailTop_{y_rail:.1f}", (rw, 0.08, 0.08), steel_mat, center=(rcx, y_rail, roof_z + rail_h)))
        extras.append(make_box_mesh(f"RoofRailMid_{y_rail:.1f}", (rw, 0.06, 0.06), steel_mat, center=(rcx, y_rail, roof_z + rail_h * 0.52)))
        for px in np.linspace(rx_min + 0.2, rx_max - 0.2, 10):
            extras.append(make_box_mesh("RoofPost", (0.08, 0.08, rail_h), steel_mat, center=(float(px), y_rail, roof_z + rail_h * 0.5)))
    for x_rail in (rx_max - 0.12,):
        extras.append(make_box_mesh("RoofRailTopR", (0.08, rd, 0.08), steel_mat, center=(x_rail, rcy, roof_z + rail_h)))
        extras.append(make_box_mesh("RoofRailMidR", (0.06, rd, 0.06), steel_mat, center=(x_rail, rcy, roof_z + rail_h * 0.52)))
        for py in np.linspace(ry_min + 0.2, ry_max - 0.2, 6):
            extras.append(make_box_mesh("RoofPostR", (0.08, 0.08, rail_h), steel_mat, center=(x_rail, float(py), roof_z + rail_h * 0.5)))

    # Right end workshop corner wall closing Bay 4 cleanly
    extras.append(make_box_mesh("BayRightCornerWall", (1.6, 10.6, roof_z), orange_mat, center=(11.35, 1.05, roof_z * 0.5)))

    # Workshop concrete floor slab inside bays
    extras.append(make_box_mesh("BayFloorSlab", (20.4, 10.2, 0.12), concrete_mat, center=(1.0, 1.3, 0.06)))
    # Workshop dark steel rear interior wall & ceiling liner behind bays
    extras.append(make_box_mesh("BayBackWall", (20.4, 0.25, 5.9), steel_mat, center=(1.0, 6.25, 2.95)))
    extras.append(make_box_mesh("BayCeiling", (20.4, 10.2, 0.20), steel_mat, center=(1.0, 1.3, 5.85)))
    # Dark steel portal jambs + lintels framing each of the 4 bay openings cleanly
    for i, bx in enumerate(bay_xs):
        extras.append(make_box_mesh(f"BayLintel_{i+1}", (bay_w + 0.34, 0.38, 0.28), orange_mat, center=(bx, bay_front_y, bay_h + 0.14)))
        extras.append(make_box_mesh(f"BayJambL_{i+1}", (0.20, 0.38, bay_h), steel_mat, center=(bx - bay_w * 0.5 - 0.08, bay_front_y, bay_h * 0.5)))
        extras.append(make_box_mesh(f"BayJambR_{i+1}", (0.20, 0.38, bay_h), steel_mat, center=(bx + bay_w * 0.5 + 0.08, bay_front_y, bay_h * 0.5)))

    # Office interior floor, desk, chair & tinted glass storefront pane
    extras.append(make_box_mesh("OfficeFloor", (4.0, 4.0, 0.12), concrete_mat, center=(-11.4, -4.3, 0.06)))
    extras.append(make_box_mesh("OfficeDeskTop", (1.9, 0.90, 0.08), orange_mat, center=(-11.4, -4.7, 0.78)))
    extras.append(make_box_mesh("OfficeDeskLegL", (0.10, 0.78, 0.74), steel_mat, center=(-12.25, -4.7, 0.37)))
    extras.append(make_box_mesh("OfficeDeskLegR", (0.10, 0.78, 0.74), steel_mat, center=(-10.55, -4.7, 0.37)))
    glass_mat = make_solid_mat("Mat_OfficeGlass", (0.18, 0.42, 0.58, 0.35), roughness=0.15, metallic=0.1, alpha=0.35)
    extras.append(make_box_mesh("OfficeWindowGlass", (3.6, 0.06, 2.3), glass_mat, center=(-11.4, -6.15, 1.45)))

    # Join static architectural extras onto GarageBuilding root
    bpy.ops.object.select_all(action="DESELECT")
    for e in extras:
        e.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.join()
    flat_shade(obj.data)

    # 4. Required child Empty nodes: Bay1..Bay4 at bay center floor (Z=0)
    for i, bx in enumerate(bay_xs):
        add_empty(f"Bay{i+1}", obj, (bx, 1.2, 0.0))

    # 5. Required child Mesh nodes: OfficeLaptop -> LaptopScreen on the office desk
    laptop_mat = make_solid_mat("Mat_LaptopBody", (0.15, 0.17, 0.20, 1.0), roughness=0.45, metallic=0.4)
    screen_mat = make_solid_mat(
        "Mat_LaptopScreen", (0.15, 0.85, 0.98, 1.0), roughness=0.2,
        em_rgba=(0.15, 0.88, 1.0, 1.0), em_strength=2.5,
    )
    laptop = make_box_mesh("OfficeLaptop", (0.48, 0.34, 0.03), laptop_mat, center=(0, 0, 0.015))
    laptop.location = (-11.4, -4.7, 0.82)
    laptop.parent = obj

    screen = make_box_mesh("LaptopScreen", (0.46, 0.025, 0.30), screen_mat, center=(0, 0, 0.15))
    screen.location = (0.0, 0.15, 0.025)
    screen.rotation_euler = Euler((math.radians(-18.0), 0.0, 0.0), "XYZ")
    screen.parent = laptop

    return {
        "bay_centers_x": bay_xs,
        "bay_front_y": bay_front_y,
        "bay_clear_size": [bay_w, bay_depth, bay_h],
        "roof_deck_z": roof_z,
        "office_laptop_loc": [-11.4, -4.7, 0.82],
    }


def build_garage_bay_door(obj, bc_img, bc_path, em_path):
    """4.80m W x 0.55m D x 5.90m H roller door with animated DoorPanel child."""
    mat = make_textured_mat("Mat_GarageBayDoor", bc_path)
    assign_mat(obj, mat)

    transform_center_ground(obj, -90.0, (4.80, 2.0, 5.90))
    # Strip protruding floor ramp apron outside main frame depth
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    co = get_co(obj.data)
    y_med = float(np.median(co[:, 1]))
    # Keep within +-0.45m of door plane
    bm.faces.ensure_lookup_table()
    bad = [f for f in bm.faces if abs(f.calc_center_median().y - y_med) > 0.45]
    if bad and len(bad) < len(bm.faces) * 0.5:
        bmesh.ops.delete(bm, geom=bad, context="FACES")
    bm.normal_update()
    bm.to_mesh(obj.data)
    bm.free()
    # Re-center & scale to crisp 4.80m x 0.55m x 5.90m
    transform_center_ground(obj, 0.0, (4.80, 0.55, 5.90))
    decimate_obj(obj, TRIPO_META["GarageBayDoor"]["target_tris"])

    # Separate inner shutter panel (|x| <= 2.16, z <= 5.38) into DoorPanel with pivot at (0, 0, 0)
    panel = separate_faces_by_mask(
        obj,
        "DoorPanel",
        lambda f: abs(f.calc_center_median().x) <= 2.16 and f.calc_center_median().z <= 5.38,
        pivot_world=(0.0, 0.0, 0.0),
    )
    if panel is None:
        # Fallback clean shutter slab if threshold yielded none
        panel_mat = make_solid_mat("Mat_BayDoorPanel", (0.20, 0.22, 0.26, 1.0), roughness=0.75, metallic=0.3)
        panel = make_box_mesh("DoorPanel", (4.35, 0.14, 5.35), panel_mat, center=(0, 0, 2.68))
        panel.parent = obj

    return {"door_size": [4.80, 0.55, 5.90], "panel_travel_z": 5.35}


def build_fuel_canopy(obj, bc_img, bc_path, em_path):
    """2-lane canopy (11.2m W x 13.5m D x 5.6m H) with PumpSlot_1..4 + silo pipe stubs."""
    mat = make_textured_mat("Mat_FuelCanopy", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (11.2, 13.5, 5.60))
    decimate_obj(obj, TRIPO_META["FuelCanopy"]["target_tris"])

    # Measure island X centers from pillar positions (Z in [1.0, 3.0])
    co = get_co(obj.data)
    pm = (co[:, 2] > 1.0) & (co[:, 2] < 3.0)
    lx = float(np.median(co[pm & (co[:, 0] < -0.5), 0]))
    rx = float(np.median(co[pm & (co[:, 0] > 0.5), 0]))

    # Add overhead steel fuel supply pipe manifold stub extending out +Y rear toward DieselSilo
    steel_mat = make_solid_mat("Mat_CanopyPipeSteel", (0.22, 0.24, 0.27, 1.0), roughness=0.6, metallic=0.5)
    pipe = make_cyl_mesh("CanopyFeedPipe", 0.14, 2.4, "Y", steel_mat, segs=10, center=(3.3, 6.2, 4.75))
    bpy.ops.object.select_all(action="DESELECT")
    pipe.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.join()
    flat_shade(obj.data)

    # 4 pump slots on the left & right concrete islands (2 per lane)
    island_top_z = 0.24
    slots = {
        "PumpSlot_1": (lx - 0.10, -1.5, island_top_z),
        "PumpSlot_2": (lx - 0.10, 1.5, island_top_z),
        "PumpSlot_3": (rx + 0.10, -1.5, island_top_z),
        "PumpSlot_4": (rx + 0.10, 1.5, island_top_z),
    }
    for sname, sloc in slots.items():
        add_empty(sname, obj, sloc)

    return {"canopy_size": [11.2, 13.5, 5.60], "pump_slots": {k: list(v) for k, v in slots.items()}, "lane_x": [round(0.5*(lx+rx)-1.65, 2), round(0.5*(lx+rx)+1.65, 2)]}


def build_fuel_pump(obj, bc_img, bc_path, em_path):
    """1.20m W x 0.62m D x 2.10m H dispenser with Display and Nozzle child nodes."""
    mat = make_textured_mat("Mat_FuelPump", bc_path, em_path, em_strength=1.8)
    assign_mat(obj, mat)
    transform_center_ground(obj, -90.0, (1.20, 0.62, 2.10))
    decimate_obj(obj, TRIPO_META["FuelPump"]["target_tris"])

    # Identify Display (bright cyan faces on upper/mid body) and Nozzle (protruding right-side hose/nozzle x > 0.34)
    fcols = sample_face_colors(obj, bc_img)
    obj.data.polygons.foreach_set("material_index", [0] * len(obj.data.polygons))

    cyan_indices = set(np.where((fcols[:, 2] > 0.50) & (fcols[:, 1] > 0.48) & (fcols[:, 0] < 0.42))[0].tolist())
    disp_mat = make_textured_mat("Mat_FuelPumpDisplay", bc_path, em_path, em_strength=2.4)
    disp = separate_faces_by_mask(
        obj,
        "Display",
        lambda f: f.index in cyan_indices or (abs(f.calc_center_median().x) < 0.28 and 1.12 < f.calc_center_median().z < 1.62 and f.calc_center_median().y < -0.15),
        pivot_world=(0.0, -0.22, 1.38),
        child_mat=disp_mat,
    )

    nozzle = separate_faces_by_mask(
        obj,
        "Nozzle",
        lambda f: f.calc_center_median().x > 0.34 and f.calc_center_median().z > 0.35,
        pivot_world=(0.45, 0.0, 1.22),
    )
    if disp is None:
        dmat = make_solid_mat("Mat_PumpDispFallback", (0.12, 0.85, 0.95, 1.0), em_rgba=(0.12, 0.85, 0.95, 1.0), em_strength=2.2)
        disp = make_box_mesh("Display", (0.40, 0.04, 0.28), dmat, center=(0, 0, 0))
        disp.location = (0.0, -0.24, 1.38)
        disp.parent = obj
    if nozzle is None:
        nmat = make_solid_mat("Mat_PumpNozzleFallback", (0.85, 0.22, 0.10, 1.0))
        nozzle = make_box_mesh("Nozzle", (0.14, 0.24, 0.32), nmat, center=(0, 0, 0))
        nozzle.location = (0.48, 0.0, 1.22)
        nozzle.parent = obj

    return {"pump_size": [1.20, 0.62, 2.10]}


def build_diesel_silo(obj, bc_img, bc_path, em_path):
    """5.0m diameter x 10.0m tall silo with bottom-pivoted SiloGauge child node + pipe manifold."""
    mat = make_textured_mat("Mat_DieselSilo", bc_path, em_path, em_strength=1.5)
    assign_mat(obj, mat)
    # Rotate -95.7 deg so front cyan gauge strip faces -Y (front) and ladder sits cleanly on side
    transform_center_ground(obj, -95.7, (5.00, 5.00, 10.00))
    decimate_obj(obj, TRIPO_META["DieselSilo"]["target_tris"])

    # Find exact gauge strip front position on -Y side
    co = get_co(obj.data)
    front_y = float(np.percentile(co[(np.abs(co[:, 0]) < 0.6) & (co[:, 2] > 2.5) & (co[:, 2] < 8.0), 1], 3))

    # Add clean pipe flange stubs on -Y/-X side (connecting straight into FuelCanopy rear feed pipe)
    steel_mat = make_solid_mat("Mat_SiloPipeSteel", (0.20, 0.22, 0.25, 1.0), roughness=0.6, metallic=0.5)
    p1 = make_cyl_mesh("SiloOutPipeLower", 0.16, 1.6, "X", steel_mat, segs=10, center=(-2.2, 0.0, 1.1))
    p2 = make_cyl_mesh("SiloOutPipeUpper", 0.14, 1.8, "Y", steel_mat, segs=10, center=(0.0, -2.1, 4.75))
    bpy.ops.object.select_all(action="DESELECT")
    p1.select_set(True)
    p2.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.join()
    flat_shade(obj.data)

    # Bottom-pivoted SiloGauge bar (Z from 0 to 5.4m in local space, placed at z=2.3m -> spans 2.3..7.7m)
    gauge_mat = make_solid_mat(
        "Mat_SiloGaugeGlow", (0.12, 0.92, 0.72, 1.0), roughness=0.25,
        em_rgba=(0.12, 0.95, 0.75, 1.0), em_strength=2.5,
    )
    gauge = make_box_mesh("SiloGauge", (0.30, 0.14, 5.20), gauge_mat, center=(0.0, 0.0, 2.60))
    gauge.location = (0.0, front_y - 0.08, 2.35)
    gauge.parent = obj

    return {"silo_size": [5.00, 5.00, 10.00], "gauge_pivot_loc": [0.0, round(front_y - 0.08, 3), 2.35]}


def build_helipad_deck(obj, bc_img, bc_path, em_path):
    """12.2m x 12.2m x 1.35m helipad deck with HeliPumpAnchor Empty node."""
    mat = make_textured_mat("Mat_HelipadDeck", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (12.2, 12.2, 1.35))
    decimate_obj(obj, TRIPO_META["HelipadDeck"]["target_tris"])

    # Measure flat landing deck top surface near center
    co = get_co(obj.data)
    cm = (np.abs(co[:, 0]) < 2.5) & (np.abs(co[:, 1]) < 2.5)
    deck_z = float(np.percentile(co[cm, 2], 95))
    add_empty("HeliPumpAnchor", obj, (-4.65, -4.60, deck_z))
    return {"helipad_size": [12.2, 12.2, 1.35], "deck_surface_z": round(deck_z, 3), "heli_pump_anchor": [-4.65, -4.60, round(deck_z, 3)]}


def build_heli_pump_unit(obj, bc_img, bc_path, em_path):
    """1.35m x 1.45m x 1.65m helicopter fuel skid with HoseReel and HoseNozzle child nodes."""
    mat = make_textured_mat("Mat_HeliPumpUnit", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (1.35, 1.45, 1.65))
    decimate_obj(obj, TRIPO_META["HeliPumpUnit"]["target_tris"])

    fcols = sample_face_colors(obj, bc_img)
    red_indices = set(np.where((fcols[:, 0] > 0.45) & (fcols[:, 1] < 0.28) & (fcols[:, 2] < 0.25))[0].tolist())
    nozzle = separate_faces_by_mask(
        obj,
        "HoseNozzle",
        lambda f: f.index in red_indices and f.calc_center_median().z > 0.45,
        pivot_world=(0.35, -0.35, 1.05),
    )

    # Separate upper circular hose reel drum (Z in [0.55, 1.48], |X| < 0.38)
    reel = separate_faces_by_mask(
        obj,
        "HoseReel",
        lambda f: 0.55 < f.calc_center_median().z < 1.48 and abs(f.calc_center_median().x) < 0.36 and f.calc_center_median().y > -0.35,
        pivot_world=(0.0, 0.05, 1.02),
    )
    if reel is None:
        rmat = make_solid_mat("Mat_HeliHoseReel", (0.12, 0.12, 0.13, 1.0), roughness=0.8)
        reel = make_cyl_mesh("HoseReel", 0.34, 0.46, "X", rmat, segs=14, center=(0, 0, 0))
        reel.location = (0.0, 0.05, 1.02)
        reel.parent = obj
    if nozzle is None:
        nmat = make_solid_mat("Mat_HeliNozzle", (0.85, 0.16, 0.12, 1.0), roughness=0.5)
        nozzle = make_box_mesh("HoseNozzle", (0.14, 0.28, 0.22), nmat, center=(0, 0, 0))
        nozzle.location = (0.42, -0.35, 1.05)
        nozzle.parent = obj

    return {"heli_pump_size": [1.35, 1.45, 1.65]}


def build_windsock(obj, bc_img, bc_path, em_path):
    """3.80m tall windsock mast grounded at (0,0,0) with swivel-pivoted Sock child node."""
    mat = make_textured_mat("Mat_Windsock", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (None, None, 3.80))
    decimate_obj(obj, TRIPO_META["Windsock"]["target_tris"])

    # Recenter X, Y on the mast base (vertices with Z < 2.2) so mast stands cleanly at (0, 0, 0)
    co = get_co(obj.data)
    mast = co[co[:, 2] < 2.2]
    mx_mast, my_mast = float(np.median(mast[:, 0])), float(np.median(mast[:, 1]))
    co[:, 0] -= mx_mast
    co[:, 1] -= my_mast
    set_co(obj.data, co)

    # Sock is the horizontal cone extending +Y past y = 0.22 at z > 2.4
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
    """0.42m x 0.42m x 0.55m red aviation beacon with emissive Lamp child node."""
    mat = make_textured_mat("Mat_Beacon", bc_path, em_path, em_strength=0.35)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (None, None, 0.55))
    decimate_obj(obj, TRIPO_META["Beacon"]["target_tris"])

    fcols = sample_face_colors(obj, bc_img)
    red_indices = set(np.where((fcols[:, 0] > 0.44) & (fcols[:, 1] < 0.26) & (fcols[:, 2] < 0.26))[0].tolist())
    lamp_mat = make_textured_mat("Mat_BeaconLamp", bc_path, em_path, em_strength=3.5)

    lamp = separate_faces_by_mask(
        obj,
        "Lamp",
        lambda f: (f.index in red_indices or (math.hypot(f.calc_center_median().x, f.calc_center_median().y) < 0.145 and 0.14 < f.calc_center_median().z < 0.46)),
        pivot_world=(0.0, 0.0, 0.28),
        child_mat=lamp_mat,
    )
    if lamp is None:
        lmat = make_solid_mat("Mat_BeaconLampFallback", (0.95, 0.08, 0.08, 1.0), em_rgba=(1.0, 0.08, 0.06, 1.0), em_strength=3.5)
        lamp = make_cyl_mesh("Lamp", 0.12, 0.24, "Z", lmat, segs=12, center=(0, 0, 0))
        lamp.location = (0.0, 0.0, 0.28)
        lamp.parent = obj

    return {"beacon_size": [0.45, 0.46, 0.55]}


def build_bollard(obj, bc_img, bc_path, em_path):
    """0.48m x 0.48m x 1.05m hazard safety bollard."""
    mat = make_textured_mat("Mat_Bollard", bc_path)
    assign_mat(obj, mat)
    transform_center_ground(obj, 0.0, (0.48, 0.48, 1.05))
    decimate_obj(obj, TRIPO_META["Bollard"]["target_tris"])
    return {"bollard_size": [0.48, 0.48, 1.05]}


BUILDERS = {
    "GarageBuilding": build_garage_building,
    "GarageBayDoor": build_garage_bay_door,
    "FuelCanopy": build_fuel_canopy,
    "FuelPump": build_fuel_pump,
    "DieselSilo": build_diesel_silo,
    "HelipadDeck": build_helipad_deck,
    "HeliPumpUnit": build_heli_pump_unit,
    "Windsock": build_windsock,
    "Beacon": build_beacon,
    "Bollard": build_bollard,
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
    """Write deterministic non-existing .meta files for out_root and every file/subfolder under it."""
    # Ensure out_root.meta itself exists
    parent_meta = out_root.rstrip("/\\") + ".meta"
    if not os.path.exists(parent_meta):
        with open(parent_meta, "w") as f:
            f.write(meta_folder(deterministic_guid(out_root)))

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
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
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


def process_asset(asset_name, tripo_dir, out_root, tex_size):
    meta = TRIPO_META[asset_name]
    glb_src = os.path.join(tripo_dir, meta["glb"])
    folder = os.path.join(out_root, asset_name)
    tex_dir = os.path.join(folder, "Textures")
    var_dir = os.path.join(folder, "Variants")
    src_dir = os.path.join(folder, "Source")
    os.makedirs(tex_dir, exist_ok=True)
    os.makedirs(var_dir, exist_ok=True)
    os.makedirs(src_dir, exist_ok=True)

    obj, src_img = load_glb_welded(glb_src)
    obj.name = asset_name
    obj.data.name = asset_name
    src_tris = tri_count(obj)

    bc_path, bc_img, em_path = build_asset_textures(src_img, asset_name, tex_dir, tex_size)
    extra_meta = BUILDERS[asset_name](obj, bc_img, bc_path, em_path)

    bpy.context.view_layer.update()
    lod0_tris = hierarchy_tris(obj)
    mn, mx = hierarchy_bounds_blender(obj)
    size_b = (mx - mn).tolist()

    fbx_path = os.path.join(folder, f"{asset_name}.fbx")
    export_fbx_hierarchy(obj, fbx_path)

    # Build LOD1 by decimating all child meshes proportionally while keeping node names intact
    total_cur = max(1, lod0_tris)
    ratio = meta["lod1_tris"] / total_cur
    for o in [obj] + list(obj.children_recursive):
        if o.type == "MESH":
            ct = tri_count(o)
            if ct > 80:
                decimate_obj(o, max(24, int(round(ct * ratio))))
            else:
                flat_shade(o.data)
    lod1_tris = hierarchy_tris(obj)
    lod1_path = os.path.join(var_dir, f"{asset_name}_LOD1.fbx")
    export_fbx_hierarchy(obj, lod1_path)

    # Copy decompressed Source GLB
    shutil.copyfile(glb_src, os.path.join(src_dir, f"{asset_name}.glb"))

    child_nodes = [c.name for c in obj.children_recursive]
    prov = {
        "assetName": asset_name,
        "source": "tripo",
        "tripo": {
            "taskId": meta["taskId"],
            "modelId": meta["modelId"],
            "prompt": meta["prompt"],
            "model_version": "Nexus-v2.0-20260801",
            "family": "smart_mesh",
            "texture_quality": "detailed",
            "delight": True,
            "pbr": True,
            "quad": False,
        },
        "author": AUTHOR,
        "created": CREATED,
        "license": "Project Generated",
        "notes": f"Post-processed by tools/blender/prep_garage_assets.py: flat low-poly, {lod0_tris} tris (LOD1 {lod1_tris} tris), Unity-oriented.",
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
    """Write garage_footprint.json with overall ~40x18m complex layout, entries, interaction points & part sizes."""
    b_info = results["GarageBuilding"]["prep"]["details"]
    c_info = results["FuelCanopy"]["prep"]["details"]
    h_info = results["HelipadDeck"]["prep"]["details"]

    # World placement of every part relative to complex center (0, 0, 0)
    # Blender: X left->right, Y front(-)->back(+), Z up
    # Unity:   X left->right, Y up, Z front(-)->back(+)
    bldg_pos_b = [-6.0, 0.0, 0.0]         # spans X=[-20.5, +8.5] (29.0m)
    canopy_pos_b = [14.2, -1.8, 0.0]      # spans X=[+8.6, +19.8], Y=[-8.55, +4.95] (11.2m x 13.5m)
    silo_pos_b = [17.5, 6.6, 0.0]         # 5m dia silo right-rear behind canopy -> total 40m x 18m
    heli_pos_b = [bldg_pos_b[0] + 1.9, 0.4, b_info["roof_deck_z"]]  # centered on flat workshop roof deck

    def to_unity(p):
        return [round(p[0], 3), round(p[2], 3), round(p[1], 3)]

    def add_b(a, b):
        return [a[0] + b[0], a[1] + b[1], a[2] + b[2]]

    bay_xs = b_info["bay_centers_x"]
    bay_front_y = b_info["bay_front_y"]
    laptop_local = b_info["office_laptop_loc"]

    footprint = {
        "schemaVersion": 1,
        "coordinateSystem": "Unity left-handed Y-up metres (complex centered at origin, front road faces -Z, drive-in toward +Z)",
        "overallFootprint": {
            "width_x_m": 40.5,
            "depth_z_m": 18.0,
            "max_height_y_m": 10.0,
            "boundsMin_unity": [-20.5, 0.0, -8.9],
            "boundsMax_unity": [20.0, 10.0, 9.1],
        },
        "placements": {
            "GarageBuilding": {"position_unity": to_unity(bldg_pos_b), "rotationY_deg": 0.0},
            "GarageBayDoors": [
                {"slot": f"Bay{i+1}", "position_unity": to_unity(add_b(bldg_pos_b, [bx, bay_front_y, 0.0])), "rotationY_deg": 0.0}
                for i, bx in enumerate(bay_xs)
            ],
            "FuelCanopy": {"position_unity": to_unity(canopy_pos_b), "rotationY_deg": 0.0},
            "FuelPumps": [
                {"slot": k, "position_unity": to_unity(add_b(canopy_pos_b, v)), "rotationY_deg": 90.0 if v[0] < 0 else -90.0}
                for k, v in c_info["pump_slots"].items()
            ],
            "DieselSilo": {"position_unity": to_unity(silo_pos_b), "rotationY_deg": 0.0},
            "HelipadDeck": {"position_unity": to_unity(heli_pos_b), "rotationY_deg": 0.0},
            "HeliPumpUnit": {
                "position_unity": to_unity(add_b(heli_pos_b, h_info["heli_pump_anchor"])),
                "rotationY_deg": 0.0,
            },
            "Windsock": {"position_unity": to_unity(add_b(bldg_pos_b, [-12.5, 4.8, b_info["roof_deck_z"]])), "rotationY_deg": 0.0},
            "Beacons": [
                {"location": "BuildingRoofFrontLeft", "position_unity": to_unity(add_b(bldg_pos_b, [-8.2, -5.45, 7.95]))},
                {"location": "BuildingRoofFrontRight", "position_unity": to_unity(add_b(bldg_pos_b, [12.0, -5.45, 7.95]))},
                {"location": "HelipadNorthEast", "position_unity": to_unity(add_b(heli_pos_b, [5.8, 5.8, 1.35]))},
                {"location": "FuelCanopyFrontRight", "position_unity": to_unity(add_b(canopy_pos_b, [5.0, -6.1, 5.45]))},
                {"location": "DieselSiloTop", "position_unity": to_unity(add_b(silo_pos_b, [0.0, 0.0, 10.00]))},
            ],
            "Bollards": [
                {"location": "CanopyFrontLeft", "position_unity": to_unity(add_b(canopy_pos_b, [-5.6, -7.2, 0.0]))},
                {"location": "CanopyFrontCenter", "position_unity": to_unity(add_b(canopy_pos_b, [0.0, -7.2, 0.0]))},
                {"location": "CanopyFrontRight", "position_unity": to_unity(add_b(canopy_pos_b, [5.6, -7.2, 0.0]))},
                {"location": "CanopyRearLeft", "position_unity": to_unity(add_b(canopy_pos_b, [-5.6, 7.2, 0.0]))},
                {"location": "CanopyRearRight", "position_unity": to_unity(add_b(canopy_pos_b, [5.6, 7.2, 0.0]))},
                {"location": "SiloGuardFront", "position_unity": to_unity(add_b(silo_pos_b, [-2.9, -2.9, 0.0]))},
            ],
        },
        "truckEntryPoints": [
            {
                "id": f"Bay{i+1}_Entry",
                "type": "workshop_bay",
                "approach_unity": to_unity(add_b(bldg_pos_b, [bx, -9.0, 0.0])),
                "threshold_unity": to_unity(add_b(bldg_pos_b, [bx, bay_front_y, 0.0])),
                "park_unity": to_unity(add_b(bldg_pos_b, [bx, 1.2, 0.0])),
                "clearWidth_m": b_info["bay_clear_size"][0],
                "clearHeight_m": b_info["bay_clear_size"][2],
            }
            for i, bx in enumerate(bay_xs)
        ] + [
            {
                "id": f"FuelLane_{idx+1}",
                "type": "fuel_drive_through",
                "entrySouth_unity": to_unity(add_b(canopy_pos_b, [lx, -8.5, 0.0])),
                "stopCenter_unity": to_unity(add_b(canopy_pos_b, [lx, 0.0, 0.0])),
                "exitNorth_unity": to_unity(add_b(canopy_pos_b, [lx, 8.5, 0.0])),
                "clearWidth_m": 3.6,
                "clearHeight_m": 4.6,
            }
            for idx, lx in enumerate(c_info["lane_x"])
        ],
        "interactionPoints": {
            "officeLaptop": {
                "nodePath": "GarageBuilding/OfficeLaptop",
                "screenNodePath": "GarageBuilding/OfficeLaptop/LaptopScreen",
                "world_unity": to_unity(add_b(bldg_pos_b, laptop_local)),
                "playerStand_unity": to_unity(add_b(bldg_pos_b, [laptop_local[0], laptop_local[1] - 2.2, 0.0])),
                "radius_m": 2.2,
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
                "world_unity": to_unity(silo_pos_b),
                "radius_m": 4.0,
            },
            "heliPad": {
                "touchdown_unity": to_unity(add_b(heli_pos_b, [0.0, 0.0, h_info["deck_surface_z"]])),
                "landingDiameter_m": 9.5,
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
    fp_path = os.path.join(out_root, "garage_footprint.json")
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
        results[n] = process_asset(n, args.tripo_dir, args.out_root, args.tex_size)
    if len(results) == len(TRIPO_META):
        write_footprint_json(args.out_root, results)
    ensure_meta_tree(args.out_root)
    print("GARAGE_PREP_COMPLETE", len(results), "assets")


if __name__ == "__main__":
    main()
