"""
Build low-poly factory machines for DeForest the Forest (FactoryShopUI pack).
Blender Z-up. FBX: Forward -Z, Up Y. Mirrors into Assets/_Project/Art/FactoryMachines/.

Machines:
  - Machine_Kreissaege_Station_LowPoly  (circular saw: logs → boards)
  - Machine_Holzspalter_LowPoly         (hydraulic splitter: logs → firewood)
  - Machine_Haecksler_LowPoly           (chipper: scrap → wood chips)
  - Machine_Entrinder_LowPoly           (debarker: raw log → debarked log + bark pile)

Add next machine: append to MACHINES list + builder fn; register id in IndustryCatalog +
FactoryMachineVisualFactory.FbxAssetNameFor.
"""
import bpy
import math
import os
from mathutils import Euler

BLEND_PATH = r"C:\Users\carlo\Deforest-The-Forest\Art\Blender\deforest_factory_machines_lowpoly.blend"
EXPORT_DIR = r"C:\Users\carlo\Deforest-The-Forest\Art\Blender\Export"
UNITY_DIR = r"C:\Users\carlo\Deforest-The-Forest\Assets\_Project\Art\FactoryMachines"

MATS = {
    "Mat_LP_FacMetal": (0.55, 0.57, 0.60, 1),
    "Mat_LP_FacMetalDark": (0.28, 0.30, 0.32, 1),
    "Mat_LP_FacHazard": (0.95, 0.78, 0.10, 1),
    "Mat_LP_FacAccent": (0.92, 0.72, 0.08, 1),
    "Mat_LP_FacBlade": (0.78, 0.80, 0.84, 1),
    "Mat_LP_FacWood": (0.48, 0.30, 0.16, 1),
    "Mat_LP_FacWoodLight": (0.72, 0.55, 0.32, 1),
    "Mat_LP_FacLamp": (1.0, 0.90, 0.35, 1),
    "Mat_LP_FacHose": (0.08, 0.08, 0.09, 1),
    "Mat_LP_FacBtnRed": (0.85, 0.12, 0.12, 1),
    "Mat_LP_FacBtnGreen": (0.18, 0.72, 0.28, 1),
    "Mat_LP_FacBtnBlue": (0.18, 0.42, 0.88, 1),
}


def clear_scene():
    bpy.ops.wm.read_homefile(use_empty=True)


def ensure_mat(name):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    rgba = MATS[name]
    bsdf.inputs["Base Color"].default_value = rgba
    if "Roughness" in bsdf.inputs:
        bsdf.inputs["Roughness"].default_value = 0.82
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.15 if "Metal" in name or "Blade" in name else 0.02
    return mat


def flat_shade(mesh):
    for p in mesh.polygons:
        p.use_smooth = False


def new_mesh_obj(name, mesh, parent, loc, rot=(0, 0, 0)):
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = loc
    obj.rotation_euler = Euler(rot, "XYZ")
    if parent is not None:
        obj.parent = parent
    return obj


def box(name, parent, loc, size, mat_name, rot=(0, 0, 0)):
    mesh = bpy.data.meshes.new(name + "_Mesh")
    sx, sy, sz = size[0] * 0.5, size[1] * 0.5, size[2] * 0.5
    verts = [
        (-sx, -sy, -sz), (sx, -sy, -sz), (sx, sy, -sz), (-sx, sy, -sz),
        (-sx, -sy, sz), (sx, -sy, sz), (sx, sy, sz), (-sx, sy, sz),
    ]
    faces = [
        (0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1),
        (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0),
    ]
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    flat_shade(mesh)
    obj = new_mesh_obj(name, mesh, parent, loc, rot)
    obj.data.materials.append(ensure_mat(mat_name))
    return obj


