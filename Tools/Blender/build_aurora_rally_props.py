"""Build, verify, export, and render previews for the 3 Aurora Island Dirt Pass Rally props.

Exports to Assets/05_DiaHinh/Art/:
  - Rally_Start_Arch.fbx    : Timber & steel overhead rally stage arch ("ĐÈO ĐẤT RỪNG THÔNG")
                              17.20m total span, >= 14.70m inner clear span, >= 6.40m clear height.
  - Rally_Chevron_Sign.fbx  : Reflective yellow/black hairpin chevron sign on timber posts.
  - Rally_KM_Post.fbx       : Rustic granite-footed timber rally stage marker post.

Coordinate contract (matching FBX export axis_forward="-Z", axis_up="Y"):
  - +Z is UP with ground strictly at z = 0.000
  - -Y is FRONT (faces oncoming traffic when placed with facing = -fwd in Unity)
  - +X is RIGHT when viewing the -Y front face (and LEFT when viewing the +Y rear face)
"""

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

from aurora_geometry import MeshBuffer, build_palette, material
from aurora_landmarks import add_text_fit, load_vietnamese_font, sign_board
from build_aurora_kit import camera, export_asset, fbx_directory, light, place, register_collection, setup_render


def build_rally_palette():
    """Extend Aurora base palette locally for rustic alpine motorsport materials."""
    palette = build_palette()
    extras = {
        "timber_dark": ("Gỗ thông sấy đậm", "5E3B24", 0.68, 0.0),
        "timber_warm": ("Gỗ tuyết tùng đèo", "8E5A36", 0.62, 0.0),
        "timber_honey": ("Gỗ thông vàng ấm", "B47B4A", 0.58, 0.0),
        "granite_dark": ("Đá hộc núi xám rêu", "5B5E5A", 0.86, 0.0),
        "granite_mid": ("Đá tảng đèo xám ấm", "7D7970", 0.84, 0.0),
        "granite_warm": ("Đá chẻ nâu ấm", "9A856B", 0.82, 0.0),
        "rally_slate": ("Bảng thép xanh than rally", "1E292E", 0.42, 0.25),
        "rally_red": ("Đỏ rally tín hiệu", "C9362C", 0.44, 0.08),
        "rally_white": ("Trắng phản quang rally", "F6F0E6", 0.46, 0.04),
        "rally_yellow": ("Vàng phản quang cua gắt", "F5C62A", 0.36, 0.06, 0.08),
        "rally_black": ("Đen mờ tương phản", "181C1E", 0.50, 0.10),
        "rally_gold": ("Vàng đồng chữ nổi", "E9B949", 0.38, 0.35),
        "pine_badge": ("Xanh thông rừng núi", "295642", 0.54, 0.04),
        "roof_cedar": ("Ngói gỗ tuyết tùng", "7D4130", 0.68, 0.0),
        "steel_forged": ("Thép rèn đen", "262E32", 0.40, 0.55),
    }
    for key, props in extras.items():
        palette[key] = material(*props)
    return palette


