import bpy
import bmesh
import math
import os
from mathutils import Vector, Euler

OUTPUT_DIR = r"E:\UnityProjects\CivilEmpire\Assets\CivilEmpire\Models"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_or_create_material(name, base_color, metallic=0.0, roughness=0.5):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name=name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (*base_color, 1.0)
            bsdf.inputs["Metallic"].default_value = metallic
            bsdf.inputs["Roughness"].default_value = roughness
    return mat


def add_box(name, size, location=(0, 0, 0), rotation=(0, 0, 0), material=None, parent=None):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=location, rotation=rotation)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if material:
        obj.data.materials.append(material)
    if parent:
        obj.parent = parent
    return obj


def add_cylinder(name, radius, depth, vertices=16, location=(0, 0, 0), rotation=(0, 0, 0), material=None, parent=None):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices, radius=radius, depth=depth, location=location, rotation=rotation
    )
    obj = bpy.context.active_object
    obj.name = name
    if material:
        obj.data.materials.append(material)
    if parent:
        obj.parent = parent
    return obj


def create_root(name):
    empty = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(empty)
    return empty


def export_fbx(subfolder, filename):
    target_dir = os.path.join(OUTPUT_DIR, subfolder)
    os.makedirs(target_dir, exist_ok=True)
    filepath = os.path.join(target_dir, filename)
    bpy.ops.export_scene.fbx(
        filepath=filepath,
        use_selection=False,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        path_mode="AUTO",
    )
    print(f"Exported {filepath}")


def build_excavator():
    clear_scene()
    m_yellow = get_or_create_material("MAT_CatYellow", (0.92, 0.68, 0.04), 0.15, 0.38)
    m_dark = get_or_create_material("MAT_DarkSteel", (0.12, 0.13, 0.15), 0.8, 0.45)
    m_rubber = get_or_create_material("MAT_TrackRubber", (0.06, 0.06, 0.07), 0.05, 0.85)
    m_glass = get_or_create_material("MAT_CabGlass", (0.18, 0.32, 0.42), 0.1, 0.1)

    root = create_root("Excavator")
    # Tracks
    add_box("TrackLeft", (0.65, 0.65, 3.6), (-1.15, -0.35, 0.35), material=m_rubber, parent=root)
    add_box("TrackRight", (0.65, 0.65, 3.6), (1.15, -0.35, 0.35), material=m_rubber, parent=root)
    add_box("Undercarriage", (1.9, 0.35, 2.2), (0, -0.35, 0.45), material=m_dark, parent=root)
    add_cylinder("TurretRing", 0.9, 0.28, 20, (0, -0.3, 0.78), material=m_dark, parent=root)

    # Upper house & cab
    add_box("Counterweight", (2.3, 1.35, 1.05), (0, -1.1, 1.4), material=m_yellow, parent=root)
    add_box("EngineDeck", (2.2, 1.2, 0.85), (0, -0.1, 1.3), material=m_yellow, parent=root)
    add_box("CabFrame", (1.05, 1.25, 1.55), (-0.55, 0.25, 1.85), material=m_dark, parent=root)
    add_box("CabGlass", (0.95, 1.15, 1.1), (-0.55, 0.32, 1.95), material=m_glass, parent=root)
    add_cylinder("ExhaustPipe", 0.08, 0.8, 12, (0.65, -1.35, 2.1), material=m_dark, parent=root)

    # Boom, Stick, Bucket
    add_box("Boom", (0.38, 2.9, 0.45), (0.35, 1.25, 2.25), (math.radians(-42), 0, 0), material=m_yellow, parent=root)
    add_box("Stick", (0.32, 0.38, 2.3), (0.35, 2.75, 2.05), (math.radians(24), 0, 0), material=m_yellow, parent=root)
    add_box("Bucket", (0.95, 0.85, 0.75), (0.35, 3.25, 0.72), (math.radians(18), 0, 0), material=m_dark, parent=root)

    # Rotate whole root so Blender Z-up translates cleanly with FBX export (-Z forward, Y up)
    export_fbx("Vehicles", "Excavator.fbx")


