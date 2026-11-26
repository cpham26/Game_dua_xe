"""Build the upgraded high-detail landmarks and plaza props for Aurora's West Sports District (Tây Vịnh).

Coordinate contract (matching FBX export axis_forward="-Z", axis_up="Y" -> Unity local (-bx, +bz, -by)):
- +Z is UP with ground strictly at z = 0.000
- -Y is NORTH / PROMENADE-FACING FRONT (facing WestPromenade & stadiumFrontage road in Unity)
- +Y is SOUTH / REAR (facing West District residences)
- +X is WEST, -X is EAST in Unity when placed with Vector3.forward
- Decorative overlays, pitch lines, LED panels, and signs are offset >= 0.025m to prevent z-fighting.
"""

import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector

TOOLS = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(TOOLS))

from aurora_geometry import build_palette, material
from aurora_landmarks import add_text_fit, load_vietnamese_font, prism, sign_board
from build_aurora_kit import export_asset


# =============================================================================
# SHARED GEOMETRY HELPERS
# =============================================================================

def oval(rx, ry, z, angle):
    return rx * math.cos(angle), ry * math.sin(angle), z


def oval_strip(mesh, inner, outer, material_key, gap=None, segments=72, flip=False):
    """Build a welded elliptical strip along contiguous non-gapped runs (minimizes vertex count)."""
    runs = []
    current = []
    for i in range(segments):
        a = math.tau * i / segments
        b = math.tau * (i + 1) / segments
        if gap is not None and gap((a + b) / 2):
            if current:
                runs.append(current)
                current = []
        else:
            current.append(i)
    if current:
        runs.append(current)
    for run in runs:
        closed = (len(run) == segments)
        n_rings = segments if closed else len(run) + 1
        verts = []
        for k in range(n_rings):
            ang = math.tau * ((run[0] + k) % segments) / segments
            verts.append(oval(*inner, ang))
            verts.append(oval(*outer, ang))
        faces = []
        for k in range(len(run)):
            i0 = k * 2
            i1 = i0 + 1
            i2 = ((k + 1) % n_rings) * 2 + 1
            i3 = ((k + 1) % n_rings) * 2
            faces.append((i3, i2, i1, i0) if flip else (i0, i1, i2, i3))
        mesh.add(verts, faces, material_key)


def flat_arc(mesh, cx, cy, r_in, r_out, z, a0, a1, mat, segments=16):
    """Thin 3D raised arc band on horizontal plane z..z+0.022 (for FIFA penalty & corner arcs)."""
    z_top = z + 0.022
    for i in range(segments):
        t0 = a0 + (a1 - a0) * i / segments
        t1 = a0 + (a1 - a0) * (i + 1) / segments
        c0, s0 = math.cos(t0), math.sin(t0)
        c1, s1 = math.cos(t1), math.sin(t1)
        p0 = (cx + r_in * c0, cy + r_in * s0, z_top)
        p1 = (cx + r_out * c0, cy + r_out * s0, z_top)
        p2 = (cx + r_out * c1, cy + r_out * s1, z_top)
        p3 = (cx + r_in * c1, cy + r_in * s1, z_top)
        mesh.add([p0, p1, p2, p3], [(0, 1, 2, 3)], mat)


def flat_disc(mesh, cx, cy, radius, z, mat, segments=16):
    """Raised circular spot (penalty spot, center spot)."""
    pts = [(cx, cy, z)]
    pts.extend((cx + radius * math.cos(math.tau * i / segments),
                cy + radius * math.sin(math.tau * i / segments), z)
               for i in range(segments))
    faces = [(0, 1 + i, 1 + (i + 1) % segments) for i in range(segments)]
    mesh.add(pts, faces, mat)


def oriented_box(mesh, center, axis_u, axis_v, axis_w, size_u, size_v, size_w, mat):
    """Watertight 6-face oriented hexahedron enforcing right-handed outward normals."""
    c = Vector(center)
    u_dir = Vector(axis_u).normalized()
    v_dir = Vector(axis_v).normalized()
    w_dir = Vector(axis_w).normalized()
    if u_dir.cross(v_dir).dot(w_dir) < 0.0:
        u_dir = -u_dir
    u = u_dir * (size_u * 0.5)
    v = v_dir * (size_v * 0.5)
    w = w_dir * (size_w * 0.5)
    bottom = [
        tuple(c - u - v - w),
        tuple(c + u - v - w),
        tuple(c + u + v - w),
        tuple(c - u + v - w),
    ]
    top = [
        tuple(c - u - v + w),
        tuple(c + u - v + w),
        tuple(c + u + v + w),
        tuple(c - u + v + w),
    ]
    prism(mesh, bottom, top, mat)


def angle_diff(a, b):
    d = (a - b + math.pi) % math.tau - math.pi
    return abs(d)


# =============================================================================
# 1. WEST_STADIUM — SÂN VẬN ĐỘNG TÂY VỊNH (fits 211 x 164 m plinth, min_z = 0)
# =============================================================================