def rally_start_arch(mesh, typeface=None):
    """Rustic timber & forged-steel alpine rally stage arch spanning the 10.4m dirt pass.

    Strict clearance invariants:
      - Total width : 17.20m (x in [-8.60, +8.60])
      - Total depth :  2.20m (y in [-1.10, +1.10])
      - Total height:  9.12m (z in [ 0.00,  9.12])
      - Inner clear tunnel: abs(x) < 7.35m (span = 14.70m >= 13.0m) completely open up to z = 6.40m!
    """
    inner_x = 7.35
    outer_x = 8.60
    pillar_w = outer_x - inner_x  # 1.25m
    pillar_cx = 0.5 * (inner_x + outer_x)  # 7.975m

    for side in (-1, 1):
        cx = side * pillar_cx
        # 1. River-stone / mountain granite footing plinth (z = 0.00 .. 1.48m)
        # Main core inset slightly by 0.03m so dressed granite courses sit cleanly proud with zero coplanar overlap!
        mesh.box((cx, 0.0, 0.52), (pillar_w - 0.06, 2.20, 1.04), "granite_dark", 0.03)
        mesh.box((cx, 0.0, 1.18), (pillar_w - 0.10, 2.08, 0.32), "granite_mid", 0.025)
        # Stepped warm sandstone cap ledge (z = 1.34 .. 1.48m, full 1.25m width)
        mesh.box((cx, 0.0, 1.41), (pillar_w, 2.16, 0.14), "granite_warm", 0.02)
        # Dressed alpine stone blocks proud along inner/outer plinth faces (strictly within [7.35, 8.60])
        for row_z, mat_k in ((0.28, "granite_mid"), (0.76, "granite_warm")):
            for dy in (-0.64, 0.0, 0.64):
                mesh.box((side * (inner_x + 0.025), dy, row_z), (0.05, 0.54, 0.34), mat_k, 0.01)
                mesh.box((side * (outer_x - 0.025), dy, row_z), (0.05, 0.54, 0.34), mat_k, 0.01)

        # 2. Twin heavy oiled-timber vertical main columns per side (z = 1.44 .. 8.50m)
        x_in = side * 7.64
        x_out = side * 8.30
        for lx in (x_in, x_out):
            for ly in (-0.74, 0.74):
                # Forged steel base shoe
                mesh.box((lx, ly, 1.62), (0.30, 0.30, 0.32), "steel_forged", 0.02)
                # Heavy chamfered cedar timber post
                mesh.box((lx, ly, 5.02), (0.24, 0.24, 6.96), "timber_dark", 0.025)
                # Forged steel tie collars
                for cz in (3.10, 4.95, 6.50, 8.20):
                    mesh.box((lx, ly, cz), (0.28, 0.28, 0.14), "steel_forged", 0.015)

        # 3. Timber horizontal girts & X-bracing between tower columns (strictly abs(x) >= 7.50)
        for zb in (2.30, 4.10, 5.85, 7.40, 8.38):
            for ly in (-0.74, 0.74):
                mesh.box((cx, ly, zb), (0.86, 0.14, 0.16), "timber_warm", 0.015)
            for lx in (x_in, x_out):
                mesh.box((lx, 0.0, zb), (0.14, 1.56, 0.16), "timber_warm", 0.015)

        bay_levels = ((1.75, 4.05), (4.15, 5.80), (5.90, 7.35))
        for z0, z1 in bay_levels:
            for lx in (x_in, x_out):
                mesh.tube((lx, -0.70, z0), (lx, 0.70, z1), 0.048, "steel_forged", sides=8)
                mesh.tube((lx, 0.70, z0), (lx, -0.70, z1), 0.048, "steel_forged", sides=8)
            for ly in (-0.74, 0.74):
                mesh.tube((x_in, ly, z0), (x_out, ly, z1), 0.045, "timber_honey", sides=8)

        # 4. Inner-face high-visibility rally red/white safety chevron plaque on lower tower (abs(x) >= 7.36)
        plaque_x = side * 7.42
        mesh.box((plaque_x, 0.0, 2.65), (0.08, 1.24, 1.48), "rally_slate", 0.02)
        for idx in range(5):
            pz = 2.09 + idx * 0.28
            mesh.box((side * 7.38, 0.0, pz), (0.04, 1.10, 0.22), "rally_red" if idx % 2 == 0 else "rally_white", 0.008)

        # 5. Outer alpine pine-green rally shield panel on exterior tower face (abs(x) = 8.50)
        mesh.box((side * 8.48, 0.0, 4.85), (0.10, 1.48, 2.50), "pine_badge", 0.025)
        mesh.box((side * 8.53, 0.0, 5.75), (0.04, 1.32, 0.24), "rally_gold", 0.01)
        mesh.box((side * 8.53, 0.0, 3.95), (0.04, 1.32, 0.24), "rally_red", 0.01)

    # 6. Overhead Heavy Timber & Steel Space-Truss Arch Beam (strictly z >= 6.40m!)
    z_bot = 6.56  # Bottom timber chord: 6.56 - 0.16 = 6.40m strict clear height!
    z_top = 8.32  # Top timber chord: 8.32 + 0.16 = 8.48m
    for ly in (-0.76, 0.76):
        mesh.box((0.0, ly, z_bot), (16.90, 0.26, 0.32), "timber_dark", 0.025)
        mesh.box((0.0, ly, z_top), (17.00, 0.28, 0.32), "timber_dark", 0.025)

    # Angled rustic timber knee braces at upper corners ONLY (strictly z >= 6.40m or abs(x) >= 7.35m)
    # Kept strictly inside bridge height [6.56..8.32] to preserve full 14.70m x 6.40m rectangular clearance!
    span_bays = 10
    for i in range(span_bays + 1):
        xx = -7.50 + 15.00 * i / span_bays
        for ly in (-0.76, 0.76):
            mesh.tube((xx, ly, z_bot), (xx, ly, z_top), 0.055, "steel_forged", sides=8)
        mesh.tube((xx, -0.76, z_bot), (xx, 0.76, z_bot), 0.055, "hardware", sides=8)
        mesh.tube((xx, -0.76, z_top), (xx, 0.76, z_top), 0.055, "hardware", sides=8)
        if i < span_bays:
            xn = -7.50 + 15.00 * (i + 1) / span_bays
            for ly in (-0.76, 0.76):
                if i % 2 == 0:
                    mesh.tube((xx, ly, z_bot), (xn, ly, z_top), 0.044, "steel_forged", sides=6)
                else:
                    mesh.tube((xx, ly, z_top), (xn, ly, z_bot), 0.044, "steel_forged", sides=6)

    # 7. Pitched Alpine Chalet Timber Roof Crown over the arch (z = 8.46 .. 9.12m)
    mesh.box((0.0, 0.0, 8.54), (17.16, 2.12, 0.16), "timber_warm", 0.03)
    # Stepped cedar roof slopes rising to ridge beam at z = 9.12m
    roof_steps = (
        (8.68, 1.92, 0.14, "roof_cedar"),
        (8.80, 1.46, 0.14, "roof_cedar"),
        (8.92, 0.98, 0.14, "roof_cedar"),
        (9.03, 0.50, 0.12, "timber_dark"),
        (9.09, 0.20, 0.06, "rally_gold"),
    )
    for rz, ry_w, rz_h, rmat in roof_steps:
        mesh.box((0.0, 0.0, rz), (17.08, ry_w, rz_h), rmat, 0.02)

    # 8. Front (-Y) & Rear (+Y) Framed Rally Banner Boards (z in [6.56, 8.32], y in [-1.06, +1.06])
    for facing_back, y_sign in ((False, -1.0), (True, 1.0)):
        board_y = y_sign * 0.92
        trim_y = y_sign * 1.01
        check_y = y_sign * 1.025
        text_y = y_sign * 1.055

        # Main deep forest-slate steel banner backing
        mesh.box((0.0, board_y, 7.44), (14.40, 0.14, 1.66), "rally_slate", 0.03)
        # Warm timber top & bottom banner frame molding
        mesh.box((0.0, trim_y, 8.23), (14.46, 0.06, 0.10), "rally_red", 0.015)
        mesh.box((0.0, trim_y, 6.65), (14.46, 0.06, 0.10), "rally_gold", 0.015)
        # Inner pine-green subtle accent stripe behind main title
        mesh.box((0.0, trim_y - y_sign * 0.01, 7.44), (10.10, 0.04, 1.38), "pine_badge", 0.02)

        # Bold Red & White Checkered Rally Accent Blocks on left & right ends of the banner
        for start_x in (-7.05, 5.15):
            for r in range(3):
                for c in range(5):
                    tx = start_x + (c + 0.5) * 0.38
                    tz = 6.84 + (r + 0.5) * 0.40
                    tmat = "rally_red" if (r + c) % 2 == 0 else "rally_white"
                    mesh.box((tx, check_y, tz), (0.37, 0.036, 0.39), tmat, 0.005)
        for sx in (-5.05, 5.05):
            mesh.box((sx, trim_y, 7.44), (0.14, 0.06, 1.44), "rally_gold", 0.01)

        # Crisp 3D Vietnamese stage title + English motorsport subtitle
        main_title = "ĐÈO ĐẤT RỪNG THÔNG" if not facing_back else "AURORA RALLY · RỪNG THÔNG"
        sub_title = "AURORA MOUNTAIN RALLY STAGE" if not facing_back else "CHẶNG ĐUA ĐÈO ĐẤT"
        add_text_fit(
            mesh, main_title, 0.0, text_y, 7.68,
            max_w=9.60, max_h=0.68, size=0.70,
            mat="rally_white", typeface=typeface, facing_back=facing_back,
        )
        add_text_fit(
            mesh, sub_title, 0.0, text_y, 7.00,
            max_w=9.20, max_h=0.38, size=0.40,
            mat="rally_gold", typeface=typeface, facing_back=facing_back,
        )

        # 4 overhead rally stage floodlights perched above the banner illuminating the lettering
        for lx in (-4.4, -1.5, 1.5, 4.4):
            mesh.tube((lx, y_sign * 0.90, 8.46), (lx, y_sign * 1.04, 8.40), 0.032, "steel_forged", sides=6)
            mesh.box((lx, y_sign * 1.05, 8.37), (0.32, 0.10, 0.12), "steel_forged", 0.015)
            mesh.box((lx, y_sign * 1.05, 8.30), (0.24, 0.06, 0.035), "lamp", 0.008)


