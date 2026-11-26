"""Build, verify, export, and render previews for the 12 Aurora Island park & mountain pass assets."""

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

from aurora_geometry import MeshBuffer, build_palette, material
from aurora_landmarks import load_vietnamese_font
from aurora_parks_mountain import ASSET_SPECS, ASSETS
from aurora_props import bench, bollard, palm, pine, rally_marker, street_bin, streetlamp
from build_aurora_kit import camera, export_asset, fbx_directory, light, place, register_collection, setup_render


def build_extended_palette():
    """Extend Aurora base palette locally without modifying aurora_geometry.py."""
    palette = build_palette()
    extras = {
        "marble": ("Đá cẩm thạch sáng", "EFE5D6", 0.36, 0.02),
        "water_turquoise": ("Nước đài phun xanh ngọc", "38A6A8", 0.14, 0.12),
        "water_foam": ("Bọt nước trắng xanh", "E2F4F4", 0.34, 0.05),
        "wood_dark": ("Gỗ thông trầm", "653F29", 0.68, 0.0),
        "wood_warm": ("Gỗ tếch sáng", "B87E4E", 0.58, 0.0),
        "bronze": ("Đồng điêu khắc", "9C6B3C", 0.30, 0.72),
        "leaf_deep": ("Tán cây xanh đậm", "2C6440", 0.74, 0.0),
        "leaf_mid": ("Tán cây xanh mướt", "46864E", 0.72, 0.0),
        "leaf_bright": ("Lộc non xanh tươi", "6EA85C", 0.70, 0.0),
        "blossom_coral": ("Hoa giấy san hô", "E06557", 0.60, 0.0),
        "blossom_yellow": ("Hoa hoàng yến vàng", "F2C34B", 0.60, 0.0),
        "blossom_ivory": ("Hoa sứ trắng ngà", "FAF1E2", 0.58, 0.0),
        "blossom_teal": ("Hoa cẩm tú cầu xanh", "49A8A6", 0.60, 0.0),
        "blossom_magenta": ("Hoa giấy tím hồng", "CC5A84", 0.60, 0.0),
        "granite_dark": ("Đá tảng xám rêu", "5D615E", 0.86, 0.0),
        "granite_mid": ("Đá tảng xám ấm", "7D7B73", 0.84, 0.0),
        "granite_warm": ("Đá vách cát nâu", "9C866D", 0.82, 0.0),
        "moss": ("Rêu đá sườn đèo", "5A7A4A", 0.85, 0.0),
        "soft_pad": ("Sàn cao su khu vui chơi", "D8BA90", 0.78, 0.0),
        "soft_pad_teal": ("Sàn cao su xanh ngọc", "5E9A94", 0.78, 0.0),
        "teal_bright": ("Sơn thể thao xanh ngọc", "28958F", 0.40, 0.28),
        "slate_dark": ("Đá đen bàn cờ", "2E3738", 0.44, 0.04),
    }
    for key, props in extras.items():
        palette[key] = material(*props)
    return palette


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


def verify_asset_geometry(key, mesh_objects, spec, stage="source", z_tol=1e-5, xy_tol=0.025):
    """Run strict automated geometry, ground-contact, footprint, and normal checks."""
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

    ground_ys = [p[1] for p in verts if p[2] < 2.60]
    ground_min_y = min(ground_ys) if ground_ys else low[1]

    if spec.get("strict_footprint", True):
        hw = spec["width"] * 0.5
        hd = spec["depth"] * 0.5
        if abs(low[0] - (-hw)) > xy_tol or abs(high[0] - hw) > xy_tol:
            raise ValueError(f"[{stage}] {key}: X bounds [{low[0]:.4f}, {high[0]:.4f}] != [-{hw:.2f}, +{hw:.2f}]")
        if abs(low[1] - (-hd)) > xy_tol or abs(high[1] - hd) > xy_tol:
            raise ValueError(f"[{stage}] {key}: Y bounds [{low[1]:.4f}, {high[1]:.4f}] != [-{hd:.2f}, +{hd:.2f}]")
        if "front_plinth_y" in spec:
            if abs(ground_min_y - spec["front_plinth_y"]) > xy_tol:
                raise ValueError(
                    f"[{stage}] {key}: ground min_y={ground_min_y:.4f} != front_plinth_y={spec['front_plinth_y']:.2f}"
                )
        if abs(high[2] - spec["target_height"]) > 0.35:
            raise ValueError(f"[{stage}] {key}: height {high[2]:.3f}m far from target {spec['target_height']:.2f}m")
    else:
        # Organic assets (Shade Tree, Rock Cluster): check centered approximate envelope
        w_act = high[0] - low[0]
        d_act = high[1] - low[1]
        h_act = high[2] - low[2]
        if abs(w_act - spec["width"]) > spec["width"] * 0.20:
            raise ValueError(f"[{stage}] {key}: organic width {w_act:.2f}m far from ~{spec['width']:.2f}m")
        if abs(d_act - spec["depth"]) > spec["depth"] * 0.22:
            raise ValueError(f"[{stage}] {key}: organic depth {d_act:.2f}m far from ~{spec['depth']:.2f}m")
        if abs(h_act - spec["target_height"]) > spec["target_height"] * 0.15:
            raise ValueError(f"[{stage}] {key}: organic height {h_act:.2f}m far from ~{spec['target_height']:.2f}m")

    return low, high, ground_min_y


