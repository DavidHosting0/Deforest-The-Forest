import bpy
import bmesh
import math
import os
import json
import random
from mathutils import Vector, noise

OUT_ROOT = r"C:\Users\ytmad\Desktop\Deforest-WorldMap\Assets\_Project\Art\Models\Environment\Mountains"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_mat(name, rgba):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = rgba
        if "Roughness" in bsdf.inputs:
            bsdf.inputs["Roughness"].default_value = 0.94
        if "Specular IOR Level" in bsdf.inputs:
            bsdf.inputs["Specular IOR Level"].default_value = 0.04
    return mat


def ensure_materials():
    return [
        make_mat("Mat_MountainRock", (0.21, 0.24, 0.29, 1.0)),
        make_mat("Mat_MountainRockDark", (0.13, 0.15, 0.19, 1.0)),
        make_mat("Mat_MountainGrass", (0.18, 0.29, 0.14, 1.0)),
        make_mat("Mat_MountainSnow", (0.94, 0.96, 0.99, 1.0)),
    ]


def ridge_noise(x, y, seed_off, octaves=3):
    val = 0.0
    amp = 0.52
    freq = 1.0
    for o in range(octaves):
        n = noise.noise(Vector((x * freq + seed_off, y * freq - seed_off * 0.7, o * 3.17)))
        r = 1.0 - abs(n)
        val += (r * r) * amp
        freq *= 1.95
        amp *= 0.45
    return val