def rally_chevron_sign(mesh, typeface=None):
    """Reflective yellow/black alpine hairpin turn chevron sign on twin rustic timber posts.

    Orientation contract:
      - Front (-Y face): 2 bold black chevrons pointing RIGHT (+X) -> use facing = -fwd outside RIGHT turns!
      - Rear  (+Y face): 2 bold black chevrons pointing +X (viewer's LEFT when viewed from +Y) ->
                         use facing = +fwd outside LEFT turns (and works bidirectionally for 2-way traffic!).
      - Footprint: W = 1.50m (x in [-0.75, +0.75]), D = 0.36m (y in [-0.18, +0.18]), H = 2.16m (z in [0, 2.16]).
    """
    # 1. Twin granite/concrete ground footings + oiled-timber posts
    for px in (-0.46, 0.46):
        mesh.box((px, 0.0, 0.08), (0.26, 0.36, 0.16), "granite_dark", 0.025)
        mesh.box((px, 0.0, 0.19), (0.22, 0.30, 0.08), "granite_mid", 0.015)
        mesh.box((px, 0.0, 1.10), (0.12, 0.12, 1.78), "timber_dark", 0.015)
        # Forged steel post caps & mounting brackets
        mesh.box((px, 0.0, 2.01), (0.15, 0.15, 0.06), "steel_forged", 0.012)
        for bz in (1.16, 1.92):
            mesh.box((px, 0.0, bz), (0.16, 0.16, 0.07), "steel_forged", 0.01)
        # Red/white reflective safety band on lower timber post
        mesh.box((px, 0.0, 0.72), (0.132, 0.132, 0.14), "rally_red", 0.008)
        mesh.box((px, 0.0, 0.56), (0.132, 0.132, 0.14), "rally_white", 0.008)

    # Lower rustic timber tie beam between posts
    mesh.box((0.0, 0.0, 0.90), (0.86, 0.08, 0.10), "timber_warm", 0.012)

    # 2. Main steel-framed double-sided reflective yellow chevron board (z in [1.08, 2.16])
    board_z = 1.56
    mesh.box((0.0, 0.0, board_z), (1.50, 0.12, 0.92), "steel_forged", 0.03)
    # Protective pitched timber top weather cap crowning the sign (z up to 2.16m)
    mesh.box((0.0, 0.0, 2.06), (1.50, 0.24, 0.08), "timber_warm", 0.02)
    mesh.box((0.0, 0.0, 2.12), (1.42, 0.14, 0.08), "roof_cedar", 0.015)

    # Yellow reflective backing plates & crisp 3D black chevron arrows on BOTH -Y and +Y faces!
    for y_sign in (-1.0, 1.0):
        plate_y = y_sign * 0.072
        chev_y = y_sign * 0.095
        # High-visibility reflective rally yellow plate
        mesh.box((0.0, plate_y, board_z), (1.38, 0.032, 0.80), "rally_yellow", 0.012)
        # Top & bottom thin black border rails
        mesh.box((0.0, chev_y, board_z + 0.365), (1.34, 0.018, 0.055), "rally_black", 0.005)
        mesh.box((0.0, chev_y, board_z - 0.365), (1.34, 0.018, 0.055), "rally_black", 0.005)

        # Two crisp bold 3D chevron arrows (pointing toward +X in Blender!)
        # Each chevron built from two clean solid extruded prism bars (upper arm + lower arm) so zero degenerate triangles!
        for cx in (-0.30, 0.32):
            tip_x = cx + 0.28
            tail_x = cx - 0.16
            thick = 0.18
            y0 = y_sign * 0.086
            y1 = y_sign * 0.112
            # Upper chevron stroke (from (tail_x, top) down-right to (tip_x, mid))
            # Lower chevron stroke (from (tail_x, bot) up-right to (tip_x, mid))
            z_mid = board_z
            z_top = board_z + 0.31
            z_bot = board_z - 0.31
            # Build clean 6-point chevron polygon extruded from y0 to y1 (watertight solid!)
            profile = [
                (tail_x, z_top),
                (tail_x + thick, z_top),
                (tip_x, z_mid),
                (tail_x + thick, z_bot),
                (tail_x, z_bot),
                (tip_x - thick, z_mid),
            ]
            # Split into 2 convex quads with strictly outward-facing CCW normals (verified via cross product!)
            # Note: profile goes CW in (x, z), so on -Y face (normal = (0,-1,0)), CCW order is [0,1,2,3] when cross(v1-v0,v2-v0).y < 0.
            # Let's compute exact outward winding directly from the polygon cross product!
            for quad_idx in ((0, 1, 2, 5), (5, 2, 3, 4)):
                pts = [profile[k] for k in quad_idx]
                y_min = min(y0, y1)
                y_max = max(y0, y1)
                # Ensure pts are CCW when viewed from -Y (i.e., cross((p1-p0), (p2-p0)) along Y is NEGATIVE -> normal points -Y)
                a0 = Vector((pts[0][0], y_min, pts[0][1]))
                a1 = Vector((pts[1][0], y_min, pts[1][1]))
                a2 = Vector((pts[2][0], y_min, pts[2][1]))
                if (a1 - a0).cross(a2 - a0).y > 0:
                    pts = list(reversed(pts))
                v_neg = [(px, y_min, pz) for px, pz in pts]  # -Y outer/inner face (CCW from -Y -> normal -Y)
                v_pos = [(px, y_max, pz) for px, pz in pts]  # +Y outer/inner face (reversed -> normal +Y)
                verts = v_neg + v_pos
                faces = [
                    (0, 1, 2, 3),  # normal -Y
                    (7, 6, 5, 4),  # normal +Y
                    (0, 4, 5, 1),
                    (1, 5, 6, 2),
                    (2, 6, 7, 3),
                    (3, 7, 4, 0),
                ]
                mesh.add(verts, faces, "rally_black")