def _build_stadium_pitch_and_track(mesh):
    # Solid elliptical ground foundation deck at z = 0.00..0.12 (clean contact with Unity plinth)
    oval_strip(mesh, (0.01, 0.01, 0.00), (97.2, 75.2, 0.00), "cement", segments=64, flip=True)
    oval_strip(mesh, (0.01, 0.01, 0.12), (97.2, 75.2, 0.12), "track_apron", segments=64)
    oval_strip(mesh, (97.2, 75.2, 0.00), (97.2, 75.2, 0.14), "cement", segments=64, flip=True)

    # 8-lane Olympic red athletics track (rx 64.5..75.7, ry 43.0..54.2) at z = 0.18
    track_in_x, track_in_y = 64.5, 43.0
    track_out_x, track_out_y = 75.7, 54.2
    oval_strip(mesh, (track_in_x, track_in_y, 0.18), (track_out_x, track_out_y, 0.18), "track", segments=96)
    # Raised white inner & outer track kerbs
    oval_strip(mesh, (track_in_x - 0.25, track_in_y - 0.25, 0.12), (track_in_x, track_in_y, 0.24), "white", segments=96)
    oval_strip(mesh, (track_in_x - 0.25, track_in_y - 0.25, 0.24), (track_in_x + 0.04, track_in_y + 0.04, 0.24), "white", segments=96)
    # 7 crisp white interior lane lines (8 lanes @ 1.4m) + outer boundary line
    for lane in range(1, 8):
        lx = track_in_x + lane * 1.40
        ly = track_in_y + lane * 1.40
        oval_strip(mesh, (lx - 0.07, ly - 0.07, 0.21), (lx + 0.07, ly + 0.07, 0.21), "white", segments=96)
    oval_strip(mesh, (track_out_x - 0.18, track_out_y - 0.18, 0.21), (track_out_x, track_out_y, 0.21), "white", segments=96)

    # Start / finish strip along North (-Y) straight (near x = -18, across all 8 track lanes)
    for k in range(12):
        yy = -43.5 - k * 0.90
        mesh.box((-18.0, yy, 0.215), (0.65, 0.48, 0.025), "white" if k % 2 == 0 else "dark")
    mesh.box((-18.45, -48.6, 0.218), (0.14, 11.1, 0.024), "white")
    mesh.box((-17.55, -48.6, 0.218), (0.14, 11.1, 0.024), "white")

    # D-zone athletics field event details (West/East infield concrete aprons + long-jump pit)
    for side in (-1, 1):
        # Long-jump sand pit & runway tucked neatly outside goal line
        mesh.box((side * 59.8, -18.0, 0.175), (2.8, 12.0, 0.06), "sandstone")
        mesh.box((side * 59.8, -18.0, 0.195), (3.1, 12.3, 0.03), "white")
        # High-jump landing mat pad on opposite D-zone
        mesh.box((side * 59.5, 16.0, 0.42), (3.2, 5.2, 0.56), "stadium_teal", bevel=0.08)

    # Outer turf surround + manicured 14-stripe FIFA football pitch (105 x 68 m)
    mesh.box((0, 0, 0.20), (114.6, 75.4, 0.18), "turf_apron", bevel=0.06)
    mesh.box((0, 0, 0.28), (108.4, 71.0, 0.10), "stadium_turf", bevel=0.04)
    n_stripes = 14
    stripe_w = 105.0 / n_stripes  # 7.5m
    for i in range(n_stripes):
        sx = -52.5 + (i + 0.5) * stripe_w
        mat = "turf_light" if i % 2 == 0 else "stadium_turf"
        mesh.box((sx, 0, 0.338), (stripe_w - 0.02, 68.4, 0.020), mat)

    # Full FIFA Pitch Markings (z = 0.362 -> proud 0.024m above turf, zero z-fighting!)
    lz = 0.362
    lh = 0.022
    lw = 0.20
    # Touchlines & Goal lines & Halfway line
    for y in (-34.0, 34.0):
        mesh.box((0, y, lz), (105.2, lw, lh), "white")
    for x in (-52.5, 0.0, 52.5):
        mesh.box((x, 0, lz), (lw, 68.2, lh), "white")
    # Center circle (r = 9.15m) & Center spot
    flat_arc(mesh, 0.0, 0.0, 9.05, 9.25, lz - 0.008, 0.0, math.tau, "white", segments=64)
    flat_disc(mesh, 0.0, 0.0, 0.48, lz + 0.012, "white", segments=16)

    # Both Penalty Boxes (16.5m x 40.32m), 6-Yard Boxes (5.5m x 18.32m), Penalty Spots & Penalty Arcs
    for side in (-1, 1):
        for depth, half_w in ((16.5, 20.16), (5.5, 9.16)):
            mesh.box((side * (52.5 - depth), 0.0, lz), (lw, half_w * 2.0 + lw, lh), "white")
            for sign in (-1, 1):
                mesh.box((side * (52.5 - depth * 0.5), sign * half_w, lz), (depth, lw, lh), "white")
        # Penalty spot at 11.0m from goal line
        pen_x = side * (52.5 - 11.0)
        flat_disc(mesh, pen_x, 0.0, 0.36, lz + 0.012, "white", segments=14)
        # Penalty arc (radius 9.15m centered at pen_x, outside x = 52.5 - 16.5 -> cos(theta) = 5.5/9.15)
        half_ang = math.acos(5.5 / 9.15)
        base_ang = math.pi if side > 0 else 0.0
        flat_arc(mesh, pen_x, 0.0, 9.05, 9.25, lz - 0.008, base_ang - half_ang, base_ang + half_ang, "white", segments=20)

    # 4 Corner Arcs + 4 Corner Flags!
    for sx in (-1, 1):
        for sy in (-1, 1):
            cx, cy = sx * 52.5, sy * 34.0
            # Quarter arc pointing into the pitch
            if sx < 0 and sy < 0:
                a0, a1 = 0.0, math.pi * 0.5
            elif sx > 0 and sy < 0:
                a0, a1 = math.pi * 0.5, math.pi
            elif sx > 0 and sy > 0:
                a0, a1 = math.pi, math.pi * 1.5
            else:
                a0, a1 = math.pi * 1.5, math.tau
            flat_arc(mesh, cx, cy, 1.25, 1.45, lz - 0.008, a0, a1, "white", segments=10)
            # Corner flag pole & fluttering pennant
            mesh.tube((cx, cy, 0.34), (cx, cy, 2.05), 0.032, "white", 0.026, sides=8)
            mesh.ellipsoid((cx, cy, 2.08), (0.045, 0.045, 0.045), "gold_trim", 8, 5)
            fdir_x = -sx * 0.42
            fdir_y = -sy * 0.28
            mesh.polygon(
                [(cx, cy, 1.98), (cx + fdir_x, cy + fdir_y, 1.78), (cx, cy, 1.52)],
                "fabric_coral" if (sx * sy > 0) else "yellow",
                two_sided=True,
            )

    # 3D FIFA Goal Frames with Fine 3D Mesh Goal Nets (at x = +-52.5, y in [-3.66, +3.66])
    for side in (-1, 1):
        gx = side * 52.5
        bx = side * 54.85
        gz0 = 0.34
        gz_top = 2.78
        gy = 3.66
        # Main front goalposts & crossbar
        for y in (-gy, gy):
            mesh.tube((gx, y, gz0), (gx, y, gz_top), 0.085, "white", sides=10)
        mesh.tube((gx, -gy - 0.06, gz_top), (gx, gy + 0.06, gz_top), 0.085, "white", sides=10)
        # Rear stanchions, ground frame, and top depth supports
        for y in (-gy, gy):
            mesh.tube((gx, y, gz_top), (bx - side * 0.35, y, gz_top - 0.10), 0.050, "hardware", sides=8)
            mesh.tube((bx - side * 0.35, y, gz_top - 0.10), (bx, y, gz0 + 0.04), 0.050, "hardware", sides=8)
            mesh.tube((gx, y, gz0 + 0.04), (bx, y, gz0 + 0.04), 0.055, "hardware", sides=8)
            # Diagonal net tension pole behind goal
            mesh.tube((bx + side * 0.55, y, gz0), (bx - side * 0.25, y, gz_top + 0.18), 0.042, "dark", sides=6)
        mesh.tube((bx, -gy, gz0 + 0.04), (bx, gy, gz0 + 0.04), 0.055, "hardware", sides=8)
        mesh.tube((bx - side * 0.35, -gy, gz_top - 0.10), (bx - side * 0.35, gy, gz_top - 0.10), 0.045, "hardware", sides=8)

        # Fine 3D Mesh Goal Net cords (back net, roof net, left & right side cheek nets!)
        net_r = 0.016
        # Vertical back cords + horizontal back cords
        n_v = 13
        for k in range(1, n_v):
            ny = -gy + (2.0 * gy) * k / n_v
            mesh.tube((bx - side * 0.35, ny, gz_top - 0.10), (bx, ny, gz0 + 0.06), net_r, "net_white", sides=4, cap=False)
            # Roof net cord from crossbar to back top bar
            mesh.tube((gx, ny, gz_top), (bx - side * 0.35, ny, gz_top - 0.10), net_r, "net_white", sides=4, cap=False)
        n_h = 5
        for k in range(1, n_h):
            t = k / n_h
            nz = gz0 + 0.06 + (gz_top - 0.16 - gz0) * t
            nx = bx - side * 0.35 * t
            mesh.tube((nx, -gy, nz), (nx, gy, nz), net_r, "net_white", sides=4, cap=False)
        for k in range(1, 4):
            t = k / 4.0
            nx = gx + (bx - side * 0.35 - gx) * t
            nz = gz_top - 0.10 * t
            mesh.tube((nx, -gy, nz), (nx, gy, nz), net_r, "net_white", sides=4, cap=False)
        # Side net cords (both y = -gy and y = +gy)
        for y in (-gy, gy):
            for k in range(1, n_h):
                t = k / n_h
                nz = gz0 + 0.06 + (gz_top - 0.16 - gz0) * t
                nx_back = bx - side * 0.35 * t
                mesh.tube((gx, y, nz), (nx_back, y, nz), net_r, "net_white", sides=4, cap=False)
            for k in range(1, 5):
                t = k / 5.0
                nx_top = gx + (bx - side * 0.35 - gx) * t
                nx_bot = gx + (bx - gx) * t
                mesh.tube((nx_bot, y, gz0 + 0.06), (nx_top, y, gz_top - 0.10 * t), net_r, "net_white", sides=4, cap=False)

    # Sideline Team Dugouts / Shelters with Benches + 4th-Official Booth (on South +Y touchline, y = 37.6)
    for dx, accent in ((-13.5, "stadium_teal"), (13.5, "fabric_coral")):
        dy = 38.0
        dw = 12.6
        # Raised technical area mat
        mesh.box((dx, dy - 0.3, 0.30), (dw + 1.4, 3.6, 0.08), "cement", bevel=0.02)
        # Back & side structural frame + curved glass/polycarbonate shelter
        mesh.box((dx, dy + 1.15, 1.42), (dw, 0.12, 2.15), "glass_light")
        mesh.box((dx, dy + 1.22, 0.62), (dw + 0.12, 0.14, 0.52), "stadium_blue")
        mesh.box((dx, dy + 1.24, 2.38), (dw + 0.18, 0.18, 0.24), accent)
        # Curved arched canopy roof overhanging benches toward pitch (-Y)
        for seg in range(4):
            a0 = seg / 4.0
            a1 = (seg + 1) / 4.0
            y0 = dy + 1.20 - 2.35 * a0
            y1 = dy + 1.20 - 2.35 * a1
            z0 = 2.48 + 0.34 * math.sin(a0 * math.pi * 0.85)
            z1 = 2.48 + 0.34 * math.sin(a1 * math.pi * 0.85)
            prism(
                mesh,
                [(dx - dw * 0.5, y1, z1 - 0.07), (dx + dw * 0.5, y1, z1 - 0.07),
                 (dx + dw * 0.5, y0, z0 - 0.07), (dx - dw * 0.5, y0, z0 - 0.07)],
                [(dx - dw * 0.5, y1, z1), (dx + dw * 0.5, y1, z1),
                 (dx + dw * 0.5, y0, z0), (dx - dw * 0.5, y0, z0)],
                "skylight",
            )
        # Side end-frames & ribs
        for rx in (-dw * 0.5, -dw * 0.17, dw * 0.17, dw * 0.5):
            mesh.tube((dx + rx, dy + 1.18, 0.34), (dx + rx, dy + 1.18, 2.50), 0.055, "dark", sides=6)
            mesh.tube((dx + rx, dy + 1.18, 2.50), (dx + rx, dy - 1.12, 2.56), 0.050, "dark", sides=6)
        for side_end in (-1, 1):
            ex = dx + side_end * (dw * 0.5)
            mesh.box((ex, dy + 0.15, 1.38), (0.08, 2.05, 2.05), "glass_light")
        # Contoured individual team seats (8 seats per dugout)
        for k in range(8):
            sx = dx - 5.25 + k * 1.50
            mesh.box((sx, dy + 0.35, 0.56), (0.58, 0.52, 0.38), "dark")
            mesh.box((sx, dy + 0.32, 0.78), (0.64, 0.58, 0.12), accent, bevel=0.02)
            mesh.box((sx, dy + 0.62, 1.18), (0.62, 0.12, 0.72), accent, bevel=0.02)
    # Central 4th official & VAR technical desk
    mesh.box((0.0, 38.2, 1.05), (3.6, 1.6, 1.42), "stadium_blue", bevel=0.05)
    mesh.box((0.0, 37.35, 1.32), (2.4, 0.08, 0.72), "screen_dark")
    mesh.box((0.0, 37.30, 1.32), (2.0, 0.05, 0.52), "led_cyan")

    # Pitchside Digital LED Advertising Boards around all 4 touchlines
    ad_palette = ("led_cyan", "stadium_teal", "led_gold", "stadium_blue", "led_red", "stadium_teal")
    # North (-Y) continuous LED line (x in [-53, +53], y = -37.2)
    for i in range(18):
        bx = -50.2 + i * 5.90
        mesh.box((bx, -37.2, 0.76), (5.84, 0.24, 0.96), "dark", bevel=0.02)
        mesh.box((bx, -37.05, 0.78), (5.56, 0.06, 0.76), ad_palette[i % len(ad_palette)])
        # Rear angled steel support leg
        mesh.tube((bx, -37.32, 1.08), (bx, -37.95, 0.28), 0.04, "hardware", sides=5)
    # South (+Y) LED line (split cleanly around the two dugouts x in [-21, +21])
    for bx_start, count in ((-53.2, 5), (23.8, 5)):
        for i in range(count):
            bx = bx_start + 2.95 + i * 5.90
            mesh.box((bx, 37.2, 0.76), (5.84, 0.24, 0.96), "dark", bevel=0.02)
            mesh.box((bx, 37.05, 0.78), (5.56, 0.06, 0.76), ad_palette[(i + 2) % len(ad_palette)])
            mesh.tube((bx, 37.32, 1.08), (bx, 37.95, 0.28), 0.04, "hardware", sides=5)
    # West (+X) & East (-X) Goal-end LED boards (split cleanly behind goal nets!)
    for side in (-1, 1):
        lx = side * 56.8
        for i in range(11):
            by = -31.5 + i * 6.30
            if abs(by) < 5.2:
                continue
            mesh.box((lx, by, 0.76), (0.24, 6.22, 0.96), "dark", bevel=0.02)
            mesh.box((lx - side * 0.14, by, 0.78), (0.06, 5.94, 0.76), ad_palette[(i + (1 if side > 0 else 4)) % len(ad_palette)])
            mesh.tube((lx + side * 0.14, by, 1.08), (lx + side * 0.72, by, 0.28), 0.04, "hardware", sides=5)


