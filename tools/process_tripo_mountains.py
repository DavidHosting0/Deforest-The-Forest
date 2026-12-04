import bpy
import bmesh
import json
import os
from mathutils import Vector

OUT_ROOT = r"C:\Users\ytmad\Desktop\Deforest-WorldMap\Assets\_Project\Art\Models\Environment\Mountains"
TMP_DIR = r"C:\Users\ytmad\Desktop\Deforest-WorldMap\Logs\tripo_tmp"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def keep_only_largest_island(bm):
    """
    Remove all disconnected mesh islands except the single largest connected component
    so zero floating splinters, foliage fragments, or detached rocks can survive.
    """
    bm.faces.ensure_lookup_table()
    visited = set()
    islands = []
    for f in bm.faces:
        if f.index in visited:
            continue
        stack = [f]
        comp = []
        visited.add(f.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for lf in v.link_faces:
                    if lf.index not in visited:
                        visited.add(lf.index)
                        stack.append(lf)
        islands.append(comp)

    if not islands:
        return 0, 0

    islands.sort(key=len, reverse=True)
    largest = set(f.index for f in islands[0])
    to_delete = [f for f in bm.faces if f.index not in largest]
    if to_delete:
        bmesh.ops.delete(bm, geom=to_delete, context="FACES")

    orphan_verts = [v for v in bm.verts if not v.link_faces]
    if orphan_verts:
        bmesh.ops.delete(bm, geom=orphan_verts, context="VERTS")

    return len(islands), len(largest)


def add_base_anchoring_skirt(bm, skirt_depth_m=14.0):
    """Extrude outer boundary rim downward so mountain/cliff bases never show gaps on slopes."""
    bm.edges.ensure_lookup_table()
    boundary_edges = [e for e in bm.edges if e.is_boundary]
    if not boundary_edges:
        return
    res = bmesh.ops.extrude_edge_only(bm, edges=boundary_edges)
    skirt_verts = [g for g in res["geom"] if isinstance(g, bmesh.types.BMVert)]
    for v in skirt_verts:
        v.co.z = min(v.co.z - skirt_depth_m, -skirt_depth_m)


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

    # First pass in bmesh: weld close vertices + prune ALL disconnected floating islands
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.008)
    orig_islands, kept_faces = keep_only_largest_island(bm)
    bm.normal_update()
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    print(f"[TripoMountain] {out_name}: pruned {orig_islands} -> 1 island ({kept_faces} faces kept)")

    # Normalize size so XZ footprint is centered at 0,0 and bottom is at Z=0 (Blender +Z up)
    pts = [v.co for v in obj.data.vertices]
    min_x = min(p.x for p in pts)
    max_x = max(p.x for p in pts)
    min_y = min(p.y for p in pts)
    max_y = max(p.y for p in pts)
    min_z = min(p.z for p in pts)

    span_xy = max(max_x - min_x, max_y - min_y, 1e-4)
    scale = target_width_m / span_xy
    cx = (min_x + max_x) * 0.5
    cy = (min_y + max_y) * 0.5

    for v in obj.data.vertices:
        v.co.x = (v.co.x - cx) * scale
        v.co.y = (v.co.y - cy) * scale
        v.co.z = (v.co.z - min_z) * scale

    obj.data.update()

    # Decimate cleanly while preserving UVs and keeping a single connected mesh
    if decimate_ratio < 0.99:
        mod = obj.modifiers.new(name="LowPolyDecimate", type="DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = decimate_ratio
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)

    # Second island check after decimation + add solid base skirt + hard-edge split for flat shading
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    post_islands, _ = keep_only_largest_island(bm)
    add_base_anchoring_skirt(bm, skirt_depth_m=14.0)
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
    best_img = None
    best_px = 0
    for img in bpy.data.images:
        px = img.size[0] * img.size[1]
        if px > best_px:
            best_px = px
            best_img = img
    if best_img is not None:
        best_img.filepath_raw = tex_path
        best_img.file_format = "PNG"
        best_img.save()
        saved_tex = True
        print(f"[TripoMountain] Saved texture -> {tex_path} ({best_img.size[0]}x{best_img.size[1]})")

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
        "license": "own (Tripo generated + single-island flat-shaded Blender pass)",
        "triangles": tri_count,
        "islandsBeforePrune": orig_islands,
        "islandsAfterPrune": post_islands,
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
        decimate_ratio=0.14,
        target_width_m=225.0,
        notes="Image-to-model Tripo Nexus-v2 anchored on mountain_target_style.png, single-island flat-shaded pass.",
    )
    process_glb(
        os.path.join(TMP_DIR, "tripo_cliff.glb"),
        "TripoCliffWall",
        decimate_ratio=0.16,
        target_width_m=56.0,
        notes="Text-to-model Tripo Nexus-v2 dark slate angular cliff massif, single-island flat-shaded pass.",
    )


if __name__ == "__main__":
    main()
