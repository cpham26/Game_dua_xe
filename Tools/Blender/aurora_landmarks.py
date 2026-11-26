"""Eight architectural landmarks for Aurora Island (urban & motorsport). All dimensions are metres.

Coordinate contract (matching FBX export axis_forward="-Z", axis_up="Y"):
- +Z is UP with ground strictly at z = 0.000
- -Y is FRONT (street / track-facing facade)
- X is centered width [-W/2, +W/2]
- Decorative panels, frames, louvers, and signs are offset >= 0.02m from host walls.
"""

import math
from pathlib import Path

import bpy
from mathutils import Vector

from aurora_buildings import balcony, flower_box, panel, side_windows


LANDMARK_SPECS = {
    "Race_Grandstand": {
        "label": "Khán đài chính Aurora",
        "group": "motorsport",
        "width": 54.0,
        "depth": 15.0,
        "target_height": 14.5,
        "front_plinth_y": -7.50,
    },
    "Race_Control_Tower": {
        "label": "Tháp điều hành trường đua",
        "group": "motorsport",
        "width": 26.0,
        "depth": 13.0,
        "target_height": 23.0,
        "front_plinth_y": -6.50,
    },
    "Race_Start_Gantry": {
        "label": "Cổng xuất phát trường đua",
        "group": "motorsport",
        "width": 30.0,
        "depth": 3.6,
        "target_height": 9.2,
        "front_plinth_y": -1.80,
        "centered_y": True,
        "clear_span_min": 26.0,
        "clear_height_min": 6.20,
    },
    "Aurora_Shopping_Mall": {
        "label": "Trung tâm thương mại Aurora Plaza",
        "group": "urban",
        "width": 46.0,
        "depth": 26.0,
        "target_height": 16.8,
        "front_plinth_y": -13.00,
    },
    "Bay_Convention_Center": {
        "label": "Trung tâm hội nghị ven vịnh",
        "group": "urban",
        "width": 44.0,
        "depth": 24.0,
        "target_height": 15.2,
        "front_plinth_y": -12.00,
    },
    "Coastal_Apartment_Tower": {
        "label": "Chung cư cao tầng ven vịnh",
        "group": "urban",
        "width": 22.0,
        "depth": 16.0,
        "target_height": 31.5,
        "front_plinth_y": -8.00,
    },
    "Office_Headquarters": {
        "label": "Tòa tháp văn phòng Aurora",
        "group": "urban",
        "width": 24.0,
        "depth": 18.0,
        "target_height": 27.5,
        "front_plinth_y": -9.00,
    },
    "Harbour_Terminal": {
        "label": "Nhà ga bến cảng & Hải đăng",
        "group": "urban",
        "width": 36.0,
        "depth": 16.0,
        "target_height": 19.5,
        "front_plinth_y": -8.00,
    },
}


def load_vietnamese_font():
    candidates = (
        Path("C:/Windows/Fonts/arialbd.ttf"),
        Path("C:/Windows/Fonts/arial.ttf"),
        Path("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"),
    )
    for path in candidates:
        if path.exists():
            return bpy.data.fonts.load(str(path), check_existing=True)
    return None


def prism(mesh, bottom, top, mat):
    """Watertight 6-face hexahedron from bottom[0..3] and top[0..3] (CCW from +Z)."""
    verts = list(bottom) + list(top)
    faces = [
        (3, 2, 1, 0),
        (4, 5, 6, 7),
        (0, 1, 5, 4),
        (1, 2, 6, 5),
        (2, 3, 7, 6),
        (3, 0, 4, 7),
    ]
    mesh.add(verts, faces, mat)


def add_text_fit(mesh, label, center_x, y_plane, center_z, max_w, max_h, size, mat,
                 typeface=None, facing_back=False):
    """Create crisp Vietnamese font mesh centered at (center_x, y_plane, center_z) and fitted inside (max_w, max_h)."""
    font = bpy.data.curves.new(label, "FONT")
    if typeface is not None:
        font.font = typeface
    font.body = label
    font.size = size
    font.align_x = "CENTER"
    font.resolution_u = 4
    obj = bpy.data.objects.new(label, font)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler.x = math.pi / 2
    if facing_back:
        obj.rotation_euler.z = math.pi
    graph = bpy.context.evaluated_depsgraph_get()
    graph.update()
    evaluated = obj.evaluated_get(graph)
    raw = evaluated.to_mesh()
    if raw is not None and len(raw.vertices) > 0 and len(raw.polygons) > 0:
        pts = [evaluated.matrix_world @ v.co for v in raw.vertices]
        xs = [p.x for p in pts]
        zs = [p.z for p in pts]
        min_x, max_x = min(xs), max(xs)
        min_z, max_z = min(zs), max(zs)
        w = max(max_x - min_x, 1e-4)
        h = max(max_z - min_z, 1e-4)
        scale = min(1.0, max_w / w, max_h / h)
        mx = 0.5 * (min_x + max_x)
        mz = 0.5 * (min_z + max_z)
        transformed = [
            (center_x + (p.x - mx) * scale, y_plane, center_z + (p.z - mz) * scale)
            for p in pts
        ]
        valid_faces = []
        for poly in raw.polygons:
            idx = tuple(poly.vertices)
            if len(idx) < 3:
                continue
            p0 = Vector(transformed[idx[0]])
            p1 = Vector(transformed[idx[1]])
            p2 = Vector(transformed[idx[2]])
            if (p1 - p0).cross(p2 - p0).length > 1e-7:
                valid_faces.append(idx)
        if valid_faces:
            mesh.add(transformed, valid_faces, mat)
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(font)


def sign_board(mesh, label, x, y_text, z, board_w, board_h, size,
               bg="dark", fg="white", depth=0.14, accent=None, typeface=None, facing_back=False):
    """Sign backing board + proud text (>=0.03m offset) with optional accent rails."""
    sign_dir = 1.0 if facing_back else -1.0
    board_front = y_text - sign_dir * 0.035
    board_center_y = board_front - sign_dir * (depth * 0.5)
    mesh.box((x, board_center_y, z), (board_w, depth, board_h), bg, min(0.04, depth * 0.25))
    if accent is not None:
        rail_y = board_front + sign_dir * 0.014
        for edge in (-1, 1):
            mesh.box((x, rail_y, z + edge * (board_h * 0.5 - 0.055)), (board_w - 0.08, 0.028, 0.07), accent)
    add_text_fit(
        mesh, label, x, y_text, z,
        max_w=board_w - 0.55, max_h=board_h - 0.24,
        size=size, mat=fg, typeface=typeface, facing_back=facing_back,
    )


def side_windows_west(mesh, x, stations, levels, width=0.84, height=1.43):
    """-X mirror of aurora_buildings.side_windows (projects -0.20m in -X from x)."""
    for z in levels:
        for i, y in enumerate(stations):
            mesh.box((x, y, z), (0.105, width + 0.14, height + 0.14), "recess", 0.02)
            mesh.box((x - 0.065, y, z), (0.045, width, height), "glass" if i % 2 else "glass_dark")
            for edge in (-1, 1):
                mesh.box((x - 0.097, y + edge * width / 2, z), (0.065, 0.045, height), "dark")
            mesh.box((x - 0.10, y, z - height / 2), (0.20, width + 0.19, 0.11), "cement")


def rear_panel(mesh, x, y, z, width, height, glass="glass", frame="dark", divisions=2):
    """+Y mirror of aurora_buildings.panel (projects +0.20m in +Y from y)."""
    mesh.box((x, y + 0.019, z), (width + 0.16, 0.14, height + 0.16), "recess", 0.025)
    mesh.box((x, y + 0.105, z), (width, 0.04, height), glass)
    mesh.box((x, y + 0.14, z + height / 2), (width + 0.10, 0.12, 0.058), frame)
    mesh.box((x, y + 0.14, z - height / 2), (width + 0.10, 0.12, 0.058), frame)
    for i in range(divisions + 1):
        xx = x - width / 2 + width * i / divisions
        mesh.box((xx, y + 0.14, z), (0.055, 0.12, height), frame)
    if height > 1.5:
        mesh.box((x, y + 0.13, z + height * 0.31), (width, 0.07, 0.038), frame)


def side_balcony(mesh, x_wall, y, z, length, depth=0.95, side=1):
    """Projecting balcony along +X (side=1) or -X (side=-1) facade."""
    edge_x = x_wall + side * depth
    mid_x = x_wall + side * (depth * 0.5)
    mesh.box((mid_x, y, z), (depth + 0.10, length, 0.18), "cement", 0.03)
    mesh.box((mid_x, y, z + 0.10), (depth - 0.04, length - 0.10, 0.04), "sandstone")
    rail_z = z + 0.92
    mesh.box((edge_x, y, rail_z), (0.055, length, 0.058), "dark", 0.01)
    posts = max(5, int(length / 0.65) + 1)
    for i in range(posts):
        yy = y - length / 2 + 0.04 + (length - 0.08) * i / (posts - 1)
        mesh.box((edge_x, yy, z + 0.50), (0.032, 0.032, 0.78), "dark")
    for end in (-1, 1):
        yy = y + end * (length / 2 - 0.03)
        mesh.box((mid_x, yy, rail_z), (depth, 0.052, 0.054), "dark")
        mesh.box((x_wall + side * depth * 0.5, yy, z + 0.50), (0.032, 0.032, 0.76), "dark")


def planter_pot(mesh, x, y, z, w=1.4, d=0.72, h=0.62):
    """Coastal architectural planter with layered foliage."""
    mesh.box((x, y, z + h * 0.5), (w, d, h), "sandstone", 0.05)
    mesh.box((x, y, z + h + 0.03), (w + 0.08, d + 0.08, 0.06), "warm_white", 0.02)
    count = max(2, int(w / 0.55))
    for i in range(count):
        t = (i / (count - 1) - 0.5) if count > 1 else 0.0
        xx = x + t * (w - 0.45)
        mesh.ellipsoid(
            (xx, y, z + h + 0.28 + 0.06 * (i % 2)),
            (0.26, min(d * 0.42, 0.28), 0.28 + 0.05 * (i % 2)),
            "palm_light" if i % 2 else "palm_dark",
            8, 6,
        )


def striped_awning(mesh, x, y, z, width, depth, mat):
    """Watertight 3D coastal striped awning (no duplicate-vertex two_sided faces)."""
    stripes = 13
    w = width / stripes
    thick = 0.045
    for i in range(stripes):
        left = x - width / 2 + w * i
        key = mat if i % 2 == 0 else "limestone"
        prism(
            mesh,
            [(left, y - depth, z - 0.26 - thick), (left + w, y - depth, z - 0.26 - thick),
             (left + w, y, z - thick), (left, y, z - thick)],
            [(left, y - depth, z - 0.26), (left + w, y - depth, z - 0.26),
             (left + w, y, z), (left, y, z)],
            key,
        )
        mesh.box((left + w / 2, y - depth, z - 0.32), (w, 0.055, 0.16), key, 0.012)
    mesh.tube((x - width / 2, y - depth, z - 0.25), (x + width / 2, y - depth, z - 0.25),
              0.024, "dark", sides=8)
    for xx in (x - width / 2 + 0.13, x + width / 2 - 0.13):
        mesh.tube((xx, y, z - 0.53), (xx, y - depth, z - 0.24), 0.024, "hardware", sides=8)


def checkered_strip(mesh, x_start, y_front, z_bottom, cols, rows, tile_w, tile_h, facing_back=False):
    """Crisp black-and-white motorsport checkered banner offset from wall."""
    depth = 0.035
    y_center = y_front - depth * 0.5 if facing_back else y_front + depth * 0.5
    for c in range(cols):
        for r in range(rows):
            mat = "dark" if (c + r) % 2 == 0 else "white"
            mesh.box(
                (x_start + (c + 0.5) * tile_w, y_center, z_bottom + (r + 0.5) * tile_h),
                (tile_w - 0.004, depth, tile_h - 0.004),
                mat,
            )