def _build_stadium_bowl_and_scoreboards(mesh, font):
    # Gates centered on North (-pi/2) & South (+pi/2)
    def gate_gap(angle):
        return angle_diff(angle, math.pi * 0.5) < 0.145 or angle_diff(angle, math.pi * 1.5) < 0.145

    # 8 Vomitory tunnel portal angles carved cleanly into tiers 5..9
    vomitory_angles = [
        math.radians(32), math.radians(66), math.radians(114), math.radians(148),
        math.radians(212), math.radians(246), math.radians(294), math.radians(328),
    ]

    def vomitory_gap(angle):
        return any(angle_diff(angle, va) < 0.046 for va in vomitory_angles)

    # Inner trackside retaining wall (rx=75.8, ry=54.3, z=0.18..1.62) + glass & steel parapet
    oval_strip(mesh, (75.8, 54.3, 0.18), (75.8, 54.3, 1.56), "cement", gate_gap, segments=72)
    oval_strip(mesh, (75.8, 54.3, 1.56), (76.4, 54.9, 1.56), "limestone", gate_gap, segments=72)
    oval_strip(mesh, (75.96, 54.46, 1.56), (75.96, 54.46, 2.24), "glass_light", gate_gap, segments=72)
    oval_strip(mesh, (76.04, 54.54, 1.56), (76.04, 54.54, 2.24), "glass_light", gate_gap, segments=72, flip=True)
    oval_strip(mesh, (75.92, 54.42, 2.24), (76.08, 54.58, 2.34), "dark", gate_gap, segments=72)

    # 14 Stepped Seating Tiers with dynamic coastal color bands & contoured seat backrests!
    tier_mats = [
        "seat_navy", "seat_navy", "seat_teal", "seat_teal", "seat_navy",
        "seat_cream", "seat_coral", "seat_coral", "seat_cream",
        "seat_navy", "seat_teal", "seat_teal", "seat_navy", "seat_cream",
    ]
    for tier in range(14):
        rx = 76.4 + tier * 1.30
        ry = 54.9 + tier * 1.30
        z = 1.48 + tier * 0.68
        in_vom = 5 <= tier <= 8

        def tier_gap(angle, v=in_vom):
            return gate_gap(angle) or (v and vomitory_gap(angle))

        # Stepped concrete tread & riser
        oval_strip(mesh, (rx, ry, z), (rx + 1.30, ry + 1.30, z), "cement", tier_gap, segments=72)
        oval_strip(mesh, (rx + 1.30, ry + 1.30, z), (rx + 1.30, ry + 1.30, z + 0.68), "cement", tier_gap, segments=72)
        # Colored spectator seat row pan & raised contoured backrest strip!
        smat = tier_mats[tier]
        oval_strip(mesh, (rx + 0.18, ry + 0.18, z + 0.24), (rx + 0.88, ry + 0.88, z + 0.24), smat, tier_gap, segments=72)
        oval_strip(mesh, (rx + 0.88, ry + 0.88, z + 0.24), (rx + 0.94, ry + 0.94, z + 0.64), smat, tier_gap, segments=72)
        oval_strip(mesh, (rx + 0.18, ry + 0.18, z), (rx + 0.18, ry + 0.18, z + 0.24), "dark", tier_gap, segments=72)

    # 16 Radial Concrete Stairways / Aisles with Yellow Safety Nosings & Steel Handrails!
    aisle_angles = [math.tau * i / 16 for i in range(16)]
    for ang in aisle_angles:
        if gate_gap(ang) or vomitory_gap(ang):
            continue
        ca, sa = math.cos(ang), math.sin(ang)
        # Tangent vector along ellipse
        tx, ty = -85.0 * sa, 64.0 * ca
        tlen = math.hypot(tx, ty)
        tx, ty = tx / tlen, ty / tlen
        nx, ny = ty, -tx  # outward normal
        for tier in range(14):
            rx = 76.4 + (tier + 0.5) * 1.30
            ry = 54.9 + (tier + 0.5) * 1.30
            z = 1.48 + tier * 0.68
            cx, cy = rx * ca, ry * sa
            # Lower & upper half-steps with yellow safety edge
            oriented_box(mesh, (cx - nx * 0.30, cy - ny * 0.30, z + 0.16), (tx, ty, 0), (nx, ny, 0), (0, 0, 1),
                         1.55, 0.62, 0.32, "pavement")
            oriented_box(mesh, (cx - nx * 0.58, cy - ny * 0.58, z + 0.33), (tx, ty, 0), (nx, ny, 0), (0, 0, 1),
                         1.50, 0.08, 0.04, "yellow")
            oriented_box(mesh, (cx + nx * 0.32, cy + ny * 0.32, z + 0.49), (tx, ty, 0), (nx, ny, 0), (0, 0, 1),
                         1.55, 0.62, 0.34, "pavement")
            oriented_box(mesh, (cx + nx * 0.04, cy + ny * 0.04, z + 0.67), (tx, ty, 0), (nx, ny, 0), (0, 0, 1),
                         1.50, 0.08, 0.04, "yellow")
        # Continuous central brushed steel handrail & vertical posts up the stairway
        p_bot = oval(76.8, 55.3, 2.55, ang)
        p_top = oval(94.4, 72.9, 11.70, ang)
        mesh.tube(p_bot, p_top, 0.055, "alu_silver", sides=6)
        for st in (0, 4, 8, 12):
            sx, sy, sz = oval(76.8 + st * 1.30, 55.3 + st * 1.30, 1.70 + st * 0.68, ang)
            mesh.tube((sx, sy, sz), (sx, sy, sz + 0.92), 0.042, "dark", sides=6)

    # 8 Recessed Architectural Vomitory Tunnel Portals (tiers 5..8)
    for va in vomitory_angles:
        ca, sa = math.cos(va), math.sin(va)
        tx, ty = -85.0 * sa, 64.0 * ca
        tlen = math.hypot(tx, ty)
        tx, ty = tx / tlen, ty / tlen
        nx, ny = ty, -tx
        # Center of vomitory portal at mid-tier
        vx = (76.4 + 6.8 * 1.30) * ca
        vy = (54.9 + 6.8 * 1.30) * sa
        vz_floor = 1.48 + 5 * 0.68  # 4.88m
        vz_lintel = 1.48 + 9 * 0.68  # 7.60m
        # Dark tunnel interior backing box
        oriented_box(mesh, (vx + nx * 1.1, vy + ny * 1.1, (vz_floor + vz_lintel) * 0.5),
                     (tx, ty, 0), (nx, ny, 0), (0, 0, 1), 6.2, 4.4, 2.75, "recess")
        # Concrete floor entry ramp
        oriented_box(mesh, (vx, vy, vz_floor - 0.12), (tx, ty, 0), (nx, ny, 0), (0, 0, 1),
                     6.8, 5.2, 0.26, "pavement")
        # Left & right concrete portal wing walls + overhead lintel beam + teal header sign
        for side_w in (-1, 1):
            wx = vx + tx * (side_w * 3.25)
            wy = vy + ty * (side_w * 3.25)
            oriented_box(mesh, (wx, wy, (vz_floor + vz_lintel) * 0.5),
                         (tx, ty, 0), (nx, ny, 0), (0, 0, 1), 0.55, 5.2, 2.95, "limestone")
        oriented_box(mesh, (vx - nx * 0.3, vy - ny * 0.3, vz_lintel + 0.25),
                     (tx, ty, 0), (nx, ny, 0), (0, 0, 1), 7.1, 4.6, 0.52, "limestone")
        oriented_box(mesh, (vx - nx * 2.55, vy - ny * 2.55, vz_lintel + 0.25),
                     (tx, ty, 0), (nx, ny, 0), (0, 0, 1), 6.6, 0.14, 0.38, "stadium_teal")
        # Top edge safety railing above vomitory lintel
        oriented_box(mesh, (vx - nx * 2.35, vy - ny * 2.35, vz_lintel + 1.05),
                     (tx, ty, 0), (nx, ny, 0), (0, 0, 1), 6.6, 0.10, 0.08, "dark")

    # Upper Concourse Ring + Glass VIP Skyboxes & Press Gallery (z = 11.0..14.4m, facing INWARD toward pitch!)
    oval_strip(mesh, (94.6, 73.1, 11.00), (96.0, 74.5, 11.00), "pavement", gate_gap, segments=72)
    # Recessed VIP skybox glazed wall facing inward toward pitch (z0 < z1, flip=False => INWARD!)
    oval_strip(mesh, (95.4, 73.9, 11.00), (95.4, 73.9, 11.95), "limestone", gate_gap, segments=72, flip=False)
    oval_strip(mesh, (95.45, 73.95, 11.95), (95.45, 73.95, 13.90), "glass_dark", gate_gap, segments=72, flip=False)
    # Warm interior ceiling glow band inside VIP skyboxes (visible from bowl & aerial!)
    oval_strip(mesh, (95.35, 73.85, 13.72), (95.35, 73.85, 13.94), "lamp", gate_gap, segments=72, flip=False)
    oval_strip(mesh, (95.0, 73.5, 14.05), (96.2, 74.7, 14.05), "stadium_blue", gate_gap, segments=72)
    oval_strip(mesh, (95.0, 73.5, 13.90), (95.0, 73.5, 14.32), "stadium_teal", gate_gap, segments=72, flip=False)
    # Vertical aluminum mullions around VIP skybox glass
    for i in range(64):
        ang = math.tau * i / 64
        if gate_gap(ang):
            continue
        p0 = oval(95.32, 73.82, 11.90, ang)
        p1 = oval(95.32, 73.82, 13.95, ang)
        mesh.tube(p0, p1, 0.085, "alu_silver", sides=6)

    # Press & Broadcast Cantilevered Skybox Suite along South-West/South-East upper flank
    for side_p in (-1, 1):
        px = side_p * 26.0
        py = 69.5
        mesh.box((px, py, 12.6), (18.0, 3.6, 2.8), "stadium_blue", bevel=0.14)
        mesh.box((px, py - 1.82, 12.75), (16.8, 0.14, 1.72), "glass")
        mesh.box((px, py - 1.88, 13.72), (17.2, 0.18, 0.24), "gold_trim")
        mesh.box((px, py - 1.86, 11.75), (16.4, 0.12, 0.20), "lamp")

    # 2 LARGE ROOF-MOUNTED JUMBOTRON SCOREBOARDS (at West +X and East -X ends!)
    for side in (-1, 1):
        jx = side * 83.2
        jz = 16.0
        jw = 19.6   # along Y
        jh = 5.6    # along Z
        jd = 1.35   # along X
        in_dir = -side  # faces toward center pitch (0, 0)
        # Main dark steel structural scoreboard box
        mesh.box((jx, 0.0, jz), (jd, jw, jh), "dark", bevel=0.18)
        # Architectural teal & gold trim bezel on front & back
        mesh.box((jx + in_dir * (jd * 0.5 + 0.04), 0.0, jz + jh * 0.5 - 0.18), (0.14, jw - 0.2, 0.34), "stadium_teal")
        mesh.box((jx + in_dir * (jd * 0.5 + 0.04), 0.0, jz - jh * 0.5 + 0.18), (0.14, jw - 0.2, 0.34), "gold_trim")
        # Rear decorative brand panel (visible from outside/overpass)
        mesh.box((jx - in_dir * (jd * 0.5 + 0.04), 0.0, jz), (0.10, jw - 0.8, jh - 0.8), "stadium_blue")
        mesh.box((jx - in_dir * (jd * 0.5 + 0.09), 0.0, jz), (0.06, jw - 2.4, 0.55), "stadium_teal")
        # Twin heavy steel hanger truss columns up into cantilevered roof
        for hy in (-6.8, 6.8):
            mesh.tube((jx, hy, jz + jh * 0.45), (jx + side * 2.2, hy, 19.4), 0.26, "dark", 0.22, sides=8)
            mesh.tube((jx, hy, jz - jh * 0.45), (jx + side * 6.8, hy, 14.5), 0.18, "hardware", sides=6)
        # Glowing Jumbotron LED Display Face (facing center pitch!)
        fx = jx + in_dir * (jd * 0.5 + 0.05)
        mesh.box((fx, 0.0, jz), (0.08, jw - 1.1, jh - 1.1), "screen_dark")
        # Top header bar (cyan glow)
        px_front = fx + in_dir * 0.06
        mesh.box((px_front, 0.0, jz + 1.68), (0.06, 16.4, 0.56), "led_cyan")
        # Left & Right team color badge blocks + glowing gold score numerals ("2 - 1" mosaic)
        mesh.box((px_front, -5.6, jz + 0.15), (0.06, 4.8, 1.85), "stadium_teal")
        mesh.box((px_front, 5.6, jz + 0.15), (0.06, 4.8, 1.85), "led_red")
        # Bright glowing center scoreboard readout digits + divider
        mesh.box((px_front + in_dir * 0.03, -1.8, jz + 0.20), (0.06, 1.55, 1.90), "led_gold")
        mesh.box((px_front + in_dir * 0.03, 0.0, jz + 0.20), (0.06, 0.55, 0.34), "lamp")
        mesh.box((px_front + in_dir * 0.03, 1.8, jz + 0.20), (0.06, 1.55, 1.90), "led_gold")
        # Bottom live match ticker & time bar
        mesh.box((px_front, 0.0, jz - 1.58), (0.06, 15.8, 0.46), "lamp")
        # Perimeter LED flood rim lights along scoreboard top
        for ly in (-7.2, -3.6, 0.0, 3.6, 7.2):
            mesh.box((jx + in_dir * 0.62, ly, jz + jh * 0.5 + 0.24), (0.42, 0.95, 0.28), "lamp")