def build_concrete_mixer():
    clear_scene()
    m_white = get_or_create_material("MAT_TruckWhite", (0.9, 0.91, 0.92), 0.1, 0.35)
    m_orange = get_or_create_material("MAT_MixerOrange", (0.92, 0.36, 0.05), 0.15, 0.35)
    m_dark = get_or_create_material("MAT_ChassisSteel", (0.14, 0.15, 0.17), 0.75, 0.5)
    m_rubber = get_or_create_material("MAT_TireRubber", (0.05, 0.05, 0.05), 0.0, 0.85)
    m_glass = get_or_create_material("MAT_Windshield", (0.15, 0.25, 0.34), 0.1, 0.08)

    root = create_root("ConcreteMixer")
    add_box("Chassis", (1.9, 6.4, 0.45), (0, 0, 0.75), material=m_dark, parent=root)
    add_box("Cab", (2.1, 1.85, 1.95), (0, 2.15, 1.75), material=m_white, parent=root)
    add_box("Windshield", (1.92, 0.12, 0.85), (0, 3.05, 2.08), material=m_glass, parent=root)
    add_box("Bumper", (2.18, 0.3, 0.38), (0, 3.12, 0.68), material=m_dark, parent=root)

    # 6 wheels
    for y_pos in (2.1, -1.35, -2.55):
        for x_pos in (-1.05, 1.05):
            add_cylinder(
                f"Wheel_{x_pos}_{y_pos}",
                0.52,
                0.38,
                18,
                (x_pos, y_pos, 0.52),
                (0, math.radians(90), 0),
                material=m_rubber,
                parent=root,
            )

    # Mixer drum
    add_cylinder(
        "MixerDrum",
        1.08,
        3.6,
        24,
        (0, -0.85, 2.15),
        (math.radians(74), 0, 0),
        material=m_orange,
        parent=root,
    )
    add_box("Chute", (0.45, 1.35, 0.22), (0, -3.35, 1.45), (math.radians(-22), 0, 0), material=m_dark, parent=root)
    export_fbx("Vehicles", "ConcreteMixer.fbx")


def build_dump_truck():
    clear_scene()
    m_yellow = get_or_create_material("MAT_DumpYellow", (0.88, 0.62, 0.06), 0.2, 0.4)
    m_dark = get_or_create_material("MAT_SteelDark", (0.14, 0.15, 0.16), 0.8, 0.45)
    m_rubber = get_or_create_material("MAT_Tire", (0.05, 0.05, 0.06), 0.0, 0.88)
    m_glass = get_or_create_material("MAT_Glass", (0.16, 0.27, 0.35), 0.1, 0.1)

    root = create_root("DumpTruck")
    add_box("Chassis", (2.0, 6.2, 0.5), (0, 0, 0.8), material=m_dark, parent=root)
    add_box("Cab", (2.15, 1.8, 1.9), (0, 2.1, 1.8), material=m_yellow, parent=root)
    add_box("Windshield", (1.95, 0.12, 0.8), (0, 2.98, 2.1), material=m_glass, parent=root)
    add_box("DumpBed", (2.35, 3.9, 1.45), (0, -0.95, 1.8), material=m_yellow, parent=root)
    add_box("BedCanopy", (2.35, 0.85, 0.16), (0, 1.0, 2.58), material=m_yellow, parent=root)

    for y_pos in (2.0, -1.1, -2.35):
        for x_pos in (-1.1, 1.1):
            add_cylinder(
                f"Wheel_{x_pos}_{y_pos}",
                0.56,
                0.42,
                18,
                (x_pos, y_pos, 0.56),
                (0, math.radians(90), 0),
                material=m_rubber,
                parent=root,
            )
    export_fbx("Vehicles", "DumpTruck.fbx")