def cyl(name, parent, loc, radius, depth, mat_name, rot=(math.pi / 2, 0, 0), verts=12):
    mesh = bpy.data.meshes.new(name + "_Mesh")
    half = depth * 0.5
    v = []
    faces = []
    for i in range(verts):
        a = (i / verts) * math.tau
        x = math.cos(a) * radius
        y = math.sin(a) * radius
        v.append((x, y, -half))
        v.append((x, y, half))
    for i in range(verts):
        i0 = i * 2
        i1 = ((i + 1) % verts) * 2
        faces.append((i0, i1, i1 + 1, i0 + 1))
    top = [i * 2 + 1 for i in range(verts)]
    bot = [i * 2 for i in range(verts)][::-1]
    faces.append(tuple(top))
    faces.append(tuple(bot))
    mesh.from_pydata(v, [], faces)
    mesh.update()
    flat_shade(mesh)
    obj = new_mesh_obj(name, mesh, parent, loc, rot)
    obj.data.materials.append(ensure_mat(mat_name))
    return obj


def empty(name, parent, loc):
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_type = "PLAIN_AXES"
    obj.empty_display_size = 0.2
    obj.location = loc
    bpy.context.scene.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    return obj


def root_empty(name, x):
    r = bpy.data.objects.new(name, None)
    r.empty_display_type = "ARROWS"
    r.empty_display_size = 0.5
    r.location = (x, 0, 0)
    bpy.context.scene.collection.objects.link(r)
    return r


def lamp(parent, loc):
    box("LampArm", parent, (loc[0] - 0.15, loc[1], loc[2] + 0.05), (0.35, 0.06, 0.06), "Mat_LP_FacMetalDark")
    cyl("Lamp", parent, (loc[0] + 0.05, loc[1], loc[2] - 0.05), 0.11, 0.1, "Mat_LP_FacLamp", rot=(0, 0, 0), verts=8)


def control_panel(parent, loc):
    box("ControlBox", parent, loc, (0.22, 0.12, 0.35), "Mat_LP_FacMetalDark")
    cyl("BtnRed", parent, (loc[0], loc[1] + 0.08, loc[2] + 0.08), 0.03, 0.02, "Mat_LP_FacBtnRed", rot=(math.pi / 2, 0, 0), verts=8)
    cyl("BtnGreen", parent, (loc[0], loc[1] + 0.08, loc[2]), 0.025, 0.02, "Mat_LP_FacBtnGreen", rot=(math.pi / 2, 0, 0), verts=8)
    cyl("BtnBlue", parent, (loc[0], loc[1] + 0.08, loc[2] - 0.08), 0.025, 0.02, "Mat_LP_FacBtnBlue", rot=(math.pi / 2, 0, 0), verts=8)


def build_kreissaege(x):
    r = root_empty("Kreissaege_Station", x)
    box("Base", r, (0, 0, 0.18), (2.4, 1.2, 0.36), "Mat_LP_FacMetalDark")
    box("Deck", r, (0, 0, 0.42), (2.2, 1.05, 0.12), "Mat_LP_FacMetal")
    box("HazardFront", r, (0, 0.58, 0.28), (2.0, 0.06, 0.1), "Mat_LP_FacHazard")
    box("Housing", r, (0.15, -0.15, 0.95), (0.9, 0.7, 0.95), "Mat_LP_FacMetal")
    box("PanelYellow", r, (0.15, 0.22, 0.95), (0.55, 0.04, 0.35), "Mat_LP_FacAccent")
    box("PipeLow", r, (-0.85, -0.35, 0.35), (0.9, 0.12, 0.12), "Mat_LP_FacMetalDark")
    cyl("SawBlade", r, (-0.15, 0.15, 0.95), 0.55, 0.06, "Mat_LP_FacBlade", rot=(0, math.pi / 2, 0), verts=16)
    box("SawGuard", r, (-0.15, 0.15, 1.25), (0.22, 0.7, 0.35), "Mat_LP_FacMetal")
    box("GuardStripe", r, (-0.15, 0.48, 1.05), (0.24, 0.05, 0.12), "Mat_LP_FacHazard")
    box("InBelt", r, (-1.05, 0.15, 0.55), (0.7, 0.45, 0.12), "Mat_LP_FacMetalDark")
    cyl("InLog", r, (-1.0, 0.15, 0.72), 0.18, 0.55, "Mat_LP_FacWood", rot=(0, math.pi / 2, 0), verts=10)
    box("OutStack", r, (0.95, 0.1, 0.62), (0.45, 0.35, 0.28), "Mat_LP_FacWoodLight")
    lamp(r, (0.55, 0.35, 1.55))
    control_panel(r, (0.85, 0.55, 0.75))
    empty("InputPort", r, (-1.35, 0, 0.55))
    empty("OutputPort", r, (1.35, 0, 0.55))
    return r