def _build_stadium_facade_roof_and_gates(mesh, font):
    def gate_gap(angle):
        return angle_diff(angle, math.pi * 0.5) < 0.145 or angle_diff(angle, math.pi * 1.5) < 0.145

    # 2-Level Sculpted Architectural Exterior Facade (rx = 95.8, ry = 74.3, z = 0..14.6m)
    # Note: for vertical walls with z0 < z1, flip=True makes normals point OUTWARD toward street/plaza!
    # Ground plinth & Level 1 recessed glass concourse (z = 0..5.4m)
    oval_strip(mesh, (96.0, 74.5, 0.0), (96.0, 74.5, 1.65), "cement", gate_gap, segments=72, flip=True)
    oval_strip(mesh, (95.7, 74.2, 1.65), (95.7, 74.2, 5.35), "glass_dark", gate_gap, segments=72, flip=True)
    # Mid-level sculptural limestone & teal concourse belt (z = 5.35..7.35m)
    oval_strip(mesh, (96.35, 74.85, 5.35), (96.35, 74.85, 7.35), "limestone", gate_gap, segments=72, flip=True)
    oval_strip(mesh, (95.7, 74.2, 5.35), (96.35, 74.85, 5.35), "limestone", gate_gap, segments=72, flip=True)
    oval_strip(mesh, (95.7, 74.2, 7.35), (96.35, 74.85, 7.35), "limestone", gate_gap, segments=72)
    oval_strip(mesh, (96.48, 74.98, 6.08), (96.48, 74.98, 6.62), "stadium_teal", gate_gap, segments=72, flip=True)
    # Subtle warm architectural linear accent light beneath upper belt
    oval_strip(mesh, (96.38, 74.88, 5.36), (96.38, 74.88, 5.54), "lamp", gate_gap, segments=72, flip=True)
    # Level 2 recessed glass concourse windows (z = 7.35..11.20m)
    oval_strip(mesh, (95.75, 74.25, 7.35), (95.75, 74.25, 11.20), "glass", gate_gap, segments=72, flip=True)
    # Upper perforated/louvered teal-blue cladding band (z = 11.20..14.60m)
    oval_strip(mesh, (96.5, 75.0, 11.20), (96.5, 75.0, 14.55), "cladding_rib", gate_gap, segments=72, flip=True)
    oval_strip(mesh, (96.65, 75.15, 12.10), (96.65, 75.15, 12.60), "stadium_teal", segments=72, flip=True)
    oval_strip(mesh, (96.65, 75.15, 13.45), (96.65, 75.15, 13.95), "stadium_teal", segments=72, flip=True)
    oval_strip(mesh, (95.75, 74.25, 11.20), (96.5, 75.0, 11.20), "hardware", gate_gap, segments=72, flip=True)

    # Rhythmic Exterior Exoskeleton Diagrid / V-Ribs + Facade Louvers (48 bays around full ellipse!)
    n_ribs = 48
    for i in range(n_ribs):
        a0 = math.tau * i / n_ribs
        a1 = math.tau * (i + 1) / n_ribs
        am = 0.5 * (a0 + a1)
        if not gate_gap(a0):
            # Primary tapered limestone vertical buttress pier (starts cleanly above z=0.15 inside collar)
            mesh.tube(oval(96.7, 75.2, 0.18, a0), oval(98.8, 76.9, 15.1, a0), 0.62, "limestone", end_radius=0.40, sides=6)
            # Vertical base pedestal collar strictly grounded at z=0.00
            mesh.tube(oval(96.7, 75.2, 0.00, a0), oval(96.7, 75.2, 1.70, a0), 0.78, "cement", end_radius=0.68, sides=6)
            # Sculpted exterior teal-blue vertical cladding fin proud of glass
            mesh.tube(oval(97.05, 75.55, 1.6, a0), oval(98.95, 77.10, 14.9, a0), 0.22, "stadium_blue", end_radius=0.18, sides=5)
        # Rhythmic diagonal architectural diagrid cross-braces between piers!
        if not gate_gap(a0) and not gate_gap(a1):
            if i % 2 == 0:
                mesh.tube(oval(96.55, 75.05, 1.7, a0), oval(97.7, 76.0, 11.2, a1), 0.16, "alu_silver", sides=5)
                mesh.tube(oval(97.7, 76.0, 11.2, a0), oval(98.6, 76.7, 14.9, a1), 0.14, "stadium_teal", sides=5)
            else:
                mesh.tube(oval(96.55, 75.05, 1.7, a1), oval(97.7, 76.0, 11.2, a0), 0.16, "alu_silver", sides=5)
                mesh.tube(oval(97.7, 76.0, 11.2, a1), oval(98.6, 76.7, 14.9, a0), 0.14, "stadium_teal", sides=5)
            # Mid-bay slender anodized aluminum window mullion & upper louver fin
            mesh.tube(oval(95.95, 74.45, 1.65, am), oval(95.95, 74.45, 11.20, am), 0.11, "alu_silver", sides=4)
            mesh.tube(oval(96.85, 75.35, 11.30, am), oval(96.85, 75.35, 14.45, am), 0.10, "alu_silver", sides=4)

    # CANTILEVERED STRUCTURAL STEEL TRUSS ROOF + TRANSLUCENT SKYLIGHT RING + SCULPTED FASCIA!
    # Outer metallic roof deck (rx 88.0..101.8, ry 67.4..78.6, rising gracefully from 15.8 -> 19.5m)
    oval_strip(mesh, (88.0, 67.4, 19.50), (101.8, 78.6, 15.85), "roof_silver", segments=72)
    oval_strip(mesh, (88.0, 67.4, 18.70), (101.8, 78.6, 15.05), "hardware", segments=72, flip=True)
    # Inner translucent polycarbonate skylight ring (rx 81.2..88.0, ry 62.0..67.4, z 19.5..20.35m)
    oval_strip(mesh, (81.2, 62.0, 20.30), (88.0, 67.4, 19.50), "skylight", segments=72)
    oval_strip(mesh, (81.2, 62.0, 19.95), (88.0, 67.4, 19.15), "skylight", segments=72, flip=True)
    # Inner tension ring fascia (non-coplanar inner & outer faces) & outer aero sculpted fascia
    oval_strip(mesh, (81.16, 61.96, 19.70), (81.16, 61.96, 20.42), "stadium_teal", segments=72, flip=False)
    oval_strip(mesh, (81.26, 62.06, 19.70), (81.26, 62.06, 20.42), "stadium_teal", segments=72, flip=True)
    oval_strip(mesh, (101.8, 78.6, 15.85), (101.8, 78.6, 14.78), "stadium_blue", segments=72)
    oval_strip(mesh, (101.95, 78.75, 15.52), (101.95, 78.75, 15.16), "stadium_teal", segments=72)
    # Inner skylight under-ring continuous warm LED strip ("lamp" so stadium bowl glows at night!)
    oval_strip(mesh, (87.8, 67.2, 18.62), (88.3, 67.6, 18.62), "lamp", segments=72, flip=True)

    # 48 Exposed Radial Steel Roof Trusses (top chord + bottom chord + structural web struts) & concentric purlins!
    for i in range(n_ribs):
        ang = math.tau * i / n_ribs
        # Standing-seam roof ridge rib on top
        mesh.tube(oval(81.2, 62.0, 20.45, ang), oval(101.7, 78.5, 15.96, ang), 0.16, "warm_white", sides=5)
        # Main underside structural truss bottom chord (every rib) + web diagonals (every 2nd rib)
        p_out_top = Vector(oval(100.6, 77.7, 15.40, ang))
        p_in_top = Vector(oval(81.4, 62.2, 20.15, ang))
        p_out_bot = Vector(oval(98.5, 76.6, 14.15, ang))
        p_in_bot = Vector(oval(81.6, 62.4, 19.25, ang))
        mesh.tube(p_out_bot, p_in_bot, 0.24 if i % 2 == 0 else 0.14, "stadium_blue", 0.16 if i % 2 == 0 else 0.10, sides=5)
        if i % 2 == 0:
            for k in range(3):
                t0, t1 = k / 3.0, (k + 1) / 3.0
                a = p_out_bot.lerp(p_in_bot, t0)
                b = p_out_top.lerp(p_in_top, t1)
                c = p_out_bot.lerp(p_in_bot, t1)
                mesh.tube(a, b, 0.085, "alu_silver", sides=4)
                mesh.tube(b, c, 0.085, "alu_silver", sides=4)
    # Concentric underside steel tension purlin rings
    for rx, ry, rz in ((82.0, 62.7, 19.30), (88.4, 67.7, 18.10), (94.8, 73.0, 16.40)):
        for i in range(48):
            a0 = math.tau * i / 48
            a1 = math.tau * (i + 1) / 48
            mesh.tube(oval(rx, ry, rz, a0), oval(rx, ry, rz, a1), 0.14, "dark", sides=5)

    # GRAND NORTH (-Y) & SOUTH (+Y) ENTRANCE COLONNADES WITH TICKET BOOTHS, TURNSTILES & 3D SIGNAGE!
    for side in (-1, 1):
        # Portal sits cleanly within y in [+-72.8, +-78.8] (strictly inside +-82m plinth!)
        y_wall = side * 73.2
        y_col = side * 77.6
        out_s = side  # -1 for North (-Y), +1 for South (+Y)
        # Wide stepped granite entry threshold (z = 0.0..0.42m)
        for st in range(3):
            mesh.box((0.0, side * (75.8 + st * 0.85), 0.07 + st * 0.11), (38.0 - st * 1.4, 3.6, 0.14), "sandstone", bevel=0.02)
        # 6 Monumental tapered colonnade piers
        for cx in (-16.8, -11.4, -5.8, 5.8, 11.4, 16.8):
            mesh.box((cx, y_col, 0.48), (1.72, 1.72, 0.96), "cement", bevel=0.06)
            mesh.tube((cx, y_col, 0.90), (cx, y_col, 8.60), 0.62, "limestone", end_radius=0.48, sides=8)
            mesh.box((cx, y_col, 8.55), (1.35, 1.35, 0.42), "stadium_teal", bevel=0.05)
        # Grand cantilevered portal canopy & illuminated soffit
        mesh.box((0.0, side * 75.4, 9.65), (39.6, 6.8, 2.35), "stadium_blue", bevel=0.22)
        mesh.box((0.0, side * 75.4, 10.95), (40.2, 7.1, 0.42), "stadium_teal", bevel=0.10)
        mesh.box((0.0, side * 75.4, 8.42), (38.8, 6.2, 0.22), "roof_silver")
        # Glowing soffit light strips under portal canopy
        for lx in (-13.5, -4.5, 4.5, 13.5):
            mesh.box((lx, side * 76.2, 8.28), (6.4, 0.48, 0.08), "lamp")
        # Ticket Booth Kiosks (flanking left & right bays) + 6 Stainless Turnstile Gates in central concourse!
        for tx in (-14.1, 14.1):
            mesh.box((tx, side * 74.1, 1.85), (4.6, 2.8, 3.20), "limestone", bevel=0.08)
            mesh.box((tx, side * 75.54, 2.05), (3.4, 0.12, 1.45), "glass_dark")
            mesh.box((tx, side * 75.66, 1.25), (3.8, 0.36, 0.14), "wood", bevel=0.02)
            mesh.box((tx, side * 75.60, 3.15), (4.2, 0.22, 0.42), "stadium_teal")
            mesh.box((tx, side * 75.64, 2.84), (3.2, 0.08, 0.10), "lamp")
        # 6 Turnstile barrier housings across central entrance opening (x in [-8.4, +8.4])
        for k in range(7):
            gx = -8.4 + k * 2.80
            mesh.box((gx, side * 74.3, 0.72), (0.34, 1.65, 1.05), "alu_silver", bevel=0.04)
            mesh.box((gx, side * 74.3, 1.28), (0.38, 1.45, 0.08), "stadium_teal")
            if k < 6:
                # Tripod turnstile barrier arms
                mx = gx + 1.40
                mesh.tube((gx + 0.18, side * 74.3, 0.92), (mx - 0.12, side * 74.3, 0.92), 0.032, "hardware", sides=6)
                mesh.tube((gx + 2.62, side * 74.3, 0.92), (mx + 0.12, side * 74.3, 0.92), 0.032, "hardware", sides=6)
        # Rear glazed portal lobby doors behind turnstiles
        mesh.box((0.0, side * 72.5, 2.60), (22.0, 0.35, 4.60), "recess")
        mesh.box((0.0, side * 72.7, 2.45), (21.2, 0.12, 4.20), "glass_dark")
        for mx in range(-10, 11, 2):
            mesh.box((mx, side * 72.8, 2.45), (0.12, 0.16, 4.25), "alu_silver")
        # Crisp 3D Vietnamese Signage: "SÂN VẬN ĐỘNG TÂY VỊNH"
        y_face = side * 78.88
        mesh.box((0.0, side * 78.82, 10.62), (37.2, 0.10, 0.12), "gold_trim")
        mesh.box((0.0, side * 78.82, 8.70), (37.2, 0.10, 0.12), "gold_trim")
        add_text_fit(
            mesh, "SÂN VẬN ĐỘNG TÂY VỊNH",
            0.0, y_face + out_s * 0.08, 9.66,
            max_w=34.5, max_h=1.75, size=2.3,
            mat="white", typeface=font, facing_back=(side > 0),
        )


