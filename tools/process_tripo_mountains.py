import bpy
import bmesh
import json
import os
from mathutils import Vector

OUT_ROOT = r"C:\Users\ytmad\Desktop\Deforest-WorldMap\Assets\_Project\Art\Models\Environment\Mountains"
TMP_DIR = r"C:\Users\ytmad\Desktop\Deforest-WorldMap\Logs\tripo_tmp"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def process_glb(glb_path, out_name, decimate_ratio, target_width_m, notes):
    clear_scene()
    bpy.ops.import_scene.gltf(filepath=glb_path)

    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError(f"No meshes in {glb_path}")

    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()

    obj = bpy.context.view_layer.objects.active
    obj.name = out_name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # Normalize size so XZ footprint is centered at 0,0 and bottom is at Z=0 (Blender +Z up)
    pts = [v.co for v in obj.data.vertices]
    min_x = min(p.x for p in pts)
    max_x = max(p.x for p in pts)
    min_y = min(p.y for p in pts)
    max_y = max(p.y for p in pts)
    min_z = min(p.z for p in pts)
    max_z = max(p.z for p in pts)

    span_xy = max(max_x - min_x, max_y - min_y, 1e-4)
    scale = target_width_m / span_xy
    cx = (min_x + max_x) * 0.5
    cy = (min_y + max_y) * 0.5

    for v in obj.data.vertices:
        v.co.x = (v.co.x - cx) * scale
        v.co.y = (v.co.y - cy) * scale
        v.co.z = (v.co.z - min_z) * scale

    obj.data.update()

    # Decimate to bold low-poly facet count while keeping UVs intact
    if decimate_ratio < 0.99:
        mod = obj.modifiers.new(name="LowPolyDecimate", type="DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = decimate_ratio
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)

    # Hard-edge split every triangle for razor-sharp flat shading in Unity
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bmesh.ops.split_edges(bm, edges=bm.edges[:])
    bm.normal_update()
    bm.to_mesh(obj.data)
    bm.free()

    obj.data.polygons.foreach_set("use_smooth", [False] * len(obj.data.polygons))
    obj.data.update()

    # Save embedded basecolor texture cleanly into Textures/<out_name>_basecolor.png
    folder = os.path.join(OUT_ROOT, out_name)
    tex_dir = os.path.join(folder, "Textures")
    os.makedirs(tex_dir, exist_ok=True)
    tex_path = os.path.join(tex_dir, f"{out_name}_basecolor.png")

    saved_tex = False
    for img in bpy.data.images:
        if img.size[0] > 0 and img.size[1] > 0:
            img.filepath_raw = tex_path
            img.file_format = "PNG"
            img.save()
            saved_tex = True
            print(f"[TripoMountain] Saved texture -> {tex_path} ({img.size[0]}x{img.size[1]})")
            break

    fbx_path = os.path.join(folder, f"{out_name}.fbx")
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
        path_mode="COPY",
        embed_textures=False,
    )

    tri_count = len(obj.data.polygons)
    pts2 = [v.co for v in obj.data.vertices]
    bx = max(p.x for p in pts2) - min(p.x for p in pts2)
    by = max(p.y for p in pts2) - min(p.y for p in pts2)
    bz = max(p.z for p in pts2) - min(p.z for p in pts2)
    meta = {
        "assetName": out_name,
        "source": "tripo+blender-flatshaded",
        "author": "cursor-agent (world-map-overhaul)",
        "created": "2026-12-04",
        "license": "own (Tripo generated + flat-shaded Blender pass)",
        "triangles": tri_count,
        "dimensions_m": [round(bx, 1), round(by, 1), round(bz, 1)],
        "hasTexture": saved_tex,
        "notes": notes,
    }
    with open(os.path.join(folder, f"{out_name}.asset.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=2)
    print(f"[TripoMountain] Exported {out_name}: {tri_count} tris, size=({bx:.1f} x {by:.1f} x {bz:.1f}m) -> {fbx_path}")


def main():
    process_glb(
        os.path.join(TMP_DIR, "tripo_mountain.glb"),
        "TripoAlpineRange",
        decimate_ratio=0.36,
        target_width_m=220.0,
        notes="Image-to-model Tripo Nexus-v2 anchored on mountain_target_style.png, flat-shaded low-poly pass.",
    )
    process_glb(
        os.path.join(TMP_DIR, "tripo_cliff.glb"),
        "TripoCliffWall",
        decimate_ratio=0.48,
        target_width_m=54.0,
        notes="Text-to-model Tripo Nexus-v2 stylized angular cliff wall with grass top, flat-shaded low-poly pass.",
    )


if __name__ == "__main__":
    main()