def build_holzspalter(x):
    r = root_empty("Holzspalter", x)
    box("BaseBeam", r, (0, 0, 0.12), (2.6, 0.85, 0.24), "Mat_LP_FacMetalDark")
    box("HazardBase", r, (0, 0.42, 0.12), (2.4, 0.08, 0.18), "Mat_LP_FacHazard")
    box("LeftPillar", r, (-1.05, 0, 0.7), (0.22, 0.22, 1.15), "Mat_LP_FacMetal")
    box("RightPillar", r, (1.05, 0, 0.7), (0.22, 0.22, 1.15), "Mat_LP_FacMetal")
    box("TopBeam", r, (0, 0, 1.28), (2.3, 0.2, 0.16), "Mat_LP_FacMetal")
    box("HazardTop", r, (0, 0.12, 1.28), (2.1, 0.05, 0.12), "Mat_LP_FacHazard")
    cyl("HydCylinder", r, (-0.55, 0, 0.7), 0.14, 0.9, "Mat_LP_FacMetalDark", rot=(0, math.pi / 2, 0), verts=10)
    box("RamHead", r, (-0.05, 0, 0.7), (0.18, 0.35, 0.35), "Mat_LP_FacMetal")
    box("Wedge", r, (0.75, 0, 0.7), (0.18, 0.45, 0.7), "Mat_LP_FacBlade")
    cyl("Log", r, (0.25, 0, 0.7), 0.22, 0.7, "Mat_LP_FacWood", rot=(0, math.pi / 2, 0), verts=10)
    box("FirewoodPile", r, (1.15, 0.35, 0.28), (0.45, 0.4, 0.28), "Mat_LP_FacWoodLight")
    box("HoseA", r, (-0.7, 0.15, 1.05), (0.08, 0.08, 0.35), "Mat_LP_FacHose")
    box("HoseB", r, (-0.55, 0.2, 1.1), (0.08, 0.08, 0.3), "Mat_LP_FacHose")
    lamp(r, (-1.05, 0.25, 1.55))
    control_panel(r, (-1.2, 0.25, 0.85))
    empty("InputPort", r, (-1.35, 0, 0.55))
    empty("OutputPort", r, (1.35, 0, 0.55))
    return r


def build_haecksler(x):
    r = root_empty("Haecksler", x)
    box("Base", r, (0, 0, 0.16), (2.0, 1.15, 0.32), "Mat_LP_FacMetalDark")
    box("HazardRail", r, (0, 0.55, 0.28), (1.8, 0.06, 0.1), "Mat_LP_FacHazard")
    box("Hopper", r, (-0.55, 0, 0.95), (0.85, 0.7, 0.7), "Mat_LP_FacMetal")
    box("HopperMouth", r, (-0.55, 0.35, 1.25), (0.7, 0.35, 0.2), "Mat_LP_FacMetalDark")
    box("Body", r, (0.25, 0, 0.75), (0.95, 0.85, 0.75), "Mat_LP_FacMetal")
    cyl("ChipDrum", r, (0.15, 0, 0.75), 0.32, 0.55, "Mat_LP_FacBlade", rot=(0, math.pi / 2, 0), verts=12)
    box("OutChute", r, (0.95, 0, 0.85), (0.55, 0.35, 0.2), "Mat_LP_FacAccent")
    box("ChipBin", r, (1.15, 0, 0.35), (0.5, 0.55, 0.4), "Mat_LP_FacMetalDark")
    box("Chips", r, (1.15, 0, 0.55), (0.38, 0.4, 0.18), "Mat_LP_FacWoodLight")
    box("ScrapIn", r, (-0.55, 0, 1.45), (0.35, 0.2, 0.12), "Mat_LP_FacWood")
    box("SidePipe", r, (0.25, -0.5, 0.45), (0.7, 0.12, 0.12), "Mat_LP_FacMetalDark")
    lamp(r, (0.35, 0.45, 1.45))
    control_panel(r, (0.55, 0.5, 0.85))
    empty("InputPort", r, (-1.2, 0, 0.55))
    empty("OutputPort", r, (1.35, 0, 0.55))
    return r


