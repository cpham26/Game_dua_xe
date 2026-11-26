"""Build and export the original Aurora asset library with three Blender previews."""

import argparse
import json
import math
import os
from pathlib import Path
import sys

import bpy
from mathutils import Vector


TOOLS = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(TOOLS))
from aurora_buildings import bay_cafe, harbour_market, pit_garage, townhouse, waterfront_hotel
from aurora_geometry import MeshBuffer, build_palette
from aurora_people import create_person
from aurora_props import bench, bollard, bus_shelter, palm, pine, race_barrier, rally_marker, street_bin, streetlamp, traffic_signal


BUILDINGS = [
    ("Townhouse_Teal", "Nhà phố Tiệm Lụa", lambda mesh: townhouse(mesh, True)),
    ("Townhouse_Peach", "Nhà phố Nhà Vườn", lambda mesh: townhouse(mesh, False)),
    ("Bay_Cafe", "Quán cà phê ven vịnh", bay_cafe),
    ("Harbour_Market", "Chợ bến tàu", harbour_market),
    ("Waterfront_Hotel", "Khách sạn ven vịnh", waterfront_hotel),
    ("Pit_Garage", "Xưởng và khu pit trường đua", pit_garage),
]
PROPS = [
    ("Street_Lamp", "Đèn đường", streetlamp),
    ("Traffic_Signal", "Cột đèn tín hiệu", traffic_signal),
    ("Bus_Shelter", "Nhà chờ xe buýt", bus_shelter),
    ("Bench", "Ghế vỉa hè", bench),
    ("Street_Bin", "Thùng rác", street_bin),
    ("Bollard", "Trụ chắn vỉa hè", bollard),
    ("Palm", "Cây cọ ven biển", palm),
    ("Pine", "Cây thông đường đèo", pine),
    ("Rally_Marker", "Biển hướng đèo đất", rally_marker),
    ("Race_Barrier", "Rào chắn trường đua", race_barrier),
]
CHARACTERS = [
    ("NPC_Duy", "Duy · cư dân ven vịnh", "local"),
    ("NPC_Lan", "Lan · khách tham quan", "visitor"),
    ("NPC_Khoa", "Khoa · điều phối trường đua", "marshal"),
]


def register_collection(scene, name):
    collection = bpy.data.collections.new(name)
    scene.collection.children.link(collection)
    return collection


def fbx_directory(catalog_dir, kind=None):
    if catalog_dir == TOOLS.parents[1] / "Art" / "AuroraIsland":
        assets = TOOLS.parents[1] / "Assets"
        return assets / "04_NhanVat" if kind == "npc" else assets / "05_DiaHinh" / "Art"
    return catalog_dir / "FBX"


def export_asset(scene, catalog_dir, key, label, kind, build, palette):
    collection = register_collection(scene, key + " · " + label)
    root = bpy.data.objects.new(key, None)
    collection.objects.link(root)
    root.empty_display_size = .27
    root["Tên"] = label
    root["Nhóm"] = kind
    buffer = MeshBuffer(palette)
    if kind == "npc":
        mesh, rig = create_person(buffer, build, collection, key)
        rig.parent = root
        bone_count = len(rig.data.bones)
        if any(abs(sum(group.weight for group in vertex.groups) - 1) > .0001 for vertex in mesh.data.vertices):
            raise ValueError(f"{key} contains unweighted vertices")
    else:
        build(buffer)
        mesh = buffer.finish(key + " · Mesh", collection)
        mesh.parent = root
        bone_count = 0
    low = [min(vertex.co[axis] for vertex in mesh.data.vertices) for axis in range(3)]
    high = [max(vertex.co[axis] for vertex in mesh.data.vertices) for axis in range(3)]
    if not all(math.isfinite(value) for value in low + high) or abs(low[2]) > .075:
        raise ValueError(f"{key} has invalid bounds {low} to {high}")
    if abs(low[2]) > 1e-6:
        for vertex in mesh.data.vertices:
            vertex.co.z -= low[2]
        mesh.data.update()
    mesh.data.calc_loop_triangles()
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = root
    folder = fbx_directory(catalog_dir, kind)
    folder.mkdir(parents=True, exist_ok=True)
    fbx = folder / (key + ".fbx")
    bpy.ops.export_scene.fbx(filepath=str(fbx), use_selection=True, object_types={"MESH", "ARMATURE", "EMPTY"},
                             global_scale=1, apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", add_leaf_bones=False, bake_anim=False,
                             mesh_smooth_type="FACE", use_mesh_modifiers=True)
    if not fbx.is_file() or fbx.stat().st_size < 1024:
        raise ValueError(f"FBX export missing: {fbx}")
    row = dict(id=key, name=label, group=kind, file=Path(os.path.relpath(fbx, catalog_dir)).as_posix(),
               dimensions_m=[round(b - a, 3) for a, b in zip(low, high)],
               vertices=len(mesh.data.vertices), triangles=len(mesh.data.loop_triangles),
               materials=len(mesh.data.materials))
    if bone_count:
        row["bones"] = bone_count
        row["rest_pose"] = "A-pose"
    return collection, root, row


