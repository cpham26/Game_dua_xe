"""Build, verify, export, and render previews for the 8 Aurora Island architectural landmarks."""

import argparse
import json
import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector

TOOLS = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(TOOLS))

from aurora_buildings import pit_garage
from aurora_geometry import MeshBuffer, build_palette
from aurora_landmarks import LANDMARK_SPECS, LANDMARKS, load_vietnamese_font
from aurora_props import bench, bollard, palm, pine, race_barrier, streetlamp
from build_aurora_kit import camera, export_asset, fbx_directory, light, place, register_collection, setup_render


def _world_mesh_metrics(mesh_objects):
    """Gather world-space vertices, polygon validity, and bounds across mesh objects."""
    verts = []
    bad_normals = 0
    degenerate_faces = 0
    invalid_meshes = 0
    total_polys = 0
    total_tris = 0
    for obj in mesh_objects:
        data = obj.data
        if data.validate(verbose=False):
            invalid_meshes += 1
        data.calc_loop_triangles()
        total_polys += len(data.polygons)
        total_tris += len(data.loop_triangles)
        mat = obj.matrix_world
        for v in data.vertices:
            p = mat @ v.co
            verts.append((p.x, p.y, p.z))
        for poly in data.polygons:
            n = poly.normal
            if not (math.isfinite(n.x) and math.isfinite(n.y) and math.isfinite(n.z)) or n.length < 0.98:
                bad_normals += 1
            if poly.area <= 1e-10:
                degenerate_faces += 1
    return {
        "verts": verts,
        "bad_normals": bad_normals,
        "degenerate_faces": degenerate_faces,
        "invalid_meshes": invalid_meshes,
        "polys": total_polys,
        "tris": total_tris,
    }


def verify_landmark_geometry(key, mesh_objects, spec, stage="source", z_tol=1e-5, xy_tol=0.015):
    """Run strict automated geometry, ground-contact, footprint, and clearance checks."""
    metrics = _world_mesh_metrics(mesh_objects)
    verts = metrics["verts"]
    if not verts or metrics["polys"] == 0:
        raise ValueError(f"[{stage}] {key}: empty mesh")
    if metrics["invalid_meshes"] > 0:
        raise ValueError(f"[{stage}] {key}: Blender mesh.validate() reported invalid geometry")
    if metrics["bad_normals"] > 0:
        raise ValueError(f"[{stage}] {key}: {metrics['bad_normals']} invalid/non-unit normals")
    if metrics["degenerate_faces"] > 0:
        raise ValueError(f"[{stage}] {key}: {metrics['degenerate_faces']} degenerate zero-area polygons")
    if not all(math.isfinite(c) for p in verts for c in p):
        raise ValueError(f"[{stage}] {key}: non-finite vertex coordinate detected")

    xs = [p[0] for p in verts]
    ys = [p[1] for p in verts]
    zs = [p[2] for p in verts]
    low = [min(xs), min(ys), min(zs)]
    high = [max(xs), max(ys), max(zs)]

    if abs(low[2]) > z_tol:
        raise ValueError(f"[{stage}] {key}: min_z={low[2]:.6f} exceeds ground tolerance {z_tol}")

    hw = spec["width"] * 0.5
    hd = spec["depth"] * 0.5
    if abs(low[0] - (-hw)) > xy_tol or abs(high[0] - hw) > xy_tol:
        raise ValueError(f"[{stage}] {key}: X bounds [{low[0]:.4f}, {high[0]:.4f}] != [-{hw:.2f}, +{hw:.2f}]")
    if abs(low[1] - (-hd)) > xy_tol or abs(high[1] - hd) > xy_tol:
        raise ValueError(f"[{stage}] {key}: Y bounds [{low[1]:.4f}, {high[1]:.4f}] != [-{hd:.2f}, +{hd:.2f}]")
    if abs(high[2] - spec["target_height"]) > 0.50:
        raise ValueError(f"[{stage}] {key}: height {high[2]:.3f}m far from target {spec['target_height']:.2f}m")

    extra = {}
    if key == "Race_Start_Gantry":
        clear_h = spec["clear_height_min"]
        clear_span_min = spec["clear_span_min"]
        below_xs = [abs(p[0]) for p in verts if p[2] < clear_h]
        if not below_xs:
            raise ValueError(f"[{stage}] {key}: no tower vertices below z={clear_h}m")
        min_abs_x = min(below_xs)
        clear_span = 2.0 * min_abs_x
        if clear_span < clear_span_min - 1e-4:
            raise ValueError(
                f"[{stage}] {key}: inner clear span {clear_span:.3f}m < {clear_span_min:.2f}m below z={clear_h}m"
            )
        overhead_zs = [p[2] for p in verts if abs(p[0]) < clear_span_min * 0.5]
        if not overhead_zs:
            raise ValueError(f"[{stage}] {key}: no overhead bridge vertices found")
        min_overhead_z = min(overhead_zs)
        if min_overhead_z < clear_h - 1e-4:
            raise ValueError(
                f"[{stage}] {key}: overhead clearance {min_overhead_z:.3f}m < {clear_h:.2f}m inside track span"
            )
        extra["inner_clear_span_m"] = round(clear_span, 3)
        extra["overhead_clearance_m"] = round(min_overhead_z, 3)

    return low, high, extra