def build_tower_crane():
    clear_scene()
    m_yellow = get_or_create_material("MAT_CraneYellow", (0.95, 0.72, 0.05), 0.25, 0.38)
    m_concrete = get_or_create_material("MAT_BallastConcrete", (0.52, 0.53, 0.52), 0.0, 0.9)
    m_dark = get_or_create_material("MAT_SteelCable", (0.15, 0.16, 0.18), 0.85, 0.4)
    m_glass = get_or_create_material("MAT_CabGlass", (0.18, 0.3, 0.4), 0.1, 0.1)

    root = create_root("TowerCrane")
    add_box("BasePad", (4.2, 4.2, 0.7), (0, 0, 0.35), material=m_concrete, parent=root)
    add_box("MastTower", (1.35, 1.35, 18.0), (0, 0, 9.35), material=m_yellow, parent=root)
    add_box("SlewingCab", (1.6, 2.0, 1.8), (1.1, 0.2, 18.8), material=m_glass, parent=root)
    add_box("PeakMast", (1.2, 1.2, 3.2), (0, 0, 19.9), material=m_yellow, parent=root)
    add_box("MainJib", (1.0, 16.0, 1.1), (0, 7.5, 18.9), material=m_yellow, parent=root)
    add_box("CounterJib", (1.0, 6.2, 0.9), (0, -3.5, 18.8), material=m_yellow, parent=root)
    add_box("Counterweight", (1.8, 1.8, 1.6), (0, -5.8, 18.6), material=m_concrete, parent=root)
    add_box("Trolley", (1.1, 1.1, 0.45), (0, 10.0, 18.15), material=m_dark, parent=root)
    add_cylinder("Cable", 0.05, 6.0, 8, (0, 10.0, 15.0), material=m_dark, parent=root)
    add_box("HookBlock", (0.45, 0.45, 0.65), (0, 10.0, 11.8), material=m_dark, parent=root)
    export_fbx("Vehicles", "TowerCrane.fbx")


def build_worker_avatar():
    clear_scene()
    m_skin = get_or_create_material("MAT_Skin", (0.78, 0.58, 0.46), 0.0, 0.65)
    m_vest = get_or_create_material("MAT_HiVisVest", (0.95, 0.48, 0.04), 0.0, 0.6)
    m_pants = get_or_create_material("MAT_WorkPants", (0.16, 0.24, 0.36), 0.0, 0.8)
    m_hat = get_or_create_material("MAT_HardHat", (0.98, 0.8, 0.05), 0.1, 0.25)
    m_boots = get_or_create_material("MAT_WorkBoots", (0.18, 0.12, 0.08), 0.05, 0.7)

    root = create_root("WorkerAvatar")
    # Boots
    add_box("BootL", (0.14, 0.24, 0.14), (-0.12, 0.03, 0.07), material=m_boots, parent=root)
    add_box("BootR", (0.14, 0.24, 0.14), (0.12, 0.03, 0.07), material=m_boots, parent=root)
    # Legs
    add_cylinder("LegL", 0.09, 0.78, 12, (-0.12, 0, 0.53), material=m_pants, parent=root)
    add_cylinder("LegR", 0.09, 0.78, 12, (0.12, 0, 0.53), material=m_pants, parent=root)
    # Torso & Safety Vest
    add_box("Torso", (0.44, 0.24, 0.56), (0, 0, 1.18), material=m_vest, parent=root)
    # Arms
    add_cylinder("ArmL", 0.07, 0.52, 10, (-0.31, 0, 1.16), material=m_skin, parent=root)
    add_cylinder("ArmR", 0.07, 0.52, 10, (0.31, 0, 1.16), material=m_skin, parent=root)
    # Head & Hard Hat
    add_cylinder("Head", 0.13, 0.24, 14, (0, 0, 1.59), material=m_skin, parent=root)
    add_cylinder("HardHatDome", 0.155, 0.12, 16, (0, 0, 1.72), material=m_hat, parent=root)
    add_cylinder("HardHatBrim", 0.18, 0.025, 16, (0, 0.03, 1.66), material=m_hat, parent=root)
    export_fbx("Characters", "WorkerAvatar.fbx")