# =============================================================================
# 1. RACE GRANDSTAND (W=54.0, D=15.0, H~14.5, front_plinth_y=-7.50)
# =============================================================================
def race_grandstand(mesh, typeface=None):
    w, d = 54.0, 15.0
    hw, hd = w / 2, d / 2  # 27.0, 7.5

    # Ground plinth flush at exact footprint [-27,+27] x [-7.5,+7.5], z in [0.0, 0.36]
    mesh.box((0, 0, 0.18), (w, d, 0.36), "cement", 0.04)
    # Front trackside lower concrete retaining wall (y in [-7.42, -7.02], z in [0.36, 1.50])
    mesh.box((0, -7.22, 0.93), (w - 0.08, 0.40, 1.14), "warm_white", 0.03)
    # Motorsport livery bands proud by 0.03m on -Y face (y_front = -7.47, inside -7.50)
    mesh.box((0, -7.45, 0.66), (w - 0.24, 0.04, 0.24), "fabric_teal")
    mesh.box((0, -7.45, 0.96), (w - 0.24, 0.04, 0.22), "fabric_coral")
    mesh.box((0, -7.45, 1.32), (w - 0.24, 0.04, 0.16), "dark")
    # Front glass & steel safety balustrade above parapet (z in [1.50, 2.28], y = -7.36)
    mesh.box((0, -7.36, 2.25), (w - 0.16, 0.08, 0.07), "dark", 0.015)
    mesh.box((0, -7.36, 1.88), (w - 0.32, 0.035, 0.66), "glass_light")
    for i in range(28):
        xx = -26.5 + 53.0 * i / 27
        mesh.box((xx, -7.36, 1.88), (0.06, 0.08, 0.74), "dark")

    # 12 Stepped spectator seating tiers (y from -6.95 to +4.45, z from 1.55 to 8.15)
    tiers = 12
    tier_d = 0.95
    tier_h = 0.55
    y0 = -6.95
    z0 = 1.55
    # Structural sloped underside deck & raker beams supporting the bowl
    for bx in (-25.8, -19.5, -13.0, -6.5, 0.0, 6.5, 13.0, 19.5, 25.8):
        # Sloped concrete raker beam from front parapet to rear upper concourse
        prism(
            mesh,
            [(bx - 0.26, -6.85, 0.85), (bx + 0.26, -6.85, 0.85),
             (bx + 0.26, 4.75, 7.15), (bx - 0.26, 4.75, 7.15)],
            [(bx - 0.26, -6.85, 1.55), (bx + 0.26, -6.85, 1.55),
             (bx + 0.26, 4.75, 8.15), (bx - 0.26, 4.75, 8.15)],
            "cement",
        )
        # Mid-span support column under raker
        mesh.box((bx, 0.40, 2.40), (0.48, 0.55, 4.10), "cement", 0.03)
        # Rear concourse main structural column up to upper deck
        mesh.box((bx, 4.55, 4.25), (0.54, 0.60, 7.80), "cement", 0.03)

    # Rear ground concourse concession kiosks tucked under the bowl (y in [0.8, 3.9])
    for kx in (-16.25, -3.25, 9.75, 22.65):
        kw = 5.4 if abs(kx) < 20 else 4.2
        mesh.box((kx, 2.45, 2.05), (kw, 2.90, 3.38), "limestone", 0.04)
        mesh.box((kx, 3.94, 2.40), (kw - 0.55, 0.10, 1.25), "recess")
        mesh.box((kx, 4.00, 2.40), (kw - 0.70, 0.04, 1.12), "glass_dark")
        mesh.box((kx, 4.08, 1.68), (kw - 0.35, 0.34, 0.14), "wood", 0.02)
        mesh.box((kx, 4.04, 3.32), (kw - 0.25, 0.18, 0.36), "plaster_teal", 0.02)

    # 6 spectator sections separated by 5 stepped aisles (aisles at x = -18, -9, 0, +9, +18)
    aisle_xs = (-18.0, -9.0, 0.0, 9.0, 18.0)
    aisle_w = 1.35
    sections = [
        (-26.45, -18.0 - aisle_w / 2, "fabric_teal"),
        (-18.0 + aisle_w / 2, -9.0 - aisle_w / 2, "warm_white"),
        (-9.0 + aisle_w / 2, 0.0 - aisle_w / 2, "fabric_coral"),
        (0.0 + aisle_w / 2, 9.0 - aisle_w / 2, "fabric_coral"),
        (9.0 + aisle_w / 2, 18.0 - aisle_w / 2, "warm_white"),
        (18.0 + aisle_w / 2, 26.45, "fabric_teal"),
    ]

    for t in range(tiers):
        ty_front = y0 + t * tier_d
        ty_mid = ty_front + tier_d * 0.5
        tz = z0 + t * tier_h
        # Concrete stepped deck riser + tread across full width
        mesh.box((0, ty_mid, tz - 0.14), (w - 0.70, tier_d + 0.02, 0.28), "cement")
        mesh.box((0, ty_front + 0.03, tz - 0.02), (w - 0.76, 0.06, 0.05), "sandstone")

        # Stepped aisles with intermediate concrete steps & yellow safety nosings
        for ax in aisle_xs:
            mesh.box((ax, ty_front + 0.24, tz + 0.12), (aisle_w - 0.06, 0.44, 0.24), "pavement")
            mesh.box((ax, ty_front + 0.03, tz + 0.255), (aisle_w - 0.10, 0.05, 0.035), "yellow")
            mesh.box((ax, ty_front + 0.70, tz + 0.39), (aisle_w - 0.06, 0.44, 0.26), "pavement")
            mesh.box((ax, ty_front + 0.50, tz + 0.525), (aisle_w - 0.10, 0.05, 0.035), "yellow")

        # Color-coded spectator seats in each section (accent stripe on rows 4 & 8)
        for s_idx, (x0, x1, base_color) in enumerate(sections):
            sw = x1 - x0
            sx = 0.5 * (x0 + x1)
            if t in (4, 8):
                seat_mat = "fabric_coral" if base_color != "fabric_coral" else "warm_white"
            elif t == 11:
                seat_mat = "fabric_teal"
            else:
                seat_mat = base_color
            # Seat steel rail & leg brackets
            mesh.box((sx, ty_mid + 0.08, tz + 0.20), (sw - 0.16, 0.12, 0.12), "dark")
            # Continuous contoured seat pans & individual segmented backrests
            mesh.box((sx, ty_mid + 0.02, tz + 0.36), (sw - 0.14, 0.42, 0.10), seat_mat, 0.02)
            # Segmented backrest shells (6 per bay) for crisp stadium rhythm
            n_shells = 7
            gap = 0.06
            shell_w = (sw - 0.16 - gap * (n_shells - 1)) / n_shells
            for k in range(n_shells):
                cx = x0 + 0.08 + shell_w * 0.5 + k * (shell_w + gap)
                mesh.box((cx, ty_mid + 0.24, tz + 0.60), (shell_w, 0.08, 0.42), seat_mat, 0.02)

    # Aisle handrails running up the stepped aisles
    for ax in aisle_xs:
        mesh.tube((ax, y0 + 0.20, z0 + 0.92), (ax, y0 + tiers * tier_d - 0.20, z0 + tiers * tier_h + 0.85),
                  0.032, "dark", sides=8)
        for t in (0, 3, 6, 9, 11):
            mesh.tube(
                (ax, y0 + (t + 0.4) * tier_d, z0 + t * tier_h + 0.15),
                (ax, y0 + (t + 0.4) * tier_d, z0 + t * tier_h + 0.90),
                0.026, "dark", sides=6,
            )

    # Side windbreak end walls enclosing left & right flanks cleanly (x = +-26.75)
    for side in (-1, 1):
        wx = side * 26.75
        prism(
            mesh,
            [(wx - 0.20, -7.25, 0.36), (wx + 0.20, -7.25, 0.36),
             (wx + 0.20, 7.25, 0.36), (wx - 0.20, 7.25, 0.36)],
            [(wx - 0.20, -7.25, 2.35), (wx + 0.20, -7.25, 2.35),
             (wx + 0.20, 7.25, 11.45), (wx - 0.20, 7.25, 11.45)],
            "limestone",
        )
        # Translucent upper side windbreak glazing & teal frame
        prism(
            mesh,
            [(wx - 0.12, -3.2, 4.1), (wx + 0.12, -3.2, 4.1),
             (wx + 0.12, 6.8, 9.6), (wx - 0.12, 6.8, 9.6)],
            [(wx - 0.12, -3.2, 6.4), (wx + 0.12, -3.2, 6.4),
             (wx + 0.12, 6.8, 11.4), (wx - 0.12, 6.8, 11.4)],
            "glass_light",
        )
        # Coral diagonal graphic accent on outer cheek wall
        mesh.box((wx + side * 0.22, 2.4, 5.2), (0.04, 7.8, 0.45), "fabric_coral")
        mesh.box((wx + side * 0.22, 2.4, 4.5), (0.04, 7.8, 0.45), "fabric_teal")

    # Upper rear concourse deck + Press/VIP glass hospitality box along top back (y in [4.45, 7.20])
    upper_z = z0 + tiers * tier_h  # 8.15
    mesh.box((0, 5.80, upper_z - 0.16), (w - 0.50, 2.70, 0.32), "cement", 0.03)
    mesh.box((0, 6.75, upper_z + 1.55), (w - 1.10, 0.70, 3.10), "warm_white", 0.03)
    # Glazed VIP/Press boxes along upper rear wall facing -Y
    for vx in (-20.0, -12.0, -4.0, 4.0, 12.0, 20.0):
        panel(mesh, vx, 6.40, upper_z + 1.55, 6.4, 2.25, "glass_dark", "dark", 4)
    # Rear upper safety railing along y = 7.22
    mesh.box((0, 7.22, upper_z + 1.02), (w - 0.80, 0.08, 0.07), "dark")

    # Twin sculptural exterior rear staircases (x = -21.0 and +21.0, y in [4.9, 7.35])
    for side in (-1, 1):
        sx = side * 21.0
        # Mid landing at z = 4.25
        mesh.box((sx, 6.20, 4.15), (3.8, 2.30, 0.26), "cement", 0.03)
        mesh.box((sx, 7.30, 4.72), (3.8, 0.08, 1.05), "dark")
        # Lower flight (ground -> mid landing)
        steps_low = 12
        for k in range(steps_low):
            tx = sx - side * 1.4 + side * (k * 0.30)
            tz_s = 0.40 + k * (3.75 / steps_low)
            mesh.box((tx, 5.55, tz_s), (0.34, 1.10, 0.26), "pavement")
        # Upper flight (mid landing -> upper concourse)
        for k in range(steps_low):
            tx = sx + side * 1.8 - side * (k * 0.30)
            tz_s = 4.30 + k * (3.75 / steps_low)
            mesh.box((tx, 6.75, tz_s), (0.34, 1.10, 0.26), "pavement")

    # 9 Rear steel twin-mast columns + cantilevered space-frame canopy roof
    mast_xs = (-25.8, -19.5, -13.0, -6.5, 0.0, 6.5, 13.0, 19.5, 25.8)
    for mx in mast_xs:
        # Twin rear steel mast rising from ground plinth to canopy crown
        mesh.tube((mx - 0.18, 7.12, 0.34), (mx - 0.18, 7.12, 12.15), 0.19, "dark", 0.17, 10)
        mesh.tube((mx + 0.18, 7.12, 0.34), (mx + 0.18, 7.12, 12.15), 0.19, "dark", 0.17, 10)
        # Diagonal back-stay strut & mast rungs
        for rz in (2.4, 4.8, 7.2, 9.6, 11.4):
            mesh.tube((mx - 0.18, 7.12, rz), (mx + 0.18, 7.12, rz), 0.07, "hardware", sides=6)
        # Forward raking tension/compression boom under canopy
        mesh.tube((mx, 7.05, 8.65), (mx, -1.80, 12.60), 0.15, "dark", 0.12, 8)
        # Main cantilevered roof truss (top chord + bottom chord + web diagonals)
        top_rear, top_front = (mx, 7.35, 12.25), (mx, -7.20, 14.22)
        bot_rear, bot_front = (mx, 7.10, 11.20), (mx, -7.05, 13.55)
        mesh.tube(top_rear, top_front, 0.16, "dark", 0.13, 8)
        mesh.tube(bot_rear, bot_front, 0.14, "dark", 0.10, 8)
        for j in range(6):
            t0, t1 = j / 6.0, (j + 1) / 6.0
            a = Vector(bot_rear).lerp(Vector(bot_front), t0)
            b = Vector(top_rear).lerp(Vector(top_front), t1)
            c = Vector(bot_rear).lerp(Vector(bot_front), t1)
            mesh.tube(a, b, 0.065, "hardware", sides=6)
            mesh.tube(b, c, 0.065, "hardware", sides=6)

    # Space-frame longitudinal purlins & diagonal roof bracing between masts
    for py, pz in ((5.8, 12.10), (2.4, 12.56), (-1.0, 13.02), (-4.4, 13.48), (-6.8, 13.80)):
        mesh.tube((-26.2, py, pz), (26.2, py, pz), 0.085, "hardware", sides=6)
    for i in range(len(mast_xs) - 1):
        x0, x1 = mast_xs[i], mast_xs[i + 1]
        mesh.tube((x0, 2.4, 12.56), (x1, -1.0, 13.02), 0.055, "hardware", sides=6)
        mesh.tube((x1, 2.4, 12.56), (x0, -1.0, 13.02), 0.055, "hardware", sides=6)

    # Sleek membrane canopy roof deck (rising cleanly to exact H = 14.50m at front)
    prism(
        mesh,
        [(-26.95, -7.30, 14.12), (26.95, -7.30, 14.12),
         (26.95, 7.45, 12.22), (-26.95, 7.45, 12.22)],
        [(-26.95, -7.30, 14.50), (26.95, -7.30, 14.50),
         (26.95, 7.45, 12.55), (-26.95, 7.45, 12.55)],
        "warm_white",
    )
    # Canopy roof ribs & teal/coral edge trim
    for mx in mast_xs:
        prism(
            mesh,
            [(mx - 0.14, -7.25, 14.42), (mx + 0.14, -7.25, 14.42),
             (mx + 0.14, 7.40, 12.48), (mx - 0.14, 7.40, 12.48)],
            [(mx - 0.10, -7.25, 14.50), (mx + 0.10, -7.25, 14.50),
             (mx + 0.10, 7.40, 12.64), (mx - 0.10, 7.40, 12.64)],
            "plaster_teal",
        )

    # Stadium floodlight pods hung under canopy leading edge
    for fx in (-22.0, -11.0, 0.0, 11.0, 22.0):
        mesh.box((fx, -6.55, 13.38), (1.35, 0.42, 0.28), "dark", 0.03)
        mesh.box((fx, -6.78, 13.36), (1.15, 0.06, 0.18), "lamp")

    # Bold front canopy fascia beam + "AURORA CIRCUIT" hero sign + checkered accents
    mesh.box((0, -7.24, 13.94), (w - 0.12, 0.34, 1.10), "dark", 0.04)
    mesh.box((0, -7.44, 13.45), (w - 0.24, 0.04, 0.10), "fabric_coral")
    mesh.box((0, -7.44, 14.43), (w - 0.24, 0.04, 0.10), "fabric_teal")
    sign_board(
        mesh, "AURORA CIRCUIT", 0.0, -7.49, 13.94,
        board_w=17.5, board_h=0.92, size=0.82,
        bg="dark", fg="white", depth=0.06, accent="fabric_coral", typeface=typeface,
    )
    checkered_strip(mesh, -14.2, -7.45, 13.62, cols=8, rows=2, tile_w=0.34, tile_h=0.32)
    checkered_strip(mesh, 11.48, -7.45, 13.62, cols=8, rows=2, tile_w=0.34, tile_h=0.32)


