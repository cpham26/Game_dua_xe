"""Build, verify, export, and render previews for the 16 Aurora specialty shops & residences."""

import argparse
import json
import math
from pathlib import Path
import sys

import bpy

TOOLS = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(TOOLS))

from aurora_geometry import MeshBuffer, build_palette
from aurora_props import bench, bollard, palm, street_bin, streetlamp
from aurora_shops import (
    SHOPS_AND_RESIDENCES,
    SHOP_SPECS,
    extend_palette,
    load_vietnamese_font,
)
from build_aurora_kit import camera, export_asset, fbx_directory, light, place, register_collection, setup_render


def _world_mesh_metrics(mesh_objects):
    """Gather world-space vertices, polygon validity, and normals across mesh objects."""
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


def verify_shop_geometry(key, mesh_objects, spec, stage="source", z_tol=1e-5, xy_tol=0.015):
    """Verify mesh integrity, ground contact, sidewalk-flush ground front (z < 2.60m), and overhangs."""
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
    fy = spec["front_plinth_y"]
    by = spec["back_depth_y"]

    # Overall X and rear +Y bounds must stay cleanly inside [-W/2, +W/2] and <= +D/2 (no neighbor collisions!)
    if abs(low[0] - (-hw)) > xy_tol or abs(high[0] - hw) > xy_tol:
        raise ValueError(f"[{stage}] {key}: X bounds [{low[0]:.4f}, {high[0]:.4f}] != [-{hw:.2f}, +{hw:.2f}]")
    if abs(high[1] - by) > xy_tol:
        raise ValueError(f"[{stage}] {key}: rear max_y={high[1]:.4f} != back_depth_y={by:.2f}")

    # Ground-level (z < 2.60m) sidewalk-flush contract
    ground_verts = [p for p in verts if p[2] < 2.60]
    if not ground_verts:
        raise ValueError(f"[{stage}] {key}: no vertices found below z=2.60m")
    g_min_y = min(p[1] for p in ground_verts)
    g_max_y = max(p[1] for p in ground_verts)
    g_min_x = min(p[0] for p in ground_verts)
    g_max_x = max(p[0] for p in ground_verts)

    if abs(g_min_y - fy) > 0.02:
        raise ValueError(
            f"[{stage}] {key}: ground (z<2.60m) min_y={g_min_y:.4f} != front_plinth_y={fy:.2f} (+-0.02m)"
        )
    if abs(g_max_y - by) > 0.02:
        raise ValueError(
            f"[{stage}] {key}: ground (z<2.60m) max_y={g_max_y:.4f} != back_depth_y={by:.2f} (+-0.02m)"
        )
    if abs(g_min_x - (-hw)) > 0.02 or abs(g_max_x - hw) > 0.02:
        raise ValueError(
            f"[{stage}] {key}: ground X bounds [{g_min_x:.4f}, {g_max_x:.4f}] != [-{hw:.2f}, +{hw:.2f}]"
        )

    # Upper overhang contract: any vertex protruding forward past front_plinth_y - 0.015 must have z >= 2.64m and overhang <= 0.90m
    overhang_verts = [p for p in verts if p[1] < fy - 0.015]
    if overhang_verts:
        min_ov_z = min(p[2] for p in overhang_verts)
        if min_ov_z < 2.64:
            raise ValueError(
                f"[{stage}] {key}: front overhang vertex at z={min_ov_z:.4f}m violates z >= 2.65m rule!"
            )
    overhang_m = max(0.0, fy - low[1])
    if overhang_m > 0.905:
        raise ValueError(
            f"[{stage}] {key}: upper front overhang {overhang_m:.4f}m exceeds 0.90m limit!"
        )

    if abs(high[2] - spec["target_height"]) > 0.45:
        raise ValueError(
            f"[{stage}] {key}: height {high[2]:.3f}m far from target {spec['target_height']:.2f}m"
        )

    return low, high, {
        "ground_min_y": round(g_min_y, 4),
        "ground_max_y": round(g_max_y, 4),
        "upper_front_overhang_m": round(overhang_m, 3),
    }