def build_preview_props(scene, palette):
    """Build lightweight prop collections purely for the preview diorama scenes (NOT exported)."""
    props = {}
    prop_defs = (
        ("Palm", palm),
        ("Pine", pine),
        ("Street_Lamp", streetlamp),
        ("Bench", bench),
        ("Bollard", bollard),
        ("Race_Barrier", race_barrier),
        ("Pit_Garage", pit_garage),
    )
    for idx, (key, builder) in enumerate(prop_defs):
        col = register_collection(scene, "PreviewProp · " + key)
        buf = MeshBuffer(palette)
        builder(buf)
        mesh = buf.finish(key + " · Preview", col)
        offset = (-120.0 + idx * 14.0, -90.0, 0.0)
        mesh.location = offset
        col.instance_offset = offset
        props[key] = col
    return props


def urban_preview_scene(assets, props, palette, samples):
    """Preview 04: Cohesive coastal boulevard & waterfront showcasing the 5 urban landmarks."""
    scene = bpy.data.scenes.new("04 • Công trình đô thị Aurora")
    setup_render(scene, "Công trình đô thị Aurora", (1800, 1000), samples, exposure=0.28)

    # All 5 urban landmarks arranged along a gentle coastal promenade with zero occlusion
    placements = (
        ("Coastal_Apartment_Tower", (-72.0, 14.0, 0.16), -6.0),
        ("Aurora_Shopping_Mall", (-32.0, 6.0, 0.16), -2.0),
        ("Office_Headquarters", (6.0, 14.0, 0.16), 0.0),
        ("Bay_Convention_Center", (45.0, 6.0, 0.16), 2.0),
        ("Harbour_Terminal", (90.0, 4.0, 0.16), 6.0),
    )
    for key, loc, yaw in placements:
        place(scene, assets, key, loc, yaw=yaw)

    # Coastal boulevard, sidewalks, seawall promenade, turquoise bay water & hills (zero overlapping slabs!)
    env = MeshBuffer(palette)
    # Main urban terrace & coastal foundation (top strictly at z = 0.16, spanning [-124, +152])
    env.box((14.0, 20.0, -0.45), (284.0, 118.0, 0.90), "sandstone", 0.08)
    env.box((14.0, 24.0, 0.04), (276.0, 82.0, 0.24), "pavement", 0.02)
    # Coastal avenue asphalt running cleanly in front of all 5 landmarks (y in [-29.0, -17.0])
    env.box((14.0, -23.0, -0.02), (276.0, 12.0, 0.08), "asphalt")
    # Waterfront promenade sidewalk & stone seawall (y in [-36.1, -29.0])
    env.box((14.0, -32.6, 0.04), (276.0, 7.1, 0.24), "pavement_alt", 0.02)
    env.box((14.0, -36.5, -0.35), (280.0, 0.80, 1.05), "sandstone", 0.06)
    # Avenue lane markings & crosswalks
    for x in range(-118, 148, 6):
        if -6 < x < 18 or 35 < x < 55:
            continue
        env.box((x, -23.0, 0.03), (2.6, 0.14, 0.02), "yellow")
    for y in (-17.4, -28.6):
        env.box((14.0, y, 0.03), (272.0, 0.12, 0.02), "white")
    for cx in (6.0, 45.0):
        for stripe in range(11):
            env.box((cx, -28.0 + stripe * 1.0, 0.035), (3.4, 0.48, 0.02), "white")
    # Turquoise bay water & subtle wave highlights
    env.box((14.0, -112.0, -0.65), (480.0, 152.0, 0.20), "water")
    for i in range(72):
        wx = -125.0 + (i * 37 % 276)
        wy = -39.5 - (i * 3.17 % 38.0)
        env.box((wx, wy, -0.53), (1.8 + (i % 5) * 0.7, 0.09, 0.02), "water_highlight")
    # Rolling lush coastal hills behind the skyline
    for i in range(10):
        hx = -112.0 + i * 28.0
        env.ellipsoid((hx, 80.0 + (i % 2) * 14.0, -4.0), (34.0, 26.0, 16.0 + (i % 3) * 5.0), "grass", 14, 8)
    env.finish("Đại lộ ven vịnh · bối cảnh trưng bày", scene.collection)

    # Streetscape dressing placed cleanly in gaps between landmarks (never blocking signage!)
    for px in (-90, -58, -8, 20, 69, 114):
        place(scene, props, "Palm", (px, -11.0, 0.16), yaw=px * 13, scale=1.12)
        place(scene, props, "Street_Lamp", (px + 2.5, -16.6, 0.16), yaw=0)
    for px in (-94, -60, -28, 4, 36, 68, 102):
        place(scene, props, "Palm", (px, 34.0, 0.16), yaw=px * 19, scale=1.25)
    for bx in (-82, -50, -18, 20, 62, 98):
        place(scene, props, "Bench", (bx, -32.2, 0.16), yaw=180)
    for x in range(-112, 136, 6):
        place(scene, props, "Bollard", (x, -35.3, 0.16))

    camera(scene, (-10.0, -214.0, 56.0), (14.0, 8.0, 12.0), 35.0)
    light(scene, "Nắng vịnh Aurora", "SUN", (-65, -90, 95), 2.85, (1.0, 0.86, 0.72), (14, 10, 0), 6.0)
    light(scene, "Hắt sáng biển", "AREA", (45, -80, 75), 14000, (0.78, 0.88, 1.0), (14, 10, 8), 55.0)
    return scene