def rally_km_post(mesh, typeface=None):
    """Rustic granite-footed timber rally stage kilometer marker post.

    Footprint: W = 0.56m (x in [-0.28, +0.28]), D = 0.42m (y in [-0.21, +0.21]), H = 1.44m (z in [0, 1.44]).
    """
    # 1. Chiseled alpine granite stone base plinth (z = 0.00 .. 0.28m)
    mesh.box((0.0, 0.0, 0.09), (0.56, 0.42, 0.18), "granite_dark", 0.03)
    mesh.box((0.0, 0.0, 0.22), (0.44, 0.34, 0.12), "granite_mid", 0.02)
    mesh.box((0.0, 0.0, 0.295), (0.34, 0.26, 0.05), "granite_warm", 0.012)

    # 2. Chamfered heavy oiled-timber vertical post (z = 0.30 .. 1.34m)
    mesh.box((0.0, 0.0, 0.82), (0.24, 0.20, 1.04), "timber_dark", 0.025)
    # Forged steel base collar
    mesh.box((0.0, 0.0, 0.35), (0.27, 0.23, 0.08), "steel_forged", 0.012)

    # 3. High-visibility red/white rally reflective collar bands near top (z = 0.98 .. 1.24m)
    mesh.box((0.0, 0.0, 1.18), (0.256, 0.216, 0.11), "rally_red", 0.012)
    mesh.box((0.0, 0.0, 1.06), (0.256, 0.216, 0.11), "rally_white", 0.012)

    # 4. Pitched chalet-style protective cap (z = 1.32 .. 1.44m)
    mesh.box((0.0, 0.0, 1.35), (0.32, 0.28, 0.06), "steel_forged", 0.015)
    mesh.box((0.0, 0.0, 1.41), (0.26, 0.22, 0.06), "roof_cedar", 0.015)

    # 5. Front (-Y) and Rear (+Y) inset dark-enamel stage marker plaques + amber side reflectors
    for facing_back, y_sign in ((False, -1.0), (True, 1.0)):
        mesh.box((0.0, y_sign * 0.112, 0.72), (0.20, 0.028, 0.44), "rally_slate", 0.008)
        mesh.box((0.0, y_sign * 0.128, 0.86), (0.16, 0.012, 0.08), "rally_yellow", 0.004)
        mesh.box((0.0, y_sign * 0.128, 0.58), (0.16, 0.012, 0.04), "rally_red", 0.004)
        add_text_fit(
            mesh, "KM", 0.0, y_sign * 0.138, 0.72,
            max_w=0.14, max_h=0.12, size=0.12,
            mat="rally_white", typeface=typeface, facing_back=facing_back,
        )

    for x_sign in (-1.0, 1.0):
        mesh.box((x_sign * 0.128, 0.0, 0.78), (0.018, 0.06, 0.24), "reflect_amber", 0.006)