def build_preview_props(scene, palette):
    """Build lightweight prop collections purely for preview showcase scenes (NOT exported)."""
    props = {}
    prop_defs = (
        ("Palm", palm),
        ("Pine", pine),
        ("Street_Lamp", streetlamp),
        ("Bench", bench),
        ("Bollard", bollard),
        ("Street_Bin", street_bin),
        ("Rally_Marker", rally_marker),
    )
    for idx, (key, builder) in enumerate(prop_defs):
        col = register_collection(scene, "PreviewProp · " + key)
        buf = MeshBuffer(palette)
        builder(buf)
        mesh = buf.finish(key + " · Preview", col)
        offset = (-110.0 + idx * 14.0, -90.0, 0.0)
        mesh.location = offset
        col.instance_offset = offset
        props[key] = col
    return props


def park_preview_scene(assets, props, palette, samples):
    """Preview 08: Sunlit Công viên Aurora showcasing all 9 public park assets naturally."""
    scene = bpy.data.scenes.new("08 • Công viên Aurora")
    setup_render(scene, "Công viên Aurora", (1840, 1040), samples, exposure=0.28)

    # Park ground, stone curbs, radial & cross paved walkways, central octagonal plaza, lawn & distant coastal hills
    env = MeshBuffer(palette)
    # Lush park lawn foundation (top at z = 0.0)
    env.box((0.0, 4.0, -0.35), (120.0, 96.0, 0.70), "grass")
    # Border avenue sidewalk & street in far foreground (-Y)
    env.box((0.0, -23.5, -0.02), (120.0, 7.0, 0.08), "asphalt")
    env.box((0.0, -18.5, 0.03), (120.0, 3.4, 0.16), "pavement", 0.02)
    env.box((0.0, -16.7, 0.07), (120.0, 0.28, 0.20), "sandstone", 0.02)
    # Non-overlapping cross walkways (z_top = 0.060) + raised terrace plazas (z_top = 0.088) -> ZERO Z-fighting!
    env.box((0.0, 0.0, 0.03), (58.0, 5.4, 0.06), "pavement", 0.015)
    # North & south walk arms stop cleanly before X walkway so no coplanar overlap!
    env.box((0.0, 10.6, 0.03), (5.8, 15.8, 0.06), "pavement", 0.015)
    env.box((0.0, -9.8, 0.03), (5.8, 14.2, 0.06), "pavement", 0.015)
    # Central plaza terrace hosting Park_Fountain (z_top = 0.088, strictly proud of walkways!)
    env.box((0.0, 0.0, 0.044), (13.6, 13.6, 0.088), "pavement_alt", 0.025)
    # Courtyard stone curb trims along plaza (outside 13.6m square -> no overlap)
    for sx in (-1, 1):
        env.box((sx * 6.96, 0.0, 0.055), (0.28, 13.8, 0.11), "sandstone")
    # Raised paved promenade pads for Kiosk, Gazebo, Sculpture, Exercise Set (z_top = 0.088)
    env.box((15.0, -5.8, 0.044), (9.6, 8.6, 0.088), "pavement_alt", 0.02)
    env.box((-15.0, 11.2, 0.044), (10.4, 10.4, 0.088), "pavement_alt", 0.02)
    env.box((0.0, -10.8, 0.044), (7.4, 6.0, 0.088), "pavement_alt", 0.02)
    env.box((-13.5, -10.6, 0.044), (10.0, 7.2, 0.088), "pavement_alt", 0.02)

    # Gentle sunlit coastal backdrop hills far behind park
    for i in range(7):
        env.ellipsoid((-56.0 + i * 19.0, 56.0 + (i % 2) * 8.0, -3.5),
                      (22.0, 18.0, 11.0 + (i % 3) * 3.5), "grass", 14, 7)
    env.finish("Công viên Aurora · mặt sân và lối dạo", scene.collection)

    # Place ALL 9 park assets with clear sightlines and harmonious composition!
    # 1. Centerpiece 3-tier marble fountain
    place(scene, assets, "Park_Fountain", (0.0, 0.0, 0.088), yaw=0.0)
    # 2. Octagonal terracotta gazebo in north-west garden
    place(scene, assets, "Park_Gazebo", (-15.0, 11.2, 0.088), yaw=-15.0)
    # 3. Arched floral pergola along west garden walk
    place(scene, assets, "Park_Pergola", (-13.8, 0.0, 0.060), yaw=0.0)
    # 4. Children's playground in north-east sunny family lawn
    place(scene, assets, "Park_Playground", (15.6, 11.2, 0.0), yaw=-8.0)
    # 5. Double-sail Aurora kinetic sculpture in central foreground entry plaza
    place(scene, assets, "Park_Sculpture", (0.0, -10.8, 0.088), yaw=0.0)
    # 6. Colorful raised flowerbeds flanking main walk & fountain plaza
    place(scene, assets, "Park_Flowerbed", (-7.8, -5.8, 0.0), yaw=0.0)
    place(scene, assets, "Park_Flowerbed", (7.4, -5.8, 0.0), yaw=0.0)
    place(scene, assets, "Park_Flowerbed", (0.0, 11.5, 0.060), yaw=0.0)
    # 7. Garden café kiosk "CÀ PHÊ VƯỜN" on east terrace facing camera clearly
    place(scene, assets, "Park_Kiosk", (15.0, -5.8, 0.088), yaw=12.0)
    # 8. Outdoor exercise set & carved stone chess table in south-west sunny fitness nook
    place(scene, assets, "Park_Exercise_Set", (-13.5, -10.6, 0.088), yaw=0.0)
    # 9. Broadleaf Park Shade Trees framing the park beautifully without blocking focal assets!
    for tx, ty, yaw, sc in (
        (-25.5, 6.5, 20.0, 1.04),
        (-23.5, 19.5, 95.0, 1.12),
        (-7.5, 20.5, 160.0, 1.08),
        (5.5, 21.0, 230.0, 1.02),
        (25.5, 18.5, 45.0, 1.10),
        (25.2, 2.5, 130.0, 0.96),
        (-24.5, -6.5, 290.0, 0.94),
    ):
        place(scene, assets, "Park_Shade_Tree", (tx, ty, 0.0), yaw=yaw, scale=sc)

    # Supporting park benches, streetlamps, bins & palms along background edge
    for bx, by, yaw in ((-4.8, 6.0, 0.0), (4.8, 6.0, 0.0), (8.2, -13.6, 180.0), (-6.8, -13.6, 180.0)):
        place(scene, props, "Bench", (bx, by, 0.08), yaw=yaw)
    for lx, ly, yaw in ((-5.8, -14.8, 0.0), (5.8, -14.8, 0.0), (-21.0, -14.8, 0.0), (21.0, -14.8, 0.0)):
        place(scene, props, "Street_Lamp", (lx, ly, 0.08), yaw=yaw)
    place(scene, props, "Street_Bin", (9.8, -13.8, 0.08), yaw=0.0)
    place(scene, props, "Street_Bin", (-8.5, -13.8, 0.08), yaw=0.0)
    for px, py in ((-28.0, 26.0), (-14.0, 28.0), (14.0, 28.0), (28.0, 26.0)):
        place(scene, props, "Palm", (px, py, 0.0), yaw=px * 13, scale=1.08)

    camera(scene, (2.5, -45.5, 23.5), (0.5, 2.2, 2.2), 36.0)
    light(scene, "Nắng công viên Aurora", "SUN", (-38, -45, 58), 2.80, (1.0, 0.87, 0.72), (0, 2, 0), 6.0)
    light(scene, "Hắt sáng bầu trời", "AREA", (26, -34, 42), 5400, (0.78, 0.89, 1.0), (0, 2, 2), 30.0)
    return scene