# =============================================================================
# 2. RACE CONTROL TOWER (W=26.0, D=13.0, H~23.0, front_plinth_y=-6.50)
# =============================================================================
def race_control_tower(mesh, typeface=None):
    w, d = 26.0, 13.0
    hw, hd = w / 2, d / 2  # 13.0, 6.5

    # Ground plinth strictly [-13,+13] x [-6.5,+6.5], z in [0.0, 0.36]
    mesh.box((0, 0, 0.18), (w, d, 0.36), "cement", 0.04)
    mesh.box((0, -6.38, 0.37), (w - 0.12, 0.20, 0.04), "sandstone")

    # Ground Pit-Lounge Podium (z in [0.36, 4.45])
    mesh.box((0, 0.55, 2.40), (25.2, 11.30, 4.08), "limestone", 0.06)
    # Recessed front VIP pit-lounge colonnade along y = -6.15 (columns) with glazing at y = -5.10
    for cx in (-11.8, -7.8, -3.8, 0.0, 3.8, 7.8, 11.8):
        mesh.box((cx, -6.12, 2.32), (0.48, 0.48, 3.92), "dark", 0.03)
        mesh.box((cx, -6.12, 0.55), (0.60, 0.60, 0.38), "sandstone", 0.03)
    for px in (-9.8, -5.8, -1.9, 1.9, 5.8, 9.8):
        panel(mesh, px, -5.10, 2.15, 3.30, 3.10, "glass_dark", "dark", 3)
    # Side & rear windows on podium
    side_windows(mesh, 12.60, (-2.8, 0.5, 3.8), (2.25,), width=2.2, height=2.2)
    side_windows_west(mesh, -12.60, (-2.8, 0.5, 3.8), (2.25,), width=2.2, height=2.2)
    for rx in (-8.5, -2.8, 2.8, 8.5):
        rear_panel(mesh, rx, 6.20, 2.20, 3.8, 2.2, "glass_dark", "dark", 3)

    # Podium overhang fascia & "THÁP ĐIỀU HÀNH" Vietnamese sign (y_front = -6.48)
    mesh.box((0, -0.05, 4.55), (25.8, 12.70, 0.46), "warm_white", 0.05)
    mesh.box((0, -6.42, 4.38), (25.6, 0.04, 0.14), "fabric_teal")
    sign_board(
        mesh, "THÁP ĐIỀU HÀNH", -1.2, -6.49, 4.62,
        board_w=12.6, board_h=1.08, size=0.78,
        bg="dark", fg="white", depth=0.14, accent="fabric_coral", typeface=typeface,
    )
    checkered_strip(mesh, -11.4, -6.45, 4.35, cols=6, rows=2, tile_w=0.30, tile_h=0.25)

    # Structural core spine rising through observation decks (z in [4.78, 15.05])
    mesh.box((-1.5, 2.05, 9.90), (20.4, 8.10, 10.25), "warm_white", 0.06)
    mesh.box((-1.5, 5.95, 9.90), (19.6, 0.40, 10.20), "plaster_teal", 0.04)
    for rz in (6.4, 9.7, 13.0):
        for rx in (-8.0, -3.5, 1.0, 5.5):
            rear_panel(mesh, rx, 6.15, rz, 3.2, 2.0, "glass", "dark", 2)

    # 3 Cantilevered Angled Glass Observation Decks facing -Y (z: 4.8..7.8, 8.1..11.1, 11.4..14.4)
    deck_specs = [
        (4.80, 7.80, -5.20, -5.58, "plaster_teal"),
        (8.10, 11.10, -5.56, -5.96, "fabric_coral"),
        (11.40, 14.40, -5.92, -6.34, "plaster_teal"),
    ]
    for idx, (z_bot, z_top, y_sill, y_head, band_mat) in enumerate(deck_specs):
        y_back = 5.95
        # Floor deck cantilevered slab (front exact at y_sill, back at y_back)
        mesh.box((-1.3, 0.5 * (y_sill + y_back), z_bot + 0.16), (22.0, y_back - y_sill, 0.32), "warm_white", 0.04)
        # Ceiling / brow cantilevered slab (front exact at y_head, back at y_back)
        mesh.box((-1.3, 0.5 * (y_head + y_back), z_top + 0.16), (22.2, y_back - y_head, 0.34), "warm_white", 0.04)
        mesh.box((-1.3, y_head - 0.04, z_top + 0.16), (22.0, 0.04, 0.14), band_mat)
        # Angled panoramic front glass bays (outward tilt from y_sill to y_head to avoid glare!)
        x_left, x_right = -12.0, 8.95
        n_bays = 7
        bay_w = (x_right - x_left) / n_bays
        for b in range(n_bays):
            bx0 = x_left + b * bay_w + 0.07
            bx1 = x_left + (b + 1) * bay_w - 0.07
            gmat = "glass_dark" if (b + idx) % 2 == 0 else "glass"
            prism(
                mesh,
                [(bx0, y_sill + 0.08, z_bot + 0.32), (bx1, y_sill + 0.08, z_bot + 0.32),
                 (bx1, y_sill + 0.20, z_bot + 0.32), (bx0, y_sill + 0.20, z_bot + 0.32)],
                [(bx0, y_head + 0.08, z_top), (bx1, y_head + 0.08, z_top),
                 (bx1, y_head + 0.20, z_top), (bx0, y_head + 0.20, z_top)],
                gmat,
            )
            # Slanted steel mullion bars between bays
            mx = x_left + b * bay_w
            mesh.tube((mx, y_sill + 0.06, z_bot + 0.30), (mx, y_head + 0.06, z_top + 0.02), 0.065, "dark", sides=8)
        mesh.tube((x_right, y_sill + 0.06, z_bot + 0.30), (x_right, y_head + 0.06, z_top + 0.02), 0.065, "dark", sides=8)
        # Horizontal transom bar across angled glass
        y_mid = 0.5 * (y_sill + y_head) + 0.04
        z_mid = 0.5 * (z_bot + 0.32 + z_top)
        mesh.box((0.5 * (x_left + x_right), y_mid, z_mid), (x_right - x_left, 0.10, 0.08), "dark")

        # West side angled wrap glazing (-X side of deck)
        prism(
            mesh,
            [(x_left - 0.08, y_sill + 0.12, z_bot + 0.32), (x_left + 0.06, y_sill + 0.12, z_bot + 0.32),
             (x_left + 0.06, 4.6, z_bot + 0.32), (x_left - 0.08, 4.6, z_bot + 0.32)],
            [(x_left - 0.08, y_head + 0.12, z_top), (x_left + 0.06, y_head + 0.12, z_top),
             (x_left + 0.06, 4.6, z_top), (x_left - 0.08, 4.6, z_top)],
            "glass",
        )
        # Decorative dark steel horizontal sun-visor overhang fin
        if idx < 2:
            mesh.box((-1.5, y_head - 0.02, z_top + 0.36), (21.6, 0.06, 0.06), "hardware")

    # Hero "RACE CONTROL" sign on top observation brow fascia (y_front = -6.49, z = 14.55)
    sign_board(
        mesh, "RACE CONTROL", -1.6, -6.49, 14.62,
        board_w=13.5, board_h=1.10, size=0.88,
        bg="dark", fg="white", depth=0.14, accent="fabric_teal", typeface=typeface,
    )

    # Rooftop 360-degree Race Director Control Room & Perimeter Deck (z in [14.74, 18.60])
    # Perimeter observation safety railing around rooftop deck
    mesh.box((-1.5, -5.85, 15.65), (20.8, 0.06, 0.06), "dark")
    mesh.box((-11.85, 0.0, 15.65), (0.06, 11.7, 0.06), "dark")
    for rx in range(-11, 9, 2):
        mesh.box((rx, -5.85, 15.20), (0.04, 0.04, 0.88), "dark")
    # Control room core & angled 360-degree panoramic windows
    mesh.box((-2.2, 0.2, 15.10), (14.4, 8.6, 0.72), "plaster_teal", 0.05)
    prism(
        mesh,
        [(-9.2, -3.9, 15.46), (4.8, -3.9, 15.46), (4.8, 4.3, 15.46), (-9.2, 4.3, 15.46)],
        [(-9.6, -4.4, 17.85), (5.2, -4.4, 17.85), (5.2, 4.7, 17.85), (-9.6, 4.7, 17.85)],
        "glass_dark",
    )
    # Vertical angled control-room mullions
    for mx in (-9.2, -6.4, -3.6, -0.8, 2.0, 4.8):
        tx = mx + (-0.4 if mx < -2.2 else 0.4) * (abs(mx + 2.2) / 7.0)
        mesh.tube((mx, -3.94, 15.45), (tx, -4.44, 17.85), 0.07, "dark", sides=8)
        mesh.tube((mx, 4.34, 15.45), (tx, 4.74, 17.85), 0.07, "dark", sides=8)
    # Sculpted overhanging control-room sun visor roof
    mesh.box((-2.2, 0.15, 18.18), (17.2, 10.6, 0.42), "warm_white", 0.06)
    mesh.box((-2.2, 0.15, 18.48), (15.8, 9.4, 0.24), "dark", 0.04)
    # Rooftop weather radar dome & satellite comms housing
    mesh.box((-6.2, 1.5, 19.05), (2.4, 2.4, 0.90), "cement", 0.05)
    mesh.ellipsoid((-6.2, 1.5, 20.15), (0.85, 0.85, 0.75), "white", 14, 8)
    mesh.tube((-1.5, 2.2, 18.55), (-1.5, 2.2, 21.10), 0.08, "hardware", 0.03, 8)

    # Iconic Vertical F1 Timing Tower Pylon on East Wing (x in [8.8, 12.6], y in [-5.6, -1.8], z up to 23.00m!)
    tx, ty = 10.65, -3.70
    mesh.box((tx, ty, 12.75), (3.55, 3.60, 16.55), "dark", 0.08)
    # Glowing coral spine & horizontal position LED bars facing -Y
    mesh.box((tx + 1.52, ty - 1.84, 12.80), (0.28, 0.06, 15.80), "fabric_coral")
    mesh.box((tx - 1.52, ty - 1.84, 12.80), (0.28, 0.06, 15.80), "fabric_teal")
    # Illuminated timing leaderboard bars (P1..P10 style LED strips)
    led_mats = ("reflect_green", "white", "white", "reflect_amber", "white",
                "white", "reflect_red", "white", "white", "reflect_green")
    for row_i, lmat in enumerate(led_mats):
        lz = 6.30 + row_i * 1.42
        mesh.box((tx, ty - 1.84, lz), (2.55, 0.05, 0.56), "recess")
        mesh.box((tx - 0.78, ty - 1.88, lz), (0.72, 0.04, 0.34), lmat)
        mesh.box((tx + 0.42, ty - 1.88, lz), (1.35, 0.04, 0.28), "lamp" if row_i == 0 else "white")
    # Timing tower crown header & twin comms masts reaching exact H = 23.00m
    mesh.box((tx, ty, 21.15), (3.85, 3.85, 0.42), "warm_white", 0.05)
    mesh.box((tx, ty, 21.48), (3.20, 3.20, 0.28), "fabric_coral", 0.03)
    mesh.tube((tx - 0.65, ty, 21.55), (tx - 0.65, ty, 23.00), 0.09, "hardware", 0.03, 10)
    mesh.tube((tx + 0.65, ty, 21.55), (tx + 0.65, ty, 22.55), 0.07, "hardware", 0.025, 10)
    mesh.ellipsoid((tx - 0.65, ty, 22.92), (0.11, 0.11, 0.08), "reflect_red", 10, 6)