def build_city_props():
    # 1. StreetLamp
    clear_scene()
    m_pole = get_or_create_material("MAT_LampPole", (0.2, 0.22, 0.25), 0.8, 0.35)
    m_led = get_or_create_material("MAT_LampLED", (1.0, 0.95, 0.82), 0.0, 0.2)
    root = create_root("StreetLamp")
    add_cylinder("Base", 0.16, 0.4, 12, (0, 0, 0.2), material=m_pole, parent=root)
    add_cylinder("Pole", 0.08, 5.2, 12, (0, 0, 2.8), material=m_pole, parent=root)
    add_box("Arm", (0.12, 1.2, 0.1), (0, 0.55, 5.35), material=m_pole, parent=root)
    add_box("LampHead", (0.32, 0.55, 0.12), (0, 1.05, 5.28), material=m_led, parent=root)
    export_fbx("City", "StreetLamp.fbx")

    # 2. BankBuilding
    clear_scene()
    m_stone = get_or_create_material("MAT_Limestone", (0.82, 0.8, 0.75), 0.0, 0.72)
    m_glass = get_or_create_material("MAT_CurtainGlass", (0.16, 0.36, 0.48), 0.25, 0.12)
    m_gold = get_or_create_material("MAT_BrassTrim", (0.82, 0.65, 0.22), 0.9, 0.25)
    root = create_root("BankBuilding")
    add_box("Podium", (16.0, 12.0, 1.2), (0, 0, 0.6), material=m_stone, parent=root)
    add_box("MainTower", (13.0, 9.5, 11.0), (0, -0.5, 6.7), material=m_glass, parent=root)
    add_box("Cornice", (14.0, 10.2, 0.9), (0, -0.5, 12.4), material=m_stone, parent=root)
    add_box("SignBand", (8.0, 0.4, 1.0), (0, 4.4, 4.8), material=m_gold, parent=root)
    for x in (-4.8, -2.4, 2.4, 4.8):
        add_cylinder(f"Column_{x}", 0.45, 4.2, 14, (x, 4.7, 3.2), material=m_stone, parent=root)
    export_fbx("City", "BankBuilding.fbx")

    # 3. CityHall
    clear_scene()
    m_marble = get_or_create_material("MAT_Marble", (0.88, 0.87, 0.85), 0.0, 0.55)
    m_slate = get_or_create_material("MAT_SlateRoof", (0.2, 0.24, 0.29), 0.1, 0.6)
    m_glass = get_or_create_material("MAT_HallGlass", (0.2, 0.32, 0.4), 0.1, 0.15)
    root = create_root("CityHall")
    add_box("Steps", (18.0, 14.0, 1.0), (0, 0, 0.5), material=m_marble, parent=root)
    add_box("HallBody", (15.5, 11.0, 8.5), (0, -0.5, 5.25), material=m_marble, parent=root)
    add_box("Windows", (15.7, 10.2, 4.5), (0, -0.5, 5.5), material=m_glass, parent=root)
    add_box("Roof", (16.4, 11.8, 1.2), (0, -0.5, 10.0), material=m_slate, parent=root)
    add_cylinder("DomeBase", 3.2, 2.2, 20, (0, -0.5, 11.6), material=m_marble, parent=root)
    add_cylinder("Cupola", 2.4, 2.0, 20, (0, -0.5, 13.6), material=m_slate, parent=root)
    export_fbx("City", "CityHall.fbx")

    # 4. SupplyDepot
    clear_scene()
    m_metal = get_or_create_material("MAT_SidingMetal", (0.35, 0.42, 0.48), 0.65, 0.45)
    m_concrete = get_or_create_material("MAT_SlabConcrete", (0.58, 0.58, 0.56), 0.0, 0.85)
    m_accent = get_or_create_material("MAT_DepotOrange", (0.85, 0.35, 0.08), 0.2, 0.45)
    root = create_root("SupplyDepot")
    add_box("FloorSlab", (18.0, 14.0, 0.4), (0, 0, 0.2), material=m_concrete, parent=root)
    add_box("Warehouse", (14.0, 10.0, 6.0), (0, -1.0, 3.4), material=m_metal, parent=root)
    add_box("RoofOverhang", (15.2, 12.0, 0.5), (0, -0.2, 6.6), material=m_accent, parent=root)
    export_fbx("City", "SupplyDepot.fbx")

    # 5. MaterialPallet
    clear_scene()
    m_wood = get_or_create_material("MAT_PalletWood", (0.62, 0.46, 0.26), 0.0, 0.82)
    m_bag = get_or_create_material("MAT_CementBag", (0.76, 0.72, 0.64), 0.0, 0.9)
    root = create_root("MaterialPallet")
    add_box("Pallet", (1.2, 1.2, 0.16), (0, 0, 0.08), material=m_wood, parent=root)
    for row in range(3):
        for col in range(2):
            add_box(
                f"Bag_{row}_{col}",
                (0.5, 0.48, 0.18),
                (-0.28 + col * 0.56, 0, 0.25 + row * 0.19),
                material=m_bag,
                parent=root,
            )
    export_fbx("Construction", "MaterialPallet.fbx")


if __name__ == "__main__":
    build_excavator()
    build_concrete_mixer()
    build_dump_truck()
    build_tower_crane()
    build_worker_avatar()
    build_city_props()
    print("ALL CIVIL EMPIRE BLENDER ASSETS GENERATED.")
