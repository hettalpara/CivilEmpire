import bpy
import math
import os

OUTPUT_DIR = r"E:\UnityProjects\CivilEmpire\Assets\CivilEmpire\Models\Phase1"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_mat(name, base_color, metallic=0.0, roughness=0.6):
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


def create_empty(name, location=(0, 0, 0), parent=None):
    obj = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(obj)
    obj.location = location
    if parent:
        obj.parent = parent
    return obj


def add_box(name, size, location=(0, 0, 0), rotation=(0, 0, 0), mat=None, parent=None):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=location, rotation=rotation)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if mat:
        obj.data.materials.append(mat)
    if parent:
        obj.parent = parent
    return obj


def add_cyl(name, r, depth, verts=16, location=(0, 0, 0), rotation=(0, 0, 0), mat=None, parent=None):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=location, rotation=rotation)
    obj = bpy.context.active_object
    obj.name = name
    if mat:
        obj.data.materials.append(mat)
    if parent:
        obj.parent = parent
    return obj


def add_cone(name, r1, r2, depth, verts=16, location=(0, 0, 0), mat=None, parent=None):
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=location)
    obj = bpy.context.active_object
    obj.name = name
    if mat:
        obj.data.materials.append(mat)
    if parent:
        obj.parent = parent
    return obj


def add_ico(name, r, subdivisions=2, location=(0, 0, 0), scale=(1, 1, 1), mat=None, parent=None):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=subdivisions, radius=r, location=location)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if mat:
        obj.data.materials.append(mat)
    if parent:
        obj.parent = parent
    return obj


def export_fbx(filename):
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    path = os.path.join(OUTPUT_DIR, filename)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=False,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
    )
    print(f"Exported {path}")


def build_articulated_player():
    clear_scene()
    m_skin = get_mat("P1_Skin", (0.80, 0.60, 0.47), 0.0, 0.65)
    m_vest = get_mat("P1_HiVisOrange", (0.96, 0.44, 0.04), 0.0, 0.55)
    m_stripe = get_mat("P1_Reflective", (0.92, 0.95, 0.30), 0.2, 0.25)
    m_shirt = get_mat("P1_WorkShirt", (0.20, 0.28, 0.38), 0.0, 0.78)
    m_pants = get_mat("P1_CargoPants", (0.16, 0.20, 0.26), 0.0, 0.85)
    m_boots = get_mat("P1_Boots", (0.14, 0.10, 0.07), 0.05, 0.72)
    m_hat = get_mat("P1_HardHatWhite", (0.96, 0.96, 0.94), 0.15, 0.22)

    root = create_empty("PlayerRig", (0, 0, 0))
    hips = create_empty("Hips", (0, 0, 0.92), parent=root)

    # Torso & Reflective Safety Vest
    torso = create_empty("Torso", (0, 0, 0.06), parent=hips)
    add_box("VestBody", (0.44, 0.25, 0.52), (0, 0, 0.26), mat=m_vest, parent=torso)
    add_box("ReflectiveBand", (0.45, 0.26, 0.08), (0, 0, 0.18), mat=m_stripe, parent=torso)
    add_box("CollarShirt", (0.36, 0.22, 0.10), (0, 0, 0.53), mat=m_shirt, parent=torso)

    # Head & Engineer Hard Hat
    head_pivot = create_empty("HeadPivot", (0, 0, 0.58), parent=torso)
    add_cyl("Neck", 0.065, 0.10, 12, (0, 0, 0.04), mat=m_skin, parent=head_pivot)
    add_ico("HeadMesh", 0.135, 2, (0, 0, 0.18), (0.92, 0.98, 1.08), mat=m_skin, parent=head_pivot)
    add_cyl("HardHatDome", 0.155, 0.13, 18, (0, 0, 0.29), mat=m_hat, parent=head_pivot)
    add_cyl("HardHatBrim", 0.185, 0.024, 18, (0, 0.035, 0.235), mat=m_hat, parent=head_pivot)

    # Left & Right Arms (pivoted at shoulders)
    for side, sx in (("L", -0.29), ("R", 0.29)):
        arm_p = create_empty(f"ArmPivot_{side}", (sx, 0, 0.48), parent=torso)
        add_cyl(f"Sleeve_{side}", 0.075, 0.18, 12, (0, 0, -0.09), mat=m_shirt, parent=arm_p)
        add_cyl(f"Forearm_{side}", 0.062, 0.34, 12, (0, 0, -0.34), mat=m_skin, parent=arm_p)
        add_box(f"Hand_{side}", (0.08, 0.09, 0.11), (0, 0, -0.54), mat=m_skin, parent=arm_p)

    # Left & Right Legs (pivoted at hips)
    for side, lx in (("L", -0.12), ("R", 0.12)):
        leg_p = create_empty(f"LegPivot_{side}", (lx, 0, 0.0), parent=hips)
        add_cyl(f"LegMesh_{side}", 0.095, 0.72, 12, (0, 0, -0.38), mat=m_pants, parent=leg_p)
        add_box(f"Boot_{side}", (0.14, 0.25, 0.15), (0, 0.03, -0.82), mat=m_boots, parent=leg_p)

    export_fbx("ArticulatedEngineer.fbx")


