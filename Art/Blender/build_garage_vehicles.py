"""
Build low-poly garage fleet for DeForest the Forest.
Blender Z-up, +Y = vehicle forward. FBX: Forward -Z, Up Y.
"""
import bpy
import math
import os
from mathutils import Vector, Euler, Matrix

BLEND_PATH = r"C:\Users\carlo\Deforest-The-Forest\Art\Blender\deforest_vehicles_lowpoly.blend"
EXPORT_DIR = r"C:\Users\carlo\Deforest-The-Forest\Art\Blender\Export"
UNITY_DIR = r"C:\Users\carlo\Deforest-The-Forest\Assets\_Project\Art\Vehicles"

MATS = {
    # Logging-camp toy palette (style ref: saturated blue cab / red stakes / yellow crane).
    "Mat_LP_VehBodyBlue": (0.16, 0.42, 0.86, 1),
    "Mat_LP_VehBodyGreen": (0.18, 0.58, 0.32, 1),
    "Mat_LP_VehBodyBrown": (0.42, 0.26, 0.16, 1),
    "Mat_LP_VehBodyOrange": (0.92, 0.48, 0.10, 1),
    "Mat_LP_VehBodyYellow": (0.95, 0.78, 0.12, 1),
    "Mat_LP_VehBodyRed": (0.82, 0.16, 0.14, 1),
    "Mat_LP_VehBodyOlive": (0.32, 0.42, 0.22, 1),
    "Mat_LP_VehCabDark": (0.14, 0.16, 0.18, 1),
    "Mat_LP_VehMetal": (0.58, 0.60, 0.63, 1),
    "Mat_LP_VehMetalDark": (0.30, 0.32, 0.34, 1),
    "Mat_LP_VehTire": (0.06, 0.06, 0.07, 1),
    "Mat_LP_VehHub": (0.70, 0.72, 0.74, 1),
    "Mat_LP_VehGlass": (0.45, 0.68, 0.88, 0.55),
    "Mat_LP_VehGlassDark": (0.22, 0.30, 0.38, 0.75),
    "Mat_LP_VehInterior": (0.28, 0.24, 0.18, 1),
    "Mat_LP_VehSeat": (0.48, 0.22, 0.14, 1),
    "Mat_LP_VehDash": (0.16, 0.16, 0.17, 1),
    "Mat_LP_VehAccent": (0.98, 0.82, 0.12, 1),
    "Mat_LP_VehAccentRed": (0.82, 0.16, 0.14, 1),
    "Mat_LP_VehRoofWhite": (0.92, 0.93, 0.94, 1),
    "Mat_LP_VehWood": (0.58, 0.40, 0.24, 1),
    "Mat_LP_VehSaw": (0.78, 0.80, 0.82, 1),
    "Mat_LP_VehLight": (1.0, 0.90, 0.35, 1),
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
        bsdf.inputs["Roughness"].default_value = 0.85
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.05
    if "Glass" in name and "Alpha" in bsdf.inputs:
        bsdf.inputs["Alpha"].default_value = rgba[3]
        try:
            mat.blend_method = "BLEND"
        except Exception:
            pass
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
    """size = full XYZ extents."""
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
    mat = ensure_mat(mat_name)
    obj.data.materials.append(mat)
    return obj


def cyl(name, parent, loc, radius, depth, mat_name, rot=(math.pi / 2, 0, 0), verts=12):
    mesh = bpy.data.meshes.new(name + "_Mesh")
    # Build cylinder along local Z, then rotate via object rot
    half = depth * 0.5
    v = []
    faces = []
    for i in range(verts):
        a = (i / verts) * math.tau
        x = math.cos(a) * radius
        y = math.sin(a) * radius
        v.append((x, y, -half))
        v.append((x, y, half))
    # side faces
    for i in range(verts):
        i0 = i * 2
        i1 = ((i + 1) % verts) * 2
        faces.append((i0, i1, i1 + 1, i0 + 1))
    # caps
    bot = [i * 2 for i in range(verts)]
    top = [i * 2 + 1 for i in range(verts)]
    faces.append(tuple(reversed(bot)))
    faces.append(tuple(top))
    mesh.from_pydata(v, [], faces)
    mesh.update()
    flat_shade(mesh)
    obj = new_mesh_obj(name, mesh, parent, loc, rot)
    obj.data.materials.append(ensure_mat(mat_name))
    return obj


def empty(name, parent, loc):
    e = bpy.data.objects.new(name, None)
    e.empty_display_type = "PLAIN_AXES"
    e.empty_display_size = 0.25
    e.location = loc
    bpy.context.scene.collection.objects.link(e)
    if parent is not None:
        e.parent = parent
    return e


def wheel(parent, loc, radius=0.32, width=0.18, name_prefix="Wheel"):
    cyl(f"{name_prefix}_Tire", parent, loc, radius, width, "Mat_LP_VehTire", rot=(0, math.pi / 2, 0), verts=10)
    cyl(f"{name_prefix}_Hub", parent, loc, radius * 0.45, width * 1.05, "Mat_LP_VehHub", rot=(0, math.pi / 2, 0), verts=8)


def wheels4(parent, x=0.85, z=0.32, y_front=0.95, y_rear=-0.85, radius=0.32):
    wheel(parent, (-x, y_front, z), radius, 0.18, "WheelFL")
    wheel(parent, (x, y_front, z), radius, 0.18, "WheelFR")
    wheel(parent, (-x, y_rear, z), radius, 0.18, "WheelRL")
    wheel(parent, (x, y_rear, z), radius, 0.18, "WheelRR")


def cockpit(parent, seat_loc, body_mat, enclosed=True, cab_size=(1.2, 1.1, 1.0), cab_loc=(0, 0.4, 1.35)):
    sx, sy, sz = cab_size
    cx, cy, cz = cab_loc

    box("SeatCushion", parent, (seat_loc[0], seat_loc[1], seat_loc[2] - 0.08), (0.42, 0.42, 0.12), "Mat_LP_VehSeat")
    box("SeatBack", parent, (seat_loc[0], seat_loc[1] - 0.18, seat_loc[2] + 0.28), (0.42, 0.1, 0.55), "Mat_LP_VehSeat")

    dash_y = seat_loc[1] + 0.55
    box("Dash", parent, (0, dash_y, seat_loc[2] + 0.15), (0.95, 0.22, 0.28), "Mat_LP_VehDash")
    box("DashAccent", parent, (0, dash_y + 0.02, seat_loc[2] + 0.28), (0.55, 0.08, 0.06), "Mat_LP_VehAccent")
    wheel_center = (0.0, dash_y - 0.12, seat_loc[2] + 0.32)
    cyl("SteeringRim", parent, wheel_center, 0.22, 0.04, "Mat_LP_VehMetalDark", rot=(math.pi / 2, 0, 0), verts=14)
    box("SteerSpokeH", parent, wheel_center, (0.36, 0.04, 0.03), "Mat_LP_VehMetal")
    box("SteerSpokeV", parent, wheel_center, (0.04, 0.04, 0.36), "Mat_LP_VehMetal")
    box("SteerColumn", parent, (0, dash_y - 0.02, seat_loc[2] + 0.05), (0.06, 0.06, 0.35), "Mat_LP_VehMetalDark")

    box("CabinFloor", parent, (0, seat_loc[1] + 0.15, seat_loc[2] - 0.35), (1.0, 0.9, 0.05), "Mat_LP_VehInterior")
    box("PedalL", parent, (-0.15, dash_y - 0.05, seat_loc[2] - 0.28), (0.1, 0.08, 0.02), "Mat_LP_VehMetal")
    box("PedalR", parent, (0.15, dash_y - 0.05, seat_loc[2] - 0.28), (0.1, 0.08, 0.02), "Mat_LP_VehMetal")

    if enclosed:
        box("CabRoof", parent, (cx, cy, cz + sz * 0.42), (sx, sy, 0.08), body_mat)
        box("CabRear", parent, (cx, cy - sy * 0.48, cz), (sx * 0.95, 0.08, sz * 0.85), "Mat_LP_VehCabDark")
        box("CabSideL", parent, (cx - sx * 0.48, cy, cz - 0.05), (0.07, sy * 0.9, sz * 0.75), body_mat)
        box("CabSideR", parent, (cx + sx * 0.48, cy, cz - 0.05), (0.07, sy * 0.9, sz * 0.75), body_mat)
        box("GlassFront", parent, (cx, cy + sy * 0.42, cz + 0.05), (sx * 0.85, 0.04, sz * 0.55), "Mat_LP_VehGlass")
        box("GlassSideL", parent, (cx - sx * 0.49, cy + 0.05, cz + 0.05), (0.03, sy * 0.55, sz * 0.45), "Mat_LP_VehGlassDark")
        box("GlassSideR", parent, (cx + sx * 0.49, cy + 0.05, cz + 0.05), (0.03, sy * 0.55, sz * 0.45), "Mat_LP_VehGlassDark")
        box("MirrorL", parent, (cx - sx * 0.55, cy + sy * 0.35, cz + 0.1), (0.08, 0.12, 0.08), "Mat_LP_VehMetal")
        box("MirrorR", parent, (cx + sx * 0.55, cy + sy * 0.35, cz + 0.1), (0.08, 0.12, 0.08), "Mat_LP_VehMetal")

    # Seat empty = seated eye attach (cushion + 0.55m up). Unity boards FPS camera here.
    eye = (seat_loc[0], seat_loc[1], seat_loc[2] + 0.55)
    return empty("Seat", parent, eye)


def make_root(name, x_offset):
    root = bpy.data.objects.new(name, None)
    root.empty_display_type = "ARROWS"
    root.empty_display_size = 0.5
    root.location = (x_offset, 0, 0)
    bpy.context.scene.collection.objects.link(root)
    return root


def build_pickup(x):
    root = make_root("Vehicle_Pickup_Truck_LowPoly_Root", x)
    body = "Mat_LP_VehBodyBlue"
    box("Chassis", root, (0, 0, 0.45), (1.5, 2.6, 0.45), body)
    box("Hood", root, (0, 0.85, 0.85), (1.35, 0.9, 0.35), body)
    box("Grill", root, (0, 1.35, 0.75), (1.1, 0.08, 0.35), "Mat_LP_VehMetal")
    box("LightL", root, (-0.45, 1.38, 0.75), (0.18, 0.06, 0.12), "Mat_LP_VehLight")
    box("LightR", root, (0.45, 1.38, 0.75), (0.18, 0.06, 0.12), "Mat_LP_VehLight")
    box("Bed", root, (0, -0.75, 0.75), (1.4, 1.2, 0.22), "Mat_LP_VehMetal")
    box("BedWallL", root, (-0.68, -0.75, 0.95), (0.06, 1.15, 0.35), "Mat_LP_VehMetalDark")
    box("BedWallR", root, (0.68, -0.75, 0.95), (0.06, 1.15, 0.35), "Mat_LP_VehMetalDark")
    box("Tailgate", root, (0, -1.35, 0.9), (1.35, 0.08, 0.35), "Mat_LP_VehMetal")
    box("RopsPostL", root, (-0.55, 0.35, 1.35), (0.07, 0.07, 0.9), "Mat_LP_VehMetalDark")
    box("RopsPostR", root, (0.55, 0.35, 1.35), (0.07, 0.07, 0.9), "Mat_LP_VehMetalDark")
    box("RopsBar", root, (0, 0.35, 1.8), (1.2, 0.07, 0.07), "Mat_LP_VehMetalDark")
    wheels4(root, x=0.85, z=0.32, y_front=0.9, y_rear=-0.9, radius=0.32)
    cockpit(root, (0, 0.35, 1.15), body, enclosed=False)
    empty("CargoAnchor", root, (0, -0.7, 0.95))
    return root


def build_flatbed(x):
    root = make_root("Vehicle_Flatbed_Hauler_LowPoly_Root", x)
    body = "Mat_LP_VehBodyGreen"
    box("Chassis", root, (0, 0, 0.5), (1.6, 4.2, 0.35), "Mat_LP_VehMetalDark")
    box("Hood", root, (0, 2.0, 0.75), (1.4, 0.8, 0.45), body)
    box("Grill", root, (0, 2.45, 0.75), (1.15, 0.08, 0.4), "Mat_LP_VehMetal")
    box("LightL", root, (-0.5, 2.48, 0.75), (0.2, 0.06, 0.12), "Mat_LP_VehLight")
    box("LightR", root, (0.5, 2.48, 0.75), (0.2, 0.06, 0.12), "Mat_LP_VehLight")
    box("Flatbed", root, (0, -0.5, 0.75), (1.7, 3.4, 0.16), "Mat_LP_VehMetal")
    box("StakeL", root, (-0.82, -0.4, 1.15), (0.07, 2.8, 0.7), "Mat_LP_VehMetalDark")
    box("StakeR", root, (0.82, -0.4, 1.15), (0.07, 2.8, 0.7), "Mat_LP_VehMetalDark")
    wheels4(root, x=0.95, z=0.35, y_front=1.5, y_rear=-1.3, radius=0.35)
    wheel(root, (-0.95, -0.1, 0.35), 0.35, 0.18, "WheelMidL")
    wheel(root, (0.95, -0.1, 0.35), 0.35, 0.18, "WheelMidR")
    cockpit(root, (0, 1.35, 1.25), body, enclosed=True, cab_size=(1.45, 1.15, 1.05), cab_loc=(0, 1.35, 1.4))
    empty("CargoAnchor", root, (0, -0.5, 0.95))
    return root


def build_heavy(x):
    root = make_root("Vehicle_Heavy_Logging_Truck_LowPoly_Root", x)
    body = "Mat_LP_VehBodyBrown"
    box("Chassis", root, (0, -0.2, 0.55), (1.7, 4.4, 0.4), body)
    box("Hood", root, (0, 2.3, 0.95), (1.6, 1.0, 0.55), body)
    box("Grill", root, (0, 2.85, 0.9), (1.3, 0.1, 0.5), "Mat_LP_VehMetal")
    box("Bumper", root, (0, 2.95, 0.55), (1.7, 0.15, 0.25), "Mat_LP_VehMetalDark")
    box("LightL", root, (-0.55, 2.9, 0.95), (0.22, 0.08, 0.14), "Mat_LP_VehLight")
    box("LightR", root, (0.55, 2.9, 0.95), (0.22, 0.08, 0.14), "Mat_LP_VehLight")
    for i, y in enumerate((0.2, -1.0, -2.2)):
        box(f"Bunk{i}", root, (0, y, 1.15), (1.85, 0.18, 0.95), "Mat_LP_VehMetal")
    wheels4(root, x=1.05, z=0.4, y_front=1.7, y_rear=-1.5, radius=0.4)
    wheel(root, (-1.05, -0.4, 0.4), 0.4, 0.2, "DualL")
    wheel(root, (1.05, -0.4, 0.4), 0.4, 0.2, "DualR")
    cockpit(root, (0, 1.55, 1.45), body, enclosed=True, cab_size=(1.7, 1.35, 1.25), cab_loc=(0, 1.55, 1.55))
    empty("CargoAnchor", root, (0, -1.0, 1.15))
    return root


def build_skidder(x):
    root = make_root("Vehicle_Chainsaw_Skidder_LowPoly_Root", x)
    body = "Mat_LP_VehBodyOrange"
    box("Body", root, (0, 0, 0.75), (1.5, 2.4, 0.9), body)
    box("EngineHood", root, (0, 0.9, 1.15), (1.2, 0.7, 0.35), "Mat_LP_VehMetalDark")
    box("CagePostFL", root, (-0.55, 0.5, 1.55), (0.08, 0.08, 0.85), "Mat_LP_VehMetal")
    box("CagePostFR", root, (0.55, 0.5, 1.55), (0.08, 0.08, 0.85), "Mat_LP_VehMetal")
    box("CagePostRL", root, (-0.55, -0.2, 1.55), (0.08, 0.08, 0.85), "Mat_LP_VehMetal")
    box("CagePostRR", root, (0.55, -0.2, 1.55), (0.08, 0.08, 0.85), "Mat_LP_VehMetal")
    box("CageRoof", root, (0, 0.15, 2.0), (1.25, 0.95, 0.08), "Mat_LP_VehMetal")
    box("Boom", root, (0, 1.5, 1.35), (0.22, 1.6, 0.22), "Mat_LP_VehMetalDark")
    cyl("SawDisk", root, (0, 2.35, 1.2), 0.55, 0.08, "Mat_LP_VehSaw", rot=(0, math.pi / 2, 0), verts=16)
    wheels4(root, x=0.9, z=0.5, y_front=0.85, y_rear=-0.85, radius=0.5)
    cockpit(root, (0, 0.2, 1.35), body, enclosed=False)
    empty("CargoAnchor", root, (0, -0.6, 1.1))
    return root


def build_harvester(x):
    root = make_root("Vehicle_Forest_Harvester_LowPoly_Root", x)
    body = "Mat_LP_VehBodyYellow"
    box("Chassis", root, (0, 0, 0.55), (1.7, 2.8, 0.55), body)
    box("BoomBase", root, (0, 0.9, 1.5), (0.4, 0.4, 0.4), "Mat_LP_VehMetal")
    box("BoomArm", root, (0, 1.8, 1.85), (0.25, 2.0, 0.25), "Mat_LP_VehMetalDark")
    box("Head", root, (0, 2.85, 1.55), (0.7, 0.55, 0.55), "Mat_LP_VehMetal")
    cyl("Cutter", root, (0, 3.15, 1.35), 0.4, 0.08, "Mat_LP_VehSaw", rot=(0, math.pi / 2, 0), verts=14)
    wheels4(root, x=0.95, z=0.35, y_front=1.0, y_rear=-0.95, radius=0.35)
    cockpit(root, (0, 0.15, 1.35), body, enclosed=True, cab_size=(1.3, 1.25, 1.1), cab_loc=(0, 0.15, 1.5))
    empty("CargoAnchor", root, (0, -0.7, 1.0))
    return root


def build_feller(x):
    root = make_root("Vehicle_Feller_Buncher_LowPoly_Root", x)
    body = "Mat_LP_VehBodyRed"
    box("Body", root, (0, -0.2, 0.85), (1.8, 2.6, 1.1), body)
    box("Arm", root, (0, 1.6, 1.8), (0.3, 2.2, 0.3), "Mat_LP_VehMetal")
    box("ClawBase", root, (0, 2.8, 1.5), (0.9, 0.45, 0.35), "Mat_LP_VehMetalDark")
    box("JawL", root, (-0.45, 3.15, 1.2), (0.18, 0.18, 0.7), "Mat_LP_VehMetal")
    box("JawR", root, (0.45, 3.15, 1.2), (0.18, 0.18, 0.7), "Mat_LP_VehMetal")
    box("TrackL", root, (-0.95, 0, 0.35), (0.4, 2.4, 0.55), "Mat_LP_VehMetalDark")
    box("TrackR", root, (0.95, 0, 0.35), (0.4, 2.4, 0.55), "Mat_LP_VehMetalDark")
    for y in (-0.8, 0.0, 0.8):
        cyl(f"SprocketL_{y}", root, (-0.95, y, 0.35), 0.28, 0.42, "Mat_LP_VehTire", rot=(0, math.pi / 2, 0), verts=8)
        cyl(f"SprocketR_{y}", root, (0.95, y, 0.35), 0.28, 0.42, "Mat_LP_VehTire", rot=(0, math.pi / 2, 0), verts=8)
    cockpit(root, (0, 0.05, 1.55), body, enclosed=True, cab_size=(1.25, 1.15, 1.0), cab_loc=(0, 0.05, 1.75))
    empty("CargoAnchor", root, (0, -0.9, 1.2))
    return root


def build_mega(x):
    root = make_root("Vehicle_Mega_Saw_Crawler_LowPoly_Root", x)
    body = "Mat_LP_VehBodyOlive"
    box("Hull", root, (0, 0, 0.95), (2.4, 3.6, 1.2), body)
    box("SawMount", root, (0, 2.0, 1.4), (2.0, 0.4, 0.35), "Mat_LP_VehMetal")
    cyl("SawL", root, (-0.7, 2.55, 1.4), 0.7, 0.1, "Mat_LP_VehSaw", rot=(0, math.pi / 2, 0), verts=16)
    cyl("SawR", root, (0.7, 2.55, 1.4), 0.7, 0.1, "Mat_LP_VehSaw", rot=(0, math.pi / 2, 0), verts=16)
    box("TrackL", root, (-1.2, 0, 0.35), (0.45, 3.4, 0.55), "Mat_LP_VehMetalDark")
    box("TrackR", root, (1.2, 0, 0.35), (0.45, 3.4, 0.55), "Mat_LP_VehMetalDark")
    box("CargoDeck", root, (0, -1.2, 1.35), (2.0, 1.6, 0.2), "Mat_LP_VehMetal")
    cockpit(root, (0, 0.35, 1.75), body, enclosed=True, cab_size=(1.55, 1.4, 1.05), cab_loc=(0, 0.35, 1.95))
    empty("CargoAnchor", root, (0, -1.1, 1.55))
    return root


VEHICLES = [
    ("Vehicle_Pickup_Truck_LowPoly", build_pickup, -18),
    ("Vehicle_Flatbed_Hauler_LowPoly", build_flatbed, -10),
    ("Vehicle_Heavy_Logging_Truck_LowPoly", build_heavy, -1),
    ("Vehicle_Chainsaw_Skidder_LowPoly", build_skidder, 8),
    ("Vehicle_Forest_Harvester_LowPoly", build_harvester, 16),
    ("Vehicle_Feller_Buncher_LowPoly", build_feller, 24),
    ("Vehicle_Mega_Saw_Crawler_LowPoly", build_mega, 33),
]


def setup_lights_camera():
    sun = bpy.data.lights.new("Sun_Golden", "SUN")
    sun.energy = 4.5
    sun_obj = bpy.data.objects.new("Sun_Golden", sun)
    sun_obj.rotation_euler = Euler((math.radians(50), math.radians(20), math.radians(35)), "XYZ")
    bpy.context.scene.collection.objects.link(sun_obj)

    fill = bpy.data.lights.new("Fill_Warm", "AREA")
    fill.energy = 80
    fill.size = 12
    fill_obj = bpy.data.objects.new("Fill_Warm", fill)
    fill_obj.location = (8, -12, 6)
    bpy.context.scene.collection.objects.link(fill_obj)

    cam_data = bpy.data.cameras.new("VehicleCam")
    cam = bpy.data.objects.new("VehicleCam", cam_data)
    cam.location = (8, -28, 12)
    cam.rotation_euler = Euler((math.radians(68), 0, math.radians(8)), "XYZ")
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam

    world = bpy.data.worlds.new("WorldWarm")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.55, 0.62, 0.48, 1)
    bg.inputs[1].default_value = 0.6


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
        # Blender MCP / background contexts lack selected_objects; override explicitly.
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
    for export_name, builder, x in VEHICLES:
        root = builder(x)
        roots.append((root.name, export_name))
        print("built", root.name, "children", len(root.children))

    setup_lights_camera()
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)

    for root_name, export_name in roots:
        export_fbx(root_name, export_name)

    bpy.ops.wm.save_mainfile()
    print("DONE vehicles", len(roots))


if __name__ == "__main__":
    main()