def build_mountain_mesh(
    name,
    width_x,
    depth_y,
    height_z,
    nx,
    ny,
    ridges,
    seed,
    snow_start=0.56,
    grass_max=0.24,
    is_cliff=False,
):
    """
    ridges: list of (cx, cy, dir_deg, length, width, pk_h, sharpness)
    Produces broad sweeping alpine massif silhouettes (matching mountain_target_style.png)
    with contiguous snow caps, dark slate-charcoal cliff walls, and zero spiky cones or speckles.
    """
    rng = random.Random(seed)
    bm = bmesh.new()

    verts = [[None] * nx for _ in range(ny)]
    sx = width_x * 0.5
    sy = depth_y * 0.5

    for iy in range(ny):
        ty = (iy / (ny - 1)) * 2.0 - 1.0
        for ix in range(nx):
            tx = (ix / (nx - 1)) * 2.0 - 1.0
            r = math.sqrt(tx * tx + ty * ty)
            px = tx * sx
            py = ty * sy

            if 0 < ix < nx - 1 and 0 < iy < ny - 1:
                px += rng.uniform(-0.26, 0.26) * (width_x / nx)
                py += rng.uniform(-0.26, 0.26) * (depth_y / ny)

            edge_fall = max(0.0, 1.0 - max(abs(tx), abs(ty)))
            radial_fall = max(0.0, 1.0 - min(1.0, (r * 0.94) ** 1.6))

            h = 0.0
            for (cx, cy, dir_deg, rlen, rwid, pk_h, sharpness) in ridges:
                rad = math.radians(dir_deg)
                ca = math.cos(rad)
                sa = math.sin(rad)
                dx = tx - cx
                dy = ty - cy
                along = dx * ca + dy * sa
                across = -dx * sa + dy * ca
                # Capsule-like ridge distance (sweeping crest instead of round cone)
                a_clamped = max(0.0, abs(along) - rlen * 0.5)
                d = math.sqrt((a_clamped / max(0.08, rwid)) ** 2 + (across / max(0.08, rwid)) ** 2)
                slope = max(0.0, 1.0 - d)
                h = max(h, (slope ** sharpness) * pk_h)

            rn = ridge_noise(tx * 1.45, ty * 1.45, seed * 1.73, 3)

            if is_cliff:
                h = h * (0.82 + 0.30 * rn)
                if h > 0.14:
                    terr = math.floor(h * 3.8) / 3.8
                    h = h * 0.74 + terr * 0.26
                z = -12.0 + min(1.0, edge_fall * 2.8) * (12.0 + h * height_z)
            else:
                h = h * (0.80 + 0.34 * rn) * min(1.0, radial_fall * 2.4)
                skirt = (1.0 - min(1.0, edge_fall * 3.2)) * -16.0
                z = h * height_z + skirt

            verts[iy][ix] = bm.verts.new((px, py, z))

    bm.verts.ensure_lookup_table()

    for iy in range(ny - 1):
        for ix in range(nx - 1):
            v00 = verts[iy][ix]
            v10 = verts[iy][ix + 1]
            v01 = verts[iy + 1][ix]
            v11 = verts[iy + 1][ix + 1]
            flip = ((ix + iy + seed) & 1) == 0
            if not flip:
                bm.faces.new((v00, v10, v11))
                bm.faces.new((v00, v11, v01))
            else:
                bm.faces.new((v00, v10, v01))
                bm.faces.new((v10, v11, v01))

    bm.normal_update()

    # Smooth contiguous material zones (no speckled isolated dots!)
    # 0=Rock, 1=RockDark, 2=Grass, 3=Snow
    for f in bm.faces:
        center = f.calc_center_median()
        nz = f.normal.z
        hn = center.z / max(1.0, height_z)
        # Smooth low-frequency snowline wave rather than high-frequency speckle
        snow_wave = noise.noise(Vector((center.x * 0.015 + seed, center.y * 0.015 - seed, 0.5))) * 0.07

        if not is_cliff and (hn + snow_wave > snow_start) and (nz > 0.30 or hn > snow_start + 0.16):
            f.material_index = 3
        elif (not is_cliff and hn < grass_max and nz > 0.58) or (is_cliff and hn > 0.74 and nz > 0.66):
            f.material_index = 2
        else:
            # Directional facet contrast (sun-facing vs shaded cliffs) instead of noisy per-face random hash
            if nz < 0.34 or f.normal.x + f.normal.y * 0.5 < -0.18:
                f.material_index = 1
            else:
                f.material_index = 0

    # Contiguity pass: eliminate any isolated single-triangle Snow or Grass speckles
    bm.faces.ensure_lookup_table()
    reassigned = {}
    for f in bm.faces:
        if f.material_index in (2, 3):
            same_neighbors = 0
            for e in f.edges:
                for lf in e.link_faces:
                    if lf is not f and lf.material_index == f.material_index:
                        same_neighbors += 1
            if same_neighbors == 0:
                reassigned[f.index] = 0 if f.normal.z >= 0.34 else 1
    for idx, mat_idx in reassigned.items():
        bm.faces[idx].material_index = mat_idx

    bmesh.ops.split_edges(bm, edges=bm.edges[:])
    bm.normal_update()

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    mesh.polygons.foreach_set("use_smooth", [False] * len(mesh.polygons))
    mesh.update()

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    for m in ensure_materials():
        mesh.materials.append(m)
    return obj