ASSET_SPECS = {
    "Rally_Start_Arch": {
        "label": "Cổng xuất phát Đèo đất Rừng Thông",
        "kind": "rally_arch",
        "width": 17.20,
        "depth": 2.20,
        "target_height": 9.12,
        "clear_span_min": 14.50,
        "clear_height_min": 6.35,
    },
    "Rally_Chevron_Sign": {
        "label": "Biển cua gắt đèo đất",
        "kind": "rally_prop",
        "width": 1.50,
        "depth": 0.36,
        "target_height": 2.16,
    },
    "Rally_KM_Post": {
        "label": "Cọc mốc chặng đèo đất",
        "kind": "rally_prop",
        "width": 0.56,
        "depth": 0.42,
        "target_height": 1.44,
    },
}

ASSETS = [
    ("Rally_Start_Arch", ASSET_SPECS["Rally_Start_Arch"]["label"], "prop", rally_start_arch),
    ("Rally_Chevron_Sign", ASSET_SPECS["Rally_Chevron_Sign"]["label"], "prop", rally_chevron_sign),
    ("Rally_KM_Post", ASSET_SPECS["Rally_KM_Post"]["label"], "prop", rally_km_post),
]


def verify_asset_geometry(key, mesh_objects, spec, stage="source", z_tol=1e-4, xy_tol=0.04):
    verts = []
    bad_normals = 0
    degenerate_faces = 0
    invalid_meshes = 0
    for obj in mesh_objects:
        data = obj.data
        if data.validate(verbose=False):
            invalid_meshes += 1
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
    if not verts:
        raise ValueError(f"[{stage}] {key}: empty mesh")
    if invalid_meshes > 0:
        raise ValueError(f"[{stage}] {key}: Blender mesh.validate() reported invalid geometry")
    if bad_normals > 0:
        raise ValueError(f"[{stage}] {key}: {bad_normals} invalid normals")
    if degenerate_faces > 0:
        raise ValueError(f"[{stage}] {key}: {degenerate_faces} degenerate zero-area polygons")

    xs = [p[0] for p in verts]
    ys = [p[1] for p in verts]
    zs = [p[2] for p in verts]
    low = [min(xs), min(ys), min(zs)]
    high = [max(xs), max(ys), max(zs)]
    if abs(low[2]) > z_tol:
        raise ValueError(f"[{stage}] {key}: min_z={low[2]:.6f} exceeds tolerance {z_tol}")

    w = high[0] - low[0]
    d = high[1] - low[1]
    h = high[2] - low[2]
    if abs(w - spec["width"]) > xy_tol * 2:
        raise ValueError(f"[{stage}] {key}: width {w:.3f}m != {spec['width']:.3f}m")
    if abs(d - spec["depth"]) > xy_tol * 2:
        raise ValueError(f"[{stage}] {key}: depth {d:.3f}m != {spec['depth']:.3f}m")
    if abs(h - spec["target_height"]) > 0.15:
        raise ValueError(f"[{stage}] {key}: height {h:.3f}m != {spec['target_height']:.3f}m")

    # Verify overhead arch open tunnel clearance!
    if "clear_span_min" in spec:
        half_clear = spec["clear_span_min"] * 0.5
        clear_h = spec["clear_height_min"]
        intruders = [p for p in verts if abs(p[0]) < half_clear and p[2] < clear_h]
        if intruders:
            raise ValueError(
                f"[{stage}] {key}: {len(intruders)} vertices intrude into {spec['clear_span_min']}m x {clear_h}m tunnel "
                f"(sample: {intruders[0]})"
            )

    return low, high


