"""Build three skinned Aurora drivers and save the Blender source and Unity FBXs."""

from pathlib import Path
import sys

import bpy

TOOLS = Path(__file__).resolve().parent
sys.path.insert(0, str(TOOLS))
sys.dont_write_bytecode = True
from aurora_geometry import MATERIALS, MeshBuffer, build_palette, material
from aurora_people import create_person

ROOT = TOOLS.parents[1]
DESTINATION = ROOT / "Assets" / "04_NhanVat" / "Resources" / "AuroraDrivers"
SOURCE = ROOT / "Art" / "AuroraIsland" / "Aurora-Drivers.blend"

DRIVERS = (
    ("Driver_Minh", "local", "2F6598", "5EBED1", "07"),
    ("Driver_Linh", "visitor", "A53E38", "F4AD67", "21"),
    ("Driver_Khai", "marshal", "314947", "79C780", "38"),
)


def suit_details(mesh, number):
    if hasattr(mesh, "garment_profile"):
        from aurora_realistic_outfits import _front, _surface_patch
        profile = mesh.garment_profile
        _surface_patch(mesh, profile, -.120, -.060, 1.242, 1.279, "driver_patch", .0025)
        point = _front(profile, -.090, 1.251, .006)
        mesh.text(number, point, .022, "white", "Chest")
        return
    mesh.box((-.090, -.091, 1.255), (.070, .014, .045), "driver_patch", .005, "Chest")
    mesh.text(number, (-.09, -.100, 1.254), .027, "white", "Chest")
    for side, arm in ((-1, "RightUpperArm"), (1, "LeftUpperArm")):
        mesh.tube((side * .174, -.025, 1.350), (side * .201, -.027, 1.315),
                  .009, "driver_patch", .006, 9, arm)


def export(driver, palette, scene, display_x):
    label, role, fabric, accent, number = driver
    cloth_key = {"local": "polo", "visitor": "jacket", "marshal": "hi_vis"}[role]
    colors = {**palette, cloth_key: material(label + "_Cloth", fabric, .80),
              "driver_patch": material(label + "_Patch", accent, .66)}
    if role == "marshal":
        colors["reflective"] = colors["driver_patch"]
    collection = bpy.data.collections.new(label)
    scene.collection.children.link(collection)
    body, rig = create_person(MeshBuffer(colors), role, collection, label,
                              separate_head=True, outfit=lambda mesh: suit_details(mesh, number))
    body.name = label + "_Body"
    for part in rig.children:
        if part != body:
            part.name = label + "_Head"
        missing = [vertex.index for vertex in part.data.vertices
                   if abs(sum(group.weight for group in vertex.groups) - 1) > .0001]
        if missing:
            raise ValueError(f"{label}/{part.name} has {len(missing)} unweighted vertices")

    bpy.ops.object.select_all(action="DESELECT")
    for part in collection.objects:
        part.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(filepath=str(DESTINATION / (label + ".fbx")),
                             use_selection=True, object_types={"MESH", "ARMATURE"},
                             global_scale=1, apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", add_leaf_bones=False,
                             bake_anim=False, mesh_smooth_type="FACE")
    rig.location.x = display_x
    print(f"Exported {label}, {len(rig.data.bones)} bones, {len(rig.children)} skinned meshes", flush=True)


def main():
    DESTINATION.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    MATERIALS.clear()
    scene = bpy.context.scene
    scene.name = "Aurora · Tay đua"
    scene.unit_settings.system = "METRIC"
    palette = build_palette()
    for index, driver in enumerate(DRIVERS):
        export(driver, palette, scene, (index - 1) * .95)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE))


if __name__ == "__main__":
    main()