def motorsport_preview_scene(assets, props, palette, samples):
    """Preview 05: 22m GP Main Straight, Pit Complex & all 3 Motorsport Landmarks."""
    scene = bpy.data.scenes.new("05 • Công trình trường đua Aurora")
    setup_render(scene, "Công trình trường đua Aurora", (1680, 960), samples, exposure=0.32)

    # All 3 motorsport landmarks positioned with clear sightlines and realistic GP track layout:
    place(scene, assets, "Race_Grandstand", (-22.0, 24.0, 0.16), yaw=0.0)
    place(scene, assets, "Race_Control_Tower", (20.0, 23.0, 0.16), yaw=0.0)
    place(scene, assets, "Race_Start_Gantry", (42.0, 0.0, 0.0), yaw=-90.0)
    # Companion Pit Garage in the far East paddock for scale continuity
    place(scene, props, "Pit_Garage", (56.0, 25.5, 0.16), yaw=0.0)

    track = MeshBuffer(palette)
    # Paddock & track valley lawn
    track.box((8.0, 10.0, -0.35), (240.0, 170.0, 0.68), "grass")
    # North paddock & spectator paved plaza (y in [14.2, 42.0])
    track.box((8.0, 28.0, 0.06), (184.0, 28.0, 0.20), "cement", 0.02)
    # 22m-wide FIA GP Main Straight asphalt (y in [-11.0, +11.0]) + 3.2m runoff aprons ([-14.2, +14.2])
    track.box((8.0, 0.0, -0.02), (220.0, 22.0, 0.06), "asphalt")
    for side in (-1, 1):
        track.box((8.0, side * 12.6, -0.03), (220.0, 3.20, 0.05), "pavement")
        # White track edge lines
        track.box((8.0, side * 10.65, 0.02), (218.0, 0.22, 0.015), "white")
        # FIA red/white rumble kerb segments
        for k in range(40):
            kx = -84.0 + k * 4.6
            track.box((kx, side * 11.45, 0.025), (2.25, 1.15, 0.03), "red" if k % 2 == 0 else "white")
        # Continuous concrete FIA trackside safety wall along +-14.55m (west & east of gantry towers)
        track.box((-24.0, side * 14.55, 0.56), (124.0, 0.48, 1.12), "warm_white", 0.03)
        track.box((-24.0, side * 14.30, 0.62), (124.0, 0.04, 0.22), "fabric_teal")
        track.box((76.0, side * 14.55, 0.56), (62.0, 0.48, 1.12), "warm_white", 0.03)
        track.box((76.0, side * 14.30, 0.62), (62.0, 0.04, 0.22), "fabric_teal")

    # Full 22m-wide Checkered Start/Finish Line directly beneath Race_Start_Gantry (x = 42.0)
    for col in range(2):
        for row in range(22):
            mat = "dark" if (col + row) % 2 == 0 else "white"
            track.box((41.4 + col * 1.2, -10.5 + row * 1.0, 0.022), (1.18, 0.98, 0.016), mat)
    # Staggered F1 Starting Grid Boxes leading up to the Start Gantry (x = -10 .. +30)
    for slot in range(8):
        gx = 31.0 - slot * 6.0
        gy = -4.5 if slot % 2 == 0 else 4.5
        track.box((gx + 1.4, gy, 0.022), (0.24, 3.2, 0.016), "white")
        track.box((gx + 0.5, gy - 1.5, 0.022), (1.8, 0.20, 0.016), "white")
        track.box((gx + 0.5, gy + 1.5, 0.022), (1.8, 0.20, 0.016), "white")

    # Pine-clad mountain backdrop hills
    for i in range(8):
        track.ellipsoid((-92.0 + i * 30.0, 76.0 + (i % 3) * 10.0, -3.5),
                        (30.0, 26.0, 15.0 + (i % 3) * 4.5), "pine_light", 16, 8)
    track.finish("Trường đua Aurora · đoạn thẳng xuất phát 22m", scene.collection)

    # Paddock & hillside pine trees, race barriers & floodlight streetlamps
    for px, py, sc in (
        (-58, 30, 1.15), (-52, 38, 1.05), (-32, 42, 1.20), (-8, 44, 1.12),
        (14, 42, 1.08), (38, 40, 1.18), (64, 38, 1.10), (74, 24, 1.02), (-58, -22, 0.95),
    ):
        place(scene, props, "Pine", (px, py, 0.0), yaw=px * 17, scale=sc)
    for i in range(6):
        place(scene, props, "Race_Barrier", (-36.0 + i * 2.4, -15.4, 0.0), yaw=0.0)
    for lx in (-48, 4, 36):
        place(scene, props, "Street_Lamp", (lx, 15.4, 0.16), yaw=0.0)

    camera(scene, (-68.0, -70.0, 30.5), (3.0, 10.5, 7.8), 35.0)
    light(scene, "Nắng trường đua", "SUN", (-48, -68, 72), 2.75, (1.0, 0.87, 0.74), (6, 10, 0), 6.0)
    light(scene, "Hắt sáng đường đua", "AREA", (32, -48, 52), 8500, (0.76, 0.87, 1.0), (6, 8, 6), 36.0)
    return scene