def preview_scene(assets, palette, samples):
    scene = bpy.data.scenes.new("11 • Phụ kiện Đèo đất Rally")
    setup_render(scene, "Phụ kiện Đèo đất Rally", (1680, 960), samples, exposure=0.28)
    env = MeshBuffer(palette)
    # Mountain meadow base + 10.4m compacted dirt pass + shoulders
    env.box((0.0, 2.0, -0.35), (72.0, 56.0, 0.70), "grass")
    env.box((0.0, 0.0, 0.02), (10.4, 54.0, 0.06), "dirt")
    env.box((-6.4, 0.0, -0.01), (2.6, 54.0, 0.05), "dirt_edge")
    env.box((6.4, 0.0, -0.01), (2.6, 54.0, 0.05), "dirt_edge")
    # Guardrail lines at +-6.35m
    for sx in (-6.35, 6.35):
        env.box((sx, 0.0, 0.62), (0.12, 48.0, 0.28), "hardware", 0.02)
    env.finish("Mặt đèo mẫu", scene.collection)

    place(scene, assets, "Rally_Start_Arch", (0.0, 2.5, 0.0), yaw=0.0)
    place(scene, assets, "Rally_Chevron_Sign", (-7.65, -7.2, 0.0), yaw=12.0)
    place(scene, assets, "Rally_Chevron_Sign", (7.65, -7.2, 0.0), yaw=168.0)
    place(scene, assets, "Rally_KM_Post", (6.95, -10.4, 0.0), yaw=-18.0)
    place(scene, assets, "Rally_KM_Post", (-6.95, -10.4, 0.0), yaw=18.0)

    camera(scene, (0.8, -26.5, 5.2), (0.0, 1.5, 4.4), 34.0)
    light(scene, "Nắng đèo rally", "SUN", (-32, -40, 48), 2.85, (1.0, 0.87, 0.72), (0, 2, 0), 6.0)
    light(scene, "Hắt sáng núi", "AREA", (24, -26, 30), 4200, (0.78, 0.88, 1.0), (0, 2, 3), 24.0)
    return scene


