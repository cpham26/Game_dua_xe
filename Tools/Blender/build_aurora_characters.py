"""Build, round-trip check and optionally install all six Aurora humanoids.

The default output is an authored build folder outside Unity's Assets tree.
Only --install replaces the six production FBXs, preserving their .meta files.
"""

import argparse
import hashlib
import json
import math
from pathlib import Path
import shutil
import sys

import bpy

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[1]
sys.path.insert(0, str(TOOLS))
sys.dont_write_bytecode = True

from aurora_geometry import MATERIALS, MeshBuffer, build_palette, material
from aurora_people import create_person
from build_aurora_drivers import DRIVERS, suit_details
from build_aurora_kit import camera, light, place, setup_render


NPCS = (
    ("NPC_Duy", "local", "Duy"),
    ("NPC_Lan", "visitor", "Lan"),
    ("NPC_Khoa", "marshal", "Khoa"),
)
BONES = {"Hips", "Spine", "Chest", "Neck", "Head"} | {
    side + part
    for side in ("Left", "Right")
    for part in ("Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes")
}


def arguments():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "Art" / "AuroraIsland" / "Character-Build")
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--samples", type=int, default=40)
    parser.add_argument("--install", action="store_true")
    parser.add_argument("--classic", action="store_true", help="Build the previous simple meshes for comparison only")
    parser.add_argument("--pack-source", type=Path, help="Pack only the selected CC0 source objects into the project")
    return parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])