def place(scene, assets, key, location, yaw=0, scale=1, label=None):
    item = bpy.data.objects.new(label or key, None)
    scene.collection.objects.link(item)
    item.instance_type = "COLLECTION"
    item.instance_collection = assets[key]
    item.empty_display_size = .25
    item.location = location
    item.rotation_euler.z = math.radians(yaw)
    item.scale = (scale, scale, scale)
    return item


def light(scene, name, kind, position, power, color, target=None, size=5):
    data = bpy.data.lights.new(name, kind)
    data.energy, data.color = power, color
    if kind == "AREA":
        data.shape = "DISK"
        data.size = size
    if kind == "SUN":
        data.angle = math.radians(size)
    obj = bpy.data.objects.new(name, data)
    scene.collection.objects.link(obj)
    obj.location = position
    if target is not None:
        obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def camera(scene, position, target, lens):
    data = bpy.data.cameras.new("Camera preview")
    data.lens = lens
    data.clip_end = 670
    obj = bpy.data.objects.new("Camera preview", data)
    scene.collection.objects.link(obj)
    obj.location = position
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = obj


def setup_render(scene, name, resolution, samples, exposure=.30):
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 5
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.world = bpy.data.worlds.new(name + " · Ánh sáng")
    scene.world.use_nodes = True
    background = scene.world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (.62, .72, .86, 1)
    background.inputs["Strength"].default_value = .47
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = exposure


def city_scene(assets, palette, samples):
    scene = bpy.data.scenes.new("01 • Phố ven vịnh")
    setup_render(scene, "Phố ven vịnh", (1540, 920), samples)
    for key, x, y in (("Townhouse_Teal", -20.1, 4.6), ("Townhouse_Peach", -12.92, 4.5),
                      ("Bay_Cafe", -3.77, 4.28), ("Harbour_Market", 6.93, 4.95),
                      ("Waterfront_Hotel", 19.71, 5.30)):
        place(scene, assets, key, (x, y, .16))
    for x in (-24.3, -16.56, -8.36, 1.42, 13.16, 25.70):
        place(scene, assets, "Palm", (x, -.87, .16), yaw=x * 17, scale=.89 + .11 * math.sin(x))
    for x in (-22.58, -5.3, 11.7, 24.4):
        place(scene, assets, "Street_Lamp", (x, -2.55, .16))
    place(scene, assets, "Bus_Shelter", (-15.42, -11.42, .15), 180)
    place(scene, assets, "Street_Bin", (-12.77, -11.94, .15), 180)
    place(scene, assets, "Traffic_Signal", (3.05, -2.20, .16), 180)
    for x in (-5.2, 9.2, 18.7):
        place(scene, assets, "Bench", (x, -12.16, .16), 180)
        place(scene, assets, "Street_Bin", (x + 1.45, -12.39, .16))
    for x in range(-25, 28, 2):
        if -1 < x < 4:
            continue
        place(scene, assets, "Bollard", (x, -10.5, .13))
    place(scene, assets, "NPC_Duy", (-1.05, -1.81, .15), -29)
    place(scene, assets, "NPC_Lan", (-14.68, -10.98, .15), 68)

    street = MeshBuffer(palette)
    street.box((0, 6.1, -.36), (68.0, 40.5, .63), "sandstone", .08)
    street.box((0, -6.52, -.035), (64, 7.47, .079), "asphalt", .01)
    street.box((0, 9.00, .042), (64, 23.67, .218), "pavement", .02)
    street.box((0, -12.16, .042), (64, 3.97, .213), "pavement", .02)
    for y in (-2.82, -10.25):
        for i in range(80):
            x = -31.65 + i * .80
            street.box((x, y, .083), (.797, .163, .167), "cement" if i % 3 else "sandstone", .009)
    for row in range(19):
        y = -2.67 + row * .145 if row < 9 else -13.97 + (row - 9) * .37
        for i in range(81):
            x = -32 + i * .80 + .40 * (row % 2)
            if (i + row) % 5:
                street.box((x, y, .152), (.779, .131 if row < 9 else .348, .015),
                           "pavement_alt" if (i + row) % 3 == 0 else "pavement")
    for x in range(-31, 33, 4):
        if -1 < x < 4:
            continue
        street.box((x, -6.52, .012), (1.49, .082, .013), "yellow")
    for y in (-3.15, -9.94):
        street.box((0, y, .012), (64, .064, .013), "white")
    for y in (-3.51, -4.12, -4.73, -5.34, -5.95, -6.56, -7.17, -7.78, -8.39, -9.0, -9.61):
        street.box((1.02, y, .015), (2.81, .275, .018), "white", .003)
    for x in (-3.03, 5.05):
        street.box((x, -6.53, .015), (.14, 5.74, .019), "white")
    street.box((0, -14.23, -.12), (67, .47, .54), "sandstone", .08)
    for i in range(66):
        x = -32.5 + i
        street.box((x, -14.48, -.12), (.965, .19, .47), "cement", .021)
    street.box((0, -27.3, -.403), (144, 27.2, .12), "water")
    for i in range(42):
        x = -43.0 + (i * 29 % 83)
        y = -15.05 - (i * .901 % 7.44)
        street.box((x, y, -.341), (.43 + (i % 7) * .25, .032 + .008 * (i % 3), .010), "water_highlight")
    for i in range(7):
        x = -28 + i * 9.3
        street.ellipsoid((x, 24 + (i % 2) * 5.8, -1.0), (13.0, 10, 4.4 + (i % 3) * 1.4), "grass", 13, 7)
    street.finish("Góc phố mẫu · mặt đường, sân và bờ vịnh", scene.collection)
    for i, x in enumerate(range(-28, 35, 4)):
        place(scene, assets, "Palm", (x, 12.3 + (i % 3) * 1.5, .15), i * 25, .88 + .11 * (i % 3))
    camera(scene, (38.8, -58.1, 27.5), (1.2, 1.2, 5.1), 42)
    light(scene, "Nắng sớm ven vịnh", "SUN", (-22, -34, 39), 2.7, (1, .84, .68), (4, 4, 0), 7)
    light(scene, "Hắt sáng mặt phố", "AREA", (18, -23, 30), 1800, (.77, .87, 1), (0, 4, 1), 23)
    return scene