def build_trees():
    # Broadleaf Tree
    clear_scene()
    m_bark = get_mat("P1_TreeBark", (0.34, 0.22, 0.13), 0.0, 0.92)
    m_leaf1 = get_mat("P1_LeafDark", (0.16, 0.42, 0.14), 0.0, 0.78)
    m_leaf2 = get_mat("P1_LeafLight", (0.24, 0.54, 0.18), 0.0, 0.75)

    root = create_empty("BroadleafTree")
    add_cyl("Trunk", 0.26, 3.2, 10, (0, 0, 1.6), mat=m_bark, parent=root)
    add_cyl("BranchA", 0.12, 1.5, 8, (0.5, 0.2, 3.0), (0, math.radians(38), 0), mat=m_bark, parent=root)
    add_cyl("BranchB", 0.11, 1.4, 8, (-0.5, -0.2, 3.2), (0, math.radians(-35), 0), mat=m_bark, parent=root)
    add_ico("CanopyMain", 1.75, 2, (0, 0, 4.4), (1.15, 1.15, 0.95), mat=m_leaf1, parent=root)
    add_ico("CanopyTop", 1.35, 2, (0.3, -0.2, 5.4), (1.0, 1.0, 0.9), mat=m_leaf2, parent=root)
    add_ico("CanopySide", 1.25, 2, (-1.0, 0.4, 4.1), (1.0, 1.0, 0.88), mat=m_leaf2, parent=root)
    export_fbx("BroadleafTree.fbx")

    # Pine Tree
    clear_scene()
    m_bark = get_mat("P1_PineBark", (0.30, 0.18, 0.11), 0.0, 0.92)
    m_pine = get_mat("P1_PineNeedles", (0.12, 0.34, 0.15), 0.0, 0.82)
    root = create_empty("PineTree")
    add_cyl("Trunk", 0.22, 2.8, 10, (0, 0, 1.4), mat=m_bark, parent=root)
    add_cone("Tier1", 1.8, 0.35, 2.4, 12, (0, 0, 3.0), mat=m_pine, parent=root)
    add_cone("Tier2", 1.4, 0.25, 2.2, 12, (0, 0, 4.4), mat=m_pine, parent=root)
    add_cone("Tier3", 0.95, 0.02, 1.9, 12, (0, 0, 5.7), mat=m_pine, parent=root)
    export_fbx("PineTree.fbx")