def verify_reimported_fbx(fbx_folder, catalog_rows):
    """Re-import each exported FBX into a fresh scene and verify round-trip fidelity."""
    for row in catalog_rows:
        key = row["id"]
        spec = LANDMARK_SPECS[key]
        fbx_path = fbx_folder / (key + ".fbx")
        if not fbx_path.is_file():
            raise FileNotFoundError(f"Missing FBX for verification: {fbx_path}")
        test_scene = bpy.data.scenes.new("Verify_" + key)
        test_scene.unit_settings.system = "METRIC"
        test_scene.unit_settings.scale_length = 1.0
        bpy.context.window.scene = test_scene
        bpy.ops.import_scene.fbx(filepath=str(fbx_path))
        mesh_objs = [o for o in test_scene.objects if o.type == "MESH"]
        low, high, extra = verify_landmark_geometry(
            key, mesh_objs, spec, stage="fbx-reimport", z_tol=0.002, xy_tol=0.02,
        )
        # Verify re-imported dims match catalog within 0.01m
        dims = [round(b - a, 3) for a, b in zip(low, high)]
        for axis, (actual, expected) in enumerate(zip(dims, row["dimensions_m"])):
            if abs(actual - expected) > 0.015:
                raise ValueError(f"[fbx-reimport] {key}: axis {axis} dim {actual} != catalog {expected}")
        extra_str = f" clear_span={extra['inner_clear_span_m']}m clear_z={extra['overhead_clearance_m']}m" if extra else ""
        print(f"VERIFY_FBX PASS {key}: dims={dims} min_z={low[2]:.5f}{extra_str}", flush=True)
        bpy.data.scenes.remove(test_scene)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=TOOLS.parent.parent / "Art" / "AuroraIsland")
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--verify", action="store_true")
    parser.add_argument("--samples", type=int, default=32)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    if not 1 <= args.samples <= 512:
        parser.error("--samples must be between 1 and 512")

    folder = args.output.resolve()
    fbx_folder = fbx_directory(folder)
    preview_folder = folder / "Preview"
    preview_folder.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    source = bpy.context.scene
    source.name = "00 • Tài sản công trình lớn"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1.0

    palette = build_palette()
    typeface = load_vietnamese_font()
    if typeface is None:
        print("WARNING: Vietnamese TrueType font not found, falling back to Blender default font", flush=True)

    rows = []
    assets = {}
    for index, (key, label, kind, builder) in enumerate(LANDMARKS):
        spec = LANDMARK_SPECS[key]
        collection, root, row = export_asset(
            source, folder, key, label, kind,
            lambda buf, fn=builder: fn(buf, typeface=typeface),
            palette,
        )
        mesh_objs = [obj for obj in collection.objects if obj.type == "MESH"]
        low, high, extra = verify_landmark_geometry(key, mesh_objs, spec, stage="source", z_tol=1e-5, xy_tol=0.015)

        row["category"] = spec["group"]
        row["dimensions_m"] = [round(b - a, 3) for a, b in zip(low, high)]
        row["min_xyz"] = [round(v, 4) for v in low]
        row["max_xyz"] = [round(v, 4) for v in high]
        row["front_plinth_y"] = round(low[1], 3)
        if spec.get("centered_y"):
            row["centered_y"] = True
        row.update(extra)

        # Space source assets neatly on the master sheet (after FBX export!)
        offset = (65.0 * (index % 4), 45.0 * (index // 4), 0.0)
        root.location = offset
        collection.instance_offset = offset
        rows.append(row)
        assets[key] = collection
        print(
            f"EXPORTED {key}: {row['triangles']} tris, {row['vertices']} verts, "
            f"dims={row['dimensions_m']} m, front_plinth_y={row['front_plinth_y']} m",
            flush=True,
        )

    # Write Landmarks-Catalog.json
    catalog = {
        "collection": "Aurora Island Architectural Landmarks",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "environment_preview_is_not_exported": True,
        "count": len(rows),
        "assets": rows,
    }
    catalog_path = folder / "Landmarks-Catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # Build dual preview showcase scenes
    props = build_preview_props(source, palette)
    urban_scene = urban_preview_scene(assets, props, palette, args.samples)
    motorsport_scene = motorsport_preview_scene(assets, props, palette, args.samples)
    for sc in (urban_scene, motorsport_scene):
        sc.unit_settings.system = "METRIC"
        sc.unit_settings.scale_length = 1.0

    bpy.context.window.scene = urban_scene
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
                area.spaces.active.region_3d.view_perspective = "CAMERA"

    previews = (
        (urban_scene, "04-Cong-Trinh-Do-Thi.png"),
        (motorsport_scene, "05-Cong-Trinh-Truong-Dua.png"),
    )
    for sc, filename in previews:
        sc.render.filepath = "//Preview/" + filename

    blend_path = folder / "Aurora-Landmarks.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    print(f"SAVED {blend_path}", flush=True)

    if args.render:
        for sc, filename in previews:
            print(f"RENDERING {filename}", flush=True)
            bpy.context.window.scene = sc
            bpy.ops.render.render(write_still=True)

    if args.verify:
        print("VERIFYING RE-IMPORTED FBX FILES...", flush=True)
        verify_reimported_fbx(fbx_folder, rows)

    print(f"READY {len(rows)} landmarks: {catalog_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        sys.exit(1)