def circuit_scene(assets, palette, samples):
    scene = bpy.data.scenes.new("02 • Pit và đường đèo")
    setup_render(scene, "Pit và đường đèo", (1400, 820), samples, .36)
    place(scene, assets, "Pit_Garage", (-3.3, 2.05, .14))
    place(scene, assets, "Rally_Marker", (8.31, -6.75, .027), 19)
    place(scene, assets, "NPC_Khoa", (4.35, -4.49, .13), -8)
    for i in range(4):
        place(scene, assets, "Race_Barrier", (-9.45 + i * 2.30, -9.14, .025), 0)
    for x, y, scale in ((-14.7, 5.0, 1.05), (-10.8, 9.7, .91), (-5.8, 11, 1.17), (2.3, 13.6, .96),
                        (8.5, 7.20, .84), (13.9, 11.2, 1.02), (19.2, 4.3, .94), (15.8, -13.7, .71)):
        place(scene, assets, "Pine", (x, y, .017), x * 17, scale)
    for x in (-11.6, 6.56):
        place(scene, assets, "Street_Lamp", (x, -3.80, .14))
    ground = MeshBuffer(palette)
    ground.box((0, 0, -.23), (62, 51, .44), "grass")
    ground.box((-3.2, -.64, .051), (18.24, 9.24, .172), "cement", .018)
    ground.box((-8.38, -8.78, .011), (28.3, 6.00, .037), "asphalt")
    for x in range(-20, 8, 3):
        ground.box((x, -7.62, .034), (1.42, .083, .018), "white")
    for x in (-9.3, -4.8, -.3, 4.18):
        ground.box((x, -3.93, .142), (.049, 2.55, .013), "yellow")
    ground.polygon([(6.0, -10.65, .031), (15.4, -9.98, .031), (29.6, .14, .031),
                    (31, 8.77, .031), (22.56, 9.3, .031), (22.14, 4.4, .031),
                    (12.04, -4.43, .031), (5.26, -4.07, .031)], "dirt")
    for i in range(54):
        x = 6.32 + (i * 1.717 % 22)
        if x < 16:
            z = -8.77 + (i * .343 % 2.6)
        else:
            z = (x - 17) * .74 - 5.8 + (i * .49 % 1.9)
        ground.ellipsoid((x, z, .031), (.11 + .027 * (i % 3), .039, .019), "dirt_edge", 6, 4)
    for i in range(6):
        ground.ellipsoid((-30 + i * 13.2, 36 + i % 3 * 2.9, -1.8),
                         (19, 20, 8.3 + 1.4 * (i % 4)), "pine_light", 22, 10)
    ground.finish("Mẫu sân pit và đường đất", scene.collection)
    camera(scene, (27.0, -32.0, 14.55), (-.97, .28, 2.9), 43)
    light(scene, "Nắng đèo", "SUN", (-19, -29, 31), 2.55, (1, .86, .72), (1, 2, 0), 7)
    light(scene, "Hắt sáng sân pit", "AREA", (11, -11, 19), 1100, (.70, .85, 1), (0, 0, 1), 15)
    return scene