def _build_stadium_floodlight_towers(mesh):
    """4 Tall Tapered Steel Lattice Truss Floodlight Towers with catwalks, ladders, and dense 'lamp' LED banks."""
    for sx in (-1, 1):
        for sy in (-1, 1):
            bx, by = sx * 84.0, sy * 62.0
            tx, ty = sx * 80.2, sy * 58.6
            z_base = 1.60
            z_top = 35.80

            # Heavy chamfered concrete foundation pedestal (z = 0.00..1.60)
            mesh.box((bx, by, 0.45), (5.6, 5.6, 0.90), "cement", bevel=0.18)
            mesh.box((bx, by, 1.25), (4.6, 4.6, 0.72), "sandstone", bevel=0.12)

            # Frame aligned pointing inward toward pitch center (0, 0)
            to_center = Vector((-tx, -ty, 0.0)).normalized()
            side_vec = Vector((-to_center.y, to_center.x, 0.0)).normalized()

            def corner_pos(t, du, dv):
                cx = bx + (tx - bx) * t
                cy = by + (ty - by) * t
                cz = z_base + (z_top - z_base) * t
                half = 1.75 * (1.0 - 0.52 * t)  # tapers smoothly from 3.5m base to 1.68m crown
                p = Vector((cx, cy, cz)) + side_vec * (du * half) + to_center * (dv * half)
                return tuple(p)

            # 4 Main tapered steel corner chords
            for du in (-1, 1):
                for dv in (-1, 1):
                    mesh.tube(corner_pos(0.0, du, dv), corner_pos(1.0, du, dv), 0.24, "dark", 0.14, sides=8)

            # 9 Lattice truss bays with horizontal collars & X-diagonal bracing on all 4 faces
            n_bays = 9
            corners = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
            for b in range(n_bays + 1):
                t = b / n_bays
                pts = [corner_pos(t, du, dv) for du, dv in corners]
                for k in range(4):
                    mesh.tube(pts[k], pts[(k + 1) % 4], 0.10, "dark", sides=6)
                if b < n_bays:
                    tn = (b + 1) / n_bays
                    pts_n = [corner_pos(tn, du, dv) for du, dv in corners]
                    for k in range(4):
                        kn = (k + 1) % 4
                        mesh.tube(pts[k], pts_n[kn], 0.068, "hardware", sides=5)
                        mesh.tube(pts[kn], pts_n[k], 0.068, "hardware", sides=5)

            # Rear vertical service ladder with safety hoops up the back face (dv = -1)
            for l_off in (-0.28, 0.28):
                a = Vector(corner_pos(0.0, 0.0, -1.0)) + side_vec * l_off - to_center * 0.22
                b = Vector(corner_pos(0.95, 0.0, -1.0)) + side_vec * l_off - to_center * 0.22
                mesh.tube(a, b, 0.036, "alu_silver", sides=5)
            for r_i in range(28):
                tr = 0.04 + 0.90 * r_i / 28.0
                mid = Vector(corner_pos(tr, 0.0, -1.0)) - to_center * 0.22
                mesh.tube(mid - side_vec * 0.28, mid + side_vec * 0.28, 0.026, "alu_silver", sides=4)

            # 2 Service Catwalk Platforms with safety railings (at t = 0.56 and t = 0.93)
            for ct, cw, cd in ((0.56, 3.6, 3.6), (0.93, 9.6, 3.2)):
                c_mid = Vector(corner_pos(ct, 0.0, 0.0))
                oriented_box(mesh, c_mid, side_vec, to_center, (0, 0, 1), cw, cd, 0.18, "hardware")
                # Perimeter safety guardrail bars
                for edge_v in (-1, 1):
                    r_pos = c_mid + to_center * (edge_v * (cd * 0.48)) + Vector((0, 0, 1.05))
                    mesh.tube(r_pos - side_vec * (cw * 0.48), r_pos + side_vec * (cw * 0.48), 0.045, "dark", sides=5)
                for edge_u in (-1, 1):
                    r_pos = c_mid + side_vec * (edge_u * (cw * 0.48)) + Vector((0, 0, 1.05))
                    mesh.tube(r_pos - to_center * (cd * 0.48), r_pos + to_center * (cd * 0.48), 0.045, "dark", sides=5)

            # Dense Multi-Module LED Floodlight Head (pitched 26 degrees downward toward pitch!)
            pitch_rad = math.radians(26.0)
            head_fwd = (to_center * math.cos(pitch_rad) - Vector((0, 0, math.sin(pitch_rad)))).normalized()
            head_up = side_vec.cross(head_fwd).normalized()
            head_center = Vector((tx, ty, z_top + 1.65)) + to_center * 0.75

            # Main structural floodlight rack frame & rear louver shroud
            oriented_box(mesh, head_center - head_fwd * 0.32, side_vec, head_fwd, head_up, 10.6, 0.55, 4.9, "dark")
            oriented_box(mesh, head_center - head_fwd * 0.62, side_vec, head_fwd, head_up, 9.8, 0.22, 4.2, "stadium_blue")
            # Top & bottom aerodynamic visors
            oriented_box(mesh, head_center + head_up * 2.52 + head_fwd * 0.25, side_vec, head_fwd, head_up, 10.8, 1.15, 0.14, "stadium_teal")
            oriented_box(mesh, head_center - head_up * 2.52 + head_fwd * 0.12, side_vec, head_fwd, head_up, 10.8, 0.72, 0.14, "dark")

            # 3 rows x 6 cols = 18 bright emissive "lamp" LED floodlight modules!
            for row in range(3):
                ru = (row - 1) * 1.45
                for col in range(6):
                    cu = (col - 2.5) * 1.62
                    m_pos = head_center + side_vec * cu + head_up * ru + head_fwd * 0.04
                    oriented_box(mesh, m_pos, side_vec, head_fwd, head_up, 1.38, 0.26, 1.14, "hardware")
                    oriented_box(mesh, m_pos + head_fwd * 0.14, side_vec, head_fwd, head_up, 1.22, 0.10, 0.98, "lamp")
            # Aviation red warning beacon at top of tower
            beacon_top = Vector((tx, ty, z_top + 4.85))
            mesh.tube((tx, ty, z_top + 3.60), beacon_top, 0.075, "alu_silver", 0.035, sides=6)
            mesh.ellipsoid(beacon_top, (0.18, 0.18, 0.16), "reflect_red", 8, 5)


def stadium(mesh):
    font = load_vietnamese_font()
    _build_stadium_pitch_and_track(mesh)
    _build_stadium_bowl_and_scoreboards(mesh, font)
    _build_stadium_facade_roof_and_gates(mesh, font)
    _build_stadium_floodlight_towers(mesh)


# =============================================================================
# 2. WEST_SPORTS_ARENA — NHÀ THI ĐẤU TÂY VỊNH (fits 109 x 77 m plinth, min_z=0)
# =============================================================================

def arena(mesh):
    font = load_vietnamese_font()
    # Ground podium strictly within 103.4 x 70.0 m (comfortably on 109 x 77 m plinth)
    mesh.box((0, 0, 0.55), (103.4, 69.6, 1.10), "cement", bevel=0.32)
    mesh.box((0, 0, 1.14), (102.2, 68.4, 0.12), "sandstone", bevel=0.04)

    # Grand wide entry staircases on North (-Y) & South (+Y)
    for side in (-1, 1):
        for st in range(5):
            y_st = side * (34.4 + st * 0.36)
            z_st = 0.11 + (4 - st) * 0.22
            mesh.box((0.0, y_st, z_st), (34.0 + st * 0.6, 0.44, 0.22), "sandstone" if st % 2 == 0 else "pavement")

    # Recessed Blue-Glass Atrium Curtain Wall Core (96.0 x 60.0 m, z = 1.2..14.6m)
    mesh.box((0, 0, 7.85), (96.0, 59.6, 13.30), "glass_dark", bevel=0.45)
    # Interior warm atrium soffit glow bands visible along the upper window perimeter
    for side in (-1, 1):
        mesh.box((0, side * 29.85, 12.85), (92.0, 0.12, 0.42), "lamp")
        mesh.box((0, side * 29.85, 5.10), (94.0, 0.28, 0.56), "stadium_blue")
        mesh.box((0, side * 29.85, 9.65), (94.0, 0.26, 0.44), "stadium_blue")
        # Crisp reflective blue glass bays proud of dark shadow backing
        for bx in range(-44, 45, 4):
            mesh.box((bx, side * 29.84, 7.40), (3.45, 0.08, 4.05), "glass")
            mesh.box((bx, side * 29.84, 11.40), (3.45, 0.08, 2.75), "glass_light")
            mesh.box((bx, side * 29.84, 3.05), (3.45, 0.08, 3.55), "glass_dark")
        # Fine anodized aluminum vertical curtain-wall mullions
        for mx in range(-46, 47, 2):
            mesh.box((mx, side * 29.94, 7.90), (0.14, 0.26, 13.20), "alu_silver")

    # East (-X) & West (+X) Glazed End Curtain Walls with aluminum mullions
    for sx in (-1, 1):
        x_w = sx * 48.05
        mesh.box((x_w, 0, 5.10), (0.28, 57.6, 0.56), "stadium_blue")
        mesh.box((x_w, 0, 9.65), (0.26, 57.6, 0.44), "stadium_blue")
        for by in range(-26, 27, 4):
            mesh.box((x_w, by, 7.40), (0.08, 3.45, 4.05), "glass")
            mesh.box((x_w, by, 11.40), (0.08, 3.45, 2.75), "glass_light")
        for my in range(-28, 29, 2):
            mesh.box((x_w + sx * 0.08, my, 7.90), (0.26, 0.14, 13.20), "alu_silver")

    # Perimeter Structural Limestone Columns & Exterior Architectural Sun-Shading Fins!
    rib_xs = [-48.0 + i * 9.6 for i in range(11)]  # 11 main structural bays matching roof arches!
    for rx in rib_xs:
        for side in (-1, 1):
            # Sculpted architectural column + chamfered pedestal base
            mesh.box((rx, side * 31.35, 1.75), (1.85, 2.20, 1.35), "cement", bevel=0.08)
            mesh.box((rx, side * 31.35, 8.25), (1.32, 1.85, 13.60), "limestone", bevel=0.14)
            mesh.box((rx, side * 32.28, 8.25), (0.38, 0.24, 13.10), "stadium_teal")
    # Vertical angled architectural brise-soleil sun-shading fins between structural columns (z = 6.0..13.4m)
    for b_i in range(len(rib_xs) - 1):
        x0, x1 = rib_xs[b_i], rib_xs[b_i + 1]
        for k in range(1, 5):
            fx = x0 + (x1 - x0) * k / 5.0
            for side in (-1, 1):
                mesh.box((fx, side * 30.85, 9.65), (0.20, 1.12, 7.40), "alu_silver" if k % 2 else "stadium_blue")
                # Horizontal tie bars linking sun-shading fins
        xm = 0.5 * (x0 + x1)
        for side in (-1, 1):
            for fz in (6.10, 9.65, 13.20):
                mesh.box((xm, side * 31.10, fz), (8.2, 0.22, 0.18), "hardware")

    # End-wall monumental vertical columns (x = +-49.2)
    for sx in (-1, 1):
        for cy in (-26.0, -17.4, -8.7, 0.0, 8.7, 17.4, 26.0):
            mesh.box((sx * 49.2, cy, 7.95), (1.45, 1.15, 13.60), "limestone", bevel=0.12)
            mesh.box((sx * 49.95, cy, 7.95), (0.20, 0.34, 13.10), "stadium_teal")

    # SCULPTED BARREL-VAULT ROOF + CLERESTORY SKYLIGHT BAND + 11 ARCHED STEEL TRUSS RIBS!
    eave_z = 14.80
    arch_rise = 9.40
    roof_half_y = 33.2
    roof_half_x = 51.8

    def vault_pt(angle, x, rise_add=0.0, rad_add=0.0):
        return (
            x,
            math.cos(angle) * (roof_half_y + rad_add),
            eave_z + rise_add + math.sin(angle) * (arch_rise + rad_add),
        )

    n_seg = 32
    for i in range(n_seg):
        a0 = math.pi * i / n_seg
        a1 = math.pi * (i + 1) / n_seg
        # Central clerestory skylight band across the top crown (segments 13..18)!
        if 13 <= i <= 18:
            rmat = "skylight"
        elif i in (0, 1, 12, 19, 30, 31):
            rmat = "stadium_teal"
        else:
            rmat = "roof_silver"
        # Outer roof shell + underside soffit thickness
        top_quad = [vault_pt(a0, -roof_half_x), vault_pt(a0, roof_half_x),
                    vault_pt(a1, roof_half_x), vault_pt(a1, -roof_half_x)]
        bot_quad = [vault_pt(a0, -roof_half_x, -0.55, -0.35), vault_pt(a0, roof_half_x, -0.55, -0.35),
                    vault_pt(a1, roof_half_x, -0.55, -0.35), vault_pt(a1, -roof_half_x, -0.55, -0.35)]
        mesh.add(top_quad, [(0, 3, 2, 1)], rmat)
        mesh.add(bot_quad, [(0, 1, 2, 3)], "hardware")
        # Longitudinal roof standing seams
        if i % 2 == 0:
            mesh.tube(vault_pt(a0, -roof_half_x, 0.14), vault_pt(a0, roof_half_x, 0.14), 0.11, "warm_white", sides=5)

        # End-gable glazed curtain walls at x = +-49.5m
        for sx in (-1, 1):
            gx = sx * 49.5
            p_base = (gx, 0.0, eave_z - 0.15)
            p_a = vault_pt(a0, gx, -0.15, -0.45)
            p_b = vault_pt(a1, gx, -0.15, -0.45)
            mesh.add([p_base, p_a, p_b], [(0, 1, 2) if sx > 0 else (0, 2, 1)], "glass" if i % 2 else "glass_light")
            # Curved arch fascia rim at gable ends
            mesh.tube(vault_pt(a0, sx * roof_half_x, 0.06), vault_pt(a1, sx * roof_half_x, 0.06), 0.34, "stadium_blue", sides=6)

    # Radial fan mullions on both glazed end gables
    for sx in (-1, 1):
        gx = sx * 49.65
        for k in range(1, 12):
            ang = math.pi * k / 12
            p_top = vault_pt(ang, gx, -0.20, -0.45)
            mesh.tube((gx, p_top[1], eave_z - 0.25), p_top, 0.11, "alu_silver", sides=5)
        for hz in (17.2, 20.0, 22.4):
            # Chord width at height hz
            s_val = (hz - eave_z) / arch_rise
            if 0.0 < s_val < 0.96:
                hy = roof_half_y * math.sqrt(max(0.0, 1.0 - s_val * s_val)) - 0.6
                mesh.tube((gx, -hy, hz), (gx, hy, hz), 0.10, "dark", sides=5)

    # 11 Sculpted Exterior Arched Steel Truss Ribs soaring cleanly above the barrel vault!
    for rx in rib_xs:
        n_rib = 18
        for k in range(n_rib):
            a0 = math.pi * k / n_rib
            a1 = math.pi * (k + 1) / n_rib
            # Inner & outer curved truss chords
            in0, in1 = vault_pt(a0, rx, 0.22, 0.05), vault_pt(a1, rx, 0.22, 0.05)
            out0, out1 = vault_pt(a0, rx, 1.25, 0.55), vault_pt(a1, rx, 1.25, 0.55)
            mesh.tube(in0, in1, 0.22, "stadium_blue", sides=6)
            mesh.tube(out0, out1, 0.26, "warm_white", sides=6)
            # Truss web diagonal + radial post
            mesh.tube(in0, out0, 0.11, "alu_silver", sides=5)
            mesh.tube(in0, out1, 0.095, "alu_silver", sides=5)
        # Anchor struts connecting arch heels cleanly down into perimeter columns
        for side in (-1, 1):
            a_end = 0.0 if side > 0 else math.pi
            mesh.tube((rx, side * 31.35, 14.5), vault_pt(a_end, rx, 1.25, 0.55), 0.28, "stadium_blue", sides=6)
            mesh.tube((rx, side * 31.35, 13.0), vault_pt(a_end, rx, 0.22, 0.05), 0.24, "dark", sides=6)

    # Eave fascia beams & perimeter gutter trim along both long sides
    for side in (-1, 1):
        mesh.box((0.0, side * 33.1, 14.55), (104.2, 0.85, 0.92), "stadium_blue", bevel=0.08)
        mesh.box((0.0, side * 33.55, 14.72), (104.4, 0.16, 0.26), "stadium_teal")
        # Linear architectural eave lights
        for lx in range(-44, 45, 8):
            mesh.box((lx, side * 32.6, 14.02), (4.8, 0.24, 0.10), "lamp")

    # Rooftop HVAC Louver Equipment Housings tucked neatly along lower roof shoulders (x = +-38)
    for sx in (-1, 1):
        for side in (-1, 1):
            hx, hy, hz = sx * 38.4, side * 26.8, 18.2
            mesh.box((hx, hy, hz), (6.4, 3.6, 2.2), "hardware", bevel=0.08)
            mesh.box((hx, hy, hz + 1.15), (6.6, 3.8, 0.18), "dark")
            for lv in range(4):
                mesh.box((hx, hy + side * 1.84, hz - 0.55 + lv * 0.38), (5.6, 0.12, 0.14), "dark")
            # Twin rooftop exhaust cowls
            for dx in (-1.6, 1.6):
                mesh.tube((hx + dx, hy, hz + 1.20), (hx + dx, hy, hz + 2.05), 0.48, "alu_silver", 0.54, sides=10)

    # GRAND CANTILEVERED ENTRANCE CANOPIES + GLOWING "lamp" SOFFIT STRIPS + 3D VIETNAMESE SIGNAGE!
    for side in (-1, 1):
        cy_base = side * 30.0
        cy_tip = side * 35.9
        cy_mid = 0.5 * (cy_base + cy_tip)
        # Main recessed glazed vestibule portal doors
        mesh.box((0.0, side * 29.7, 3.15), (26.0, 0.65, 4.10), "recess")
        for dx in range(-10, 11, 4):
            mesh.box((dx, side * 30.0, 3.00), (3.4, 0.14, 3.70), "glass_dark")
            mesh.box((dx, side * 30.12, 3.00), (0.14, 0.18, 3.80), "alu_silver")
        # Sculpted cantilevered canopy roof slab + navy/teal fascia
        mesh.box((0.0, cy_mid, 6.25), (38.8, 6.4, 1.32), "stadium_blue", bevel=0.16)
        mesh.box((0.0, cy_mid, 6.98), (39.2, 6.6, 0.28), "stadium_teal", bevel=0.08)
        mesh.box((0.0, cy_mid, 5.56), (38.0, 5.9, 0.14), "roof_silver")
        # 5 Warm Glowing "lamp" Soffit Light Strips under canopy!
        for lx in (-14.4, -7.2, 0.0, 7.2, 14.4):
            mesh.box((lx, cy_mid + side * 0.4, 5.46), (5.4, 0.46, 0.08), "lamp")
        # Twin V-shaped structural steel canopy support struts
        for sx in (-15.8, -8.2, 8.2, 15.8):
            mesh.box((sx, side * 34.4, 1.35), (1.10, 1.10, 0.50), "cement", bevel=0.04)
            mesh.tube((sx, side * 34.4, 1.55), (sx - 0.55, side * 34.6, 5.60), 0.18, "dark", 0.14, sides=8)
            mesh.tube((sx, side * 34.4, 1.55), (sx + 0.55, side * 34.6, 5.60), 0.18, "dark", 0.14, sides=8)
        # Gold trim rails + Crisp 3D "NHÀ THI ĐẤU TÂY VỊNH" Signage!
        mesh.box((0.0, cy_tip + side * 0.22, 6.76), (36.4, 0.08, 0.09), "gold_trim")
        mesh.box((0.0, cy_tip + side * 0.22, 5.74), (36.4, 0.08, 0.09), "gold_trim")
        add_text_fit(
            mesh, "NHÀ THI ĐẤU TÂY VỊNH",
            0.0, cy_tip + side * 0.34, 6.26,
            max_w=33.5, max_h=1.05, size=1.45,
            mat="white", typeface=font, facing_back=(side > 0),
        )