def build_preview_props(scene, palette):
    """Build lightweight streetscape props purely for preview scenes (NOT exported)."""
    props = {}
    for idx, (key, builder) in enumerate((
        ("Palm", palm),
        ("Street_Lamp", streetlamp),
        ("Bench", bench),
        ("Street_Bin", street_bin),
        ("Bollard", bollard),
    )):
        col = register_collection(scene, "PreviewProp · " + key)
        buf = MeshBuffer(palette)
        builder(buf)
        mesh = buf.finish(key + " · Preview", col)
        offset = (-80.0 + idx * 10.0, -70.0, 0.0)
        mesh.location = offset
        col.instance_offset = offset
        props[key] = col
    return props


def _layout_row(keys, gap=1.50):
    """Compute centered X offsets for a row of buildings with uniform gaps."""
    widths = [SHOP_SPECS[k]["width"] for k in keys]
    total = sum(widths) + gap * (len(keys) - 1)
    cursor = -total * 0.5
    positions = []
    for key, w in zip(keys, widths):
        positions.append((key, cursor + w * 0.5))
        cursor += w + gap
    return positions, total


def commercial_preview_scene(assets, props, palette, samples):
    """Preview 06: All 12 specialty shops arranged on a lush two-tier sunlit coastal avenue."""
    scene = bpy.data.scenes.new("06 • Phố thương mại đa dạng")
    setup_render(scene, "Phố thương mại đa dạng", (1920, 1080), samples, exposure=0.28)

    # Front boulevard row (lower/mid height shops <= 10.4m) + Elevated upper terrace row (taller 3-story shops)
    front_keys = [
        "Shop_Bakery",
        "Shop_Gelato_Tea",
        "Shop_Florist_Studio",
        "Shop_Seafood_Bistro",
        "Shop_Art_Gallery",
        "Shop_EV_Showroom",
    ]
    upper_keys = [
        "Shop_Bookstore",
        "Shop_Pharmacy",
        "Shop_Convenience",
        "Shop_Fashion_Boutique",
        "Shop_Electronics",
        "Shop_Sport_Moto",
    ]

    front_layout, front_span = _layout_row(front_keys, gap=1.45)
    upper_layout, upper_span = _layout_row(upper_keys, gap=1.45)

    z_lower = 0.16
    y_lower_line = 0.0  # All front-row front_plinth_y align flush at y = 0.0!
    for key, cx in front_layout:
        fy = SHOP_SPECS[key]["front_plinth_y"]
        place(scene, assets, key, (cx, y_lower_line - fy, z_lower), yaw=0.0)

    z_upper = 11.40
    y_upper_line = 15.0  # Upper promenade sidewalk flush line at y = 15.0, z = 11.40 (zero occlusion!)
    for key, cx in upper_layout:
        fy = SHOP_SPECS[key]["front_plinth_y"]
        place(scene, assets, key, (cx, y_upper_line - fy, z_upper), yaw=0.0)

    env = MeshBuffer(palette)
    # Lower building pad strictly behind y = 0.0 (y in [0.0, 11.6], z_top = 0.16, zero overlap with front sidewalk!)
    env.box((0.0, 5.8, -0.44), (104.0, 11.6, 1.20), "pavement", 0.0)
    # Front decorative sidewalk strictly in y in [-4.0, 0.0] (z_top = 0.16)
    env.box((0.0, -2.0, 0.05), (104.0, 4.0, 0.22), "pavement_alt", 0.0)
    # Curb stones along y = -4.09
    for i in range(96):
        env.box((-47.5 + i * 1.0, -4.09, 0.07), (0.98, 0.16, 0.18), "cement" if i % 3 else "sandstone")
    # Sunlit boulevard asphalt (y in [-12.2, -4.18])
    env.box((0.0, -8.19, -0.04), (104.0, 8.02, 0.08), "asphalt")
    for x in range(-44, 46, 5):
        if -4 < x < 4:
            continue
        env.box((x, -8.19, 0.015), (2.2, 0.12, 0.015), "yellow")
    for y in (-4.48, -11.88):
        env.box((0.0, y, 0.015), (102.0, 0.10, 0.015), "white")
    for sy in range(9):
        env.box((0.0, -4.98 - sy * 0.80, 0.018), (3.0, 0.36, 0.018), "white")
    # South waterfront promenade & bay water foreground (y in [-16.0, -12.2])
    env.box((0.0, -14.1, 0.05), (104.0, 3.8, 0.22), "pavement", 0.0)
    env.box((0.0, -16.3, -0.35), (106.0, 0.60, 1.05), "sandstone", 0.05)
    env.box((0.0, -48.0, -0.60), (220.0, 62.8, 0.20), "water")
    for i in range(48):
        wx = -60.0 + (i * 23 % 120)
        wy = -18.5 - (i * 1.7 % 18.0)
        env.box((wx, wy, -0.48), (1.4 + (i % 5) * 0.5, 0.08, 0.018), "water_highlight")

    # Upper Coastal Terrace Retaining Wall & Promenade Deck (strictly non-overlapping slabs -> zero Z-fighting!)
    env.box((0.0, 23.5, 5.70), (104.0, 17.0, 11.40), "pavement", 0.0)
    env.box((0.0, 13.3, 5.60), (104.0, 3.4, 11.20), "limestone", 0.0)
    env.box((0.0, 13.3, 11.30), (104.0, 3.4, 0.20), "pavement_alt", 0.0)
    # Stone balustrade along upper promenade edge (y = 11.75)
    env.box((0.0, 11.75, 12.16), (96.0, 0.18, 0.12), "warm_white")
    for i in range(65):
        env.box((-48.0 + i * 1.5, 11.75, 11.78), (0.14, 0.14, 0.68), "sandstone")
    # Rolling lush coastal hills behind the upper commercial terrace
    for i in range(8):
        hx = -56.0 + i * 16.0
        env.ellipsoid((hx, 44.0 + (i % 2) * 8.0, 8.0), (22.0, 18.0, 14.0 + (i % 3) * 3.5), "grass", 14, 8)
    env.finish("Đại lộ thương mại Aurora · bối cảnh", scene.collection)

    # Clean streetscape props positioned strictly in gaps between buildings (zero sign occlusion!)
    for px in (-38.5, 38.5):
        place(scene, props, "Palm", (px, -2.6, z_lower), yaw=px * 11, scale=0.98)
        place(scene, props, "Palm", (px, 13.2, z_upper), yaw=px * 17, scale=1.02)
    for lx in (-35.6, -25.2, -5.9, 7.95, 20.2, 35.6):
        place(scene, props, "Street_Lamp", (lx, -3.55, z_lower), yaw=0.0)
    for bx in (-26.0, -10.0, 10.0, 26.0):
        place(scene, props, "Bench", (bx, -13.8, z_lower), yaw=180.0)
        place(scene, props, "Street_Bin", (bx + 1.5, -13.8, z_lower), yaw=180.0)
    for x in range(-38, 40, 4):
        place(scene, props, "Bollard", (x, -15.4, z_lower))

    camera(scene, (0.0, -82.0, 29.0), (0.0, 8.5, 10.5), 35.0)
    light(scene, "Nắng thương mại Aurora", "SUN", (-32, -62, 68), 2.80, (1.0, 0.87, 0.74), (0, 8, 6), 5.5)
    light(scene, "Hắt sáng đại lộ", "AREA", (24, -46, 48), 9500, (0.78, 0.88, 1.0), (0, 8, 8), 42.0)
    return scene