def people_scene(assets, palette, samples):
    scene = bpy.data.scenes.new("03 • NPC Aurora")
    setup_render(scene, "NPC Aurora", (1320, 900), samples, .54)
    stage = MeshBuffer(palette)
    cove = [(-6, -.095), (1.60, -.095), (2.68, .001), (3.54, .34),
            (4.21, .93), (4.61, 1.75), (4.70, 2.73), (4.70, 6)]
    stage.add([(x, y, z) for y, z in cove for x in (-9, 9)],
              [(i, i + 1, i + 3, i + 2) for i in range(0, (len(cove) - 1) * 2, 2)], "studio", True)
    for key, name, x, y, yaw in (("NPC_Duy", "DUY", -1.12, .0, 10), ("NPC_Lan", "LAN", 0, -.11, -8),
                                ("NPC_Khoa", "KHOA", 1.12, .03, -12)):
        stage.tube((x, y, -.095), (x, y, .065), .447, "plinth", .429, 40)
        place(scene, assets, key, (x, y, .066), yaw)
        stage.box((x, y - .446, -.012), (.40, .037, .097), "dark", .01)
        stage.text(name, (x, y - .467, -.037), .067, "white")
    stage.finish("Studio · bục trưng bày", scene.collection)
    for name, position, power, color, size in (
            ("Key", (-3.5, -4.8, 6.0), 580, (1, .87, .74), 4.5),
            ("Fill", (4, -3.8, 3.7), 350, (.78, .88, 1), 4.1),
            ("Rim", (0, 3.6, 4.1), 515, (.86, .94, 1), 3.8)):
        light(scene, name, "AREA", position, power, color, (0, 0, 1.05), size)
    camera(scene, (.0, -7.25, 2.24), (0, -.03, .94), 64)
    return scene


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=TOOLS.parent.parent / "Art" / "AuroraIsland")
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--samples", type=int, default=30)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    if not 1 <= args.samples <= 512:
        parser.error("--samples must be between 1 and 512")
    folder = args.output.resolve()
    folder.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    source = bpy.context.scene
    source.name = "04 • Tài sản gốc"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1
    palette = build_palette()
    rows, assets = [], {}
    for kind, records in (("building", BUILDINGS), ("prop", PROPS), ("npc", CHARACTERS)):
        for index, (key, label, builder) in enumerate(records):
            collection, root, row = export_asset(source, folder, key, label, kind, builder, palette)
            if kind == "building":
                offset = (18 * (index % 3), 17 * (index // 3), 0)
            elif kind == "prop":
                offset = (6 * (index % 5), -12 - 7 * (index // 5), 0)
            else:
                offset = (2.6 * index, -29, 0)
            root.location = offset
            collection.instance_offset = offset
            rows.append(row)
            assets[key] = collection
            print(f"EXPORTED {key}: {row['triangles']} triangles, {row['dimensions_m']} m", flush=True)
    city = city_scene(assets, palette, args.samples)
    pit = circuit_scene(assets, palette, args.samples)
    people = people_scene(assets, palette, args.samples)
    for scene in (city, pit, people):
        scene.unit_settings.system = "METRIC"
        scene.unit_settings.scale_length = 1
    bpy.context.window.scene = city
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
                area.spaces.active.region_3d.view_perspective = "CAMERA"
    preview_folder = folder / "Preview"
    preview_folder.mkdir(exist_ok=True)
    previews = ((city, "01-Pho-Ven-Vinh.png"), (pit, "02-Pit-Va-Deo-Dat.png"), (people, "03-NPC-Aurora.png"))
    for scene, filename in previews:
        scene.render.filepath = "//Preview/" + filename
    blend_path = folder / "Aurora-Island-Asset-Kit.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    catalog = dict(collection="Aurora Island Asset Kit", units="metre",
                   blender_up="Z", fbx_up="Y", environment_preview_is_not_exported=True,
                   count=len(rows), assets=rows)
    (folder / "Asset-Catalog.json").write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    if args.render:
        for scene, filename in previews:
            print(f"RENDERING {filename}", flush=True)
            bpy.context.window.scene = scene
            bpy.ops.render.render(write_still=True)
    print(f"READY {len(rows)} assets: {blend_path}", flush=True)


if __name__ == "__main__":
    main()