# =============================================================================
# 3. WEST_AQUATIC_CENTRE — TRUNG TÂM THỂ THAO DƯỚI NƯỚC (fits 105 x 76 m plinth)
# =============================================================================

def aquatics(mesh):
    font = load_vietnamese_font()
    # Ground podium strictly 98.4 x 67.6 m (comfortably on 105 x 76 m plinth, z = 0.00..1.00)
    mesh.box((0, 0, 0.50), (98.4, 67.6, 1.00), "cement", bevel=0.28)
    mesh.box((0, 0, 1.03), (97.2, 66.4, 0.08), "sandstone")

    # Wide Entry Stairs on North (-Y) promenade front (centered on natatorium entrance x = -9) & South (+Y)
    for side in (-1, 1):
        for st in range(4):
            y_st = side * (33.5 + st * 0.42)
            z_st = 0.12 + (3 - st) * 0.24
            mesh.box((-9.0, y_st, z_st), (30.0 + st * 0.6, 0.48, 0.24), "sandstone" if st % 2 == 0 else "pavement")

    # =========================================================================
    # VISIBLE INTERIOR OLYMPIC SWIMMING POOL DECK, LANE ROPES, STARTING BLOCKS
    # & MULTI-PLATFORM DIVING TOWER (100% visible through panoramic glass bays!)
    # =========================================================================
    # Bright light-reflective wet ceramic pool deck floor inside the natatorium (x in [-46, +28], y in [-28, +28])
    mesh.box((-9.0, 0.0, 1.12), (74.0, 56.0, 0.14), "pool_tile")

    # Main 50m x 25m Olympic Competition Pool (positioned close to North -Y panoramic glass!)
    px_c, py_c = -13.0, -5.5
    pool_w, pool_d = 50.0, 24.0  # x in [-38, +12], y in [-17.5, +6.5]
    # Raised crisp pool coping edge + turquoise luminous water surface
    mesh.box((px_c, py_c, 1.24), (pool_w + 1.4, pool_d + 1.4, 0.14), "warm_white", bevel=0.03)
    mesh.box((px_c, py_c, 1.32), (pool_w, pool_d, 0.06), "pool_water")
    # Subtle water highlight shimmer lanes & bottom navy T-lines
    for lane in range(8):
        ly = py_c - pool_d * 0.5 + (lane + 0.5) * (pool_d / 8.0)
        mesh.box((px_c, ly, 1.356), (pool_w - 3.6, 0.28, 0.015), "stadium_blue")
        mesh.box((px_c + (lane % 3 - 1) * 5.0, ly + 0.45, 1.358), (12.0, 0.42, 0.014), "pool_shallow")
    # 7 Floating Competition Lane Ropes (alternating white / red / yellow buoy segments!)
    for rope in range(1, 8):
        ry = py_c - pool_d * 0.5 + rope * (pool_d / 8.0)
        # Continuous white cable line
        mesh.tube((px_c - pool_w * 0.5 + 0.1, ry, 1.41), (px_c + pool_w * 0.5 - 0.1, ry, 1.41), 0.055, "white", sides=6)
        # 5m Red end-zone warning floats & mid-pool alternating white/yellow markers
        for end_s in (-1, 1):
            rx_end = px_c + end_s * (pool_w * 0.5 - 2.6)
            mesh.tube((rx_end - 2.4, ry, 1.42), (rx_end + 2.4, ry, 1.42), 0.082, "red", sides=6)
        for seg in range(-3, 4):
            sx_m = px_c + seg * 5.2
            mesh.tube((sx_m - 1.1, ry, 1.42), (sx_m + 1.1, ry, 1.42), 0.075, "yellow" if seg % 2 == 0 else "white", sides=6)
    # 8 Olympic Starting Blocks at both East (-38.5) & West (+12.5) ends of the 50m pool!
    for end_s in (-1, 1):
        sbx = px_c + end_s * (pool_w * 0.5 + 0.65)
        for lane in range(8):
            ly = py_c - pool_d * 0.5 + (lane + 0.5) * (pool_d / 8.0)
            mesh.box((sbx, ly, 1.56), (0.68, 0.62, 0.58), "warm_white", bevel=0.04)
            mesh.box((sbx - end_s * 0.06, ly, 1.90), (0.76, 0.68, 0.12), "stadium_teal", bevel=0.02)
            mesh.box((sbx - end_s * 0.36, ly, 1.72), (0.08, 0.54, 0.10), "alu_silver")

    # Diving Pool & Iconic Multi-Platform Sculptural Olympic Diving Tower (x in [+16, +26.5], y in [-17, +6])
    dx_c, dy_c = 21.0, -5.5
    mesh.box((dx_c, dy_c, 1.24), (11.6, 23.0, 0.14), "warm_white", bevel=0.03)
    mesh.box((dx_c, dy_c, 1.32), (10.4, 21.8, 0.06), "pool_water")
    mesh.box((dx_c, dy_c, 1.358), (6.5, 14.0, 0.015), "pool_shallow")
    # Sculpted White Concrete Cantilevered Multi-Platform Diving Tower (standing at x = +25.4, facing -X over diving well!)
    tw_x = 25.6
    # Twin sculpted tapered vertical concrete spine columns (z = 1.2..11.2m)
    mesh.box((tw_x, -2.8, 6.15), (1.35, 2.20, 9.90), "warm_white", bevel=0.14)
    mesh.box((tw_x, -8.2, 4.40), (1.20, 1.80, 6.40), "warm_white", bevel=0.12)
    # Rear stepped access stair spine with continuous diagonal steel stringers & handrail
    for st in range(14):
        mesh.box((tw_x + 1.05, -2.8 - st * 0.35, 1.65 + st * 0.66), (1.10, 0.45, 0.14), "pavement")
    for sx_s in (tw_x + 0.56, tw_x + 1.54):
        mesh.tube((sx_s, -2.8, 1.48), (sx_s, -2.8 - 13 * 0.35, 1.48 + 13 * 0.66), 0.11, "stadium_blue", sides=6)
    mesh.tube((tw_x + 1.54, -2.8, 2.52), (tw_x + 1.54, -2.8 - 13 * 0.35, 2.52 + 13 * 0.66), 0.045, "alu_silver", sides=5)
    # Cantilevered Diving Platforms at 3m, 5m, 7.5m, and 10m heights!
    for pz, py, plen, pw in (
        (4.20, -11.4, 4.0, 1.35),   # 3m springboard platform
        (6.20, -8.2, 4.8, 1.75),    # 5m platform
        (8.70, -5.2, 5.2, 1.95),    # 7.5m platform
        (11.10, -2.5, 5.8, 2.20),   # 10m Olympic high platform!
    ):
        mesh.box((tw_x - plen * 0.42, py, pz), (plen, pw, 0.32), "warm_white", bevel=0.05)
        mesh.box((tw_x - plen * 0.42 - 0.15, py, pz + 0.18), (plen - 0.2, pw - 0.16, 0.06), "stadium_teal")
        # Brushed aluminum safety guardrails on both sides of platform
        for side_r in (-1, 1):
            ry_p = py + side_r * (pw * 0.44)
            mesh.tube((tw_x + 0.4, ry_p, pz + 1.02), (tw_x - plen * 0.62, ry_p, pz + 1.02), 0.045, "alu_silver", sides=5)
            for post_x in (tw_x + 0.3, tw_x - plen * 0.25, tw_x - plen * 0.60):
                mesh.tube((post_x, ry_p, pz + 0.14), (post_x, ry_p, pz + 1.02), 0.036, "alu_silver", sides=5)

    # Interior Poolside Spectator Bleacher Gallery along South (+Y, y in [+13.5, +24.0])
    for tier in range(6):
        ty = 13.8 + tier * 1.65
        tz = 1.60 + tier * 0.72
        mesh.box((-9.0, ty, tz), (64.0, 1.62, 0.72), "cement")
        mesh.box((-9.0, ty - 0.15, tz + 0.48), (62.8, 0.72, 0.28),
                 ("seat_teal", "seat_navy", "seat_cream", "seat_teal", "seat_navy", "seat_coral")[tier])
    # Warm Interior "lamp" Ceiling Light Strips spanning above the pool hall (visible through glass & skylights!)
    for lx in (-32.0, -18.0, -4.0, 10.0, 21.0):
        mesh.box((lx, -5.5, 12.65), (0.62, 42.0, 0.16), "lamp")
        mesh.box((lx, -5.5, 12.82), (0.95, 42.6, 0.18), "dark")

    # =========================================================================
    # SUPPORT & LOCKER ARCHITECTURAL WING (x in [+28.5, +47.2], limestone + louvers)
    # =========================================================================
    mesh.box((37.8, 0.0, 6.80), (18.6, 57.6, 11.60), "limestone", bevel=0.35)
    for side in (-1, 1):
        # Clerestory & horizontal louver windows on support wing
        mesh.box((37.8, side * 28.85, 8.80), (15.2, 0.16, 2.80), "glass_dark")
        for lv in range(4):
            mesh.box((37.8, side * 29.02, 7.80 + lv * 0.65), (15.6, 0.22, 0.14), "alu_silver")
        mesh.box((37.8, side * 28.92, 4.40), (15.8, 0.20, 0.46), "stadium_teal")
    # West end facade (+X = 47.2) architectural louvers & glass ribbon
    mesh.box((47.18, 0.0, 8.80), (0.16, 48.0, 2.80), "glass_dark")
    for ly in range(-22, 23, 4):
        mesh.box((47.35, ly, 6.80), (0.34, 0.44, 11.40), "warm_white")

    # =========================================================================
    # FULL-HEIGHT PANORAMIC MULLIONED GLASS FACADES (Clear Open Sightlines into Pool!)
    # =========================================================================
    # North (-Y = -28.8) & South (+Y = +28.8) panoramic natatorium curtain walls (x in [-46.4, +28.6])
    for side in (-1, 1):
        yw = side * 28.8
        # Low reflective spandrel sill (z = 1.0..1.95m) & upper glazed transom band (z = 10.7..12.6m)
        mesh.box((-8.9, yw, 1.48), (75.2, 0.42, 0.96), "glass_dark")
        mesh.box((-8.9, yw, 1.98), (75.4, 0.56, 0.16), "alu_silver")
        mesh.box((-8.9, yw, 11.65), (75.2, 0.26, 1.85), "glass_light")
        mesh.box((-8.9, yw, 10.68), (75.4, 0.42, 0.24), "alu_silver")
        # Horizontal wind-girt transoms (slender, preserving clear sightline into Olympic pool!)
        mesh.box((-8.9, yw, 6.20), (75.2, 0.22, 0.16), "alu_silver")
        # Structural coastal vertical fin columns + anodized aluminum curtain-wall mullions
        for x in range(-46, 29, 5):
            if x % 10 == 0 or x == -46 or x == 28:
                # Primary architectural coastal pier
                mesh.box((x, yw + side * 0.28, 6.90), (0.58, 1.05, 11.80), "warm_white", bevel=0.08)
                mesh.box((x, yw + side * 0.84, 6.90), (0.18, 0.16, 11.40), "stadium_teal")
            else:
                # Slender glass-curtain mullion bar
                mesh.box((x, yw, 6.90), (0.18, 0.34, 11.70), "alu_silver")
        # Corner glazed accent bay strips (end bays tinted glass for architectural framing)
        for ex in (-43.5, 25.8):
            mesh.box((ex, yw, 6.30), (4.6, 0.12, 8.6), "glass")

    # East end panoramic curtain wall (x = -46.4, y in [-28.8, +28.8]) — completely open sightline into pool!
    xw = -46.4
    mesh.box((xw, 0.0, 1.48), (0.42, 57.6, 0.96), "glass_dark")
    mesh.box((xw, 0.0, 1.98), (0.56, 57.8, 0.16), "alu_silver")
    mesh.box((xw, 0.0, 11.65), (0.26, 57.6, 1.85), "glass_light")
    mesh.box((xw, 0.0, 10.68), (0.42, 57.8, 0.24), "alu_silver")
    mesh.box((xw, 0.0, 6.20), (0.22, 57.6, 0.16), "alu_silver")
    for y in range(-28, 29, 4):
        if y % 8 == 0:
            mesh.box((xw - 0.28, y, 6.90), (1.05, 0.56, 11.80), "warm_white", bevel=0.08)
            mesh.box((xw - 0.84, y, 6.90), (0.16, 0.18, 11.40), "stadium_teal")
        else:
            mesh.box((xw, y, 6.90), (0.34, 0.18, 11.70), "alu_silver")

    # =========================================================================
    # ICONIC 3-WAVE SCULPTURAL ROOF WITH EXPOSED CURVED STEEL ARCHES & SKYLIGHTS
    # =========================================================================
    # Sculpted overhanging perimeter roof deck ring (framing open central skylights!)
    for side in (-1, 1):
        mesh.box((0.0, side * 30.2, 13.05), (99.4, 3.6, 0.92), "roof_silver", bevel=0.20)
        mesh.box((0.0, side * 32.0, 13.05), (99.6, 0.24, 0.54), "stadium_teal")
    for sx in (-1, 1):
        mesh.box((sx * 48.2, 0.0, 13.05), (3.2, 63.6, 0.92), "roof_silver", bevel=0.20)
        mesh.box((sx * 49.8, 0.0, 13.05), (0.24, 63.8, 0.54), "stadium_teal")

    # 3 Sculptural Sinusoidal Wave Roof Vaults with Curved Steel Structural Arches & Skylight Gables!
    waves = [
        (-32.0, 29.0, 6.2),   # East wave (over shallow end of 50m pool)
        (-3.0, 30.0, 9.4),    # Grand center wave (iconic peak = 22.8m!)
        (26.5, 29.0, 5.6),    # West wave (over diving tower & support wing)
    ]
    for w_idx, (base_x, span_x, rise_z) in enumerate(waves):
        n_w = 18
        y_half = 30.2
        for i in range(n_w):
            t0 = i / n_w
            t1 = (i + 1) / n_w
            x0 = base_x - span_x * 0.5 + span_x * t0
            x1 = base_x - span_x * 0.5 + span_x * t1
            z0 = 13.38 + rise_z * math.sin(math.pi * t0)
            z1 = 13.38 + rise_z * math.sin(math.pi * t1)
            # Central translucent skylight strip across each wave crown (segments 7..10)
            is_sky = (7 <= i <= 10)
            w_mat = "skylight" if is_sky else ("stadium_teal" if i in (0, n_w - 1) else "roof_silver")
            # Split Y into 3 bands: North roof wing, sunlit skylight bay, South roof wing
            # Top & bottom shell faces for watertight architectural depth
            mesh.add([(x0, -y_half, z0), (x1, -y_half, z1), (x1, y_half, z1), (x0, y_half, z0)],
                     [(0, 1, 2, 3)], w_mat)
            mesh.add([(x0, -y_half, z0 - 0.36), (x1, -y_half, z1 - 0.36), (x1, y_half, z1 - 0.36), (x0, y_half, z0 - 0.36)],
                     [(3, 2, 1, 0)], "skylight" if is_sky else "warm_white")
            # Longitudinal wave standing seams
            if i % 3 == 0:
                mesh.tube((x0, -y_half, z0 + 0.08), (x0, y_half, z0 + 0.08), 0.11, "warm_white", sides=5)

            # Glazed skylight gable arches at North (-Y) & South (+Y) ends of each wave!
            for y_side in (-1, 1):
                yg = y_side * 28.95
                # Glazed gable glass panel + crisp aluminum vertical fan mullions
                mesh.add(
                    [(x0, yg, 13.35), (x1, yg, 13.35), (x1, yg, z1 - 0.12), (x0, yg, z0 - 0.12)],
                    [(0, 1, 2, 3) if y_side < 0 else (0, 3, 2, 1)],
                    "glass_light" if (i % 2 == 0) else "glass",
                )
                if i % 2 == 1 and 1 <= i <= n_w - 2:
                    mesh.tube((x0, yg + y_side * 0.08, 13.35), (x0, yg + y_side * 0.08, z0 - 0.10), 0.10, "alu_silver", sides=5)

        # Exposed Curved Steel Structural Arches (front, 2 intermediate interior, and rear!)
        for ay in (-30.1, -10.5, 10.5, 30.1):
            is_outer = abs(ay) > 25.0
            for i in range(n_w):
                t0, t1 = i / n_w, (i + 1) / n_w
                x0 = base_x - span_x * 0.5 + span_x * t0
                x1 = base_x - span_x * 0.5 + span_x * t1
                z0 = 13.45 + rise_z * math.sin(math.pi * t0)
                z1 = 13.45 + rise_z * math.sin(math.pi * t1)
                if is_outer:
                    # Dramatic exposed twin-chord curved steel arch above the wave rim!
                    mesh.tube((x0, ay, z0 + 0.12), (x1, ay, z1 + 0.12), 0.24, "stadium_blue", sides=6)
                    mesh.tube((x0, ay, z0 + 0.92), (x1, ay, z1 + 0.92), 0.22, "warm_white", sides=6)
                    if i % 2 == 0:
                        mesh.tube((x0, ay, z0 + 0.12), (x0, ay, z0 + 0.92), 0.09, "alu_silver", sides=4)
                        mesh.tube((x0, ay, z0 + 0.12), (x1, ay, z1 + 0.92), 0.085, "alu_silver", sides=4)
                else:
                    # Interior curved ceiling steel truss ribs visible inside the natatorium
                    mesh.tube((x0, ay, z0 - 0.52), (x1, ay, z1 - 0.52), 0.20, "stadium_blue", sides=6)

        # Valley gutter beam between waves
        if w_idx < 2:
            vx = base_x + span_x * 0.5
            mesh.box((vx, 0.0, 13.40), (1.10, 61.4, 0.65), "stadium_blue")

    # =========================================================================
    # GRAND CANTILEVERED ENTRANCE CANOPY + CRISP 3D VIETNAMESE SIGNAGE
    # =========================================================================
    for side in (-1, 1):
        cx = -9.0
        cy_base = side * 28.8
        cy_tip = side * 35.1
        cy_mid = 0.5 * (cy_base + cy_tip)
        cw = 34.4 if side < 0 else 28.0
        # Sculpted cantilevered canopy slab with aero silver trim
        mesh.box((cx, cy_mid, 5.42), (cw, 6.6, 1.12), "stadium_blue", bevel=0.16)
        mesh.box((cx, cy_mid, 6.06), (cw + 0.4, 6.8, 0.26), "stadium_teal", bevel=0.08)
        mesh.box((cx, cy_mid, 4.82), (cw - 0.6, 6.1, 0.14), "roof_silver")
        # Warm glowing "lamp" soffit strips under entrance canopy
        for lx in (-12.0, -4.0, 4.0, 12.0):
            if abs(lx) < cw * 0.44:
                mesh.box((cx + lx, cy_mid + side * 0.35, 4.72), (5.2, 0.44, 0.08), "lamp")
        # Sculptural V-shaped canopy support struts
        for sx in (-cw * 0.40, cw * 0.40):
            px_s = cx + sx
            mesh.box((px_s, side * 33.8, 1.25), (1.05, 1.05, 0.50), "cement", bevel=0.04)
            mesh.tube((px_s, side * 33.8, 1.45), (px_s - 0.52, side * 34.1, 4.86), 0.16, "dark", 0.13, sides=8)
            mesh.tube((px_s, side * 33.8, 1.45), (px_s + 0.52, side * 34.1, 4.86), 0.16, "dark", 0.13, sides=8)
        # Gold accent rails + Crisp 3D Vietnamese Signage!
        mesh.box((cx, cy_tip + side * 0.14, 5.86), (cw - 1.6, 0.08, 0.08), "gold_trim")
        mesh.box((cx, cy_tip + side * 0.14, 4.98), (cw - 1.6, 0.08, 0.08), "gold_trim")
        label = "TRUNG TÂM THỂ THAO DƯỚI NƯỚC" if side < 0 else "THỂ THAO DƯỚI NƯỚC TÂY VỊNH"
        add_text_fit(
            mesh, label,
            cx, cy_tip + side * 0.26, 5.42,
            max_w=cw - 3.0, max_h=0.86, size=1.18,
            mat="white", typeface=font, facing_back=(side > 0),
        )