# =============================================================================
# 3. RACE START GANTRY (W=30.0, D=3.6, H~9.2, centered y=0, inner clear >=26.0m below z=6.20m)
# =============================================================================
def race_start_gantry(mesh, typeface=None):
    # CRITICAL CLEARANCE INVARIANT:
    # - Twin side truss towers strictly inside abs(x) in [13.05, 15.00] -> inner clear span = 26.10m >= 26.0m!
    # - Overhead bridge & all 5 F1 start-light pods strictly z >= 6.26m (strictly >= 6.20m!)
    # - Footprint: x in [-15.00, +15.00], y in [-1.80, +1.80], z in [0.00, 9.20]
    inner_x = 13.05
    outer_x = 15.00
    tower_w = outer_x - inner_x  # 1.95
    tower_cx = 0.5 * (inner_x + outer_x)  # 14.025

    for side in (-1, 1):
        cx = side * tower_cx
        # Anchor concrete plinth (exact outer bounds +-15.00, +-1.80, z=0.0..0.55)
        mesh.box((cx, 0.0, 0.275), (tower_w, 3.60, 0.55), "cement", 0.04)
        mesh.box((cx, 0.0, 0.58), (tower_w - 0.08, 3.44, 0.08), "sandstone", 0.02)

        # 4 steel corner legs strictly within [13.18..14.87] x [-1.62..+1.62]
        lx_in = side * 13.22
        lx_out = side * 14.83
        for lx in (lx_in, lx_out):
            for ly in (-1.56, 1.56):
                mesh.tube((lx, ly, 0.58), (lx, ly, 8.95), 0.14, "dark", 0.14, 10)

        # Horizontal & X-truss bracing across 5 bays (z = 0.70 .. 8.80)
        bays = 5
        z_start, z_end = 0.70, 8.80
        for b in range(bays + 1):
            zb = z_start + (z_end - z_start) * b / bays
            # Front/back horizontals
            for ly in (-1.56, 1.56):
                mesh.tube((lx_in, ly, zb), (lx_out, ly, zb), 0.07, "dark", sides=8)
            # Inner/outer horizontals
            for lx in (lx_in, lx_out):
                mesh.tube((lx, -1.56, zb), (lx, 1.56, zb), 0.07, "dark", sides=8)
            if b < bays:
                zn = z_start + (z_end - z_start) * (b + 1) / bays
                for ly in (-1.56, 1.56):
                    mesh.tube((lx_in, ly, zb), (lx_out, ly, zn), 0.052, "hardware", sides=6)
                    mesh.tube((lx_out, ly, zb), (lx_in, ly, zn), 0.052, "hardware", sides=6)
                for lx in (lx_in, lx_out):
                    mesh.tube((lx, -1.56, zb), (lx, 1.56, zn), 0.052, "hardware", sides=6)
                    mesh.tube((lx, 1.56, zb), (lx, -1.56, zn), 0.052, "hardware", sides=6)

        # Trackside impact safety stripe panel on inner base (abs(x) >= 13.06, strictly outside 13.00!)
        bump_x = side * 13.10
        for s in range(4):
            mesh.box((bump_x, -1.05 + s * 0.70, 1.05), (0.06, 0.64, 0.62), "red" if s % 2 == 0 else "white")

        # Outer flank architectural cladding panels (abs(x) = 14.94)
        mesh.box((side * 14.94, 0.0, 4.90), (0.08, 2.95, 5.40), "plaster_teal", 0.02)
        mesh.box((side * 14.97, 0.0, 6.20), (0.04, 2.75, 0.45), "fabric_coral")
        mesh.box((side * 14.97, 0.0, 3.60), (0.04, 2.75, 0.45), "warm_white")

    # Overhead Steel Space-Truss Bridge (strictly z in [6.88, 9.20], y in [-1.62, +1.62])
    z_bot, z_top = 6.94, 8.86
    # 4 main longitudinal chords spanning x in [-14.85, +14.85]
    for ly in (-1.54, 1.54):
        mesh.tube((-14.85, ly, z_bot), (14.85, ly, z_bot), 0.13, "dark", sides=10)
        mesh.tube((-14.85, ly, z_top), (14.85, ly, z_top), 0.13, "dark", sides=10)
    # Truss vertical posts, cross-beams & Warren diagonals across 12 bays
    span_bays = 12
    for i in range(span_bays + 1):
        xx = -13.20 + 26.40 * i / span_bays
        for ly in (-1.54, 1.54):
            mesh.tube((xx, ly, z_bot), (xx, ly, z_top), 0.07, "dark", sides=8)
        mesh.tube((xx, -1.54, z_bot), (xx, 1.54, z_bot), 0.075, "hardware", sides=8)
        mesh.tube((xx, -1.54, z_top), (xx, 1.54, z_top), 0.075, "hardware", sides=8)
        if i < span_bays:
            xn = -13.20 + 26.40 * (i + 1) / span_bays
            for ly in (-1.54, 1.54):
                if i % 2 == 0:
                    mesh.tube((xx, ly, z_bot), (xn, ly, z_top), 0.055, "hardware", sides=6)
                else:
                    mesh.tube((xx, ly, z_top), (xn, ly, z_bot), 0.055, "hardware", sides=6)
            mesh.tube((xx, -1.54, z_bot), (xn, 1.54, z_bot), 0.045, "hardware", sides=6)

    # Bridge interior deck & rooftop safety handrail up to exact H = 9.20m
    mesh.box((0.0, 0.0, z_bot + 0.08), (29.50, 2.95, 0.14), "cement")
    mesh.box((0.0, 0.0, z_top + 0.14), (29.80, 3.22, 0.18), "warm_white", 0.03)
    for ly in (-1.52, 1.52):
        mesh.box((0.0, ly, 9.16), (29.40, 0.06, 0.08), "dark")

    # Front (-Y) Banner Board, Checkered Graphics & "AURORA GRAND PRIX" Sign (y in [-1.78, -1.54])
    mesh.box((0.0, -1.62, 7.90), (26.60, 0.18, 1.72), "dark", 0.03)
    mesh.box((0.0, -1.73, 8.70), (26.50, 0.04, 0.12), "fabric_coral")
    mesh.box((0.0, -1.73, 7.10), (26.50, 0.04, 0.12), "fabric_teal")
    sign_board(
        mesh, "AURORA GRAND PRIX", 0.0, -1.78, 7.92,
        board_w=17.4, board_h=1.26, size=0.92,
        bg="dark", fg="white", depth=0.06, typeface=typeface,
    )
    checkered_strip(mesh, -13.05, -1.76, 7.36, cols=9, rows=3, tile_w=0.38, tile_h=0.36)
    checkered_strip(mesh, 9.63, -1.76, 7.36, cols=9, rows=3, tile_w=0.38, tile_h=0.36)

    # Rear (+Y) Finished Banner Board, Checkered Graphics & "AURORA CIRCUIT" facing +Y
    mesh.box((0.0, 1.62, 7.90), (26.60, 0.18, 1.72), "dark", 0.03)
    mesh.box((0.0, 1.73, 8.70), (26.50, 0.04, 0.12), "fabric_teal")
    mesh.box((0.0, 1.73, 7.10), (26.50, 0.04, 0.12), "fabric_coral")
    sign_board(
        mesh, "AURORA CIRCUIT", 0.0, 1.78, 7.92,
        board_w=15.6, board_h=1.26, size=0.90,
        bg="dark", fg="white", depth=0.06, typeface=typeface, facing_back=True,
    )
    checkered_strip(mesh, -13.05, 1.76, 7.36, cols=9, rows=3, tile_w=0.38, tile_h=0.36, facing_back=True)
    checkered_strip(mesh, 9.63, 1.76, 7.36, cols=9, rows=3, tile_w=0.38, tile_h=0.36, facing_back=True)

    # 5 F1 Start-Light Pods suspended cleanly beneath front fascia (strictly z >= 6.26m > 6.20m!)
    for px in (-6.0, -3.0, 0.0, 3.0, 6.0):
        # Twin hanger brackets up into bridge bottom chord
        for dx in (-0.28, 0.28):
            mesh.tube((px + dx, -1.48, 7.04), (px + dx, -1.48, 7.35), 0.042, "hardware", sides=6)
        # Sculpted aerodynamic F1 pod housing (z in [6.28, 7.06], y in [-1.32, -1.68])
        mesh.box((px, -1.50, 6.67), (0.86, 0.36, 0.78), "dark", 0.04)
        mesh.box((px, -1.69, 6.67), (0.76, 0.04, 0.68), "recess", 0.02)
        # 2x2 F1 start-light red hooded lenses + top green status LED bar (y_front = -1.78)
        for lx in (-0.19, 0.19):
            for lz in (6.47, 6.81):
                mesh.tube((px + lx, -1.68, lz), (px + lx, -1.77, lz), 0.125, "dark", sides=14)
                mesh.tube((px + lx, -1.74, lz), (px + lx, -1.78, lz), 0.095, "reflect_red", sides=14)
        mesh.box((px, -1.72, 7.01), (0.58, 0.04, 0.06), "reflect_green")

    # Twin track-marshal overhead status LED boards at x = +-10.2m (z in [6.36, 7.04], strictly >= 6.20m!)
    for mx in (-10.2, 10.2):
        mesh.tube((mx, -1.48, 7.00), (mx, -1.48, 7.35), 0.045, "hardware", sides=6)
        mesh.box((mx, -1.52, 6.70), (1.35, 0.28, 0.66), "dark", 0.03)
        mesh.box((mx, -1.69, 6.70), (1.14, 0.04, 0.48), "reflect_amber")