def pack_source(source):
    from aurora_realistic_heads import SOURCE_OBJECT_NAMES as head_names
    from aurora_realistic_outfits import SOURCE_OBJECT_NAMES as hand_names

    names = sorted(set(head_names) | set(hand_names))
    destination = ROOT / "Art" / "AuroraIsland" / "Character-Sources" / "Aurora-Human-Foundation.blend"
    destination.parent.mkdir(parents=True, exist_ok=True)
    with bpy.data.libraries.load(str(source), link=False) as (available, loaded):
        missing = set(names) - set(available.objects)
        if missing:
            raise ValueError("Missing CC0 source objects: " + repr(sorted(missing)))
        loaded.objects = names
    objects = [obj for obj in loaded.objects if obj is not None]
    manifest = []
    for obj in objects:
        metadata = obj.asset_data
        manifest.append({
            "object": obj.name,
            "author": getattr(metadata, "author", "") if metadata else "",
            "license": getattr(metadata, "license", "") if metadata else "",
            "copyright": getattr(metadata, "copyright", "") if metadata else "",
            "description": getattr(metadata, "description", "") if metadata else "",
        })
    bpy.data.libraries.write(str(destination), set(objects), fake_user=True, compress=True)
    (destination.parent / "source-manifest.json").write_text(
        json.dumps({"bundle": "Blender Human Base Meshes v1.4.1", "objects": manifest}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    print("Packed character foundation:", destination, flush=True)


def validate_model(label, rig, parts, separate_head):
    actual_bones = {bone.name for bone in rig.data.bones}
    if actual_bones != BONES:
        raise ValueError(f"{label}: changed skeleton: {sorted(actual_bones ^ BONES)}")
    if len(parts) != (2 if separate_head else 1):
        raise ValueError(f"{label}: incorrect number of skinned meshes")
    stats = {"id": label, "bones": len(actual_bones), "vertices": 0, "triangles": 0, "meshes": []}
    for part in parts:
        data = part.data
        data.calc_loop_triangles()
        if not data.vertices or not data.polygons:
            raise ValueError(f"{label}: empty mesh {part.name}")
        for vertex in data.vertices:
            if not all(math.isfinite(value) for value in vertex.co):
                raise ValueError(f"{label}: non-finite position")
            if abs(sum(group.weight for group in vertex.groups) - 1.0) > .0001:
                raise ValueError(f"{label}: unnormalized skin weights at {part.name}/{vertex.index}")
        if any(group.name not in BONES for group in part.vertex_groups):
            raise ValueError(f"{label}: unknown skin joint")
        if data.shape_keys:
            surface_ratios = {}
            for shape in list(data.shape_keys.key_blocks)[1:]:
                if abs(shape.value) > .00001:
                    raise ValueError(f"{label}: standing model must start with {shape.name} at zero")
                hand = shape.name.removesuffix("Grip") + "Hand"
                for index, point in enumerate(shape.data):
                    distance = (point.co - data.vertices[index].co).length
                    if distance > .17:
                        raise ValueError(f"{label}: excessive {shape.name} morph delta at {index}: {distance}")
                    if distance > .00001:
                        influences = {part.vertex_groups[g.group].name: g.weight for g in data.vertices[index].groups}
                        if influences.get(hand, 0) < .95:
                            raise ValueError(f"{label}: {shape.name} changes non-hand vertex {index}: "
                                             f"delta={distance:.6f}, weights={influences}, expected={hand}")
                minimum_ratio = 1.0
                for triangle in data.loop_triangles:
                    original = [data.vertices[i].co for i in triangle.vertices]
                    target = [shape.data[i].co for i in triangle.vertices]
                    if not any((a - b).length > .00001 for a, b in zip(original, target)):
                        continue
                    area = (original[1] - original[0]).cross(original[2] - original[0]).length
                    if area <= 1e-10:
                        continue
                    # Check both the selector grip and the fully closed hand.
                    # Bounds and finite-vertex checks cannot detect flat tips.
                    for weight in (.45, 1.0):
                        posed = [a.lerp(b, weight) for a, b in zip(original, target)]
                        ratio = (posed[1] - posed[0]).cross(posed[2] - posed[0]).length / area
                        if ratio < .02:
                            raise ValueError(f"{label}: {shape.name} collapses a finger surface "
                                             f"at weight {weight}: area ratio={ratio:.6f}")
                        minimum_ratio = min(minimum_ratio, ratio)
                surface_ratios[shape.name] = round(minimum_ratio, 6)
            stats["grip_min_triangle_area_ratios"] = surface_ratios
        if not any(mod.type == "ARMATURE" and mod.object == rig for mod in part.modifiers):
            raise ValueError(f"{label}: missing armature modifier")
        stats["vertices"] += len(data.vertices)
        stats["triangles"] += len(data.loop_triangles)
        stats["meshes"].append({"name": part.name, "vertices": len(data.vertices), "triangles": len(data.loop_triangles)})
    if stats["triangles"] > 120000:
        raise ValueError(f"{label}: excessive gameplay mesh budget: {stats['triangles']} triangles")
    if separate_head and {part.name for part in parts} != {label + "_Body", label + "_Head"}:
        raise ValueError(f"{label}: cockpit head/body names were not preserved")
    points = [vertex.co for part in parts for vertex in part.data.vertices]
    low = [min(point[axis] for point in points) for axis in range(3)]
    high = [max(point[axis] for point in points) for axis in range(3)]
    if low[2] < -.025 or low[2] > .05 or not 1.55 <= high[2] <= 1.95:
        raise ValueError(f"{label}: changed character ground/head bounds: {low} to {high}")
    if high[0] - low[0] > 1.3 or high[1] - low[1] > .75:
        raise ValueError(f"{label}: oversized parts would not fit the existing walking/cockpit rig")
    stats["bounds_min_m"] = [round(value, 6) for value in low]
    stats["bounds_max_m"] = [round(value, 6) for value in high]
    return stats


def build_model(scene, label, role, palette, output, driver=None, detail="realistic"):
    collection = bpy.data.collections.new(label)
    scene.collection.children.link(collection)
    colors = dict(palette)
    if driver:
        _, _, fabric, accent, number = driver
        cloth_key = {"local": "polo", "visitor": "jacket", "marshal": "hi_vis"}[role]
        colors[cloth_key] = material(label + "_Cloth", fabric, .80)
        colors["driver_patch"] = material(label + "_Patch", accent, .66)
        if role == "marshal":
            colors["reflective"] = colors["driver_patch"]
        outfit = lambda mesh: suit_details(mesh, number)
    else:
        outfit = None
    body, rig = create_person(MeshBuffer(colors), role, collection, label,
                              separate_head=bool(driver), outfit=outfit, detail=detail)
    if not driver:
        # Match the resident FBX hierarchy used by the existing island prefabs.
        root = bpy.data.objects.new(label, None)
        collection.objects.link(root)
        root.empty_display_size = .27
        rig.parent = root
    if driver:
        body.name = label + "_Body"
        for part in rig.children:
            if part.type == "MESH" and part != body:
                part.name = label + "_Head"
    parts = [part for part in rig.children if part.type == "MESH"]
    stats = validate_model(label, rig, parts, bool(driver))
    rig["Aurora character detail"] = detail
    rig["Skeleton contract"] = "21 bones; A-pose; +Z up; -Y front"
    folder = output / ("Drivers" if driver else "Residents")
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / (label + ".fbx")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH", "ARMATURE", "EMPTY"},
        global_scale=1, apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z", axis_up="Y", add_leaf_bones=False, bake_anim=False,
        mesh_smooth_type="FACE", use_mesh_modifiers=True,
    )
    stats["file"] = str(path.relative_to(output))
    stats["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
    print("Built", label, stats["triangles"], "triangles", flush=True)
    return collection, stats


def studio_scene(name, assets, keys, portrait=False, samples=40):
    scene = bpy.data.scenes.new(name)
    setup_render(scene, name, (1500, 900) if not portrait else (1000, 1200), samples, exposure=.12)
    scene.world.node_tree.nodes["Background"].inputs["Color"].default_value = (.15, .18, .24, 1)
    scene.world.node_tree.nodes["Background"].inputs["Strength"].default_value = .38
    palette = {"floor": material("Character studio floor", "26313F", .8)}
    floor = MeshBuffer(palette)
    floor.box((0, 0, -.035), (200, 200, .05), "floor")
    floor.finish("Studio floor", scene.collection)
    for index, key in enumerate(keys):
        x = (index - (len(keys) - 1) * .5) * 1.0
        place(scene, assets, key, (x, 0, 0), yaw=-4 if index % 2 else 4)
    if portrait:
        camera(scene, (.25, -1.17, 1.64), (0, 0, 1.54), 73)
    else:
        camera(scene, (2.1, -7.8, 2.1), (0, 0, .94), 58)
    light(scene, "Portrait key", "AREA", (-2.4, -3.5, 4.0), 400, (1.0, .87, .77), (0, 0, 1.3), 3.0)
    light(scene, "Portrait fill", "AREA", (2.5, -1.0, 2.5), 170, (.72, .84, 1.0), (0, 0, 1.2), 2.6)
    light(scene, "Hair rim", "AREA", (0, 1.5, 3.0), 260, (.85, .93, 1.0), (0, 0, 1.5), 2.2)
    return scene


def roundtrip_check(output, rows):
    for row in rows:
        scene = bpy.data.scenes.new("Verify " + row["id"])
        bpy.context.window.scene = scene
        before = set(bpy.data.objects)
        bpy.ops.import_scene.fbx(filepath=str(output / row["file"]), use_anim=False)
        imported = set(bpy.data.objects) - before
        rigs = [obj for obj in imported if obj.type == "ARMATURE"]
        meshes = [obj for obj in imported if obj.type == "MESH"]
        if len(rigs) != 1 or {bone.name for bone in rigs[0].data.bones} != BONES:
            raise ValueError(row["id"] + ": rig lost during FBX round trip")
        expected = {mesh["name"] for mesh in row["meshes"]}
        actual = {mesh.name.rsplit(".", 1)[0] if mesh.name[-3:].isdigit() else mesh.name for mesh in meshes}
        if row["id"].startswith("Driver_") and not expected.issubset(actual):
            raise ValueError(row["id"] + ": driver mesh names changed during round trip: " + repr(actual))
        if not meshes or sum(len(mesh.data.vertices) for mesh in meshes) == 0:
            raise ValueError(row["id"] + ": no FBX mesh data")
        for mesh in meshes:
            if mesh.data.shape_keys:
                for shape in list(mesh.data.shape_keys.key_blocks)[1:]:
                    if abs(shape.value) > .00001:
                        raise ValueError(row["id"] + ": FBX retained a closed hand in the rest pose")
            for vertex in mesh.data.vertices:
                if abs(sum(group.weight for group in vertex.groups) - 1) > .0002:
                    raise ValueError(row["id"] + ": skin weights lost during FBX round trip")
        for obj in imported:
            bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.scenes.remove(scene)
        row["fbx_roundtrip"] = "PASS"


def install(output, rows):
    for row in rows:
        label = row["id"]
        folder = ROOT / "Assets" / "04_NhanVat"
        if label.startswith("Driver_"):
            folder = folder / "Resources" / "AuroraDrivers"
        destination = folder / (label + ".fbx")
        meta = Path(str(destination) + ".meta")
        if not destination.is_file() or not meta.is_file():
            raise ValueError("Expected existing production model and metadata: " + str(destination))
        original_meta = meta.read_bytes()
        shutil.copy2(output / row["file"], destination)
        if meta.read_bytes() != original_meta:
            raise ValueError("Production metadata changed unexpectedly: " + str(meta))
    source = ROOT / "Art" / "AuroraIsland" / "Aurora-Characters.blend"
    shutil.copy2(output / "Aurora-Characters.blend", source)
    shutil.copy2(output / "Character-Catalog.json", source.parent / "Character-Catalog.json")
    print("Installed all six character FBXs, preserving existing Unity metadata.", flush=True)


def main():
    args = arguments()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    if args.pack_source:
        pack_source(args.pack_source.resolve())
        bpy.ops.wm.read_factory_settings(use_empty=True)
    MATERIALS.clear()
    scene = bpy.context.scene
    scene.name = "00 · Character sources"
    scene.unit_settings.system = "METRIC"
    palette = build_palette()
    assets, rows = {}, []
    detail = "classic" if args.classic else "realistic"
    for driver in DRIVERS:
        label, role = driver[:2]
        assets[label], row = build_model(scene, label, role, palette, output, driver, detail)
        rows.append(row)
    for label, role, _ in NPCS:
        assets[label], row = build_model(scene, label, role, palette, output, detail=detail)
        rows.append(row)
    previews = [
        (studio_scene("01 · Drivers", assets, [driver[0] for driver in DRIVERS], samples=args.samples), "01-Drivers-Fullbody.png"),
        (studio_scene("02 · Residents", assets, [npc[0] for npc in NPCS], samples=args.samples), "02-Residents-Fullbody.png"),
    ]
    for index, driver in enumerate(DRIVERS):
        previews.append((studio_scene(driver[0] + " · Portrait", assets, [driver[0]], True, args.samples),
                         f"{index + 3:02d}-{driver[0]}-Portrait.png"))
    for preview, filename in previews:
        preview.render.filepath = str(output / "Preview" / filename)
    bpy.context.window.scene = previews[0][0]
    bpy.ops.wm.save_as_mainfile(filepath=str(output / "Aurora-Characters.blend"), compress=True)
    roundtrip_check(output, rows)
    catalog = {"detail": detail, "count": len(rows), "skeleton_bones": 21, "models": rows}
    (output / "Character-Catalog.json").write_text(json.dumps(catalog, ensure_ascii=False, indent=2), encoding="utf-8")
    if args.render:
        (output / "Preview").mkdir(exist_ok=True)
        for preview, _ in previews:
            bpy.context.window.scene = preview
            bpy.ops.render.render(write_still=True, scene=preview.name)
    if args.install:
        if args.classic:
            raise ValueError("Refusing to install comparison-only classic geometry")
        install(output, rows)
    print("AURORA_CHARACTERS_COMPLETE " + str(output / "Character-Catalog.json"), flush=True)


if __name__ == "__main__":
    main()