# =============================================================================
# 4. WEST_FLAGPOLE — CỘT CỜ LỄ HỘI KHU THỂ THAO (H = 11.4m, base 1.05 x 1.05 m)
# =============================================================================

def west_flagpole(mesh):
    # Chamfered architectural granite & limestone pedestal base (z = 0.00..0.78)
    mesh.box((0, 0, 0.22), (1.06, 1.06, 0.44), "cement", bevel=0.08)
    mesh.box((0, 0, 0.58), (0.78, 0.78, 0.34), "limestone", bevel=0.06)
    mesh.tube((0, 0, 0.72), (0, 0, 1.15), 0.20, "stadium_blue", 0.14, sides=10)
    # Tapered anodized aluminum flagpole mast (z = 1.10..11.15m)
    mesh.tube((0, 0, 1.10), (0, 0, 11.15), 0.115, "alu_silver", 0.055, sides=12)
    # Gold finial sphere & decorative collar
    mesh.tube((0, 0, 10.98), (0, 0, 11.18), 0.085, "gold_trim", 0.065, sides=10)
    mesh.ellipsoid((0, 0, 11.30), (0.14, 0.14, 0.14), "gold_trim", 12, 7)
    # Top banner arm & sculpted rippling 3D sports festival banner flag (z = 7.45..10.85m)!
    mesh.tube((0, 0, 10.85), (1.58, 0, 10.85), 0.036, "alu_silver", sides=8)
    mesh.tube((0, 0, 7.55), (0.12, 0, 7.55), 0.025, "hardware", sides=6)

    # 3D rippling sports banner cloth (vertical strips with gentle sinusoidal wave in Y, watertight thickness!)
    cols = 8
    flag_w = 1.48
    z_bot, z_top = 7.55, 10.80
    z_mid1 = 8.45
    z_mid2 = 9.05
    thick = 0.032
    for i in range(cols):
        u0, u1 = i / cols, (i + 1) / cols
        x0, x1 = 0.09 + flag_w * u0, 0.09 + flag_w * u1
        w0 = 0.14 * math.sin(u0 * math.pi * 2.1) * (0.25 + 0.75 * u0)
        w1 = 0.14 * math.sin(u1 * math.pi * 2.1) * (0.25 + 0.75 * u1)
        # Taper bottom hem slightly for sleek pennant silhouette
        zb0 = z_bot + 0.32 * u0
        zb1 = z_bot + 0.32 * u1
        for za0, za1, zt0, zt1, fmat in (
            (zb0, zb1, z_mid1, z_mid1, "stadium_blue"),
            (z_mid1, z_mid1, z_mid2, z_mid2, "fabric_coral"),
            (z_mid2, z_mid2, z_top, z_top, "stadium_teal"),
        ):
            prism(
                mesh,
                [(x0, w0 - thick * 0.5, za0), (x1, w1 - thick * 0.5, za1),
                 (x1, w1 + thick * 0.5, za1), (x0, w0 + thick * 0.5, za0)],
                [(x0, w0 - thick * 0.5, zt0), (x1, w1 - thick * 0.5, zt1),
                 (x1, w1 + thick * 0.5, zt1), (x0, w0 + thick * 0.5, zt0)],
                fmat,
            )