# =============================================================================
# 4. AURORA SHOPPING MALL (W=46.0, D=26.0, H~16.8, front_plinth_y=-13.00)
# =============================================================================
def aurora_shopping_mall(mesh, typeface=None):
    w, d = 46.0, 26.0
    hw, hd = w / 2, d / 2  # 23.0, 13.0

    # Ground stone plinth exact [-23,+23] x [-13,+13], z in [0.0, 0.38]
    mesh.box((0, 0, 0.19), (w, d, 0.38), "sandstone", 0.04)

    # Ground floor recessed retail arcade wall (y_front = -10.70, creating 2.3m sheltered arcade)
    mesh.box((0, 0.95, 2.65), (45.2, 23.30, 4.54), "limestone", 0.06)

    # Ground retail arcade colonnade piers flush along y = -12.60 (front at -12.98)
    pier_xs = (-22.50, -17.50, -12.50, -7.40, 7.40, 12.50, 17.50, 22.50)
    for px in pier_xs:
        mesh.box((px, -12.60, 2.62), (0.82, 0.76, 4.48), "limestone", 0.04)
        mesh.box((px, -12.60, 0.62), (0.94, 0.80, 0.48), "sandstone", 0.03)
        mesh.box((px, -12.60, 4.70), (0.94, 0.80, 0.24), "gold_trim", 0.02)
    # Ground floor boutique storefronts + striped coastal awnings + planters
    for i, sx in enumerate((-20.0, -15.0, -10.0, 10.0, 15.0, 20.0)):
        panel(mesh, sx, -10.70, 2.30, 3.85, 3.30, "glass_dark" if i % 2 == 0 else "glass_light", "dark", 3)
        striped_awning(mesh, sx, -10.92, 4.05, 4.05, 1.15, "fabric_teal" if i % 2 == 0 else "fabric_coral")
    for px in (-19.8, -10.2, 10.2, 19.8):
        planter_pot(mesh, px, -12.20, 0.38, w=1.45, d=0.68, h=0.58)

    # Horizontal Arcade Entablature / Cornice Slab (recessed slightly so hero sign board sits proud!)
    mesh.box((0, 0.06, 5.14), (45.80, 25.56, 0.56), "sandstone", 0.05)

    # Floors 2 & 3 Commercial Wings (West & East flanking the central atrium, z in [5.42, 13.85])
    for side in (-1, 1):
        wx = side * 14.80
        mesh.box((wx, 0.20, 9.64), (16.10, 24.80, 8.44), "warm_white", 0.08)
        # Floor 2/3 mid-belt cornice & teal accent ribbon
        mesh.box((wx, 0.15, 9.52), (16.35, 25.10, 0.32), "sandstone", 0.03)
        mesh.box((wx, -12.42, 9.52), (16.25, 0.06, 0.16), "plaster_teal")
        # Front gallery windows on floors 2 & 3 + architectural wood fins & dining terrace balcony
        for floor_i, fz in enumerate((7.45, 11.65)):
            for bx in (side * 10.6, side * 14.8, side * 19.0):
                panel(mesh, bx, -12.20, fz, 3.15, 2.55, "glass" if (floor_i == 0) else "glass_light", "dark", 3)
            # Decorative warm-wood vertical sun fins between bays (staying inside y >= -12.88)
            for fx in (side * 8.5, side * 12.7, side * 16.9, side * 21.1):
                mesh.box((fx, -12.56, fz), (0.18, 0.62, 3.30), "wood", 0.025)
        # Dining terrace balcony on Floor 2 center bay of each wing (y=-12.20, depth=0.68 -> front -12.94)
        balcony(mesh, side * 14.8, -12.20, 5.85, 4.10, depth=0.68, painted=True)

    # Central Glazed 3-Story Skylight Atrium (x in [-6.8, +6.8], y in [-12.50, +12.20])
    mesh.box((0, 0.40, 7.10), (13.60, 24.40, 13.44), "limestone", 0.05)
    # Recessed monumental 3-story curtain wall facing -Y (y = -12.25)
    mesh.box((0, -11.95, 7.10), (12.40, 0.65, 13.10), "recess")
    for cx in (-4.4, -1.48, 1.48, 4.4):
        for fz, fh in ((2.40, 3.60), (7.45, 3.30), (11.55, 3.00)):
            gmat = "glass_light" if fz > 5.0 else "glass_dark"
            mesh.box((cx, -12.30, fz), (2.75, 0.08, fh), gmat)
    # Bold vertical & horizontal curtain-wall mullions + gold portal surround
    for mx in (-5.9, -2.95, 0.0, 2.95, 5.9):
        mesh.box((mx, -12.40, 7.05), (0.16, 0.24, 13.20), "dark")
    for mz in (4.55, 9.52, 13.55):
        mesh.box((0, -12.42, mz), (12.20, 0.28, 0.22), "dark")
    # Grand gold-trimmed entrance portal arch frame at ground level
    for sx in (-6.15, 6.15):
        mesh.box((sx, -12.55, 7.10), (0.45, 0.55, 13.45), "gold_trim", 0.03)
    mesh.box((0, -12.55, 13.65), (12.75, 0.55, 0.42), "gold_trim", 0.03)

    # Glazed Arched Barrel-Vault Skylight Atrium Roof (z in [13.85, 16.80], exact H = 16.80m!)
    arch_segs = 8
    arch_r = 6.75
    arch_z0 = 13.85
    arch_h = 2.86  # 13.85 + 2.86 + 0.09 rib = 16.80m!
    y_vault_front, y_vault_back = -12.20, 10.60
    pts_arc = []
    for k in range(arch_segs + 1):
        theta = math.pi * (1.0 - k / arch_segs)  # pi -> 0 (left to right)
        pts_arc.append((arch_r * math.cos(theta), arch_z0 + arch_h * math.sin(theta)))
    # Faceted glass vault panels (thickened via prism for valid outward normals)
    for k in range(arch_segs):
        ax0, az0 = pts_arc[k]
        ax1, az1 = pts_arc[k + 1]
        prism(
            mesh,
            [(ax0, y_vault_front, az0 - 0.08), (ax1, y_vault_front, az1 - 0.08),
             (ax1, y_vault_back, az1 - 0.08), (ax0, y_vault_back, az0 - 0.08)],
            [(ax0, y_vault_front, az0 + 0.04), (ax1, y_vault_front, az1 + 0.04),
             (ax1, y_vault_back, az1 + 0.04), (ax0, y_vault_back, az0 + 0.04)],
            "glass_light" if k % 2 == 0 else "glass",
        )
    # 7 arched dark steel skylight ribs + longitudinal skylight purlins
    for ry in (-12.15, -8.35, -4.55, -0.75, 3.05, 6.85, 10.55):
        for k in range(arch_segs):
            ax0, az0 = pts_arc[k]
            ax1, az1 = pts_arc[k + 1]
            mesh.tube((ax0, ry, az0 + 0.02), (ax1, ry, az1 + 0.02), 0.09, "dark", sides=8)
    for k in range(1, arch_segs):
        ax, az = pts_arc[k]
        mesh.tube((ax, y_vault_front, az + 0.03), (ax, y_vault_back, az + 0.03), 0.06, "hardware", sides=6)
    # Glazed semi-circular front & rear atrium gable lunette infill (exact arch-following prisms)
    for gy in (y_vault_front + 0.10, y_vault_back - 0.10):
        for k in range(arch_segs):
            ax0, az0 = pts_arc[k]
            ax1, az1 = pts_arc[k + 1]
            if max(az0, az1) <= arch_z0 + 0.05:
                continue
            z_lo = arch_z0
            z_hi0 = max(az0 - 0.06, z_lo + 0.04)
            z_hi1 = max(az1 - 0.06, z_lo + 0.04)
            prism(
                mesh,
                [(ax0, gy - 0.05, z_lo), (ax1, gy - 0.05, z_lo),
                 (ax1, gy + 0.05, z_lo), (ax0, gy + 0.05, z_lo)],
                [(ax0, gy - 0.05, z_hi0), (ax1, gy - 0.05, z_hi1),
                 (ax1, gy + 0.05, z_hi1), (ax0, gy + 0.05, z_hi0)],
                "glass_dark",
            )

    # Rooftop Parapet, Timber Pergolas & Garden Terraces on East & West Wings (z in [13.85, 16.25])
    mesh.box((0, 0.15, 14.00), (45.80, 25.40, 0.30), "warm_white", 0.04)
    for side in (-1, 1):
        wx = side * 14.80
        # Rooftop parapet walls around wing perimeter
        mesh.box((wx, -12.30, 14.48), (15.8, 0.32, 0.76), "warm_white", 0.03)
        mesh.box((wx, 12.50, 14.48), (15.8, 0.32, 0.76), "warm_white", 0.03)
        mesh.box((side * 22.65, 0.10, 14.48), (0.32, 24.8, 0.76), "warm_white", 0.03)
        # Sculptural Rooftop Timber Pergola over front half of each wing (y in [-10.8, +2.8])
        for px in (side * 8.6, side * 14.8, side * 21.0):
            for py in (-10.6, -4.0, 2.6):
                mesh.box((px, py, 15.10), (0.30, 0.30, 2.05), "dark", 0.02)
            mesh.box((px, -4.0, 16.16), (0.28, 13.6, 0.24), "dark", 0.02)
        for py in (-10.6, -4.0, 2.6):
            mesh.box((wx, py, 16.16), (12.8, 0.28, 0.24), "dark", 0.02)
        for i in range(18):
            sy = -10.4 + 12.8 * i / 17
            mesh.box((wx, sy, 16.30), (12.6, 0.14, 0.12), "wood", 0.015)
        # Rooftop planters & rear HVAC louver enclosure
        for px in (side * 11.4, side * 18.2):
            planter_pot(mesh, px, -11.45, 14.15, w=2.2, d=0.80, h=0.55)
        mesh.box((wx, 8.20, 14.95), (7.4, 4.6, 1.65), "cement", 0.05)
        for j in range(5):
            mesh.box((wx, 5.88, 14.40 + j * 0.28), (6.6, 0.06, 0.08), "hardware")

    # Side & Rear 3-story Fenestration (East +X, West -X, Rear +Y)
    side_windows(mesh, 22.75, (-9.0, -4.5, 0.0, 4.5, 9.0), (2.45, 7.45, 11.65), width=2.50, height=2.25)
    side_windows_west(mesh, -22.75, (-9.0, -4.5, 0.0, 4.5, 9.0), (2.45, 7.45, 11.65), width=2.50, height=2.25)
    for rx in (-18.0, -12.0, -6.0, 0.0, 6.0, 12.0, 18.0):
        for fz in (7.45, 11.65):
            rear_panel(mesh, rx, 12.60, fz, 3.80, 2.30, "glass", "dark", 3)
        rear_panel(mesh, rx, 12.60, 2.40, 3.80, 2.70, "glass_dark", "dark", 3)

    # Hero "AURORA PLAZA" Signs (Main Entrance Portal + Upper Atrium Frieze)
    sign_board(
        mesh, "AURORA PLAZA", 0.0, -12.98, 5.38,
        board_w=14.4, board_h=1.42, size=1.08,
        bg="dark", fg="white", depth=0.16, accent="gold_trim", typeface=typeface,
    )
    sign_board(
        mesh, "AURORA PLAZA", 0.0, -12.92, 13.55,
        board_w=12.0, board_h=1.10, size=0.84,
        bg="plaster_teal", fg="white", depth=0.14, accent="gold_trim", typeface=typeface,
    )