def build_site_props_and_neighborhood():
    # Boundary Concrete/Steel Fence Segment (6m wide)
    clear_scene()
    m_conc = get_mat("P1_WallConcrete", (0.64, 0.64, 0.62), 0.0, 0.88)
    m_metal = get_mat("P1_FenceSteel", (0.28, 0.34, 0.40), 0.55, 0.50)
    m_warn = get_mat("P1_HazardYellow", (0.94, 0.72, 0.06), 0.1, 0.35)
    root = create_empty("BoundaryWallSegment")
    add_box("BasePlinth", (6.0, 0.45, 0.75), (0, 0, 0.375), mat=m_conc, parent=root)
    add_box("FencePanel", (5.6, 0.10, 1.55), (0, 0, 1.52), mat=m_metal, parent=root)
    add_box("HazardStripe", (5.6, 0.13, 0.18), (0, 0, 2.20), mat=m_warn, parent=root)
    add_box("PostL", (0.26, 0.48, 2.45), (-2.9, 0, 1.225), mat=m_conc, parent=root)
    add_box("PostR", (0.26, 0.48, 2.45), (2.9, 0, 1.225), mat=m_conc, parent=root)
    export_fbx("BoundaryWall.fbx")

    # Safety Cone
    clear_scene()
    m_orange = get_mat("P1_ConeOrange", (0.96, 0.34, 0.03), 0.0, 0.38)
    m_white = get_mat("P1_ConeStripe", (0.95, 0.95, 0.95), 0.0, 0.25)
    m_base = get_mat("P1_ConeBlack", (0.08, 0.08, 0.09), 0.0, 0.8)
    root = create_empty("TrafficCone")
    add_box("Base", (0.46, 0.46, 0.06), (0, 0, 0.03), mat=m_base, parent=root)
    add_cone("Body", 0.18, 0.05, 0.72, 14, (0, 0, 0.42), mat=m_orange, parent=root)
    add_cyl("Stripe", 0.135, 0.14, 14, (0, 0, 0.45), mat=m_white, parent=root)
    export_fbx("TrafficCone.fbx")

    # Plot Info / Deed Signboard
    clear_scene()
    m_steel = get_mat("P1_SignSteel", (0.22, 0.24, 0.28), 0.75, 0.4)
    m_board = get_mat("P1_SignBoard", (0.12, 0.34, 0.56), 0.05, 0.35)
    m_frame = get_mat("P1_SignYellow", (0.95, 0.72, 0.06), 0.15, 0.35)
    root = create_empty("InfoSignboard")
    add_cyl("PostL", 0.06, 2.2, 10, (-0.85, 0, 1.1), mat=m_steel, parent=root)
    add_cyl("PostR", 0.06, 2.2, 10, (0.85, 0, 1.1), mat=m_steel, parent=root)
    add_box("Frame", (2.1, 0.12, 1.15), (0, 0, 1.75), mat=m_frame, parent=root)
    add_box("Panel", (1.92, 0.15, 0.96), (0, 0, 1.75), mat=m_board, parent=root)
    export_fbx("InfoSignboard.fbx")

    # Nearby Residential Building
    clear_scene()
    m_stucco = get_mat("P1_Stucco", (0.86, 0.82, 0.74), 0.0, 0.78)
    m_roof = get_mat("P1_RoofTile", (0.48, 0.22, 0.16), 0.0, 0.70)
    m_glass = get_mat("P1_HouseGlass", (0.18, 0.36, 0.48), 0.15, 0.12)
    m_door = get_mat("P1_HouseDoor", (0.38, 0.22, 0.12), 0.0, 0.65)
    root = create_empty("NearbyHouse")
    add_box("Foundation", (11.0, 9.0, 0.6), (0, 0, 0.3), mat=m_stucco, parent=root)
    add_box("MainMass", (10.4, 8.4, 6.2), (0, 0, 3.7), mat=m_stucco, parent=root)
    add_box("RoofSlab", (11.4, 9.4, 0.65), (0, 0, 7.1), mat=m_roof, parent=root)
    add_box("RoofCrown", (8.2, 6.6, 0.95), (0, 0, 7.9), mat=m_roof, parent=root)
    add_box("FrontDoor", (1.4, 0.25, 2.4), (0, 4.22, 1.8), mat=m_door, parent=root)
    for wx in (-3.2, 3.2):
        for wz in (2.2, 5.0):
            add_box(f"Win_{wx}_{wz}", (1.8, 0.25, 1.3), (wx, 4.22, wz), mat=m_glass, parent=root)
    export_fbx("NearbyHouse.fbx")

    # Nearby Commercial Office Building
    clear_scene()
    m_concrete = get_mat("P1_OfficeConcrete", (0.72, 0.74, 0.77), 0.0, 0.7)
    m_curtain = get_mat("P1_OfficeGlass", (0.16, 0.34, 0.46), 0.35, 0.10)
    m_trim = get_mat("P1_OfficeTrim", (0.18, 0.20, 0.24), 0.7, 0.35)
    root = create_empty("NearbyOffice")
    add_box("Podium", (15.0, 12.0, 3.6), (0, 0, 1.8), mat=m_concrete, parent=root)
    add_box("TowerGlass", (13.2, 10.2, 12.0), (0, 0, 9.6), mat=m_curtain, parent=root)
    for fz in (6.2, 9.6, 13.0, 15.8):
        add_box(f"FloorBand_{fz}", (13.7, 10.7, 0.45), (0, 0, fz), mat=m_trim, parent=root)
    export_fbx("NearbyOffice.fbx")


if __name__ == "__main__":
    build_articulated_player()
    build_trees()
    build_site_props_and_neighborhood()
    print("ALL PHASE 1 BLENDER ASSETS EXPORTED.")