# =============================================================================
# 5. WEST_BANNER_TOTEM — TRỤ CHỈ DẪN CHIẾU SÁNG TÂY VỊNH (H = 4.65m, 1.35x0.52m)
# =============================================================================

def west_banner_totem(mesh):
    font = load_vietnamese_font()
    # Granite pedestal base (z = 0.00..0.38m)
    mesh.box((0, 0, 0.19), (1.36, 0.56, 0.38), "cement", bevel=0.05)
    # Main sculpted navy architectural monolith body (z = 0.38..4.32m)
    mesh.box((0, 0, 2.35), (1.18, 0.36, 3.94), "stadium_blue", bevel=0.06)
    # Anodized silver side channels + warm glowing "lamp" vertical LED light bars!
    for sx in (-1, 1):
        mesh.box((sx * 0.62, 0.0, 2.35), (0.10, 0.40, 3.88), "alu_silver", bevel=0.02)
        mesh.box((sx * 0.68, 0.0, 2.40), (0.06, 0.18, 3.52), "lamp")
    # Angled coastal teal crown cap & gold trim bar
    mesh.box((0, 0, 4.46), (1.34, 0.44, 0.32), "stadium_teal", bevel=0.06)
    mesh.box((0, 0, 4.24), (1.24, 0.42, 0.08), "gold_trim")
    # Front (-Y) & Back (+Y) graphic accent bands + crisp "TÂY VỊNH" wayfinding text
    for side in (-1, 1):
        yf = side * 0.205
        mesh.box((0, yf, 3.55), (0.98, 0.04, 0.72), "stadium_teal")
        mesh.box((0, yf, 2.55), (0.98, 0.04, 0.16), "fabric_coral")
        mesh.box((0, yf, 1.65), (0.88, 0.04, 0.92), "glass_dark")
        mesh.box((0, yf + side * 0.02, 1.92), (0.70, 0.03, 0.10), "lamp")
        mesh.box((0, yf + side * 0.02, 1.65), (0.58, 0.03, 0.10), "white")
        mesh.box((0, yf + side * 0.02, 1.38), (0.64, 0.03, 0.10), "led_cyan")
        add_text_fit(
            mesh, "TÂY VỊNH",
            0.0, yf + side * 0.04, 3.55,
            max_w=0.92, max_h=0.45, size=0.34,
            mat="white", typeface=font, facing_back=(side > 0),
        )


# =============================================================================
# MAIN EXPORT PIPELINE
# =============================================================================

def build_west_palette():
    palette = build_palette()
    extra = (
        ("stadium_blue", "Xanh đêm Tây Vịnh", "1F4562", 0.44, 0.25, 0.0),
        ("stadium_teal", "Xanh ngọc Tây Vịnh", "1E8B8D", 0.42, 0.18, 0.0),
        ("roof_silver", "Mái bạc ánh lam", "C9DEDF", 0.30, 0.46, 0.0),
        ("track", "Đường chạy gạch đỏ", "A34E41", 0.76, 0.0, 0.0),
        ("stadium_turf", "Cỏ sân vận động", "396E3B", 0.88, 0.0, 0.0),
        ("turf_light", "Cỏ sân cắt sáng", "4E8547", 0.88, 0.0, 0.0),
        ("turf_apron", "Viền cỏ sân vận động", "5B8652", 0.86, 0.0, 0.0),
        ("track_apron", "Sân bê tông đường chạy", "B4B0A4", 0.82, 0.0, 0.0),
        ("seat_navy", "Ghế khán đài xanh đêm", "1A3D5C", 0.52, 0.05, 0.0),
        ("seat_teal", "Ghế khán đài xanh ngọc", "1C8587", 0.50, 0.05, 0.0),
        ("seat_coral", "Ghế khán đài cam san hô", "D05C44", 0.50, 0.05, 0.0),
        ("seat_cream", "Ghế khán đài kem sáng", "EFE4CE", 0.52, 0.04, 0.0),
        ("led_cyan", "Đèn LED xanh ngọc", "2BE6D8", 0.20, 0.08, 0.58),
        ("led_gold", "Đèn LED bảng tỷ số", "FFD259", 0.20, 0.08, 0.62),
        ("led_red", "Đèn LED bảng quảng cáo đỏ", "F0483E", 0.22, 0.08, 0.52),
        ("screen_dark", "Màn hình Jumbotron", "0D1B24", 0.22, 0.18, 0.0),
        ("skylight", "Mái lấy sáng polycarbonate", "B8E1E8", 0.15, 0.12, 0.05),
        ("pool_water", "Nước hồ bơi Olympic", "1AB8C7", 0.12, 0.06, 0.14),
        ("pool_shallow", "Ánh sáng mặt hồ bơi", "57DCE6", 0.14, 0.04, 0.16),
        ("pool_tile", "Gạch sàn hồ bơi", "DCEBF0", 0.36, 0.04, 0.0),
        ("net_white", "Lưới khung thành", "F2EFE9", 0.66, 0.0, 0.0),
        ("alu_silver", "Nhôm kiến trúc sáng", "BDC9CD", 0.28, 0.64, 0.0),
        ("cladding_rib", "Ốp lam thép mặt tiền", "1A3950", 0.38, 0.42, 0.0),
    )
    for key, name, hex_col, rough, metal, emis in extra:
        palette[key] = material(name, hex_col, rough, metal, emis)
    return palette


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.context.scene.unit_settings.scale_length = 1.0
    palette = build_west_palette()
    output = TOOLS.parents[1] / "Art" / "AuroraIsland"

    assets = [
        ("West_Stadium", "Sân vận động Tây Vịnh", stadium, (0.0, 0.0, 0.0)),
        ("West_Sports_Arena", "Nhà thi đấu đa năng", arena, (170.0, 0.0, 0.0)),
        ("West_Aquatic_Centre", "Trung tâm thể thao dưới nước", aquatics, (-190.0, 0.0, 0.0)),
        ("West_Flagpole", "Cột cờ khu thể thao Tây Vịnh", west_flagpole, (-8.0, -98.0, 0.0)),
        ("West_Banner_Totem", "Trụ chỉ dẫn khu thể thao Tây Vịnh", west_banner_totem, (8.0, -98.0, 0.0)),
    ]

    for key, name, builder, preview_offset in assets:
        collection, root, result = export_asset(
            bpy.context.scene, output, key, name, "west-district", builder, palette
        )
        # Verify exact bounds & lamp material presence on exported mesh
        mesh_obj = next(obj for obj in collection.objects if obj.type == "MESH")
        verts = mesh_obj.data.vertices
        min_v = [round(min(v.co[a] for v in verts), 3) for a in range(3)]
        max_v = [round(max(v.co[a] for v in verts), 3) for a in range(3)]
        mat_names = [m.name for m in mesh_obj.data.materials]
        has_lamp = "Kính đèn trắng" in mat_names
        print(
            f"EXPORTED {key}: tris={result['triangles']}, verts={result['vertices']}, "
            f"dims={result['dimensions_m']}, min={min_v}, max={max_v}, "
            f"mats={result['materials']}, has_lamp={has_lamp}",
            flush=True,
        )
        # Spread assets cleanly inside Aurora-West-Sports.blend after FBX export
        root.location = preview_offset
        collection.instance_offset = preview_offset

    bpy.ops.wm.save_as_mainfile(filepath=str(output / "Aurora-West-Sports.blend"))
    print("SAVED Aurora-West-Sports.blend cleanly.", flush=True)


if __name__ == "__main__":
    main()