# =============================================================================
# 5. BAY CONVENTION CENTER (W=44.0, D=24.0, H~15.2, front_plinth_y=-12.00)
# =============================================================================
def bay_convention_center(mesh, typeface=None):
    w, d = 44.0, 24.0
    hw, hd = w / 2, d / 2  # 22.0, 12.0

    # Full-footprint travertine plinth exact [-22,+22] x [-12,+12], z in [0.0, 0.24]
    mesh.box((0, 0, 0.12), (w, d, 0.24), "sandstone", 0.03)
    # Grand shallow monumental approach steps rising to lobby deck z = 0.60
    mesh.box((0, 0.45, 0.30), (w - 0.20, d - 0.90, 0.24), "limestone", 0.03)
    mesh.box((0, 0.90, 0.48), (w - 0.40, d - 1.80, 0.24), "warm_white", 0.03)

    # Main Rear Civic Auditorium Shell (x in [-21.0, +21.0], y in [-4.0, +11.60], z in [0.60, 12.60])
    mesh.box((0, 3.80, 6.60), (42.0, 15.60, 12.00), "limestone", 0.08)
    # Horizontal architectural sandstone courses & upper teal clerestory band on auditorium
    for cz in (4.20, 8.20):
        mesh.box((0, 3.80, cz), (42.30, 15.85, 0.26), "sandstone", 0.03)
    # Clerestory glazing along rear & upper flanks
    for rx in (-16.0, -9.6, -3.2, 3.2, 9.6, 16.0):
        rear_panel(mesh, rx, 11.60, 9.80, 4.6, 2.6, "glass_light", "dark", 3)
        rear_panel(mesh, rx, 11.60, 2.80, 4.6, 3.2, "glass_dark", "dark", 3)

    # Grand Panoramic Double-Height Curtain-Wall Lobby Foyer (x in [-19.6, +19.6], y in [-9.2, -4.0])
    mesh.box((0, -6.50, 6.10), (39.2, 5.20, 11.00), "recess")
    n_bays = 12
    foyer_w = 38.8
    bay_w = foyer_w / n_bays
    for b in range(n_bays):
        bx = -foyer_w / 2 + (b + 0.5) * bay_w
        gmat = "glass_light" if b % 3 == 1 else "glass"
        mesh.box((bx, -9.16, 6.10), (bay_w - 0.14, 0.08, 10.60), gmat)
    # Curtain wall mullions & transoms
    for b in range(n_bays + 1):
        mx = -foyer_w / 2 + b * bay_w
        mesh.box((mx, -9.22, 6.10), (0.14, 0.20, 10.80), "dark")
    for tz in (3.60, 6.60, 9.60):
        mesh.box((0, -9.24, tz), (foyer_w + 0.10, 0.22, 0.18), "dark")

    # Signature Vertical Limestone & Warm-Wood Architectural Fins across front & side flanks
    fin_count = 17
    for i in range(fin_count):
        fx = -19.8 + 39.6 * i / (fin_count - 1)
        # Skip central entrance doorway axis so entry feels wide and welcoming
        if abs(fx) < 3.2:
            continue
        is_stone = i % 2 == 0
        fmat = "limestone" if is_stone else "wood"
        fw = 0.34 if is_stone else 0.20
        fd = 0.88 if is_stone else 0.72
        mesh.box((fx, -9.62, 6.15), (fw, fd, 11.10), fmat, 0.025)
    # Side-flank timber & limestone sculptural fins on East (+X) and West (-X)
    for side in (-1, 1):
        for i in range(11):
            fy = -8.6 + 18.8 * i / 10
            fmat = "wood" if i % 2 else "limestone"
            mesh.box((side * 21.45, fy, 6.50), (0.65, 0.24, 11.20), fmat, 0.025)
        side_windows(mesh, 21.02, (-6.2, -1.2, 3.8, 8.2), (3.4, 9.8), width=2.8, height=2.6) if side > 0 else \
            side_windows_west(mesh, -21.02, (-6.2, -1.2, 3.8, 8.2), (3.4, 9.8), width=2.8, height=2.6)

    # Central Welcome Entrance Canopy + Flanking Coastal Planters (y in [-11.45, -9.20], z = 4.45)
    mesh.box((0, -10.35, 4.45), (12.8, 2.30, 0.34), "dark", 0.04)
    mesh.box((0, -10.35, 4.24), (12.2, 2.05, 0.08), "wood")
    mesh.box((0, -11.52, 4.45), (12.7, 0.05, 0.12), "gold_trim")
    for sx in (-5.6, 5.6):
        mesh.tube((sx, -11.20, 0.60), (sx, -11.20, 4.30), 0.16, "hardware", sides=10)
    for px in (-10.5, -7.2, 7.2, 10.5):
        planter_pot(mesh, px, -10.90, 0.60, w=2.1, d=0.78, h=0.60)

    # 6 Expressive V-Shaped Feature Columns supporting the Cantilevered Wave Canopy
    for vx in (-17.5, -10.5, -3.5, 3.5, 10.5, 17.5):
        # Arch curve roof height at vx
        u = vx / hw
        z_soffit = 13.75 - 1.35 * (u * u)
        mesh.tube((vx, -10.55, 0.60), (vx - 1.05, -11.10, z_soffit), 0.22, "warm_white", 0.18, 10)
        mesh.tube((vx, -10.55, 0.60), (vx + 1.05, -11.10, z_soffit), 0.22, "warm_white", 0.18, 10)
        mesh.box((vx, -10.55, 0.72), (0.68, 0.68, 0.28), "sandstone", 0.03)

    # Expressive Sweeping Cantilevered Coastal Wave Canopy Roof (z peaks at exact 15.20m at center!)
    wave_segs = 16
    y_front_roof, y_back_roof = -11.92, 11.88
    for i in range(wave_segs):
        x0 = -21.95 + 43.90 * i / wave_segs
        x1 = -21.95 + 43.90 * (i + 1) / wave_segs
        u0, u1 = x0 / hw, x1 / hw
        # Graceful arched prow at front (peaks at 15.20m at center, sweeps to 13.75m at wings)
        zf_top0 = 15.20 - 1.45 * (u0 * u0)
        zf_top1 = 15.20 - 1.45 * (u1 * u1)
        zf_bot0 = zf_top0 - 0.62
        zf_bot1 = zf_top1 - 0.62
        # Gentle upward lift from rear (12.85m) to dramatic front cantilever
        zb_top0 = 13.10 - 0.45 * (u0 * u0)
        zb_top1 = 13.10 - 0.45 * (u1 * u1)
        zb_bot0 = zb_top0 - 0.50
        zb_bot1 = zb_top1 - 0.50
        # Main white sculptural shell
        prism(
            mesh,
            [(x0, y_front_roof, zf_bot0), (x1, y_front_roof, zf_bot1),
             (x1, y_back_roof, zb_bot1), (x0, y_back_roof, zb_bot0)],
            [(x0, y_front_roof, zf_top0), (x1, y_front_roof, zf_top1),
             (x1, y_back_roof, zb_top1), (x0, y_back_roof, zb_top0)],
            "warm_white",
        )
        # Warm timber slatted acoustic soffit underneath front cantilever
        prism(
            mesh,
            [(x0 + 0.05, y_front_roof + 0.22, zf_bot0 - 0.10), (x1 - 0.05, y_front_roof + 0.22, zf_bot1 - 0.10),
             (x1 - 0.05, -8.80, zf_bot1 - 0.34), (x0 + 0.05, -8.80, zf_bot0 - 0.34)],
            [(x0 + 0.05, y_front_roof + 0.22, zf_bot0 - 0.01), (x1 - 0.05, y_front_roof + 0.22, zf_bot1 - 0.01),
             (x1 - 0.05, -8.80, zf_bot1 - 0.24), (x0 + 0.05, -8.80, zf_bot0 - 0.24)],
            "wood",
        )
        # Coastal teal fascia accent along front brow edge
        prism(
            mesh,
            [(x0, y_front_roof - 0.04, zf_bot0 + 0.12), (x1, y_front_roof - 0.04, zf_bot1 + 0.12),
             (x1, y_front_roof + 0.02, zf_bot1 + 0.12), (x0, y_front_roof + 0.02, zf_bot0 + 0.12)],
            [(x0, y_front_roof - 0.04, zf_bot0 + 0.30), (x1, y_front_roof - 0.04, zf_bot1 + 0.30),
             (x1, y_front_roof + 0.02, zf_bot1 + 0.30), (x0, y_front_roof + 0.02, zf_bot0 + 0.30)],
            "plaster_teal",
        )

    # Monumental Vietnamese Sign: "TRUNG TÂM HỘI NGHỊ AURORA" cleanly suspended below canopy brow
    for sx in (-10.5, -3.5, 3.5, 10.5):
        u = sx / hw
        z_roof_at_s = 15.20 - 1.45 * (u * u) - 0.55
        mesh.tube((sx, -11.82, 13.42), (sx, -11.82, z_roof_at_s), 0.075, "dark", sides=8)
        mesh.tube((sx, -11.75, 12.68), (sx, -9.20, 12.10), 0.065, "hardware", sides=6)
    sign_board(
        mesh, "TRUNG TÂM HỘI NGHỊ AURORA", 0.0, -11.98, 12.68,
        board_w=26.4, board_h=1.70, size=1.08,
        bg="dark", fg="white", depth=0.18, accent="gold_trim", typeface=typeface,
    )


# =============================================================================
# 6. COASTAL APARTMENT TOWER (W=22.0, D=16.0, H~31.5, front_plinth_y=-8.00)
# =============================================================================
def coastal_apartment_tower(mesh, typeface=None):
    w, d = 22.0, 16.0
    hw, hd = w / 2, d / 2  # 11.0, 8.0

    # Exact ground plinth [-11,+11] x [-8,+8], z in [0.0, 0.36]
    mesh.box((0, 0, 0.18), (w, d, 0.36), "sandstone", 0.04)

    # 2-Floor Limestone Retail Podium (Floors 1-2, z in [0.36, 7.50])
    # Ground retail slightly recessed behind front stone piers so coastal awnings sit flush inside -8.00!
    mesh.box((0, 0.40, 2.18), (21.40, 14.70, 3.64), "limestone", 0.06)
    mesh.box((0, 0.10, 5.65), (21.50, 15.30, 3.45), "limestone", 0.06)
    # Ground floor retail storefronts + real coastal striped awnings (reaching y = -7.94, inside -8.00)
    for sx, sw, cmat in ((-7.4, 4.4, "fabric_teal"), (7.4, 4.4, "fabric_coral")):
        panel(mesh, sx, -6.95, 2.00, sw, 2.95, "glass_dark", "dark", 3)
        striped_awning(mesh, sx, -7.16, 3.62, sw + 0.30, 0.76, cmat)
    # Central ground lobby recessed entrance bay
    panel(mesh, 0.0, -6.95, 2.05, 5.20, 3.10, "glass_light", "wood", 4)
    mesh.box((0.0, -7.42, 3.82), (6.40, 1.00, 0.28), "dark", 0.04)
    sign_board(
        mesh, "AURORA RESIDENCE", 0.0, -7.98, 4.02,
        board_w=6.60, board_h=0.58, size=0.38,
        bg="plaster_teal", fg="white", depth=0.10, accent="gold_trim", typeface=typeface,
    )
    # Podium Floor 2 gallery windows + limestone pilasters
    for px in (-7.4, -2.5, 2.5, 7.4):
        panel(mesh, px, -7.55, 5.65, 3.60, 2.15, "glass", "dark", 3)
    for cx in (-10.4, -4.9, 4.9, 10.4):
        mesh.box((cx, -7.35, 3.85), (0.50, 0.86, 6.95), "sandstone", 0.03)
    # Podium side & rear windows
    side_windows(mesh, 10.75, (-4.5, 0.0, 4.5), (2.05, 5.65), width=2.8, height=2.2)
    side_windows_west(mesh, -10.75, (-4.5, 0.0, 4.5), (2.05, 5.65), width=2.8, height=2.2)
    for rx in (-6.5, 0.0, 6.5):
        for fz in (2.05, 5.65):
            rear_panel(mesh, rx, 7.75, fz, 3.8, 2.1, "glass", "dark", 3)

    # Podium Terrace Cornice & Balustrade (z in [7.34, 7.66], exact edge inside [-11,+11] x [-8,+8])
    mesh.box((0, 0.0, 7.50), (21.92, 15.92, 0.34), "sandstone", 0.04)

    # 7 Residential Floors (Floors 3-9, z in [7.67, 28.67], 3.0m per floor)
    # Main tower shaft recessed slightly so wrap-around balconies stay strictly within [-11,+11] x [-8,+8]!
    # Warm-white western/central residential massing + Bay-teal eastern accent wing (echoing Waterfront_Hotel!)
    mesh.box((-1.65, 0.15, 18.17), (15.50, 12.90, 21.00), "warm_white", 0.10)
    mesh.box((6.45, 0.25, 18.17), (6.10, 12.60, 21.00), "plaster_teal", 0.08)
    # Vertical architectural wood privacy fins & corner accent mullions
    for fx in (-9.35, -3.55, 3.15, 9.45):
        mesh.box((fx, -6.55, 18.17), (0.18, 0.42, 20.90), "wood", 0.02)

    for floor in range(7):
        z_floor = 7.67 + floor * 3.00
        z_win = z_floor + 1.50
        # Horizontal floor slab accent band wrapping the shaft
        mesh.box((0.0, 0.15, z_floor + 0.06), (19.35, 13.15, 0.18), "sandstone", 0.025)

        # Front (-Y) sliding glass doors & wrap-around balconies (reuse aurora_buildings.balcony!)
        # Wall front at y = -6.30, balcony depth = 1.15 -> slab front at -7.51 (safely inside -8.00!)
        for idx, bx in enumerate((-6.45, -0.20)):
            panel(mesh, bx, -6.30, z_win, 4.10, 2.20,
                  "glass_dark" if (floor + idx) % 2 == 0 else "glass", "dark", 3)
            balcony(mesh, bx, -6.42, z_floor + 0.12, 4.90, depth=1.15, painted=(floor + idx) % 2 == 0)

        # East bay-teal wing front balcony & tall glass doors
        panel(mesh, 6.45, -6.05, z_win, 3.80, 2.30, "glass_light", "dark", 3)
        balcony(mesh, 6.45, -6.18, z_floor + 0.12, 4.65, depth=1.25, painted=(floor % 2 == 1))

        # Side wrap-around balconies on both West (-X) and East (+X) facades (projecting to +-10.82)
        side_balcony(mesh, -9.40, -1.80, z_floor + 0.12, length=6.80, depth=1.15, side=-1)
        side_balcony(mesh, 9.50, -1.80, z_floor + 0.12, length=6.60, depth=1.12, side=1)
        # Side & rear windows on residential floors
        side_windows(mesh, 9.50, (-3.6, 0.0, 3.6), (z_win,), width=2.20, height=2.10)
        side_windows_west(mesh, -9.40, (-3.6, 0.0, 3.6), (z_win,), width=2.20, height=2.10)
        for rx in (-6.2, -0.2, 6.2):
            rear_panel(mesh, rx, 6.60, z_win, 3.60, 2.15, "glass", "dark", 3)
            # Rear Juliette rail & slab
            mesh.box((rx, 7.15, z_floor + 0.12), (4.20, 0.96, 0.18), "cement", 0.03)
            mesh.box((rx, 7.58, z_floor + 1.02), (4.20, 0.055, 0.06), "dark")
            for k in range(7):
                mesh.box((rx - 1.95 + 3.90 * k / 6, 7.58, z_floor + 0.60), (0.03, 0.03, 0.78), "dark")

    # Rooftop Sky-Garden Parapet, Amenity Core & Timber Pergola Crown (z in [28.67, 31.50], exact H = 31.50m!)
    mesh.box((0.0, 0.15, 28.84), (20.20, 13.80, 0.34), "warm_white", 0.05)
    mesh.box((0.0, -6.78, 28.86), (20.10, 0.06, 0.16), "plaster_teal")
    # Sky-garden parapet walls
    mesh.box((0.0, -6.58, 29.40), (19.6, 0.28, 0.84), "warm_white", 0.03)
    mesh.box((0.0, 6.82, 29.40), (19.6, 0.28, 0.84), "warm_white", 0.03)
    for sx in (-9.68, 9.68):
        mesh.box((sx, 0.12, 29.40), (0.28, 13.2, 0.84), "warm_white", 0.03)
    # Recessed rooftop penthouse lounge/mechanical volume
    mesh.box((0.0, 1.80, 29.95), (10.6, 6.2, 2.20), "cement", 0.06)
    panel(mesh, 0.0, -1.30, 30.05, 7.2, 1.45, "glass_dark", "dark", 4)
    # Rooftop Timber & Steel Pergola Crown reaching exact z = 31.50m
    for px in (-8.4, -2.8, 2.8, 8.4):
        for py in (-5.6, -1.6, 2.4, 5.8):
            if abs(px) < 5.0 and py > -1.0:
                continue
            mesh.box((px, py, 30.15), (0.28, 0.28, 2.30), "dark", 0.02)
    for py in (-5.6, 5.8):
        mesh.box((0.0, py, 31.30), (17.4, 0.30, 0.26), "dark", 0.025)
    for px in (-8.4, 8.4):
        mesh.box((px, 0.10, 31.30), (0.30, 11.7, 0.26), "dark", 0.025)
    for i in range(15):
        sy = -5.2 + 10.6 * i / 14
        mesh.box((0.0, sy, 31.43), (17.1, 0.16, 0.14), "wood", 0.015)
    for px in (-5.8, 5.8):
        planter_pot(mesh, px, -5.95, 29.01, w=2.2, d=0.72, h=0.52)