def mountain_preview_scene(assets, props, palette, samples):
    """Preview 09: Scenic Pine-Forest Mountain Pass Turnout showcasing Lodge, Viewing Deck, Rocks & Pines."""
    scene = bpy.data.scenes.new("09 • Đèo đất Rừng Thông")
    setup_render(scene, "Đèo đất Rừng Thông", (1840, 1040), samples, exposure=0.30)

    # Sloped mountain pass hillside, 10.4m compacted dirt rally road, stone turnout pad & 3D steel guardrail
    env = MeshBuffer(palette)
    # Mountain meadow & upland hillside floor (z = 0.0)
    env.box((4.0, 12.0, -0.50), (150.0, 120.0, 1.00), "grass")
    # Rising pine-forest mountain embankment well behind pine grove (+Y >= 58m so ZERO tree clipping!)
    for i in range(9):
        hx = -56.0 + i * 15.0
        env.ellipsoid((hx, 62.0 + (i % 2) * 8.0, 1.0),
                      (22.0, 18.0, 16.0 + (i % 3) * 4.0), "pine_dark" if i % 2 else "grass", 14, 8)
    for i in range(6):
        hx = -50.0 + i * 21.0
        env.ellipsoid((hx, 92.0 + (i % 3) * 6.0, 7.0),
                      (28.0, 22.0, 26.0 + (i % 2) * 5.0), "pine_light", 14, 8)

    # 10.4m-wide Compacted Dirt Mountain Rally Pass running cleanly in front of turnout (y in [-11.2, -0.8])
    env.box((4.0, -6.0, 0.02), (140.0, 10.4, 0.06), "dirt")
    # Sloped gravel/earth outer shoulders (strictly outside [-11.2, -0.8] -> zero overlap!)
    env.box((4.0, -12.3, -0.01), (140.0, 2.2, 0.05), "dirt_edge")
    env.box((4.0, 0.3, -0.01), (140.0, 2.2, 0.05), "dirt_edge")
    # Subtle rally wheel tracks raised cleanly above dirt top (0.05 -> 0.064)
    for track_y in (-8.4, -6.9, -4.9, -3.4):
        env.box((4.0, track_y, 0.064), (138.0, 0.55, 0.010), "dirt_edge")

    # 3D W-Beam Mountain Guardrail along outer valley edge (y = -12.35)
    env.box((4.0, -12.35, 0.62), (126.0, 0.12, 0.28), "hardware", 0.02)
    for gx in range(-54, 64, 4):
        env.box((float(gx), -12.35, 0.42), (0.12, 0.14, 0.84), "hardware", 0.015)
        env.box((float(gx), -12.26, 0.64), (0.08, 0.04, 0.14), "red" if (gx // 4) % 2 == 0 else "white")

    # Stone-retained paved Summit Overlook Turnout Plaza butt-joined cleanly to dirt pass (y in [-0.8, +20.0])
    env.box((3.0, 9.6, 0.10), (42.0, 20.8, 0.20), "granite_mid", 0.04)
    env.box((3.0, 9.6, 0.225), (41.2, 20.0, 0.05), "pavement", 0.015)
    # Stone retaining curb flanking outer turnout wings
    env.box((-24.5, 0.6, 0.32), (13.0, 0.50, 0.64), "granite_warm", 0.03)
    env.box((30.5, 0.6, 0.32), (13.0, 0.50, 0.64), "granite_warm", 0.03)
    env.finish("Đèo đất Rừng Thông · mặt đèo và sân dừng chân", scene.collection)

    # 1. Mountain Overlook Lodge ("TRẠM DỪNG ĐÈO RỪNG THÔNG") on left-center of turnout
    place(scene, assets, "Mountain_Overlook_Lodge", (-6.8, 10.6, 0.25), yaw=0.0)
    # 2. Mountain Viewing Deck ("ĐÀI VỌNG CẢNH") on right side of turnout facing front scenic angle
    place(scene, assets, "Mountain_Viewing_Deck", (13.2, 9.8, 0.25), yaw=-8.0)
    # 3. Sculpted Mountain Rock Clusters framing the cliffside cut-banks & roadside pass!
    rock_placements = (
        (-22.5, 7.2, -0.15, 18.0, 1.05),
        (-28.0, 16.5, -0.20, 145.0, 1.25),
        (-15.5, 22.8, -0.25, 82.0, 1.18),
        (5.2, 22.2, -0.20, -35.0, 1.12),
        (25.5, 11.5, -0.18, 210.0, 1.08),
        (30.0, 2.5, -0.15, 65.0, 0.88),
        (-28.5, -16.8, -0.20, 115.0, 0.85),
        (22.0, -17.5, -0.20, -45.0, 0.92),
    )
    for rx, ry, rz, ryaw, rsc in rock_placements:
        place(scene, assets, "Mountain_Rock_Cluster", (rx, ry, rz), yaw=ryaw, scale=rsc)

    # Turnout floral accents, benches, rally sign & streetlamps
    place(scene, assets, "Park_Flowerbed", (-12.0, 2.2, 0.25), yaw=0.0)
    place(scene, assets, "Park_Flowerbed", (4.4, 2.2, 0.25), yaw=0.0)
    place(scene, props, "Rally_Marker", (-20.8, 0.8, 0.04), yaw=12.0)
    place(scene, props, "Rally_Marker", (26.5, -12.6, 0.04), yaw=-15.0)
    place(scene, props, "Street_Lamp", (-16.8, 1.2, 0.25), yaw=0.0)
    place(scene, props, "Street_Lamp", (3.6, 1.2, 0.25), yaw=0.0)
    place(scene, props, "Street_Lamp", (22.2, 1.2, 0.25), yaw=0.0)
    place(scene, props, "Bench", (3.6, 4.4, 0.25), yaw=0.0)

    # Dense Pine Forest surrounding the pass & mountain slopes (plus 2 broadleaf mountain shade trees)
    pine_spots = [
        (-34, 4, 1.15), (-32, 12, 1.25), (-26, 22, 1.32), (-20, 25, 1.18), (-11, 26, 1.35),
        (-3, 25, 1.22), (4, 27, 1.38), (12, 24, 1.25), (19, 25, 1.30), (26, 22, 1.22),
        (33, 16, 1.18), (36, 8, 1.12), (-38, 19, 1.35), (-30, 30, 1.45), (-18, 32, 1.40),
        (-5, 33, 1.50), (8, 34, 1.42), (22, 32, 1.46), (34, 28, 1.35), (40, 18, 1.28),
        (-24, -18, 0.96), (-14, -20, 0.88), (18, -20, 0.92), (31, -18, 1.05),
        (-36, -15, 1.08), (40, -12, 1.12),
    ]
    for idx, (px, py, psc) in enumerate(pine_spots):
        place(scene, props, "Pine", (float(px), float(py), 0.0), yaw=idx * 37.0, scale=psc)
    place(scene, assets, "Park_Shade_Tree", (-21.0, 15.0, 0.0), yaw=30.0, scale=0.92)
    place(scene, assets, "Park_Shade_Tree", (24.5, 17.5, 0.0), yaw=140.0, scale=0.95)

    camera(scene, (4.5, -39.5, 17.2), (2.2, 8.2, 3.8), 36.0)
    light(scene, "Nắng đèo Rừng Thông", "SUN", (-42, -50, 56), 2.85, (1.0, 0.86, 0.70), (2, 10, 0), 6.0)
    light(scene, "Hắt sáng núi rừng", "AREA", (32, -32, 40), 5800, (0.76, 0.88, 1.0), (2, 8, 3), 32.0)
    return scene


def verify_reimported_fbx(fbx_folder, catalog_rows):
    """Re-import each exported FBX into an empty scene and verify round-trip fidelity."""
    for row in catalog_rows:
        key = row["id"]
        spec = ASSET_SPECS[key]
        fbx_path = fbx_folder / (key + ".fbx")
        if not fbx_path.is_file():
            raise FileNotFoundError(f"Missing FBX for verification: {fbx_path}")
        test_scene = bpy.data.scenes.new("Verify_" + key)
        test_scene.unit_settings.system = "METRIC"
        test_scene.unit_settings.scale_length = 1.0
        bpy.context.window.scene = test_scene
        bpy.ops.import_scene.fbx(filepath=str(fbx_path))
        mesh_objs = [o for o in test_scene.objects if o.type == "MESH"]
        low, high, ground_min_y = verify_asset_geometry(
            key, mesh_objs, spec, stage="fbx-reimport", z_tol=0.002, xy_tol=0.03,
        )
        dims = [round(b - a, 3) for a, b in zip(low, high)]
        for axis, (actual, expected) in enumerate(zip(dims, row["dimensions_m"])):
            if abs(actual - expected) > 0.015:
                raise ValueError(f"[fbx-reimport] {key}: axis {axis} dim {actual} != catalog {expected}")
        print(
            f"VERIFY_FBX PASS {key}: dims={dims} min_z={low[2]:.5f} ground_min_y={ground_min_y:.3f}",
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
    source.name = "00 • Tài sản công viên & đèo núi"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1.0

    palette = build_extended_palette()
    typeface = load_vietnamese_font()
    if typeface is None:
        print("WARNING: Vietnamese TrueType font not found, falling back to Blender default font", flush=True)

    rows = []
    assets = {}
    for index, (key, label, kind, builder) in enumerate(ASSETS):
        spec = ASSET_SPECS[key]
        collection, root, row = export_asset(
            source, folder, key, label, kind,
            lambda buf, fn=builder: fn(buf, typeface=typeface),
            palette,
        )
        mesh_objs = [obj for obj in collection.objects if obj.type == "MESH"]
        low, high, ground_min_y = verify_asset_geometry(
            key, mesh_objs, spec, stage="source", z_tol=1e-5, xy_tol=0.025,
        )

        row["category"] = spec["category"]
        row["dimensions_m"] = [round(b - a, 3) for a, b in zip(low, high)]
        row["min_xyz"] = [round(v, 4) for v in low]
        row["max_xyz"] = [round(v, 4) for v in high]
        if "front_plinth_y" in spec:
            row["front_plinth_y"] = round(ground_min_y, 3)

        # Space source assets neatly on master sheet AFTER FBX export
        offset = (22.0 * (index % 4), 18.0 * (index // 4), 0.0)
        root.location = offset
        collection.instance_offset = offset
        rows.append(row)
        assets[key] = collection
        fp_str = f", front_plinth_y={row['front_plinth_y']}" if "front_plinth_y" in row else ""
        print(
            f"EXPORTED {key}: {row['triangles']} tris, {row['vertices']} verts, "
            f"dims={row['dimensions_m']} m{fp_str}",
            flush=True,
        )

    catalog = {
        "collection": "Aurora Island Park Amenities & Mountain Pass",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "environment_preview_is_not_exported": True,
        "count": len(rows),
        "assets": rows,
    }
    catalog_path = folder / "Parks-Mountain-Catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # Build dual preview showcase scenes
    props = build_preview_props(source, palette)
    park_sc = park_preview_scene(assets, props, palette, args.samples)
    mountain_sc = mountain_preview_scene(assets, props, palette, args.samples)
    for sc in (park_sc, mountain_sc):
        sc.unit_settings.system = "METRIC"
        sc.unit_settings.scale_length = 1.0

    bpy.context.window.scene = park_sc
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
                area.spaces.active.region_3d.view_perspective = "CAMERA"

    previews = (
        (park_sc, "08-Cong-Vien-Aurora.png"),
        (mountain_sc, "09-Deo-Dat-Rung-Thong.png"),
    )
    for sc, filename in previews:
        sc.render.filepath = "//Preview/" + filename

    blend_path = folder / "Aurora-Parks-Mountain.blend"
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

    print(f"READY {len(rows)} park & mountain assets: {catalog_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        sys.exit(1)