def export_asset(name, build_fn, notes):
    clear_scene()
    obj = build_fn()

    folder = os.path.join(OUT_ROOT, name)
    os.makedirs(folder, exist_ok=True)
    fbx_path = os.path.join(folder, f"{name}.fbx")

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    bpy.ops.export_scene.fbx(
        filepath=fbx_path,
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="OFF",
        use_tspace=False,
        bake_space_transform=True,
        path_mode="AUTO",
    )

    tri_count = len(obj.data.polygons)
    meta = {
        "assetName": name,
        "source": "blender-procedural",
        "author": "cursor-agent (world-map-overhaul)",
        "created": "2026-12-04",
        "license": "own (procedural Blender flat-shaded low-poly)",
        "triangles": tri_count,
        "notes": notes,
    }
    with open(os.path.join(folder, f"{name}.asset.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=2)
    print(f"[MountainGen] Exported {name}: {tri_count} tris -> {fbx_path}")


def main():
    os.makedirs(OUT_ROOT, exist_ok=True)

    # 1. Broad sweeping alpine massif with bold faceted ridgeline & contiguous snow cap
    export_asset(
        "AlpineMountainPeak",
        lambda: build_mountain_mesh(
            "AlpineMountainPeak",
            width_x=190.0,
            depth_y=155.0,
            height_z=126.0,
            nx=15,
            ny=13,
            ridges=[
                (0.02, 0.0, 12.0, 0.55, 0.72, 1.00, 1.12),
                (-0.32, 0.16, 48.0, 0.42, 0.54, 0.72, 1.15),
                (0.36, -0.14, -35.0, 0.40, 0.52, 0.68, 1.15),
            ],
            seed=109,
            snow_start=0.52,
            grass_max=0.20,
        ),
        "Broad sweeping flat-shaded alpine mountain massif with contiguous snow cap and dark slate cliffs.",
    )

    # 2. Twin alpine massif with broad shoulder saddle
    export_asset(
        "AlpineMountainTwin",
        lambda: build_mountain_mesh(
            "AlpineMountainTwin",
            width_x=215.0,
            depth_y=160.0,
            height_z=116.0,
            nx=17,
            ny=13,
            ridges=[
                (-0.34, 0.04, 22.0, 0.45, 0.62, 0.96, 1.12),
                (0.34, -0.04, -18.0, 0.48, 0.60, 0.90, 1.14),
                (0.0, 0.18, 90.0, 0.28, 0.50, 0.56, 1.10),
            ],
            seed=211,
            snow_start=0.50,
            grass_max=0.22,
        ),
        "Twin snow-capped flat-shaded low-poly alpine massif with connected ridge saddle.",
    )

    # 3. Long sweeping serrated mountain wall
    export_asset(
        "AlpineMountainRidge",
        lambda: build_mountain_mesh(
            "AlpineMountainRidge",
            width_x=240.0,
            depth_y=145.0,
            height_z=98.0,
            nx=18,
            ny=12,
            ridges=[
                (-0.42, 0.04, 8.0, 0.55, 0.58, 0.86, 1.10),
                (0.02, -0.05, -6.0, 0.62, 0.64, 0.96, 1.10),
                (0.45, 0.06, 14.0, 0.50, 0.56, 0.82, 1.12),
            ],
            seed=317,
            snow_start=0.54,
            grass_max=0.24,
        ),
        "Broad flat-shaded alpine ridge massif connecting valley perimeter ranges.",
    )

    # 4. Steep angular plateau / canyon cliff wall with muted mossy top ledge
    export_asset(
        "CliffWallAngular",
        lambda: build_mountain_mesh(
            "CliffWallAngular",
            width_x=56.0,
            depth_y=36.0,
            height_z=25.0,
            nx=13,
            ny=9,
            ridges=[
                (-0.28, 0.0, 4.0, 0.48, 0.66, 0.94, 0.72),
                (0.16, 0.02, -6.0, 0.52, 0.68, 1.00, 0.70),
            ],
            seed=421,
            snow_start=99.0,
            grass_max=0.18,
            is_cliff=True,
        ),
        "Steep flat-shaded dark slate cliff wall with desaturated mossy top ledge for plateau rims.",
    )

    # 5. Solid angular rock crag outcrop
    export_asset(
        "CliffOutcropCrag",
        lambda: build_mountain_mesh(
            "CliffOutcropCrag",
            width_x=26.0,
            depth_y=22.0,
            height_z=17.0,
            nx=10,
            ny=9,
            ridges=[
                (-0.10, 0.02, 18.0, 0.36, 0.66, 1.00, 0.88),
                (0.28, -0.10, -25.0, 0.30, 0.50, 0.72, 0.95),
            ],
            seed=541,
            snow_start=99.0,
            grass_max=0.15,
            is_cliff=True,
        ),
        "Solid flat-shaded low-poly rocky crag outcrop for Stony Barrens and cliff shoulders.",
    )


if __name__ == "__main__":
    main()