# =============================================================================
# 7. OFFICE HEADQUARTERS (W=24.0, D=18.0, H~27.5, front_plinth_y=-9.00)
# =============================================================================
def office_headquarters(mesh, typeface=None):
    w, d = 24.0, 18.0
    hw, hd = w / 2, d / 2  # 12.0, 9.0

    # Exact ground plinth [-12,+12] x [-9,+9], z in [0.0, 0.36]
    mesh.box((0, 0, 0.18), (w, d, 0.36), "sandstone", 0.04)

    # Double-Height Ground Floor: Corporate Lobby + Panoramic EV Showroom (Floor 1, z in [0.36, 5.20])
    mesh.box((0, 0.25, 2.78), (23.20, 16.90, 4.84), "limestone", 0.06)
    # Panoramic EV Showroom Showcase Window on West/Center-Left front (x in [-10.4, +2.8], y = -8.20)
    mesh.box((-3.80, -8.10, 2.55), (13.20, 0.50, 4.20), "recess")
    for sx in (-8.2, -3.8, 0.6):
        mesh.box((sx, -8.38, 2.55), (4.18, 0.08, 3.98), "glass_light")
    # Sleek metallic showroom frame, interior showroom floor strip & gold trim
    for mx in (-10.40, -6.00, -1.60, 2.80):
        mesh.box((mx, -8.45, 2.55), (0.16, 0.22, 4.18), "dark")
    mesh.box((-3.80, -8.48, 4.66), (13.45, 0.26, 0.22), "gold_trim", 0.02)
    mesh.box((-3.80, -8.48, 0.46), (13.45, 0.26, 0.16), "dark")
    # Exterior EV Showroom Charging Totem & Showcase Sign on forecourt (y = -8.74, inside -9.00)
    mesh.box((-9.80, -8.74, 1.30), (0.48, 0.28, 1.88), "dark", 0.04)
    mesh.box((-9.80, -8.89, 1.65), (0.30, 0.04, 0.62), "reflect_green")
    mesh.box((-9.80, -8.89, 0.95), (0.32, 0.04, 0.14), "gold_trim")
    sign_board(
        mesh, "EV SHOWROOM", -3.80, -8.98, 5.18,
        board_w=7.20, board_h=0.68, size=0.46,
        bg="plaster_teal", fg="white", depth=0.12, accent="gold_trim", typeface=typeface,
    )

    # East Corporate Entrance Lobby (x in [3.8, 10.6]) + Cantilevered Glass & Steel Canopy
    panel(mesh, 7.20, -8.20, 2.40, 6.20, 3.65, "glass_dark", "dark", 4)
    mesh.box((7.20, -8.56, 4.42), (7.60, 0.80, 0.22), "dark", 0.03)
    mesh.box((7.20, -8.56, 4.46), (7.10, 0.64, 0.06), "glass_light")
    mesh.box((7.20, -8.56, 4.29), (6.40, 0.12, 0.04), "lamp")
    # Street-level lobby sign above canopy
    sign_board(
        mesh, "AURORA TOWER", 7.20, -8.98, 5.20,
        board_w=7.60, board_h=0.76, size=0.52,
        bg="dark", fg="white", depth=0.12, accent="gold_trim", typeface=typeface,
    )

    # Upper 6 Corporate Floors (Floors 2-7, z in [5.20, 25.00], 3.30m per floor -> 7 stories total!)
    mesh.box((0, 0.15, 15.10), (23.10, 16.90, 19.80), "limestone", 0.07)
    # Recessed continuous curtain-wall glass core across front, sides & rear
    mesh.box((0, -8.16, 15.10), (20.40, 0.45, 19.30), "recess")
    # Sculpted vertical limestone perimeter & bay piers (giving crisp corporate solidity)
    for px in (-11.15, -5.60, 0.0, 5.60, 11.15):
        pw = 1.35 if abs(px) > 10 else 0.72
        mesh.box((px, -8.40, 15.20), (pw, 0.85, 19.80), "limestone", 0.04)
        mesh.box((px, -8.85, 15.20), (0.14, 0.06, 19.60), "sandstone")
    # Central vertical teal glass feature spine around x = 0
    mesh.box((0.0, -8.48, 15.20), (0.34, 0.56, 19.60), "plaster_teal", 0.02)

    for floor in range(6):
        z_bot = 5.20 + floor * 3.30
        z_mid = z_bot + 1.65
        # Floor spandrel band
        mesh.box((0, 0.10, z_bot + 0.18), (23.35, 17.20, 0.42), "sandstone", 0.03)
        # Front floor-to-ceiling corporate glass bays (4 wide bays between piers)
        for b_idx, bx in enumerate((-8.35, -2.80, 2.80, 8.35)):
            gmat = "glass_light" if (floor + b_idx) % 2 == 0 else "glass"
            mesh.box((bx, -8.42, z_mid + 0.10), (4.65, 0.08, 2.65), gmat)
            # Fine vertical curtain-wall mullions
            for dx in (-1.55, 0.0, 1.55):
                mesh.box((bx + dx, -8.48, z_mid + 0.10), (0.06, 0.14, 2.68), "dark")
            # Architectural Horizontal Sun-Shading Louvers projecting cleanly proud (y_front = -8.92)
            for lz in (z_bot + 2.55, z_bot + 2.88):
                mesh.box((bx, -8.69, lz), (4.72, 0.46, 0.075), "wood" if lz > z_bot + 2.7 else "hardware", 0.015)

        # Side facades (+X and -X) curtain-wall bays + horizontal sun-shading louvers
        for side in (-1, 1):
            wx = side * 11.55
            for sy in (-5.2, 0.0, 5.2):
                mesh.box((wx, sy, z_mid + 0.10), (0.12, 4.30, 2.60), "recess")
                mesh.box((wx + side * 0.07, sy, z_mid + 0.10), (0.06, 4.10, 2.48),
                         "glass" if floor % 2 == 0 else "glass_dark")
                for dy in (-1.35, 0.0, 1.35):
                    mesh.box((wx + side * 0.12, sy + dy, z_mid + 0.10), (0.12, 0.06, 2.52), "dark")
                # Side sun-shading louvers (strictly inside abs(x) <= 11.94)
                mesh.box((wx + side * 0.24, sy, z_bot + 2.68), (0.30, 4.25, 0.08), "hardware", 0.015)
                mesh.box((wx + side * 0.24, sy, z_bot + 2.96), (0.30, 4.25, 0.07), "wood", 0.015)

        # Rear (+Y) facade glazing
        for rx in (-8.2, -2.7, 2.7, 8.2):
            rear_panel(mesh, rx, 8.60, z_mid + 0.10, 4.40, 2.45, "glass", "dark", 3)

    # Side ground windows on Floor 1
    side_windows(mesh, 11.60, (-4.8, 0.2, 5.2), (2.55,), width=3.4, height=3.1)
    side_windows_west(mesh, -11.60, (-4.8, 0.2, 5.2), (2.55,), width=3.4, height=3.1)
    for rx in (-7.5, 0.0, 7.5):
        rear_panel(mesh, rx, 8.70, 2.50, 4.8, 3.0, "glass_dark", "dark", 3)

    # Architectural Rooftop Crown & Mechanical Louver Screen (z in [25.00, 27.50], exact H = 27.50m!)
    mesh.box((0, 0.10, 25.25), (23.60, 17.50, 0.50), "warm_white", 0.05)
    mesh.box((0, 0.10, 26.42), (23.40, 17.20, 2.00), "limestone", 0.06)
    mesh.box((0, 0.10, 27.42), (23.70, 17.55, 0.16), "gold_trim", 0.03)
    # Recessed louvered crown screen & teal top accent
    for sx in (-11.72, 11.72):
        for k in range(4):
            mesh.box((sx, 0.10, 25.85 + k * 0.36), (0.08, 14.5, 0.12), "dark")
    # Rooftop helipad/MEP core tucked cleanly inside crown parapet
    mesh.box((0, 1.50, 26.20), (11.5, 8.5, 1.80), "cement", 0.06)

    # Hero Crown Sign: "AURORA TOWER" (y_front = -8.98, z = 26.35)
    sign_board(
        mesh, "AURORA TOWER", 0.0, -8.98, 26.38,
        board_w=15.6, board_h=1.42, size=1.08,
        bg="dark", fg="white", depth=0.18, accent="gold_trim", typeface=typeface,
    )