def build_entrinder(x):
    r = root_empty("Entrinder", x)
    box("Base", r, (0, 0, 0.16), (2.5, 1.1, 0.32), "Mat_LP_FacMetalDark")
    box("HazardRail", r, (0, 0.52, 0.28), (2.2, 0.06, 0.1), "Mat_LP_FacHazard")
    box("FrameLeft", r, (-0.85, 0, 0.75), (0.2, 0.7, 1.0), "Mat_LP_FacMetal")
    box("FrameRight", r, (0.85, 0, 0.75), (0.2, 0.7, 1.0), "Mat_LP_FacMetal")
    box("TopRail", r, (0, 0, 1.25), (1.9, 0.2, 0.12), "Mat_LP_FacMetal")
    cyl("DebarkDrum", r, (0, 0, 0.75), 0.4, 0.9, "Mat_LP_FacBlade", rot=(0, math.pi / 2, 0), verts=12)
    box("BladeRing", r, (0, 0.38, 0.75), (0.55, 0.08, 0.08), "Mat_LP_FacAccent")
    cyl("InLogBark", r, (-1.05, 0, 0.7), 0.2, 0.65, "Mat_LP_FacWood", rot=(0, math.pi / 2, 0), verts=10)
    cyl("OutLogClean", r, (1.05, 0, 0.7), 0.18, 0.65, "Mat_LP_FacWoodLight", rot=(0, math.pi / 2, 0), verts=10)
    box("BarkPile", r, (0.35, 0.45, 0.28), (0.55, 0.4, 0.22), "Mat_LP_FacWood")
    box("BarkChunkA", r, (0.15, 0.5, 0.4), (0.18, 0.2, 0.1), "Mat_LP_FacWood")
    box("BarkChunkB", r, (0.5, 0.35, 0.38), (0.2, 0.16, 0.08), "Mat_LP_FacWood")
    box("SidePipe", r, (0, -0.45, 0.4), (1.2, 0.12, 0.12), "Mat_LP_FacMetalDark")
    lamp(r, (0.2, 0.35, 1.55))
    control_panel(r, (1.05, 0.45, 0.9))
    empty("InputPort", r, (-1.35, 0, 0.55))
    empty("OutputPort", r, (1.35, 0, 0.55))
    return r


def build_conveyor_straight(x):
    r = root_empty("Conveyor_Straight", x)
    length = 2.8
    box("Frame", r, (0, 0, 0.28), (0.95, length, 0.28), "Mat_LP_FacMetal")
    box("BeltDeck", r, (0, 0, 0.42), (0.7, length - 0.15, 0.06), "Mat_LP_FacMetalDark")
    for i in range(7):
        t = (i / 6.0) - 0.5
        box(f"Slat{i}", r, (0, t * (length - 0.4), 0.46), (0.62, 0.14, 0.03), "Mat_LP_FacMetalDark")
    box("HazardL", r, (-0.48, 0, 0.28), (0.05, length - 0.2, 0.18), "Mat_LP_FacHazard")
    box("HazardR", r, (0.48, 0, 0.28), (0.05, length - 0.2, 0.18), "Mat_LP_FacHazard")
    half = length * 0.5 - 0.25
    for i, loc in enumerate(((-0.35, -half, 0.08), (0.35, -half, 0.08), (-0.35, half, 0.08), (0.35, half, 0.08))):
        box(f"Foot{i}", r, loc, (0.22, 0.22, 0.16), "Mat_LP_FacMetalDark")
    lamp(r, (0.4, length * 0.5 - 0.2, 0.95))
    empty("WaypointA", r, (0, -1.4, 0.42))
    empty("WaypointB", r, (0, 1.4, 0.42))
    return r


