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
            bsdf.inputs["Roughness"].default_value = 0.90
        if "Specular IOR Level" in bsdf.inputs:
            bsdf.inputs["Specular IOR Level"].default_value = 0.08
    return mat


def ensure_materials():
    return [
        make_mat("Mat_MountainRock", (0.36, 0.40, 0.45, 1.0)),
        make_mat("Mat_MountainRockDark", (0.24, 0.27, 0.32, 1.0)),
        make_mat("Mat_MountainGrass", (0.28, 0.50, 0.19, 1.0)),
        make_mat("Mat_MountainSnow", (0.93, 0.96, 0.99, 1.0)),
    ]


def ridge_noise(x, y, seed_off, octaves=3):
    val = 0.0
    amp = 0.55
    freq = 1.0
    for o in range(octaves):
        n = noise.noise(Vector((x * freq + seed_off, y * freq - seed_off * 0.7, o * 3.17)))
        r = 1.0 - abs(n)
        val += (r * r) * amp
        freq *= 2.05
        amp *= 0.48
    return val


def build_mountain_mesh(
    name,
    width_x,
    depth_y,
    height_z,
    nx,
    ny,
    peaks,
    seed,
    snow_start=0.64,
    grass_max=0.34,
    is_cliff=False,
):
    rng = random.Random(seed)
    bm = bmesh.new()

    # Build radial / irregular triangulated grid with crisp angular jitter
    verts = [[None] * nx for _ in range(ny)]
    sx = width_x * 0.5
    sy = depth_y * 0.5

    for iy in range(ny):
        ty = (iy / (ny - 1)) * 2.0 - 1.0  # -1..1
        for ix in range(nx):
            tx = (ix / (nx - 1)) * 2.0 - 1.0  # -1..1
            r = math.sqrt(tx * tx + ty * ty)
            px = tx * sx
            py = ty * sy

            # Angular vertex jitter in interior so triangles look natural & jagged
            if 0 < ix < nx - 1 and 0 < iy < ny - 1:
                px += rng.uniform(-0.32, 0.32) * (width_x / nx)
                py += rng.uniform(-0.32, 0.32) * (depth_y / ny)

            # Edge skirt drop below terrain so mountains never float
            edge_fall = max(0.0, 1.0 - max(abs(tx), abs(ty)))
            radial_fall = max(0.0, 1.0 - min(1.0, r * 0.96))

            if is_cliff:
                # Steep flat-topped / terraced plateau cliff buttress or jagged crag
                h = 0.0
                for (cx, cy, rad_x, rad_y, pk_h, sharpness) in peaks:
                    dx = (tx - cx) / max(0.05, rad_x)
                    dy = (ty - cy) / max(0.05, rad_y)
                    d = math.sqrt(dx * dx + dy * dy)
                    cone = max(0.0, 1.0 - d)
                    cone = cone ** sharpness
                    h = max(h, cone * pk_h)

                rn = ridge_noise(tx * 2.2, ty * 2.2, seed * 1.7, 3)
                h = h * (0.78 + 0.42 * rn)
                # Terraced cliff step quantization for crisp flat rock planes
                if h > 0.15:
                    terr = math.floor(h * 4.5) / 4.5
                    h = h * 0.72 + terr * 0.28
                z = -8.0 + min(1.0, edge_fall * 2.8) * (8.0 + h * height_z)
            else:
                # Multi-peak jagged alpine mountain
                h = 0.0
                for (cx, cy, rad_x, rad_y, pk_h, sharpness) in peaks:
                    dx = (tx - cx) / max(0.05, rad_x)
                    dy = (ty - cy) / max(0.05, rad_y)
                    # Anisotropic angular ridge distance (faceted diamond/star cross-section!)
                    angle = math.atan2(dy, dx)
                    star = 1.0 + 0.24 * math.cos(angle * 3.0 + seed) + 0.16 * math.sin(angle * 5.0 - seed * 0.5)
                    d = math.sqrt(dx * dx + dy * dy) / star
                    cone = max(0.0, 1.0 - d)
                    h = max(h, (cone ** sharpness) * pk_h)

                rn = ridge_noise(tx * 2.1, ty * 2.1, seed * 2.13, 3)
                # Carve sharp couloirs / ridgelines
                h = h * (0.72 + 0.48 * rn) * min(1.0, radial_fall * 2.6)
                skirt = (1.0 - min(1.0, edge_fall * 3.5)) * -12.0
                z = h * height_z + skirt

            verts[iy][ix] = bm.verts.new((px, py, z))

    bm.verts.ensure_lookup_table()

    # Alternate diagonal split per quad for organic faceted low-poly triangulation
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

    # Assign crisp per-face materials before splitting edges
    # 0=Rock, 1=RockDark, 2=Grass, 3=Snow
    for f in bm.faces:
        center = f.calc_center_median()
        nz = f.normal.z  # +Z is up in Blender
        hn = center.z / max(1.0, height_z)
        jit = (noise.noise(center * 0.045 + Vector((seed, seed, 0))) * 0.12)

        if not is_cliff and (hn + jit > snow_start) and (nz > 0.24 or hn > snow_start + 0.14):
            f.material_index = 3  # Snow cap
        elif (hn + jit * 0.6 < grass_max and nz > 0.50) or (is_cliff and hn > 0.72 and nz > 0.62):
            f.material_index = 2  # Grass shelf / top cap
        else:
            # Facet contrast between medium and dark slate rock
            facet_hash = abs(math.sin(center.x * 12.9898 + center.y * 78.233 + center.z * 37.719))
            if nz < 0.36 or facet_hash > 0.58:
                f.material_index = 1  # Dark slate rock
            else:
                f.material_index = 0  # Medium slate rock

    # Hard edge split for guaranteed crisp flat-shaded triangles in Unity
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

    # 1. Hero single alpine peak with bold jagged crest & snow cap
    export_asset(
        "AlpineMountainPeak",
        lambda: build_mountain_mesh(
            "AlpineMountainPeak",
            width_x=165.0,
            depth_y=150.0,
            height_z=128.0,
            nx=16,
            ny=15,
            peaks=[
                (0.05, -0.04, 0.88, 0.85, 1.00, 1.25),
                (-0.34, 0.22, 0.56, 0.52, 0.66, 1.18),
                (0.38, 0.25, 0.52, 0.48, 0.58, 1.20),
                (0.18, -0.42, 0.46, 0.42, 0.48, 1.15),
            ],
            seed=101,
            snow_start=0.58,
            grass_max=0.30,
        ),
        "Tall jagged flat-shaded alpine mountain peak with grass foothills, slate cliffs, and snow cap.",
    )

    # 2. Twin alpine peaks with sharp V-saddle
    export_asset(
        "AlpineMountainTwin",
        lambda: build_mountain_mesh(
            "AlpineMountainTwin",
            width_x=195.0,
            depth_y=155.0,
            height_z=114.0,
            nx=18,
            ny=15,
            peaks=[
                (-0.32, 0.02, 0.62, 0.78, 0.96, 1.22),
                (0.34, -0.06, 0.60, 0.76, 0.88, 1.26),
                (0.02, 0.28, 0.52, 0.48, 0.54, 1.15),
            ],
            seed=207,
            snow_start=0.56,
            grass_max=0.31,
        ),
        "Twin snow-capped flat-shaded low-poly alpine peaks with V-saddle.",
    )

    # 3. Broad serrated mountain ridge wall
    export_asset(
        "AlpineMountainRidge",
        lambda: build_mountain_mesh(
            "AlpineMountainRidge",
            width_x=220.0,
            depth_y=135.0,
            height_z=92.0,
            nx=19,
            ny=13,
            peaks=[
                (-0.46, 0.04, 0.50, 0.72, 0.84, 1.18),
                (-0.04, -0.08, 0.56, 0.78, 0.95, 1.20),
                (0.44, 0.06, 0.50, 0.72, 0.80, 1.22),
            ],
            seed=313,
            snow_start=0.60,
            grass_max=0.34,
        ),
        "Broad serrated flat-shaded alpine ridge connecting valley perimeter peaks.",
    )

    # 4. Steep angular plateau / canyon cliff wall with grass cap
    export_asset(
        "CliffWallAngular",
        lambda: build_mountain_mesh(
            "CliffWallAngular",
            width_x=54.0,
            depth_y=34.0,
            height_z=24.0,
            nx=13,
            ny=9,
            peaks=[
                (-0.35, 0.0, 0.58, 0.78, 0.92, 0.78),
                (0.05, 0.04, 0.58, 0.82, 1.00, 0.74),
                (0.40, -0.04, 0.54, 0.76, 0.88, 0.80),
            ],
            seed=419,
            snow_start=99.0,
            grass_max=0.22,
            is_cliff=True,
        ),
        "Steep flat-shaded slate-grey cliff wall with green top ledges for plateau rims and canyons.",
    )

    # 5. Angular rock crag outcrop
    export_asset(
        "CliffOutcropCrag",
        lambda: build_mountain_mesh(
            "CliffOutcropCrag",
            width_x=24.0,
            depth_y=20.0,
            height_z=16.0,
            nx=10,
            ny=9,
            peaks=[
                (-0.12, 0.04, 0.74, 0.76, 1.00, 0.95),
                (0.32, -0.14, 0.52, 0.54, 0.68, 1.05),
            ],
            seed=523,
            snow_start=99.0,
            grass_max=0.18,
            is_cliff=True,
        ),
        "Sharp flat-shaded low-poly rocky crag outcrop for Stony Barrens and cliff shoulders.",
    )


if __name__ == "__main__":
    main()