def residential_preview_scene(assets, props, palette, samples):
    """Preview 07: All 4 purely residential unbranded buildings along a tranquil coastal street."""
    scene = bpy.data.scenes.new("07 • Nhà phố dân cư Aurora")
    setup_render(scene, "Nhà phố dân cư Aurora", (1680, 960), samples, exposure=0.28)

    res_keys = [
        "Residence_Limestone_Villa",
        "Residence_Terracotta_Row",
        "Residence_Modern_Loft",
        "Residence_Corner_Midrise",
    ]
    layout, span = _layout_row(res_keys, gap=1.80)

    z_walk = 0.16
    y_line = 0.0
    for key, cx in layout:
        fy = SHOP_SPECS[key]["front_plinth_y"]
        place(scene, assets, key, (cx, y_line - fy, z_walk), yaw=0.0)

    env = MeshBuffer(palette)
    # Residential block pad strictly behind y = 0.0 (y in [0.0, 18.0], z_top = 0.16, zero overlap with front sidewalk!)
    env.box((0.0, 9.0, -0.44), (82.0, 18.0, 1.20), "pavement", 0.0)
    env.box((0.0, -2.0, 0.05), (82.0, 4.0, 0.22), "pavement_alt", 0.0)
    for i in range(76):
        env.box((-37.5 + i * 1.0, -4.09, 0.07), (0.98, 0.16, 0.18), "cement" if i % 3 else "sandstone")
    # Quiet coastal residential lane asphalt (y in [-11.4, -4.18])
    env.box((0.0, -7.79, -0.04), (82.0, 7.22, 0.08), "asphalt")
    for x in range(-36, 38, 5):
        env.box((x, -7.79, 0.015), (2.0, 0.10, 0.015), "yellow")
    for y in (-4.48, -11.10):
        env.box((0.0, y, 0.015), (80.0, 0.09, 0.015), "white")
    # Opposite sidewalk & parkway lawn (strictly non-overlapping Y!)
    env.box((0.0, -11.75, 0.05), (82.0, 0.70, 0.22), "pavement", 0.0)
    env.box((0.0, -15.9, 0.04), (82.0, 7.6, 0.20), "grass", 0.0)
    # Rolling green coastal hills behind the residences
    for i in range(7):
        hx = -36.0 + i * 12.0
        env.ellipsoid((hx, 34.0 + (i % 2) * 6.0, -1.5), (17.0, 14.0, 8.5 + (i % 3) * 2.5), "grass", 14, 8)
    env.finish("Phố dân cư Aurora · bối cảnh", scene.collection)

    # Street palms & lamps strictly in alleys/flanks (zero facade blocking!)
    for px in (-28.5, 28.5):
        place(scene, props, "Palm", (px, -2.2, z_walk), yaw=px * 15, scale=1.05)
    for px in (-24.0, -8.0, 8.0, 24.0):
        place(scene, props, "Palm", (px, 15.2, z_walk), yaw=px * 21, scale=1.18)
    for lx in (-25.0, -13.9, -4.3, 7.1, 25.0):
        place(scene, props, "Street_Lamp", (lx, -3.55, z_walk), yaw=0.0)
    for bx in (-17.5, -1.0, 17.0):
        place(scene, props, "Bench", (bx, -13.0, z_walk), yaw=180.0)

    camera(scene, (-12.0, -56.0, 16.5), (1.0, 4.0, 7.8), 37.0)
    light(scene, "Nắng khu dân cư", "SUN", (-28, -48, 56), 2.75, (1.0, 0.87, 0.74), (0, 4, 4), 5.5)
    light(scene, "Hắt sáng phố ở", "AREA", (20, -34, 34), 4800, (0.78, 0.88, 1.0), (0, 4, 6), 28.0)
    return scene