# =============================================================================
# 8. HARBOUR TERMINAL & LIGHTHOUSE (W=36.0, D=16.0, H~19.5, front_plinth_y=-8.00)
# =============================================================================
def harbour_terminal(mesh, typeface=None):
    w, d = 36.0, 16.0
    hw, hd = w / 2, d / 2  # 18.0, 8.0

    # Full-footprint coastal stone quay plinth exact [-18,+18] x [-8,+8], z in [0.0, 0.40]
    mesh.box((0, 0, 0.20), (w, d, 0.40), "sandstone", 0.04)

    # --- Coastal Ferry / Marina Terminal Hall (x in [-17.8, +9.8], y in [-7.95, +7.80]) ---
    hall_cx = -4.0
    hall_w = 27.4
    # Main terminal building shell recessed behind front colonnade (y in [-5.80, +6.30], z in [0.40, 6.75])
    mesh.box((hall_cx, 0.25, 3.58), (hall_w - 0.60, 12.10, 6.35), "limestone", 0.08)
    # Front maritime colonnade along y = -7.60 (front at -7.96, flush inside -8.00)
    col_xs = (-17.30, -12.90, -8.50, -4.10, 0.30, 4.70, 9.10)
    for cx in col_xs:
        mesh.box((cx, -7.60, 3.25), (0.68, 0.68, 5.70), "warm_white", 0.04)
        mesh.box((cx, -7.60, 0.85), (0.80, 0.76, 0.90), "plaster_teal", 0.03)
        mesh.box((cx, -7.60, 5.95), (0.82, 0.78, 0.26), "sandstone", 0.03)
        # Overhead colonnade timber cross-beam to terminal wall
        mesh.box((cx, -6.70, 5.98), (0.28, 1.90, 0.26), "wood", 0.02)
    # Colonnade entablature roof beam (front face at y = -7.75 so hero sign board sits cleanly proud!)
    mesh.box((hall_cx, -6.75, 6.45), (hall_w, 2.00, 0.88), "warm_white", 0.05)

    # Front glazed ticket hall windows, boarding doors & coastal awnings (along y = -5.80)
    for i, bx in enumerate((-15.1, -10.7, -6.3, -1.9, 2.5, 6.9)):
        panel(mesh, bx, -5.80, 2.75, 3.50, 3.80, "glass_light" if i % 2 == 0 else "glass", "wood", 3)
        striped_awning(mesh, bx, -6.02, 4.95, 3.70, 1.05, "fabric_teal" if i % 2 == 0 else "fabric_coral")
    for px in (-15.1, -6.3, 2.5):
        planter_pot(mesh, px, -7.30, 0.40, w=1.55, d=0.65, h=0.52)

    # Rear (+Y) Waterfront Boarding Colonnade & Marina Gates (y in [+6.30, +7.85])
    mesh.box((hall_cx, 7.05, 4.65), (hall_w - 0.60, 1.55, 0.30), "roof", 0.04)
    for cx in col_xs:
        mesh.tube((cx, 7.55, 0.40), (cx, 7.55, 4.60), 0.14, "dark", sides=10)
    for bx in (-15.1, -10.7, -6.3, -1.9, 2.5, 6.9):
        rear_panel(mesh, bx, 6.30, 2.40, 3.40, 3.20, "glass_dark", "wood", 3)
    # West (-X) terminal gable windows
    side_windows_west(mesh, -17.40, (-3.2, 0.4, 4.0), (2.75,), width=2.4, height=2.6)

    # Coastal Terracotta Pitched Roof + Raised Glazed Skylight Clerestory Monitor (z in [6.85, 10.55])
    rx0, rx1 = -17.90, 9.80
    ry0, ry1 = -7.72, 7.80
    rz0, rz_mid = 6.98, 8.95
    # Two pitched terracotta roof slopes with thick prism geometry
    # South/front slope (-Y)
    prism(
        mesh,
        [(rx0, ry0, rz0 - 0.15), (rx1, ry0, rz0 - 0.15),
         (rx1, -1.60, rz_mid - 0.15), (rx0, -1.60, rz_mid - 0.15)],
        [(rx0, ry0, rz0 + 0.15), (rx1, ry0, rz0 + 0.15),
         (rx1, -1.60, rz_mid + 0.15), (rx0, -1.60, rz_mid + 0.15)],
        "roof",
    )
    # North/rear slope (+Y)
    prism(
        mesh,
        [(rx0, 1.60, rz_mid - 0.15), (rx1, 1.60, rz_mid - 0.15),
         (rx1, ry1, rz0 - 0.15), (rx0, ry1, rz0 - 0.15)],
        [(rx0, 1.60, rz_mid + 0.15), (rx1, 1.60, rz_mid + 0.15),
         (rx1, ry1, rz0 + 0.15), (rx0, ry1, rz0 + 0.15)],
        "roof",
    )
    # Terracotta standing ribs along roof slopes
    for k in range(24):
        tx = rx0 + 0.40 + (rx1 - rx0 - 0.80) * k / 23
        mesh.tube((tx, ry0 + 0.08, rz0 + 0.16), (tx, -1.65, rz_mid + 0.16), 0.055, "roof", sides=6)
        mesh.tube((tx, ry1 - 0.08, rz0 + 0.16), (tx, 1.65, rz_mid + 0.16), 0.055, "roof", sides=6)
    # West gable limestone infill (solid watertight prism)
    prism(
        mesh,
        [(rx0 + 0.15, ry0 + 0.25, rz0), (rx0 + 0.45, ry0 + 0.25, rz0),
         (rx0 + 0.45, ry1 - 0.25, rz0), (rx0 + 0.15, ry1 - 0.25, rz0)],
        [(rx0 + 0.15, -1.60, rz_mid), (rx0 + 0.45, -1.60, rz_mid),
         (rx0 + 0.45, 1.60, rz_mid), (rx0 + 0.15, 1.60, rz_mid)],
        "limestone",
    )
    # Raised Clerestory Skylight Monitor along roof ridge (y in [-1.75, +1.75], z in [8.70, 10.45])
    mesh.box((hall_cx, 0.0, 9.35), (24.5, 3.50, 1.30), "warm_white", 0.04)
    for mx in (-13.5, -8.7, -4.0, 0.7, 5.4):
        panel(mesh, mx, -1.75, 9.42, 3.80, 0.92, "glass_light", "dark", 3)
        rear_panel(mesh, mx, 1.75, 9.42, 3.80, 0.92, "glass_light", "dark", 3)
    # Monitor pitched cap
    prism(
        mesh,
        [(hall_cx - 12.6, -2.05, 9.96), (hall_cx + 12.6, -2.05, 9.96),
         (hall_cx + 12.6, 0.0, 10.42), (hall_cx - 12.6, 0.0, 10.42)],
        [(hall_cx - 12.6, -2.05, 10.12), (hall_cx + 12.6, -2.05, 10.12),
         (hall_cx + 12.6, 0.0, 10.56), (hall_cx - 12.6, 0.0, 10.56)],
        "roof",
    )
    prism(
        mesh,
        [(hall_cx - 12.6, 0.0, 10.42), (hall_cx + 12.6, 0.0, 10.42),
         (hall_cx + 12.6, 2.05, 9.96), (hall_cx - 12.6, 2.05, 9.96)],
        [(hall_cx - 12.6, 0.0, 10.56), (hall_cx + 12.6, 0.0, 10.56),
         (hall_cx + 12.6, 2.05, 10.12), (hall_cx - 12.6, 2.05, 10.12)],
        "roof",
    )

    # Hero Maritime Sign: "BẾN CẢNG AURORA" proud on front colonnade entablature (board front -7.945, text -7.98)
    sign_board(
        mesh, "BẾN CẢNG AURORA", hall_cx, -7.98, 6.26,
        board_w=16.8, board_h=1.42, size=1.02,
        bg="dark", fg="white", depth=0.16, accent="gold_trim", typeface=typeface,
    )

    # --- 19.5m Lighthouse & Clock Beacon Tower (East End: x=13.7, y=-2.4, strictly inside [+9.6,+17.9] x [-7.8,+3.0]) ---
    lx, ly = 13.70, -2.40
    # Square Coastal Stone Tower Base (z in [0.40, 8.85], 7.4m x 7.4m)
    mesh.box((lx, ly, 4.62), (7.40, 7.40, 8.45), "limestone", 0.10)
    # Corner stone quoins & base collar
    for sx in (-1, 1):
        for sy in (-1, 1):
            mesh.box((lx + sx * 3.55, ly + sy * 3.55, 4.62), (0.55, 0.55, 8.40), "sandstone", 0.04)
    mesh.box((lx, ly, 8.95), (7.85, 7.85, 0.42), "sandstone", 0.05)
    # Arched / framed maritime windows on lighthouse base
    panel(mesh, lx, ly - 3.70, 2.50, 2.50, 3.10, "glass_dark", "wood", 2)
    panel(mesh, lx, ly - 3.70, 6.45, 2.10, 2.05, "glass_light", "dark", 2)
    side_windows(mesh, lx + 3.70, (ly,), (2.60, 6.45), width=2.0, height=2.0)

    # Tapered 12-Sided Coastal Striped Lighthouse Shaft (z in [9.15, 14.65])
    band_specs = [
        (9.15, 10.55, 3.15, 2.95, "warm_white"),
        (10.55, 11.95, 2.95, 2.75, "fabric_coral"),
        (11.95, 13.35, 2.75, 2.55, "warm_white"),
        (13.35, 14.65, 2.55, 2.38, "fabric_coral"),
    ]
    for z0, z1, r0, r1, bmat in band_specs:
        mesh.loft([(lx, ly, z0, r0, r0), (lx, ly, z1, r1, r1)], bmat, sides=12)

    # Prominent Illuminated Maritime Clock Faces facing -Y (front) and +X (harbour approach) at z = 11.75m
    clock_z = 11.85
    # Front (-Y) clock housing + white dial + gold rim + dark hands
    mesh.box((lx, ly - 2.86, clock_z), (2.75, 0.48, 2.75), "warm_white", 0.06)
    mesh.tube((lx, ly - 3.06, clock_z), (lx, ly - 3.24, clock_z), 1.24, "gold_trim", 1.24, 24)
    mesh.tube((lx, ly - 3.22, clock_z), (lx, ly - 3.30, clock_z), 1.08, "white", 1.08, 24)
    # Clock hands (proud by 0.04m from dial)
    mesh.box((lx, ly - 3.34, clock_z + 0.34), (0.09, 0.05, 0.72), "dark")
    mesh.box((lx + 0.26, ly - 3.35, clock_z), (0.56, 0.05, 0.10), "dark")
    # 12/3/6/9 hour markers
    for angle in (0, math.pi / 2, math.pi, 1.5 * math.pi):
        mesh.box((lx + 0.86 * math.cos(angle), ly - 3.33, clock_z + 0.86 * math.sin(angle)),
                 (0.11, 0.04, 0.11), "dark")
    # East (+X) clock face
    mesh.box((lx + 2.86, ly, clock_z), (0.48, 2.75, 2.75), "warm_white", 0.06)
    mesh.tube((lx + 3.06, ly, clock_z), (lx + 3.24, ly, clock_z), 1.24, "gold_trim", 1.24, 24)
    mesh.tube((lx + 3.22, ly, clock_z), (lx + 3.30, ly, clock_z), 1.08, "white", 1.08, 24)
    mesh.box((lx + 3.34, ly, clock_z + 0.34), (0.05, 0.09, 0.72), "dark")
    mesh.box((lx + 3.35, ly + 0.26, clock_z), (0.05, 0.56, 0.10), "dark")

    # Corbeled Observation Gallery Deck & Circular Iron Balustrade (z in [14.65, 15.80])
    mesh.loft([(lx, ly, 14.60, 2.38, 2.38), (lx, ly, 14.98, 3.02, 3.02), (lx, ly, 15.18, 3.02, 3.02)],
              "sandstone", sides=16)
    # Circular gallery handrail & stanchions
    rail_r = 2.88
    rail_segs = 16
    for k in range(rail_segs):
        a0 = math.tau * k / rail_segs
        a1 = math.tau * (k + 1) / rail_segs
        p0 = (lx + rail_r * math.cos(a0), ly + rail_r * math.sin(a0))
        p1 = (lx + rail_r * math.cos(a1), ly + rail_r * math.sin(a1))
        mesh.tube((p0[0], p0[1], 15.16), (p0[0], p0[1], 16.05), 0.042, "dark", sides=6)
        mesh.tube((p0[0], p0[1], 16.05), (p1[0], p1[1], 16.05), 0.048, "dark", sides=6)
        mesh.tube((p0[0], p0[1], 15.60), (p1[0], p1[1], 15.60), 0.032, "dark", sides=6)

    # Glazed Lantern Room & Bright Glowing Fresnel Beacon Drum (z in [15.18, 17.85])
    mesh.loft([(lx, ly, 15.18, 2.15, 2.15), (lx, ly, 15.72, 2.15, 2.15)], "dark", sides=12)
    # Bright glowing Fresnel lantern drum visible from all 360 degrees
    mesh.loft([(lx, ly, 15.72, 1.92, 1.92), (lx, ly, 17.72, 1.92, 1.92)], "lamp", sides=12)
    # Dark iron lantern cage mullions & diagonal astragal rings
    for k in range(12):
        ang = math.tau * k / 12
        ang_next = math.tau * (k + 1) / 12
        px, py = lx + 2.00 * math.cos(ang), ly + 2.00 * math.sin(ang)
        nx, ny = lx + 2.00 * math.cos(ang_next), ly + 2.00 * math.sin(ang_next)
        mesh.tube((px, py, 15.70), (px, py, 17.78), 0.06, "dark", sides=6)
        mesh.tube((px, py, 16.72), (nx, ny, 16.72), 0.042, "dark", sides=6)
        mesh.tube((px, py, 15.74), (nx, ny, 17.70), 0.030, "hardware", sides=6)

    # Domed Coral Lantern Roof + Gold Finial Spire reaching exact H = 19.50m!
    mesh.loft([
        (lx, ly, 17.72, 2.28, 2.28),
        (lx, ly, 17.95, 2.12, 2.12),
        (lx, ly, 18.30, 1.55, 1.55),
        (lx, ly, 18.62, 0.78, 0.78),
        (lx, ly, 18.82, 0.25, 0.25),
    ], "fabric_coral", sides=16)
    mesh.ellipsoid((lx, ly, 18.92), (0.28, 0.28, 0.20), "gold_trim", 12, 6)
    mesh.tube((lx, ly, 18.98), (lx, ly, 19.50), 0.055, "gold_trim", 0.02, 8)


LANDMARKS = [
    ("Race_Grandstand", "Khán đài chính Aurora", "building", race_grandstand),
    ("Race_Control_Tower", "Tháp điều hành trường đua", "building", race_control_tower),
    ("Race_Start_Gantry", "Cổng xuất phát trường đua", "building", race_start_gantry),
    ("Aurora_Shopping_Mall", "Trung tâm thương mại Aurora Plaza", "building", aurora_shopping_mall),
    ("Bay_Convention_Center", "Trung tâm hội nghị ven vịnh", "building", bay_convention_center),
    ("Coastal_Apartment_Tower", "Chung cư cao tầng ven vịnh", "building", coastal_apartment_tower),
    ("Office_Headquarters", "Tòa tháp văn phòng Aurora", "building", office_headquarters),
    ("Harbour_Terminal", "Nhà ga bến cảng & Hải đăng", "building", harbour_terminal),
]