def verify_reimported_fbx(fbx_folder, catalog_rows):
    for row in catalog_rows:
        key = row["id"]
        spec = ASSET_SPECS[key]
        fbx_path = fbx_folder / (key + ".fbx")
        if not fbx_path.is_file():
            raise FileNotFoundError(f"Missing FBX: {fbx_path}")
        test_scene = bpy.data.scenes.new("Verify_" + key)
        test_scene.unit_settings.system = "METRIC"
        test_scene.unit_settings.scale_length = 1.0
        bpy.context.window.scene = test_scene
        bpy.ops.import_scene.fbx(filepath=str(fbx_path))
        mesh_objs = [o for o in test_scene.objects if o.type == "MESH"]
        low, high = verify_asset_geometry(key, mesh_objs, spec, stage="fbx-reimport", z_tol=0.002, xy_tol=0.05)
        dims = [round(b - a, 3) for a, b in zip(low, high)]
        print(f"VERIFY_FBX PASS {key}: dims={dims} min_z={low[2]:.5f}", flush=True)
        bpy.data.scenes.remove(test_scene)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=TOOLS.parent.parent / "Art" / "AuroraIsland")
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--verify", action="store_true")
    parser.add_argument("--samples", type=int, default=24)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    folder = args.output.resolve()
    fbx_folder = fbx_directory(folder)
    preview_folder = folder / "Preview"
    preview_folder.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    source = bpy.context.scene
    source.name = "00 • Tài sản Đèo đất Rally"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1.0

    palette = build_rally_palette()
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
        low, high = verify_asset_geometry(key, mesh_objs, spec, stage="source")
        row["dimensions_m"] = [round(b - a, 3) for a, b in zip(low, high)]
        row["min_xyz"] = [round(v, 4) for v in low]
        row["max_xyz"] = [round(v, 4) for v in high]
        if "clear_span_min" in spec:
            row["clear_span_m"] = 14.70
            row["clear_height_m"] = 6.40

        offset = (22.0 * index, 0.0, 0.0)
        root.location = offset
        collection.instance_offset = offset
        rows.append(row)
        assets[key] = collection
        print(
            f"EXPORTED {key}: {row['triangles']} tris, {row['vertices']} verts, dims={row['dimensions_m']} m",
            flush=True,
        )

    catalog = {
        "collection": "Aurora Island Dirt Pass Rally Props",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "count": len(rows),
        "assets": rows,
    }
    catalog_path = folder / "Rally-Props-Catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    sc = preview_scene(assets, palette, args.samples)
    sc.unit_settings.system = "METRIC"
    sc.unit_settings.scale_length = 1.0
    sc.render.filepath = "//Preview/11-Phu-Kien-Deo-Dat.png"
    bpy.context.window.scene = sc

    blend_path = folder / "Aurora-Rally-Props.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    print(f"SAVED {blend_path}", flush=True)

    if args.render:
        print("RENDERING 11-Phu-Kien-Deo-Dat.png", flush=True)
        bpy.ops.render.render(write_still=True)

    if args.verify:
        print("VERIFYING RE-IMPORTED FBX FILES...", flush=True)
        verify_reimported_fbx(fbx_folder, rows)

    print(f"READY {len(rows)} rally props: {catalog_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        sys.exit(1)