def verify_reimported_fbx(fbx_folder, catalog_rows):
    """Re-import all 16 exported FBX files into fresh scenes and verify full round-trip fidelity."""
    for row in catalog_rows:
        key = row["id"]
        spec = SHOP_SPECS[key]
        fbx_path = fbx_folder / (key + ".fbx")
        if not fbx_path.is_file():
            raise FileNotFoundError(f"Missing FBX for verification: {fbx_path}")
        test_scene = bpy.data.scenes.new("Verify_" + key)
        test_scene.unit_settings.system = "METRIC"
        test_scene.unit_settings.scale_length = 1.0
        bpy.context.window.scene = test_scene
        bpy.ops.import_scene.fbx(filepath=str(fbx_path))
        mesh_objs = [o for o in test_scene.objects if o.type == "MESH"]
        low, high, extra = verify_shop_geometry(
            key, mesh_objs, spec, stage="fbx-reimport", z_tol=0.002, xy_tol=0.02,
        )
        dims = [round(b - a, 3) for a, b in zip(low, high)]
        for axis, (actual, expected) in enumerate(zip(dims, row["dimensions_m"])):
            if abs(actual - expected) > 0.015:
                raise ValueError(f"[fbx-reimport] {key}: axis {axis} dim {actual} != catalog {expected}")
        print(
            f"VERIFY_FBX PASS {key}: dims={dims} min_z={low[2]:.5f} "
            f"ground_min_y={extra['ground_min_y']:.4f} overhang={extra['upper_front_overhang_m']:.3f}m",
            flush=True,
        )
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
    source.name = "00 • Tài sản cửa hàng & nhà phố"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1.0

    palette = extend_palette(build_palette())
    typeface = load_vietnamese_font()
    if typeface is None:
        print("WARNING: Vietnamese TrueType font not found, falling back to Blender default font", flush=True)

    rows = []
    assets = {}
    for index, (key, label, group, builder) in enumerate(SHOPS_AND_RESIDENCES):
        spec = SHOP_SPECS[key]
        collection, root, row = export_asset(
            source, folder, key, label, group,
            lambda buf, fn=builder: fn(buf, typeface=typeface),
            palette,
        )
        mesh_objs = [obj for obj in collection.objects if obj.type == "MESH"]
        low, high, extra = verify_shop_geometry(key, mesh_objs, spec, stage="source", z_tol=1e-5, xy_tol=0.015)

        entry = {
            "id": key,
            "name": label,
            "kind": spec["kind"],
            "group": group,
            "sign_text": spec["sign_text"],
            "floors": spec["floors"],
            "file": row["file"],
            "dimensions_m": [round(b - a, 3) for a, b in zip(low, high)],
            "ground_footprint_m": [spec["width"], spec["depth"]],
            "min_xyz": [round(v, 4) for v in low],
            "max_xyz": [round(v, 4) for v in high],
            "front_plinth_y": round(extra["ground_min_y"], 3),
            "back_depth_y": round(extra["ground_max_y"], 3),
            "upper_front_overhang_m": extra["upper_front_overhang_m"],
            "vertices": row["vertices"],
            "triangles": row["triangles"],
            "materials": row["materials"],
        }

        # Space source assets neatly on the master sheet (after FBX export!)
        offset = (18.0 * (index % 4), 18.0 * (index // 4), 0.0)
        root.location = offset
        collection.instance_offset = offset
        rows.append(entry)
        assets[key] = collection
        print(
            f"EXPORTED {key} ({spec['kind']}): {entry['triangles']} tris, {entry['vertices']} verts, "
            f"dims={entry['dimensions_m']} m, front_plinth_y={entry['front_plinth_y']} m, "
            f"overhang={entry['upper_front_overhang_m']} m",
            flush=True,
        )

    catalog = {
        "collection": "Aurora Island Specialty Shops & Residences",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "environment_preview_is_not_exported": True,
        "count": len(rows),
        "shop_count": sum(1 for r in rows if r["kind"] == "shop"),
        "residence_count": sum(1 for r in rows if r["kind"] == "residence"),
        "assets": rows,
    }
    catalog_path = folder / "Shops-Catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # Build dual preview showcase scenes
    props = build_preview_props(source, palette)
    commercial_scene = commercial_preview_scene(assets, props, palette, args.samples)
    residential_scene = residential_preview_scene(assets, props, palette, args.samples)
    for sc in (commercial_scene, residential_scene):
        sc.unit_settings.system = "METRIC"
        sc.unit_settings.scale_length = 1.0

    bpy.context.window.scene = commercial_scene
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
                area.spaces.active.region_3d.view_perspective = "CAMERA"

    previews = (
        (commercial_scene, "06-Pho-Thuong-Mai-Da-Dang.png"),
        (residential_scene, "07-Nha-Pho-Dan-Cu.png"),
    )
    for sc, filename in previews:
        sc.render.filepath = "//Preview/" + filename

    blend_path = folder / "Aurora-Shops.blend"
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

    print(f"READY {len(rows)} shops & residences: {catalog_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        sys.exit(1)