def build_conveyor_curve90(x):
    r = root_empty("Conveyor_Curve90", x)
    box("ArmA", r, (-0.55, 0, 0.28), (1.5, 0.95, 0.28), "Mat_LP_FacMetal")
    box("ArmB", r, (0, 0.55, 0.28), (0.95, 1.5, 0.28), "Mat_LP_FacMetal")
    box("BeltA", r, (-0.55, 0, 0.42), (1.3, 0.7, 0.06), "Mat_LP_FacMetalDark")
    box("BeltB", r, (0, 0.55, 0.42), (0.7, 1.3, 0.06), "Mat_LP_FacMetalDark")
    box("HazardOuter", r, (-0.55, -0.48, 0.28), (1.3, 0.05, 0.16), "Mat_LP_FacHazard")
    box("HazardOuterB", r, (0.48, 0.55, 0.28), (0.05, 1.3, 0.16), "Mat_LP_FacHazard")
    lamp(r, (0.35, 0.9, 0.95))
    empty("WaypointA", r, (-1.2, 0, 0.42))
    empty("WaypointB", r, (0, 0, 0.42))
    empty("WaypointC", r, (0, 1.2, 0.42))
    return r


MACHINES = [
    ("Machine_Kreissaege_Station_LowPoly", build_kreissaege, -12.0),
    ("Machine_Holzspalter_LowPoly", build_holzspalter, -6.0),
    ("Machine_Haecksler_LowPoly", build_haecksler, 0.0),
    ("Machine_Entrinder_LowPoly", build_entrinder, 6.0),
    ("Conveyor_Straight_LowPoly", build_conveyor_straight, 12.0),
    ("Conveyor_Curve90_LowPoly", build_conveyor_curve90, 16.0),
]


def setup_lights_camera():
    light_data = bpy.data.lights.new("Key", "AREA")
    light_data.energy = 400
    light_data.size = 6
    light = bpy.data.objects.new("Key", light_data)
    light.location = (4, -6, 8)
    bpy.context.scene.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("FactoryCam")
    cam = bpy.data.objects.new("FactoryCam", cam_data)
    cam.location = (8, -18, 10)
    cam.rotation_euler = Euler((math.radians(62), 0, math.radians(12)), "XYZ")
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam


def export_fbx(root_name, export_name):
    os.makedirs(EXPORT_DIR, exist_ok=True)
    os.makedirs(UNITY_DIR, exist_ok=True)

    for obj in bpy.context.scene.objects:
        obj.select_set(False)

    root = bpy.data.objects.get(root_name)
    if root is None:
        raise RuntimeError(f"Missing root {root_name}")

    def select_hierarchy(obj):
        obj.select_set(True)
        for child in obj.children:
            select_hierarchy(child)

    select_hierarchy(root)
    bpy.context.view_layer.objects.active = root
    selected = [o for o in bpy.context.view_layer.objects if o.select_get()]

    for out_dir in (EXPORT_DIR, UNITY_DIR):
        path = os.path.join(out_dir, export_name + ".fbx")
        with bpy.context.temp_override(
            selected_objects=selected,
            active_object=root,
            object=root,
            view_layer=bpy.context.view_layer,
            scene=bpy.context.scene,
        ):
            bpy.ops.export_scene.fbx(
                filepath=path,
                use_selection=True,
                apply_scale_options="FBX_SCALE_ALL",
                axis_forward="-Z",
                axis_up="Y",
                apply_unit_scale=True,
                bake_space_transform=True,
                object_types={"EMPTY", "MESH"},
                mesh_smooth_type="FACE",
                use_mesh_modifiers=True,
                add_leaf_bones=False,
                path_mode="AUTO",
                embed_textures=False,
                batch_mode="OFF",
            )
        print("exported", path)


def main():
    clear_scene()
    for mat in list(bpy.data.materials):
        bpy.data.materials.remove(mat)

    roots = []
    for export_name, builder, x in MACHINES:
        root = builder(x)
        roots.append((root.name, export_name))
        print("built", root.name, "children", len(root.children))

    setup_lights_camera()
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

    for root_name, export_name in roots:
        export_fbx(root_name, export_name)

    bpy.ops.wm.save_mainfile()
    print("DONE factory machines", len(roots))


if __name__ == "__main__":
    main()
