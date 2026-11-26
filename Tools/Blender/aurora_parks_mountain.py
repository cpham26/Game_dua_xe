"""Twelve park amenity and scenic mountain pass assets for Aurora Island. All dimensions are metres.

Coordinate contract (matching FBX export axis_forward="-Z", axis_up="Y"):
- +Z is UP with ground strictly at z = 0.000
- -Y is FRONT
- X is centered width [-W/2, +W/2]
- Decorative panels, water ripples, chessboard tiles, and signs are offset >= 0.02m from host surfaces.
"""

import math
from pathlib import Path

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

from aurora_buildings import panel, side_windows
from aurora_landmarks import load_vietnamese_font, prism, rear_panel, side_windows_west, striped_awning


ASSET_SPECS = {
    "Park_Fountain": {
        "label": "Đài phun nước đá cẩm thạch 3 tầng",
        "category": "park",
        "group": "prop",
        "width": 8.4,
        "depth": 8.4,
        "target_height": 4.2,
        "front_plinth_y": -4.20,
        "strict_footprint": True,
    },
    "Park_Gazebo": {
        "label": "Chòi nghỉ bát giác mái ngói",
        "category": "park",
        "group": "building",
        "width": 7.2,
        "depth": 7.2,
        "target_height": 5.8,
        "front_plinth_y": -3.60,
        "strict_footprint": True,
    },
    "Park_Pergola": {
        "label": "Giàn hoa gỗ vòm dạo mát",
        "category": "park",
        "group": "prop",
        "width": 10.4,
        "depth": 4.2,
        "target_height": 3.6,
        "front_plinth_y": -2.10,
        "strict_footprint": True,
    },
    "Park_Playground": {
        "label": "Khu vui chơi trẻ em liên hoàn",
        "category": "park",
        "group": "prop",
        "width": 11.6,
        "depth": 8.6,
        "target_height": 4.4,
        "front_plinth_y": -4.30,
        "strict_footprint": True,
    },
    "Park_Sculpture": {
        "label": "Tượng nghệ thuật Cánh Buồm Aurora",
        "category": "park",
        "group": "prop",
        "width": 4.2,
        "depth": 4.2,
        "target_height": 5.6,
        "front_plinth_y": -2.10,
        "strict_footprint": True,
    },
    "Park_Flowerbed": {
        "label": "Bồn hoa cảnh đa sắc",
        "category": "park",
        "group": "prop",
        "width": 6.4,
        "depth": 2.8,
        "target_height": 1.15,
        "front_plinth_y": -1.40,
        "strict_footprint": True,
    },
    "Park_Kiosk": {
        "label": "Quầy giải khát công viên Cà Phê Vườn",
        "category": "park",
        "group": "building",
        "width": 6.8,
        "depth": 5.6,
        "target_height": 3.9,
        "front_plinth_y": -2.80,
        "strict_footprint": True,
    },
    "Park_Exercise_Set": {
        "label": "Khu thể dục công viên và bàn cờ đá",
        "category": "park",
        "group": "prop",
        "width": 7.0,
        "depth": 4.8,
        "target_height": 2.4,
        "front_plinth_y": -2.40,
        "strict_footprint": True,
    },
    "Park_Shade_Tree": {
        "label": "Cây cổ thụ bóng mát tán rộng",
        "category": "park",
        "group": "prop",
        "width": 7.4,
        "depth": 7.4,
        "target_height": 8.2,
        "strict_footprint": False,
    },
    "Mountain_Rock_Cluster": {
        "label": "Cụm đá tảng và vách đá sườn đèo",
        "category": "mountain",
        "group": "prop",
        "width": 9.6,
        "depth": 7.4,
        "target_height": 5.4,
        "strict_footprint": False,
    },
    "Mountain_Overlook_Lodge": {
        "label": "Trạm dừng Đèo Rừng Thông",
        "category": "mountain",
        "group": "building",
        "width": 18.0,
        "depth": 12.0,
        "target_height": 8.8,
        "front_plinth_y": -6.00,
        "strict_footprint": True,
    },
    "Mountain_Viewing_Deck": {
        "label": "Đài vọng cảnh gỗ sườn đèo",
        "category": "mountain",
        "group": "building",
        "width": 14.0,
        "depth": 6.8,
        "target_height": 4.8,
        "front_plinth_y": -3.40,
        "strict_footprint": True,
    },
}


# =============================================================================
# GEOMETRY PRIMITIVE HELPERS
# =============================================================================

def reg_poly(cx, cy, z, radius, sides, phase=0.0):
    """CCW regular polygon ring in XY plane at height z."""
    return [
        (cx + radius * math.cos(phase + math.tau * i / sides),
         cy + radius * math.sin(phase + math.tau * i / sides),
         z)
        for i in range(sides)
    ]


def oct_radius(flat_to_flat):
    """Circumradius of an octagon with phase=pi/8 whose flat faces span flat_to_flat."""
    return (flat_to_flat * 0.5) / math.cos(math.pi / 8.0)


def poly_prism(mesh, ring_bot, ring_top, mat, smooth_sides=False, cap_bot=True, cap_top=True):
    """Watertight frustum/prism connecting CCW bottom ring and CCW top ring of equal length."""
    n = len(ring_bot)
    verts = list(ring_bot) + list(ring_top)
    faces = []
    smooth = []
    if cap_bot:
        faces.append(tuple(reversed(range(n))))
        smooth.append(False)
    if cap_top:
        faces.append(tuple(range(n, 2 * n)))
        smooth.append(False)
    for i in range(n):
        j = (i + 1) % n
        faces.append((i, j, n + j, n + i))
        smooth.append(smooth_sides)
    mesh.add(verts, faces, mat, smooth)


def poly_ring(mesh, outer_bot, outer_top, inner_bot, inner_top, mat, smooth_sides=False):
    """Watertight hollow polygonal ring (basin walls, rims, planters)."""
    n = len(outer_bot)
    verts = list(outer_bot) + list(outer_top) + list(inner_top) + list(inner_bot)
    faces = []
    smooth = []
    for i in range(n):
        j = (i + 1) % n
        faces.append((i, j, n + j, n + i))
        smooth.append(smooth_sides)
        faces.append((n + i, n + j, 2 * n + j, 2 * n + i))
        smooth.append(False)
        faces.append((2 * n + i, 2 * n + j, 3 * n + j, 3 * n + i))
        smooth.append(smooth_sides)
        faces.append((3 * n + i, 3 * n + j, j, i))
        smooth.append(False)
    mesh.add(verts, faces, mat, smooth)


def cone_cap(mesh, ring_bot, apex, mat, smooth_sides=False, cap_bot=True):
    """Watertight pyramid/cone from CCW ring_bot up to apex point."""
    n = len(ring_bot)
    verts = list(ring_bot) + [tuple(apex)]
    faces = []
    smooth = []
    if cap_bot:
        faces.append(tuple(reversed(range(n))))
        smooth.append(False)
    for i in range(n):
        j = (i + 1) % n
        faces.append((i, j, n))
        smooth.append(smooth_sides)
    mesh.add(verts, faces, mat, smooth)


def tri_prism(mesh, p0, p1, p2, thickness, mat):
    """Watertight 3D triangular gable slab centered on triangle (p0, p1, p2) with thickness along its normal."""
    v0, v1, v2 = Vector(p0), Vector(p1), Vector(p2)
    n = (v1 - v0).cross(v2 - v0)
    if n.length < 1e-7:
        return
    half = n.normalized() * (thickness * 0.5)
    verts = [
        tuple(v0 - half), tuple(v1 - half), tuple(v2 - half),
        tuple(v0 + half), tuple(v1 + half), tuple(v2 + half),
    ]
    faces = [
        (2, 1, 0),
        (3, 4, 5),
        (0, 1, 4, 3),
        (1, 2, 5, 4),
        (2, 0, 3, 5),
    ]
    mesh.add(verts, faces, mat, False)


def rotated_box(mesh, center, size, mat, yaw=0.0, pitch=0.0, roll=0.0):
    """Axis-aligned box rotated by Euler (roll, pitch, yaw) radians around its center."""
    cx, cy, cz = center
    hx, hy, hz = size[0] * 0.5, size[1] * 0.5, size[2] * 0.5
    rot = Euler((roll, pitch, yaw), "XYZ").to_matrix()
    local = [
        Vector((sx * hx, sy * hy, sz * hz))
        for sz in (-1, 1)
        for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))
    ]
    origin = Vector((cx, cy, cz))
    verts = [tuple(origin + (rot @ pt)) for pt in local]
    faces = [(3, 2, 1, 0), (4, 5, 6, 7)]
    faces.extend((i, (i + 1) % 4, (i + 1) % 4 + 4, i + 4) for i in range(4))
    mesh.add(verts, faces, mat, False)


def curved_tube(mesh, pts, radii, mat, sides=10, cap_start=True, cap_end=True, smooth=True):
    """Sweep a smooth, twist-free tube along 3D polyline pts with per-point radii."""
    pts = [Vector(p) for p in pts]
    if isinstance(radii, (int, float)):
        radii = [float(radii)] * len(pts)
    clean_pts = [pts[0]]
    clean_rad = [radii[0]]
    for p, r in zip(pts[1:], radii[1:]):
        if (p - clean_pts[-1]).length > 1e-4:
            clean_pts.append(p)
            clean_rad.append(r)
    if len(clean_pts) < 2:
        return

    tangents = []
    m = len(clean_pts)
    for i in range(m):
        if i == 0:
            t = (clean_pts[1] - clean_pts[0]).normalized()
        elif i == m - 1:
            t = (clean_pts[-1] - clean_pts[-2]).normalized()
        else:
            t1 = (clean_pts[i] - clean_pts[i - 1]).normalized()
            t2 = (clean_pts[i + 1] - clean_pts[i]).normalized()
            t = t1 + t2
            t = t.normalized() if t.length > 1e-5 else t2
        tangents.append(t)

    # Parallel transport frame to keep cross-sections twist-free
    t0 = tangents[0]
    ref = Vector((0.0, 0.0, 1.0)) if abs(t0.z) < 0.90 else Vector((0.0, 1.0, 0.0))
    n_vec = t0.cross(ref).normalized()
    b_vec = t0.cross(n_vec).normalized()
    frames = [(n_vec, b_vec)]
    for i in range(1, m):
        prev_t = tangents[i - 1]
        cur_t = tangents[i]
        axis = prev_t.cross(cur_t)
        if axis.length > 1e-6:
            angle = math.acos(max(-1.0, min(1.0, prev_t.dot(cur_t))))
            rot = Matrix.Rotation(angle, 3, axis.normalized())
            n_vec = (rot @ n_vec).normalized()
        n_vec = (n_vec - cur_t * n_vec.dot(cur_t)).normalized()
        b_vec = cur_t.cross(n_vec).normalized()
        frames.append((n_vec, b_vec))

    verts = []
    for p, r, (nv, bv) in zip(clean_pts, clean_rad, frames):
        for i in range(sides):
            ang = math.tau * i / sides
            verts.append(tuple(p + (nv * math.cos(ang) + bv * math.sin(ang)) * r))

    faces = []
    smooth_flags = []
    for seg in range(m - 1):
        base = seg * sides
        for i in range(sides):
            j = (i + 1) % sides
            faces.append((base + i, base + j, base + sides + j, base + sides + i))
            smooth_flags.append(smooth)
    if cap_start:
        faces.append(tuple(reversed(range(sides))))
        smooth_flags.append(False)
    if cap_end:
        last = (m - 1) * sides
        faces.append(tuple(range(last, last + sides)))
        smooth_flags.append(False)
    mesh.add(verts, faces, mat, smooth_flags)


def add_text_fit_clean(mesh, label, center_x, y_plane, center_z, max_w, max_h, size, mat,
                       typeface=None, facing_back=False):
    """Create crisp triangulated Vietnamese font mesh guaranteed free of degenerate faces."""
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
    obj.rotation_euler.x = math.pi / 2.0
    if facing_back:
        obj.rotation_euler.z = math.pi
    graph = bpy.context.evaluated_depsgraph_get()
    graph.update()
    evaluated = obj.evaluated_get(graph)
    raw = evaluated.to_mesh()
    if raw is not None and len(raw.vertices) > 0 and len(raw.polygons) > 0:
        bm = bmesh.new()
        bm.from_mesh(raw)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.verts.ensure_lookup_table()
        world_m = evaluated.matrix_world
        pts = [world_m @ v.co for v in bm.verts]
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
        want_y = 1.0 if facing_back else -1.0
        valid_faces = []
        for f in bm.faces:
            idx = tuple(v.index for v in f.verts)
            if len(idx) != 3:
                continue
            p0 = Vector(transformed[idx[0]])
            p1 = Vector(transformed[idx[1]])
            p2 = Vector(transformed[idx[2]])
            cr = (p1 - p0).cross(p2 - p0)
            if cr.length < 2e-6:
                continue
            if cr.y * want_y < 0.0:
                idx = (idx[0], idx[2], idx[1])
            valid_faces.append(idx)
        if valid_faces:
            mesh.add(transformed, valid_faces, mat, False)
        bm.free()
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(font)


def sign_board_clean(mesh, label, x, y_text, z, board_w, board_h, size,
                     bg="dark", fg="white", depth=0.14, accent=None, typeface=None, facing_back=False):
    """Sign backing board + proud triangulated Vietnamese text (>=0.035m offset)."""
    sign_dir = 1.0 if facing_back else -1.0
    board_front = y_text - sign_dir * 0.035
    board_center_y = board_front - sign_dir * (depth * 0.5)
    mesh.box((x, board_center_y, z), (board_w, depth, board_h), bg, min(0.035, depth * 0.25))
    if accent is not None:
        rail_y = board_front + sign_dir * 0.014
        for edge in (-1, 1):
            mesh.box((x, rail_y, z + edge * (board_h * 0.5 - 0.05)), (board_w - 0.08, 0.028, 0.065), accent)
    add_text_fit_clean(
        mesh, label, x, y_text, z,
        max_w=board_w - 0.48, max_h=board_h - 0.22,
        size=size, mat=fg, typeface=typeface, facing_back=facing_back,
    )


def foliage_puff(mesh, center, radii, mat, seed=0.0, sides=11, rings=6, lump=0.14):
    """Sculpted organic broadleaf canopy puff with subtle lobe variation."""
    cx, cy, cz = center
    rx, ry, rz = radii
    verts = []
    # Bottom pole
    b_scale = 1.0 + lump * 0.4 * math.sin(seed * 3.1)
    verts.append((cx, cy, cz - rz * 0.78 * b_scale))
    for r_i in range(1, rings):
        theta = -math.pi * 0.42 + math.pi * 0.92 * (r_i / rings)
        ct = math.cos(theta)
        st = math.sin(theta)
        for s_i in range(sides):
            phi = math.tau * s_i / sides + seed * 0.37
            disp = 1.0 + lump * (
                0.55 * math.sin(3.0 * phi + seed * 2.1 + r_i * 1.1)
                + 0.45 * math.cos(2.0 * phi - seed * 1.7 + theta * 2.4)
            )
            vx = cx + rx * ct * math.cos(phi) * disp
            vy = cy + ry * ct * math.sin(phi) * disp
            vz = cz + rz * st * (0.94 + 0.08 * math.sin(2.0 * phi + seed))
            verts.append((vx, vy, vz))
    # Top pole
    t_scale = 1.0 + lump * 0.35 * math.cos(seed * 2.3)
    verts.append((cx, cy, cz + rz * t_scale))

    top_idx = len(verts) - 1
    last_ring = top_idx - sides
    faces = [(0, 1 + (i + 1) % sides, 1 + i) for i in range(sides)]
    for base in range(1, last_ring, sides):
        for i in range(sides):
            j = (i + 1) % sides
            faces.append((base + i, base + j, base + sides + j, base + sides + i))
    faces.extend((last_ring + i, last_ring + (i + 1) % sides, top_idx) for i in range(sides))
    mesh.add(verts, faces, mat, True)


def deformed_boulder(mesh, center, radii, mat, seed=0.0, sides=14, rings=7,
                     flat_bottom_z=0.0, crag=0.20, yaw=0.0):
    """Faceted mountain boulder with wide, strictly flat grounded base at z = flat_bottom_z."""
    cx, cy, cz = center
    rx, ry, rz = radii
    cyaw, syaw = math.cos(yaw), math.sin(yaw)

    def rock_disp(phi, u):
        # Deterministic angular strata + craggy faceting
        return (
            1.0
            + crag * 0.50 * math.sin(3.0 * phi + seed * 2.7 + u * 2.2)
            + crag * 0.32 * math.cos(5.0 * phi - seed * 1.9 + u * 3.5)
            + crag * 0.18 * math.sin(2.0 * phi + seed * 4.3 - u * 4.1)
        )

    ring_verts = []
    for r_i in range(rings):
        # u goes from 0.0 (flat grounded base) to ~0.94 (near crown)
        u = r_i / float(rings)
        # Profile: broad flared base tapering naturally to sculpted summit shoulder
        if r_i == 0:
            r_profile = 0.96
            z_level = flat_bottom_z
        else:
            theta = u * (math.pi * 0.5)
            r_profile = max(0.18, math.cos(theta * 0.96) * (1.0 + 0.06 * math.sin(u * math.pi)))
            z_level = flat_bottom_z + (cz + rz - flat_bottom_z) * math.sin(theta)
        ring = []
        for s_i in range(sides):
            phi = math.tau * s_i / sides + seed * 0.41
            d = rock_disp(phi, u)
            lx = rx * r_profile * math.cos(phi) * d
            ly = ry * r_profile * math.sin(phi) * d
            wx = cx + lx * cyaw - ly * syaw
            wy = cy + lx * syaw + ly * cyaw
            if r_i == 0:
                wz = flat_bottom_z
            else:
                z_jit = rz * 0.07 * math.sin(4.0 * phi + seed * 3.1 + r_i)
                wz = max(flat_bottom_z + 0.08 * r_i, z_level + z_jit)
            ring.append((wx, wy, wz))
        ring_verts.append(ring)

    # Summit apex (slightly offset for natural crag character)
    apex_x = cx + rx * 0.08 * math.sin(seed * 1.7)
    apex_y = cy + ry * 0.08 * math.cos(seed * 2.3)
    apex_z = max(flat_bottom_z + 0.35, cz + rz)

    verts = []
    for ring in ring_verts:
        verts.extend(ring)
    apex_idx = len(verts)
    verts.append((apex_x, apex_y, apex_z))

    faces = []
    # Flat bottom cap (normal -Z)
    faces.append(tuple(reversed(range(sides))))
    for r_i in range(rings - 1):
        b0 = r_i * sides
        b1 = (r_i + 1) * sides
        for i in range(sides):
            j = (i + 1) % sides
            faces.append((b0 + i, b0 + j, b1 + j, b1 + i))
    last = (rings - 1) * sides
    for i in range(sides):
        j = (i + 1) % sides
        faces.append((last + i, last + j, apex_idx))
    # Flat-shaded faces give crisp natural granite facets
    mesh.add(verts, faces, mat, False)


def parasol(mesh, cx, cy, z_base, height=2.45, radius=1.18, mat1="fabric_teal", mat2="warm_white"):
    """Striped octagonal patio café parasol with stone base and scalloped canopy."""
    mesh.tube((cx, cy, z_base), (cx, cy, z_base + 0.14), 0.24, "sandstone", 0.20, 12)
    mesh.tube((cx, cy, z_base + 0.12), (cx, cy, z_base + height - 0.08), 0.036, "wood_dark", 0.032, 8)
    sides = 8
    z_eave = z_base + height - 0.44
    z_apex = z_base + height
    rim = reg_poly(cx, cy, z_eave, radius, sides, math.pi / 8.0)
    rim_in = reg_poly(cx, cy, z_eave - 0.035, radius - 0.04, sides, math.pi / 8.0)
    apex_top = (cx, cy, z_apex)
    apex_bot = (cx, cy, z_apex - 0.045)
    for i in range(sides):
        j = (i + 1) % sides
        m = mat1 if i % 2 == 0 else mat2
        # Top triangular gore + bottom triangular gore + valance edge (watertight!)
        p0, p1 = rim[i], rim[j]
        q0, q1 = rim_in[i], rim_in[j]
        mesh.add([p0, p1, apex_top], [(0, 1, 2)], m, False)
        mesh.add([q1, q0, apex_bot], [(0, 1, 2)], m, False)
        # Hanging valance skirt
        v0 = (p0[0], p0[1], z_eave - 0.15)
        v1 = (p1[0], p1[1], z_eave - 0.15)
        w0 = (q0[0], q0[1], z_eave - 0.15)
        w1 = (q1[0], q1[1], z_eave - 0.15)
        mesh.add(
            [p0, p1, v1, v0, q0, q1, w1, w0],
            [(0, 3, 2, 1), (4, 5, 6, 7), (2, 3, 7, 6)],
            m,
            False,
        )
    mesh.ellipsoid((cx, cy, z_apex + 0.03), (0.06, 0.06, 0.06), "gold_trim", 8, 5)


def patio_cafe_set(mesh, cx, cy, z_base, parasol_mat="fabric_teal", table_yaw=0.0):
    """Round café patio table + 3 charming chairs + striped parasol."""
    # Table pedestal & marble top
    mesh.tube((cx, cy, z_base), (cx, cy, z_base + 0.06), 0.28, "dark", 0.24, 12)
    mesh.tube((cx, cy, z_base + 0.05), (cx, cy, z_base + 0.72), 0.055, "dark", 0.048, 10)
    mesh.tube((cx, cy, z_base + 0.71), (cx, cy, z_base + 0.77), 0.56, "marble", 0.56, 16)
    mesh.tube((cx, cy, z_base + 0.70), (cx, cy, z_base + 0.72), 0.57, "wood_dark", 0.57, 16)
    # 3 chairs arranged radially around table
    for k in range(3):
        ang = table_yaw + k * (math.tau / 3.0)
        dist = 0.74
        chx = cx + math.cos(ang) * dist
        chy = cy + math.sin(ang) * dist
        # Chair faces inward toward table
        face_yaw = ang + math.pi * 0.5
        # 4 slim dark legs
        rot = Matrix.Rotation(face_yaw, 3, "Z")
        for lx in (-0.17, 0.17):
            for ly in (-0.17, 0.17):
                p_bot = Vector((chx, chy, z_base)) + rot @ Vector((lx, ly, 0.0))
                p_top = Vector((chx, chy, z_base + 0.45)) + rot @ Vector((lx, ly, 0.0))
                mesh.tube(p_bot, p_top, 0.020, "dark", sides=6)
        rotated_box(mesh, (chx, chy, z_base + 0.46), (0.42, 0.42, 0.045), "wood_warm", yaw=face_yaw)
        # Backrest posts & slats on outward edge (+Y in chair local space -> outward along radial)
        for lx in (-0.17, 0.17):
            p_b = Vector((chx, chy, z_base + 0.46)) + rot @ Vector((lx, -0.18, 0.0))
            p_t = Vector((chx, chy, z_base + 0.86)) + rot @ Vector((lx, -0.21, 0.0))
            mesh.tube(p_b, p_t, 0.020, "dark", sides=6)
        for sz in (0.64, 0.79):
            p_s = Vector((chx, chy, z_base + sz)) + rot @ Vector((0.0, -0.195, 0.0))
            rotated_box(mesh, tuple(p_s), (0.40, 0.035, 0.10), "wood_warm", yaw=face_yaw)
    parasol(mesh, cx, cy, z_base + 0.75, height=1.78, radius=1.12, mat1=parasol_mat, mat2="warm_white")


# =============================================================================
# 1. PARK FOUNTAIN (~8.4 x 8.4 x 4.2m)
# =============================================================================

def park_fountain(mesh, typeface=None):
    phase = math.pi / 8.0
    sides = 8

    # Octagonal stepped stone base apron (exact 8.40 x 8.40m footprint)
    r_step1 = oct_radius(8.40)
    r_step2 = oct_radius(7.68)
    poly_prism(mesh, reg_poly(0, 0, 0.00, r_step1, sides, phase),
               reg_poly(0, 0, 0.16, r_step1 - 0.04, sides, phase), "sandstone")
    poly_prism(mesh, reg_poly(0, 0, 0.16, r_step2, sides, phase),
               reg_poly(0, 0, 0.30, r_step2 - 0.03, sides, phase), "limestone")

    # Main carved octagonal limestone basin wall + marble sitting coping rim
    r_out = oct_radius(7.04)
    r_in = oct_radius(6.02)
    poly_ring(
        mesh,
        reg_poly(0, 0, 0.30, r_out, sides, phase),
        reg_poly(0, 0, 0.88, r_out, sides, phase),
        reg_poly(0, 0, 0.30, r_in, sides, phase),
        reg_poly(0, 0, 0.88, r_in, sides, phase),
        "limestone",
    )
    # Marble sitting coping rim
    r_cop_out = oct_radius(7.28)
    r_cop_in = oct_radius(5.90)
    poly_ring(
        mesh,
        reg_poly(0, 0, 0.88, r_cop_out, sides, phase),
        reg_poly(0, 0, 0.98, r_cop_out - 0.03, sides, phase),
        reg_poly(0, 0, 0.88, r_cop_in, sides, phase),
        reg_poly(0, 0, 0.98, r_cop_in + 0.02, sides, phase),
        "marble",
    )

    # Carved sandstone corner pilasters & proud decorative panels on all 8 faces
    for i in range(sides):
        ang_corner = phase + math.tau * i / sides
        px = (r_out + 0.03) * math.cos(ang_corner)
        py = (r_out + 0.03) * math.sin(ang_corner)
        rotated_box(mesh, (px, py, 0.59), (0.24, 0.24, 0.58), "sandstone", yaw=ang_corner)
        ang_face = math.tau * (i + 0.5) / sides + phase
        dist_face = 7.04 * 0.5 + 0.035
        fx = dist_face * math.cos(ang_face)
        fy = dist_face * math.sin(ang_face)
        rotated_box(mesh, (fx, fy, 0.59), (0.05, 1.85, 0.34), "sandstone", yaw=ang_face)
        fx2 = (dist_face + 0.025) * math.cos(ang_face)
        fy2 = (dist_face + 0.025) * math.sin(ang_face)
        rotated_box(mesh, (fx2, fy2, 0.59), (0.03, 1.48, 0.20), "marble", yaw=ang_face)

    # Pool floor + vibrant turquoise water surface + white concentric ripple rings
    poly_prism(mesh, reg_poly(0, 0, 0.30, r_in + 0.04, sides, phase),
               reg_poly(0, 0, 0.44, r_in + 0.04, sides, phase), "plaster_teal")
    poly_prism(mesh, reg_poly(0, 0, 0.74, r_in + 0.03, sides, phase),
               reg_poly(0, 0, 0.78, r_in + 0.03, sides, phase), "water_turquoise")

    # Concentric water ripple rings offset >= 0.025m above water (z = 0.805..0.825)
    for r_mid, thick in ((1.18, 0.055), (1.76, 0.050), (2.32, 0.045), (2.78, 0.038)):
        poly_ring(
            mesh,
            reg_poly(0, 0, 0.802, r_mid + thick, 24),
            reg_poly(0, 0, 0.822, r_mid + thick * 0.6, 24),
            reg_poly(0, 0, 0.802, r_mid - thick, 24),
            reg_poly(0, 0, 0.822, r_mid - thick * 0.6, 24),
            "water_foam",
            smooth_sides=True,
        )

    # Central 3-tier sculpted marble fountain column & bowls
    # Submerged octagonal base pedestal
    poly_prism(mesh, reg_poly(0, 0, 0.44, 0.96, sides, phase),
               reg_poly(0, 0, 1.04, 0.78, sides, phase), "marble")
    poly_prism(mesh, reg_poly(0, 0, 1.04, 0.84, sides, phase),
               reg_poly(0, 0, 1.14, 0.74, sides, phase), "gold_trim")

    # Tier 1 stem + grand lower sculpted bowl (z = 1.14..2.06, dia ~3.40m)
    mesh.loft([
        (0, 0, 1.14, 0.64, 0.64),
        (0, 0, 1.32, 0.46, 0.46),
        (0, 0, 1.56, 0.56, 0.56),
        (0, 0, 1.72, 1.25, 1.25),
        (0, 0, 1.94, 1.70, 1.70),
        (0, 0, 2.04, 1.72, 1.72),
    ], "marble", sides=16)
    # Hollow bowl rim & turquoise bowl water
    poly_ring(
        mesh,
        reg_poly(0, 0, 1.96, 1.72, 16),
        reg_poly(0, 0, 2.08, 1.76, 16),
        reg_poly(0, 0, 1.96, 1.54, 16),
        reg_poly(0, 0, 2.08, 1.56, 16),
        "marble",
        smooth_sides=True,
    )
    poly_prism(mesh, reg_poly(0, 0, 1.96, 1.56, 16),
               reg_poly(0, 0, 2.01, 1.56, 16), "water_turquoise", smooth_sides=True)

    # Tier 2 stem + middle sculpted bowl (z = 2.00..2.94, dia ~2.12m)
    mesh.loft([
        (0, 0, 1.99, 0.50, 0.50),
        (0, 0, 2.16, 0.34, 0.34),
        (0, 0, 2.42, 0.38, 0.38),
        (0, 0, 2.60, 0.76, 0.76),
        (0, 0, 2.84, 1.06, 1.06),
        (0, 0, 2.92, 1.08, 1.08),
    ], "marble", sides=16)
    poly_ring(
        mesh,
        reg_poly(0, 0, 2.84, 1.08, 16),
        reg_poly(0, 0, 2.95, 1.11, 16),
        reg_poly(0, 0, 2.84, 0.94, 16),
        reg_poly(0, 0, 2.95, 0.96, 16),
        "marble",
        smooth_sides=True,
    )
    poly_prism(mesh, reg_poly(0, 0, 2.85, 0.96, 16),
               reg_poly(0, 0, 2.89, 0.96, 16), "water_turquoise", smooth_sides=True)
    poly_prism(mesh, reg_poly(0, 0, 2.28, 0.40, 16),
               reg_poly(0, 0, 2.36, 0.40, 16), "gold_trim", smooth_sides=True)

    # Tier 3 stem + crown bowl + gilded nozzle finial (z = 2.88..3.82)
    mesh.loft([
        (0, 0, 2.87, 0.34, 0.34),
        (0, 0, 3.04, 0.22, 0.22),
        (0, 0, 3.22, 0.26, 0.26),
        (0, 0, 3.40, 0.56, 0.56),
        (0, 0, 3.54, 0.58, 0.58),
    ], "marble", sides=14)
    poly_prism(mesh, reg_poly(0, 0, 3.51, 0.48, 14),
               reg_poly(0, 0, 3.56, 0.48, 14), "water_turquoise", smooth_sides=True)
    mesh.loft([
        (0, 0, 3.54, 0.22, 0.22),
        (0, 0, 3.68, 0.14, 0.14),
        (0, 0, 3.80, 0.08, 0.08),
    ], "gold_trim", sides=12)

    # Dynamic arched water-jet plumes (crown spray, upper arcs, basin perimeter arcs, overflow drips)
    # Central crown plume reaching exact H = 4.20m
    mesh.loft([
        (0, 0, 3.79, 0.06, 0.06),
        (0, 0, 3.98, 0.11, 0.11),
        (0, 0, 4.14, 0.15, 0.15),
        (0, 0, 4.20, 0.07, 0.07),
    ], "water_foam", sides=10)

    # 8 top cascading arcs from crown into Tier 2 bowl
    for i in range(8):
        ang = math.tau * i / 8.0
        ca, sa = math.cos(ang), math.sin(ang)
        pts = [
            (0.08 * ca, 0.08 * sa, 4.02),
            (0.32 * ca, 0.32 * sa, 4.12),
            (0.58 * ca, 0.58 * sa, 3.86),
            (0.76 * ca, 0.76 * sa, 3.40),
            (0.84 * ca, 0.84 * sa, 2.88),
        ]
        curved_tube(mesh, pts, [0.032, 0.038, 0.036, 0.032, 0.042], "water_foam", sides=6)

    # 8 bronze outer perimeter nozzles shooting dramatic high parabolic arcs inward into Tier 1
    for i in range(8):
        ang = math.tau * i / 8.0 + math.pi / 8.0
        ca, sa = math.cos(ang), math.sin(ang)
        # Bronze jet head inside basin
        mesh.tube((2.76 * ca, 2.76 * sa, 0.76), (2.56 * ca, 2.56 * sa, 0.94), 0.065, "bronze", 0.040, 8)
        arc_pts = []
        arc_rad = []
        for s in range(9):
            t = s / 8.0
            rr = 2.54 * (1.0 - t) + 1.24 * t
            zz = 0.94 * (1.0 - t) + 2.00 * t + 1.15 * math.sin(math.pi * t)
            arc_pts.append((rr * ca, rr * sa, zz))
            arc_rad.append(0.032 + 0.018 * math.sin(math.pi * t))
        curved_tube(mesh, arc_pts, arc_rad, "water_foam", sides=7)

        # Tier 1 cascading overflow streams splashing down into main basin
        ang2 = ang + math.pi / 8.0
        ca2, sa2 = math.cos(ang2), math.sin(ang2)
        drop_pts = [
            (1.68 * ca2, 1.68 * sa2, 2.04),
            (1.92 * ca2, 1.92 * sa2, 1.88),
            (2.12 * ca2, 2.12 * sa2, 1.40),
            (2.22 * ca2, 2.22 * sa2, 0.80),
        ]
        curved_tube(mesh, drop_pts, [0.040, 0.036, 0.034, 0.048], "water_foam", sides=6)
        # Small splash ring where overflow hits main pool
        poly_ring(
            mesh,
            reg_poly(2.22 * ca2, 2.22 * sa2, 0.804, 0.22, 10),
            reg_poly(2.22 * ca2, 2.22 * sa2, 0.824, 0.20, 10),
            reg_poly(2.22 * ca2, 2.22 * sa2, 0.804, 0.13, 10),
            reg_poly(2.22 * ca2, 2.22 * sa2, 0.824, 0.15, 10),
            "water_foam",
        )


# =============================================================================
# 2. PARK GAZEBO (~7.2 x 7.2 x 5.8m)
# =============================================================================

def park_gazebo(mesh, typeface=None):
    phase = math.pi / 8.0
    sides = 8

    # 2-Step Octagonal Stone Plinth (exact 7.20 x 7.20m footprint)
    r_step1 = oct_radius(7.20)
    r_step2 = oct_radius(6.48)
    poly_prism(mesh, reg_poly(0, 0, 0.00, r_step1, sides, phase),
               reg_poly(0, 0, 0.22, r_step1 - 0.03, sides, phase), "sandstone")
    poly_prism(mesh, reg_poly(0, 0, 0.22, r_step2, sides, phase),
               reg_poly(0, 0, 0.44, r_step2 - 0.02, sides, phase), "limestone")
    # Decorative inlaid floor medallion proud by 0.025m
    poly_prism(mesh, reg_poly(0, 0, 0.44, 1.85, sides, phase),
               reg_poly(0, 0, 0.465, 1.80, sides, phase), "warm_white")
    poly_prism(mesh, reg_poly(0, 0, 0.465, 0.92, sides, phase),
               reg_poly(0, 0, 0.488, 0.88, sides, phase), "sandstone")

    # 8 Classical White & Oiled-Wood Columns at octagon corners
    r_col = oct_radius(5.64)
    col_pts = []
    for i in range(sides):
        ang = phase + math.tau * i / sides
        cx = r_col * math.cos(ang)
        cy = r_col * math.sin(ang)
        col_pts.append((cx, cy, ang))
        # Stone plinth base block
        rotated_box(mesh, (cx, cy, 0.68), (0.38, 0.38, 0.48), "warm_white", yaw=ang)
        rotated_box(mesh, (cx, cy, 0.94), (0.42, 0.42, 0.06), "sandstone", yaw=ang)
        # Oiled-wood lower shaft accent + crisp white tapered upper column
        mesh.tube((cx, cy, 0.96), (cx, cy, 1.48), 0.145, "wood", 0.135, 12)
        mesh.tube((cx, cy, 1.46), (cx, cy, 3.24), 0.130, "warm_white", 0.112, 12)
        mesh.tube((cx, cy, 3.18), (cx, cy, 3.27), 0.140, "gold_trim", 0.145, 12)
        rotated_box(mesh, (cx, cy, 3.35), (0.34, 0.34, 0.14), "warm_white", yaw=ang)

    # Octagonal ring beam & ornamental cornice frieze (z = 3.42..3.72)
    r_beam_out = oct_radius(5.96)
    r_beam_in = oct_radius(5.32)
    poly_ring(
        mesh,
        reg_poly(0, 0, 3.42, r_beam_out, sides, phase),
        reg_poly(0, 0, 3.68, r_beam_out, sides, phase),
        reg_poly(0, 0, 3.42, r_beam_in, sides, phase),
        reg_poly(0, 0, 3.68, r_beam_in, sides, phase),
        "warm_white",
    )
    poly_ring(
        mesh,
        reg_poly(0, 0, 3.50, r_beam_out + 0.03, sides, phase),
        reg_poly(0, 0, 3.59, r_beam_out + 0.03, sides, phase),
        reg_poly(0, 0, 3.50, r_beam_out - 0.01, sides, phase),
        reg_poly(0, 0, 3.59, r_beam_out - 0.01, sides, phase),
        "wood_dark",
    )

    # Ornamental balustrades on 6 sides (leave bay i=1 [+Y rear] & bay i=5 [-Y front] open!)
    # Check angles: phase=pi/8:
    # i=0 (22.5°) -> i=1 (67.5°): mid=45° (+X,+Y)
    # i=1 (67.5°) -> i=2 (112.5°): mid=90° (+Y REAR entrance!)
    # i=5 (247.5°) -> i=6 (292.5°): mid=270° (-Y FRONT entrance!)
    open_bays = {1, 5}
    bench_bays = {0, 3, 4, 7}  # Built-in wooden benches inside 4 side/diagonal bays

    for i in range(sides):
        j = (i + 1) % sides
        p0 = Vector((col_pts[i][0], col_pts[i][1], 0.0))
        p1 = Vector((col_pts[j][0], col_pts[j][1], 0.0))
        mid = (p0 + p1) * 0.5
        edge_vec = p1 - p0
        edge_len = edge_vec.length
        yaw_edge = math.atan2(edge_vec.y, edge_vec.x)
        inward = Vector((-mid.x, -mid.y, 0.0)).normalized()

        # Decorative timber knee braces at top of every bay
        for end_pt, dir_sign in ((p0, 1.0), (p1, -1.0)):
            b_start = end_pt + Vector((0, 0, 2.86))
            b_end = end_pt + edge_vec.normalized() * (dir_sign * 0.52) + Vector((0, 0, 3.44))
            mesh.tube(b_start, b_end, 0.048, "wood_dark", sides=6)

        if i in open_bays:
            # Framing stone step cheek curbs at entrance steps
            for side_s in (-1.0, 1.0):
                cp = mid + edge_vec.normalized() * (side_s * (edge_len * 0.45)) - inward * 0.34
                rotated_box(mesh, (cp.x, cp.y, 0.22), (0.20, 0.62, 0.44), "sandstone", yaw=yaw_edge)
            continue

        # Balustrade bottom rail, top oiled-wood rail, and 7 turned white balusters
        rotated_box(mesh, (mid.x, mid.y, 0.56), (edge_len - 0.30, 0.14, 0.14), "warm_white", yaw=yaw_edge)
        rotated_box(mesh, (mid.x, mid.y, 1.24), (edge_len - 0.24, 0.18, 0.08), "wood_dark", yaw=yaw_edge)
        for k in range(7):
            t = 0.14 + 0.72 * (k / 6.0)
            bp = p0.lerp(p1, t)
            mesh.tube((bp.x, bp.y, 0.62), (bp.x, bp.y, 1.21), 0.036, "warm_white", 0.032, 8)
            mesh.ellipsoid((bp.x, bp.y, 0.92), (0.052, 0.052, 0.065), "warm_white", 8, 5)

        # Built-in wooden benches along interior of bench_bays
        if i in bench_bays:
            seat_c = mid + inward * 0.34
            # 3 dark-wood bench leg supports
            for t in (0.22, 0.50, 0.78):
                lp = p0.lerp(p1, t) + inward * 0.34
                rotated_box(mesh, (lp.x, lp.y, 0.66), (0.09, 0.44, 0.44), "wood_dark", yaw=yaw_edge)
            # 3 oiled-wood seat slats + backrest slat
            for off in (-0.14, 0.0, 0.14):
                sp = seat_c + inward * off
                rotated_box(mesh, (sp.x, sp.y, 0.90), (edge_len - 0.46, 0.11, 0.05), "wood_warm", yaw=yaw_edge)
            bp = mid + inward * 0.11
            rotated_box(mesh, (bp.x, bp.y, 1.12), (edge_len - 0.46, 0.05, 0.16), "wood_warm", yaw=yaw_edge)

    # Warm central hanging gazebo lantern inside ceiling
    mesh.tube((0, 0, 3.22), (0, 0, 3.85), 0.025, "dark", sides=6)
    mesh.box((0, 0, 3.06), (0.34, 0.34, 0.36), "dark", 0.03)
    mesh.box((0, 0, 3.06), (0.24, 0.24, 0.26), "lamp", 0.02)

    # Exposed timber roof rafters radiating inside eaves
    r_eave = oct_radius(7.04)
    for i in range(sides):
        ang = phase + math.tau * i / sides
        mesh.tube((0.0, 0.0, 4.70), (r_eave * 0.96 * math.cos(ang), r_eave * 0.96 * math.sin(ang), 3.64),
                  0.065, "wood_dark", sides=6)

    # Lower tiered terracotta hipped roof (z = 3.66..4.84)
    r_tier1_top = oct_radius(2.74)
    poly_prism(mesh, reg_poly(0, 0, 3.64, r_eave, sides, phase),
               reg_poly(0, 0, 3.74, r_eave, sides, phase), "wood_dark")
    poly_prism(mesh, reg_poly(0, 0, 3.72, r_eave, sides, phase),
               reg_poly(0, 0, 4.82, r_tier1_top, sides, phase), "roof")
    # 8 raised terracotta hip ridge rolls
    for i in range(sides):
        ang = phase + math.tau * i / sides
        ca, sa = math.cos(ang), math.sin(ang)
        mesh.tube((r_eave * ca, r_eave * sa, 3.75), (r_tier1_top * ca, r_tier1_top * sa, 4.85),
                  0.065, "roof", 0.055, 8)

    # Clerestory octagonal lantern cupola (z = 4.78..5.16)
    r_cup = oct_radius(2.26)
    poly_prism(mesh, reg_poly(0, 0, 4.78, r_cup, sides, phase),
               reg_poly(0, 0, 5.14, r_cup, sides, phase), "warm_white")
    poly_prism(mesh, reg_poly(0, 0, 4.84, r_cup - 0.10, sides, phase),
               reg_poly(0, 0, 5.08, r_cup - 0.10, sides, phase), "lamp")
    for i in range(sides):
        ang = phase + math.tau * i / sides
        mesh.tube((r_cup * math.cos(ang), r_cup * math.sin(ang), 4.78),
                  (r_cup * math.cos(ang), r_cup * math.sin(ang), 5.16), 0.055, "wood_dark", sides=6)

    # Upper pagoda-style terracotta cap roof + sculpted bronze/gold finial reaching exact H = 5.80m
    r_cap = oct_radius(2.94)
    poly_prism(mesh, reg_poly(0, 0, 5.10, r_cap, sides, phase),
               reg_poly(0, 0, 5.17, r_cap, sides, phase), "wood_dark")
    cone_cap(mesh, reg_poly(0, 0, 5.16, r_cap, sides, phase), (0, 0, 5.58), "roof")
    for i in range(sides):
        ang = phase + math.tau * i / sides
        mesh.tube((r_cap * math.cos(ang), r_cap * math.sin(ang), 5.18), (0, 0, 5.58), 0.042, "roof", 0.028, 6)
    mesh.tube((0, 0, 5.52), (0, 0, 5.80), 0.06, "gold_trim", 0.015, 10)
    mesh.ellipsoid((0, 0, 5.65), (0.11, 0.11, 0.09), "bronze", 10, 6)


# =============================================================================
# 3. PARK PERGOLA (~10.4 x 4.2 x 3.6m)
# =============================================================================

def park_pergola(mesh, typeface=None):
    # Paved stone walkway base (exact 10.40 x 4.20m footprint)
    mesh.box((0.0, 0.0, 0.045), (10.40, 4.20, 0.09), "pavement", 0.02)
    # Decorative alternating stepping stone slabs along central walk (proud z = 0.09..0.112)
    for k in range(11):
        sx = -4.60 + k * 0.92
        mesh.box((sx, 0.0, 0.101), (0.76, 2.36, 0.022), "pavement_alt" if k % 2 == 0 else "limestone", 0.008)

    # Flanking low stone planter beds on -Y and +Y sides (y in [-2.08, -1.26] and [+1.26, +2.08])
    for side in (-1, 1):
        py = side * 1.67
        # Planter outer sandstone body (segmented into 2 long wings with small decorative break)
        for wx in (-2.58, 2.58):
            mesh.box((wx, py, 0.30), (5.08, 0.80, 0.44), "sandstone", 0.03)
            mesh.box((wx, py, 0.54), (5.16, 0.86, 0.06), "limestone", 0.02)
            # Soil & lush overflowing planter bushes
            mesh.box((wx, py, 0.56), (4.80, 0.56, 0.04), "dirt")
            for b_i in range(9):
                bx = wx - 2.15 + b_i * 0.54
                seed = bx * 1.7 + side * 3.1
                rx = 0.38 + 0.07 * math.sin(seed)
                ry = 0.30 + 0.05 * math.cos(seed)
                rz = 0.24 + 0.06 * (b_i % 3)
                foliage_puff(
                    mesh, (bx, py + 0.04 * math.sin(seed), 0.72 + 0.04 * (b_i % 2)),
                    (rx, ry, rz),
                    ("leaf_deep", "leaf_mid", "leaf_bright")[b_i % 3],
                    seed=seed, sides=8, rings=5, lump=0.16,
                )
                if b_i % 2 == 0:
                    f_mat = ("blossom_coral", "blossom_yellow", "blossom_ivory", "blossom_magenta")[b_i % 4]
                    mesh.ellipsoid((bx + 0.06, py - side * 0.12, 0.90 + 0.04 * (b_i % 2)),
                                   (0.13, 0.12, 0.10), f_mat, 7, 4)

    # 5 Pairs of Oiled-Wood Arched Trellis Columns & Curved Arches
    arch_xs = (-4.60, -2.30, 0.0, 2.30, 4.60)
    post_y = 1.66
    for idx, ax in enumerate(arch_xs):
        for side in (-1, 1):
            # Stone column pedestal
            mesh.box((ax, side * post_y, 0.38), (0.36, 0.36, 0.60), "limestone", 0.025)
            mesh.box((ax, side * post_y, 0.70), (0.42, 0.42, 0.06), "sandstone", 0.015)
            # Main oiled-wood vertical post
            mesh.box((ax, side * post_y, 1.62), (0.17, 0.17, 1.84), "wood_dark", 0.015)
            # Diagonal timber knee brace along walkway
            if idx < len(arch_xs) - 1:
                mesh.tube((ax, side * post_y, 2.08), (ax + 0.48, side * post_y, 2.52), 0.045, "wood_dark", sides=6)
            if idx > 0:
                mesh.tube((ax, side * post_y, 2.08), (ax - 0.48, side * post_y, 2.52), 0.045, "wood_dark", sides=6)

        # Graceful arched laminated-wood overhead rib spanning y = -1.66 .. +1.66
        arch_pts = []
        for s in range(13):
            t = s / 12.0
            ang = math.pi * (1.0 - t)  # pi -> 0
            ay = -post_y * math.cos(ang)
            az = 2.48 + 0.96 * math.sin(ang)
            arch_pts.append((ax, ay, az))
        curved_tube(mesh, arch_pts, 0.082, "wood_dark", sides=8)
        # Decorative scrolled arch eave tails
        for side in (-1, 1):
            mesh.tube((ax, side * post_y, 2.50), (ax, side * 1.98, 2.38), 0.065, "wood_dark", 0.045, 8)

    # Side longitudinal beams + crisscross wood trellis panels between posts
    for side in (-1, 1):
        sy = side * post_y
        mesh.box((0.0, sy, 2.52), (10.16, 0.16, 0.16), "wood_dark", 0.018)
        for seg_i in range(len(arch_xs) - 1):
            x0, x1 = arch_xs[seg_i], arch_xs[seg_i + 1]
            # Leave central bay open on both sides for easy cross-walkway entry!
            if seg_i in (1, 2):
                # Decorative high trellis frieze only
                for k in range(5):
                    tx = x0 + 0.25 + (x1 - x0 - 0.50) * k / 4.0
                    mesh.box((tx, sy, 2.26), (0.045, 0.045, 0.44), "wood")
                mesh.box(((x0 + x1) * 0.5, sy, 2.06), (x1 - x0 - 0.18, 0.06, 0.06), "wood")
            else:
                # Full climbing-vine wooden diamond lattice panel
                for k in range(4):
                    t = (k + 0.5) / 4.0
                    xx = x0 + (x1 - x0) * t
                    mesh.tube((xx - 0.38, sy, 0.85), (xx + 0.38, sy, 2.44), 0.025, "wood", sides=5)
                    mesh.tube((xx + 0.38, sy, 0.85), (xx - 0.38, sy, 2.44), 0.025, "wood", sides=5)

    # Longitudinal arched purlins spanning full 10.2m roof curve
    for p_i in range(7):
        ang = math.pi * (0.14 + 0.72 * p_i / 6.0)
        py = -post_y * math.cos(ang)
        pz = 2.54 + 0.96 * math.sin(ang)
        mesh.tube((-5.08, py, pz), (5.08, py, pz), 0.046, "wood", sides=6)

    # Climbing vine trunks + Lush Overhead Green Vine Canopy & Coral/Yellow/Ivory Flower Clusters
    for idx, ax in enumerate(arch_xs):
        for side in (-1, 1):
            sy = side * (post_y - 0.06)
            vine_pts = [
                (ax + 0.08 * side, sy, 0.58),
                (ax - 0.12 * side, sy - 0.08 * side, 1.25),
                (ax + 0.10 * side, sy + 0.06 * side, 1.95),
                (ax, sy - 0.14 * side, 2.56),
            ]
            curved_tube(mesh, vine_pts, [0.040, 0.032, 0.026, 0.022], "bark", sides=6)

    # Lush organic vine canopy draped richly along the arched roof (strictly inside [-5.20,5.20] x [-2.10,2.10], Z <= 3.60)
    blossom_mats = ("blossom_coral", "blossom_yellow", "blossom_ivory", "blossom_coral", "blossom_magenta")
    leaf_mats = ("leaf_deep", "leaf_mid", "leaf_bright")
    # Dense continuous vine garlands spanning the arches
    for k in range(44):
        u = (k + 0.5) / 44.0
        vx = -4.38 + 8.76 * u
        # Wave across the arch so thick lush vine garlands weave organically from side to side
        ang = math.pi * (0.14 + 0.72 * (0.5 + 0.46 * math.sin(k * 1.15)))
        vy = max(-1.42, min(1.42, -post_y * 0.90 * math.cos(ang)))
        vz = 2.54 + 0.92 * math.sin(ang)
        rx = 0.62 + 0.12 * math.sin(k * 2.3)
        ry = 0.50 + 0.08 * math.cos(k * 1.9)
        rz = 0.24 + 0.05 * (k % 3)
        vz = min(vz, 3.59 - rz * 1.08)
        foliage_puff(mesh, (vx, vy, vz), (rx, ry, rz), leaf_mats[k % 3], seed=k * 1.37, sides=9, rings=5, lump=0.14)
        # Hanging colorful flower clusters in coral, yellow, ivory & bougainvillea magenta
        bm = blossom_mats[k % len(blossom_mats)]
        mesh.ellipsoid((vx + 0.16 * math.sin(k), vy * 0.92, vz - 0.14), (0.21, 0.18, 0.16), bm, 8, 5)
        if k % 2 == 0:
            mesh.ellipsoid((vx - 0.14 * math.cos(k), vy * 0.86, min(3.46, vz + 0.11)), (0.17, 0.15, 0.13),
                           blossom_mats[(k + 2) % len(blossom_mats)], 7, 4)
        # Cascading floral tendrils along front & rear eaves
        if k % 3 == 0:
            side_e = -1 if (k // 3) % 2 == 0 else 1
            mesh.ellipsoid((vx, side_e * 1.72, 2.38 - 0.14 * (k % 2)), (0.18, 0.16, 0.23),
                           blossom_mats[(k + 1) % len(blossom_mats)], 7, 5)


# =============================================================================
# 4. PARK PLAYGROUND (~11.6 x 8.6 x 4.4m)
# =============================================================================

def park_playground(mesh, typeface=None):
    # Bordered soft play pad (exact 11.60 x 8.60m footprint, z = 0.0..0.14)
    mesh.box((0.0, 0.0, 0.07), (11.60, 8.60, 0.14), "sandstone", 0.035)
    mesh.box((0.0, 0.0, 0.085), (11.16, 8.16, 0.13), "soft_pad", 0.02)
    # Colorful inlaid safety rubber zones proud by 0.022m (z = 0.15..0.172)
    poly_prism(mesh, reg_poly(-0.35, -2.55, 0.150, 1.35, 16),
               reg_poly(-0.35, -2.55, 0.172, 1.32, 16), "soft_pad_teal")
    poly_prism(mesh, reg_poly(3.35, 1.30, 0.150, 1.85, 16),
               reg_poly(3.35, 1.30, 0.172, 1.82, 16), "soft_pad_teal")
    poly_prism(mesh, reg_poly(3.25, -2.15, 0.150, 1.45, 16),
               reg_poly(3.25, -2.15, 0.172, 1.42, 16), "yellow")

    # Twin Timber Playhouse Towers (Tower 1 at (-3.65, +1.35), Tower 2 at (-0.35, +1.35))
    tower_specs = [
        (-3.65, 1.35, 1.80, 1.80, 1.58, 3.32, 4.40, "roof", "yellow"),
        (-0.35, 1.35, 1.72, 1.72, 1.58, 3.16, 4.06, "fabric_teal", "fabric_coral"),
    ]
    for idx, (tx, ty, tw, td, z_deck, z_eave, z_peak, roof_mat, trim_mat) in enumerate(tower_specs):
        hw, hd = tw * 0.5, td * 0.5
        # 4 sturdy oiled-wood corner posts grounded to soft pad
        for sx in (-1, 1):
            for sy in (-1, 1):
                px, py = tx + sx * (hw - 0.08), ty + sy * (hd - 0.08)
                mesh.box((px, py, 0.22), (0.24, 0.24, 0.16), "dark", 0.02)
                mesh.box((px, py, (0.14 + z_eave) * 0.5), (0.15, 0.15, z_eave - 0.14), "wood_dark", 0.015)
        # Elevated timber floor deck + joists
        mesh.box((tx, ty, z_deck), (tw + 0.08, td + 0.08, 0.14), "wood_warm", 0.02)
        mesh.box((tx, ty, z_deck - 0.11), (tw - 0.12, td - 0.12, 0.10), "wood_dark")
        # Lower playhouse cozy timber bench / fort panel
        mesh.box((tx, ty + hd - 0.14, 0.72), (tw - 0.28, 0.12, 0.92), "wood", 0.015)
        # Protective slatted safety railings (leave bridge-facing side, stair side on T1, slide side on T2 open!)
        open_sides = {"+X", "-X"} if idx == 0 else {"-X", "-Y"}
        for side_name, rx, ry, rw, rd in (
            ("-Y", tx, ty - hd + 0.08, tw - 0.24, 0.08),
            ("+Y", tx, ty + hd - 0.08, tw - 0.24, 0.08),
            ("-X", tx - hw + 0.08, ty, 0.08, td - 0.24),
            ("+X", tx + hw - 0.08, ty, 0.08, td - 0.24),
        ):
            if side_name in open_sides:
                continue
            mesh.box((rx, ry, z_deck + 0.86), (rw, rd, 0.08), trim_mat, 0.012)
            mesh.box((rx, ry, z_deck + 0.22), (rw, rd, 0.07), "wood_dark")
            horizontal_x = rw > rd
            span = rw if horizontal_x else rd
            for k in range(6):
                off = -span * 0.42 + span * 0.84 * (k / 5.0)
                bx = rx + (off if horizontal_x else 0.0)
                by = ry + (0.0 if horizontal_x else off)
                mesh.box((bx, by, z_deck + 0.54), (0.065, 0.065, 0.60), "wood_warm" if k % 2 == 0 else "warm_white")

        # Pitched Playhouse Gable Roof (ridge along Y so front -Y shows charming triangular gable!)
        roof_ov_x = hw + 0.28
        roof_ov_y = hd + 0.24
        thick = 0.09
        for side_s in (-1, 1):
            ex = tx + side_s * roof_ov_x
            prism(
                mesh,
                [(ex, ty - roof_ov_y, z_eave - thick), (tx, ty - roof_ov_y, z_peak - thick),
                 (tx, ty + roof_ov_y, z_peak - thick), (ex, ty + roof_ov_y, z_eave - thick)]
                if side_s < 0 else
                [(tx, ty - roof_ov_y, z_peak - thick), (ex, ty - roof_ov_y, z_eave - thick),
                 (ex, ty + roof_ov_y, z_eave - thick), (tx, ty + roof_ov_y, z_peak - thick)],
                [(ex, ty - roof_ov_y, z_eave), (tx, ty - roof_ov_y, z_peak),
                 (tx, ty + roof_ov_y, z_peak), (ex, ty + roof_ov_y, z_eave)]
                if side_s < 0 else
                [(tx, ty - roof_ov_y, z_peak), (ex, ty - roof_ov_y, z_eave),
                 (ex, ty + roof_ov_y, z_eave), (tx, ty + roof_ov_y, z_peak)],
                roof_mat,
            )
        # Front & rear triangular gable infill panels (watertight 3D slabs)
        for sy in (-1, 1):
            gy = ty + sy * (hd - 0.06)
            tri_prism(
                mesh,
                (tx - hw + 0.04, gy, z_eave - 0.04),
                (tx + hw - 0.04, gy, z_eave - 0.04),
                (tx, gy, z_peak - 0.06),
                0.08,
                "warm_white",
            )
        # Ridge cap beam
        mesh.tube((tx, ty - roof_ov_y, z_peak + 0.02), (tx, ty + roof_ov_y, z_peak + 0.02), 0.06, "wood_dark", sides=8)

    # Climbing Timber Staircase on -X side of Tower 1 (x = -5.45..-4.55, y = 1.35)
    for step_i in range(6):
        sx = -5.36 + step_i * 0.165
        sz = 0.34 + step_i * 0.225
        mesh.box((sx, 1.35, sz), (0.24, 0.96, 0.065), "wood_warm", 0.01)
    for sy in (0.84, 1.86):
        mesh.tube((-5.42, sy, 0.16), (-4.55, sy, 1.56), 0.055, "wood_dark", sides=8)
        mesh.tube((-5.42, sy, 0.92), (-4.55, sy, 2.32), 0.036, "teal_bright", sides=8)
        mesh.tube((-5.42, sy, 0.16), (-5.42, sy, 0.92), 0.036, "teal_bright", sides=8)

    # Arched Timber Plank Bridge connecting Tower 1 and Tower 2 (x in [-2.75, -1.21], y = 1.35)
    for p_i in range(8):
        t = (p_i + 0.5) / 8.0
        bx = -2.74 + 1.52 * t
        bz = 1.58 + 0.16 * math.sin(math.pi * t)
        mesh.box((bx, 1.35, bz), (0.15, 1.18, 0.055), "wood_warm" if p_i % 2 == 0 else "wood", 0.008)
    for sy in (0.74, 1.96):
        rail_pts = [(-2.74 + 1.52 * (s / 8.0), sy, 2.38 + 0.16 * math.sin(math.pi * s / 8.0)) for s in range(9)]
        curved_tube(mesh, rail_pts, 0.038, "teal_bright", sides=8)
        low_pts = [(-2.74 + 1.52 * (s / 8.0), sy, 1.56 + 0.16 * math.sin(math.pi * s / 8.0)) for s in range(9)]
        curved_tube(mesh, low_pts, 0.042, "wood_dark", sides=8)
        for p_i in range(1, 7, 2):
            t = p_i / 7.0
            bx = -2.74 + 1.52 * t
            bz = 1.58 + 0.16 * math.sin(math.pi * t)
            mesh.tube((bx, sy, bz), (bx, sy, bz + 0.80), 0.025, "yellow", sides=6)

    # Bright Coral Wave Slide descending forward (-Y) from Tower 2 (x = -0.35, y = +0.52 -> -2.70)
    slide_x = -0.35
    slide_w = 0.64
    n_seg = 12
    slide_pts = []
    for s in range(n_seg + 1):
        t = s / float(n_seg)
        sy = 0.50 - 3.20 * t
        # Smooth S-wave chute descending from z=1.56 to z=0.34
        sz = 1.56 * (1.0 - t) + 0.34 * t + 0.14 * math.sin(math.tau * t) * (1.0 - 0.35 * t)
        slide_pts.append((sy, sz))
    # Chute floor & raised protective side walls
    for s in range(n_seg):
        y0, z0 = slide_pts[s]
        y1, z1 = slide_pts[s + 1]
        prism(
            mesh,
            [(slide_x - slide_w * 0.5, y1, z1 - 0.06), (slide_x + slide_w * 0.5, y1, z1 - 0.06),
             (slide_x + slide_w * 0.5, y0, z0 - 0.06), (slide_x - slide_w * 0.5, y0, z0 - 0.06)],
            [(slide_x - slide_w * 0.5, y1, z1), (slide_x + slide_w * 0.5, y1, z1),
             (slide_x + slide_w * 0.5, y0, z0), (slide_x - slide_w * 0.5, y0, z0)],
            "fabric_coral",
        )
        for side_s in (-1, 1):
            wx0 = slide_x + side_s * (slide_w * 0.5 - 0.03)
            wx1 = slide_x + side_s * (slide_w * 0.5 + 0.05)
            xa, xb = min(wx0, wx1), max(wx0, wx1)
            prism(
                mesh,
                [(xa, y1, z1 - 0.02), (xb, y1, z1 - 0.02), (xb, y0, z0 - 0.02), (xa, y0, z0 - 0.02)],
                [(xa, y1, z1 + 0.24), (xb, y1, z1 + 0.24), (xb, y0, z0 + 0.24), (xa, y0, z0 + 0.24)],
                "fabric_coral",
            )
    # Slide exit support legs & top yellow safety grab bar
    for side_s in (-1, 1):
        mesh.tube((slide_x + side_s * 0.26, -2.55, 0.15), (slide_x + side_s * 0.26, -2.55, 0.36), 0.038, "dark", sides=8)
    mesh.tube((slide_x - 0.42, 0.48, 2.34), (slide_x + 0.42, 0.48, 2.34), 0.032, "yellow", sides=8)

    # 2-Seat A-Frame Swing Set (right quadrant, x in [1.65, 5.05], y = 1.35)
    sw_x0, sw_x1 = 1.65, 5.05
    sw_y = 1.35
    sw_h = 2.86
    # A-frame tubular legs
    for sx in (sw_x0, sw_x1):
        mesh.tube((sx, sw_y - 1.12, 0.14), (sx, sw_y, sw_h), 0.060, "teal_bright", 0.055, 10)
        mesh.tube((sx, sw_y + 1.12, 0.14), (sx, sw_y, sw_h), 0.060, "teal_bright", 0.055, 10)
        mesh.tube((sx, sw_y - 0.62, 1.38), (sx, sw_y + 0.62, 1.38), 0.042, "yellow", sides=8)
        for foot_y in (sw_y - 1.12, sw_y + 1.12):
            mesh.tube((sx, foot_y, 0.14), (sx, foot_y, 0.22), 0.12, "dark", 0.10, 8)
    # Horizontal top crossbar + end caps
    mesh.tube((sw_x0 - 0.14, sw_y, sw_h), (sw_x1 + 0.14, sw_y, sw_h), 0.068, "yellow", sides=10)
    # 2 Hanging swings
    for seat_x, seat_mat in ((2.68, "fabric_coral"), (4.02, "yellow")):
        for dx in (-0.24, 0.24):
            mesh.tube((seat_x + dx, sw_y, sw_h - 0.04), (seat_x + dx, sw_y, 0.68), 0.014, "hardware", sides=6)
        mesh.box((seat_x, sw_y, 0.66), (0.54, 0.24, 0.055), seat_mat, 0.018)

    # Colorful Seesaw (front-right, centered at x = 3.25, y = -2.15)
    ss_x, ss_y = 3.25, -2.15
    # Heavy central fulcrum A-stand
    mesh.box((ss_x, ss_y, 0.20), (0.52, 0.56, 0.12), "dark", 0.02)
    for dy in (-0.18, 0.18):
        mesh.tube((ss_x - 0.16, ss_y + dy, 0.24), (ss_x, ss_y + dy, 0.72), 0.038, "teal_bright", sides=8)
        mesh.tube((ss_x + 0.16, ss_y + dy, 0.24), (ss_x, ss_y + dy, 0.72), 0.038, "teal_bright", sides=8)
    mesh.tube((ss_x, ss_y - 0.24, 0.72), (ss_x, ss_y + 0.24, 0.72), 0.044, "yellow", sides=8)
    # Tilted balance beam (pitch = -0.18 rad)
    tilt = -0.18
    rotated_box(mesh, (ss_x, ss_y, 0.78), (3.20, 0.22, 0.10), "fabric_coral", pitch=tilt)
    for end_s, seat_mat in ((-1, "yellow"), (1, "teal_bright")):
        dx = end_s * 1.32
        dz = -dx * math.sin(tilt)
        # Contoured seat + grab handle
        rotated_box(mesh, (ss_x + dx, ss_y, 0.85 + dz), (0.38, 0.34, 0.06), seat_mat, pitch=tilt)
        hx = ss_x + end_s * 0.96
        hz = 0.82 - end_s * 0.96 * math.sin(tilt)
        mesh.tube((hx, ss_y, hz), (hx, ss_y, hz + 0.28), 0.022, "dark", sides=6)
        mesh.tube((hx, ss_y - 0.18, hz + 0.28), (hx, ss_y + 0.18, hz + 0.28), 0.022, "dark", sides=6)
    # Rubber ground bumpers under seesaw ends
    for end_s in (-1, 1):
        mesh.tube((ss_x + end_s * 1.34, ss_y, 0.15), (ss_x + end_s * 1.34, ss_y, 0.26), 0.14, "dark", 0.12, 10)

    # Cozy Parent Bench along front-left border (x = -3.75, y = -3.15)
    mesh.box((-3.75, -3.15, 0.56), (1.76, 0.44, 0.06), "wood_warm", 0.015)
    mesh.box((-3.75, -3.36, 0.82), (1.76, 0.06, 0.26), "wood_warm", 0.015)
    for lx in (-4.42, -3.08):
        mesh.box((lx, -3.15, 0.35), (0.09, 0.42, 0.42), "dark", 0.015)


# =============================================================================
# 5. PARK SCULPTURE — TƯỢNG CÁNH BUỒM AURORA (~4.2 x 4.2 x 5.6m)
# =============================================================================

def _loft_sail(mesh, slices, mat_body, mat_edge):
    """Build a smooth watertight curved double-surface kinetic sail from (lead, mid_l, mid_r, trail) slices."""
    # Each slice: (p_lead, p_belly_a, p_trail, p_belly_b) forming a closed CCW airfoil loop in XY/3D
    n = 4
    verts = []
    for sl in slices:
        verts.extend(sl)
    faces = []
    smooth = []
    # Bottom cap
    faces.append((3, 2, 1, 0))
    smooth.append(False)
    for s in range(len(slices) - 1):
        b0 = s * n
        b1 = (s + 1) * n
        for i in range(n):
            j = (i + 1) % n
            faces.append((b0 + i, b0 + j, b1 + j, b1 + i))
            smooth.append(True)
    # Top cap
    last = (len(slices) - 1) * n
    faces.append((last, last + 1, last + 2, last + 3))
    smooth.append(False)
    mesh.add(verts, faces, mat_body, smooth)

    # Gleaming leading-edge and trailing-edge metallic spars
    lead_pts = [sl[0] for sl in slices]
    trail_pts = [sl[2] for sl in slices]
    lead_r = [0.068 * (1.0 - 0.52 * (i / (len(slices) - 1))) for i in range(len(slices))]
    trail_r = [0.044 * (1.0 - 0.48 * (i / (len(slices) - 1))) for i in range(len(slices))]
    curved_tube(mesh, lead_pts, lead_r, mat_edge, sides=8)
    curved_tube(mesh, trail_pts, trail_r, mat_edge, sides=7)


def park_sculpture(mesh, typeface=None):
    # Stepped dark-stone & sandstone square/chamfered pedestal (exact 4.20 x 4.20m footprint)
    mesh.box((0.0, 0.0, 0.11), (4.20, 4.20, 0.22), "sandstone", 0.04)
    mesh.box((0.0, 0.0, 0.33), (3.44, 3.44, 0.22), "slate_dark", 0.04)
    # Tapered limestone sculptural plinth (z = 0.44..1.34)
    poly_prism(
        mesh,
        [(-1.14, -1.14, 0.44), (1.14, -1.14, 0.44), (1.14, 1.14, 0.44), (-1.14, 1.14, 0.44)],
        [(-0.96, -0.96, 1.32), (0.96, -0.96, 1.32), (0.96, 0.96, 1.32), (-0.96, 0.96, 1.32)],
        "limestone",
    )
    # Dark-stone accent collar & gold trim cornice
    mesh.box((0.0, 0.0, 1.36), (2.06, 2.06, 0.08), "slate_dark", 0.02)
    mesh.box((0.0, 0.0, 1.42), (1.88, 1.88, 0.05), "gold_trim", 0.015)

    # Front bronze memorial plaque ("AURORA") proud of sloped plinth face
    sign_board_clean(
        mesh, "AURORA", 0.0, -1.13, 0.88,
        board_w=1.22, board_h=0.38, size=0.22,
        bg="bronze", fg="warm_white", depth=0.05, accent="gold_trim", typeface=typeface,
    )

    # 4 Corner architectural uplight pods on Step 2
    for sx in (-1.38, 1.38):
        for sy in (-1.38, 1.38):
            mesh.tube((sx, sy, 0.44), (sx, sy, 0.56), 0.10, "dark", 0.085, 10)
            mesh.tube((sx, sy, 0.55), (sx, sy, 0.58), 0.068, "lamp", 0.068, 10)

    # Swirling bronze & turquoise wave ring at base of sails (z = 1.44..1.98)
    wave_pts = []
    for s in range(17):
        t = s / 16.0
        ang = -0.3 + math.tau * 0.82 * t
        rr = 0.82 - 0.14 * t
        zz = 1.50 + 0.36 * math.sin(math.pi * t)
        wave_pts.append((rr * math.cos(ang), rr * math.sin(ang), zz))
    curved_tube(mesh, wave_pts, [0.065 + 0.03 * math.sin(math.pi * i / 16.0) for i in range(17)], "bronze", sides=8)

    # Primary Hero Sail (Bay-Teal kinetic billowing crescent rising to exact H = 5.60m)
    slices_main = []
    steps = 12
    for i in range(steps + 1):
        t = i / float(steps)
        z = 1.44 + (5.58 - 1.44) * t
        # Graceful sweeping arc leaning slightly +X then curving back to graceful tip
        cx = -0.22 + 0.58 * math.sin(math.pi * t * 0.85) - 0.18 * (t ** 2)
        cy = 0.08 - 0.24 * math.sin(math.pi * t)
        chord = 1.32 * (1.0 - 0.84 * (t ** 1.35)) + 0.08
        thick = 0.14 * (1.0 - 0.62 * t) + 0.03
        twist = -0.35 + 0.72 * t
        ct, st = math.cos(twist), math.sin(twist)
        # Leading, belly+, trailing, belly- in local chord frame
        p_lead = (cx - 0.50 * chord * ct, cy - 0.50 * chord * st, z)
        p_trail = (cx + 0.50 * chord * ct, cy + 0.50 * chord * st, z)
        camber = 0.16 * chord
        nx, ny = -st, ct
        p_a = (cx + (camber + thick) * nx, cy + (camber + thick) * ny, z)
        p_b = (cx + (camber - thick) * nx, cy + (camber - thick) * ny, z)
        slices_main.append((p_lead, p_b, p_trail, p_a))
    _loft_sail(mesh, slices_main, "teal_bright", "gold_trim")

    # Secondary Companion Sail (Gleaming Bronze intertwining counter-curve rising to 4.52m)
    slices_sec = []
    for i in range(steps + 1):
        t = i / float(steps)
        z = 1.44 + (4.50 - 1.44) * t
        cx = 0.34 - 0.62 * math.sin(math.pi * t * 0.88) + 0.16 * (t ** 2)
        cy = -0.14 + 0.34 * math.sin(math.pi * t)
        chord = 1.06 * (1.0 - 0.84 * (t ** 1.35)) + 0.07
        thick = 0.12 * (1.0 - 0.60 * t) + 0.025
        twist = 2.65 - 0.70 * t
        ct, st = math.cos(twist), math.sin(twist)
        p_lead = (cx - 0.50 * chord * ct, cy - 0.50 * chord * st, z)
        p_trail = (cx + 0.50 * chord * ct, cy + 0.50 * chord * st, z)
        camber = 0.15 * chord
        nx, ny = -st, ct
        p_a = (cx + (camber + thick) * nx, cy + (camber + thick) * ny, z)
        p_b = (cx + (camber - thick) * nx, cy + (camber - thick) * ny, z)
        slices_sec.append((p_lead, p_b, p_trail, p_a))
    _loft_sail(mesh, slices_sec, "bronze", "gold_trim")

    # Floating brushed-gold Aurora Sun-Ring suspended gracefully between the two sails
    ring_pts = []
    for s in range(21):
        ang = math.tau * s / 20.0
        rr = 0.48
        rx = 0.04 + rr * math.cos(ang) * 0.92
        ry = -0.02 + rr * math.cos(ang) * 0.38
        rz = 3.48 + rr * math.sin(ang)
        ring_pts.append((rx, ry, rz))
    curved_tube(mesh, ring_pts, 0.042, "gold_trim", sides=8, cap_start=False, cap_end=False)


# =============================================================================
# 6. PARK FLOWERBED (~6.4 x 2.8 x 1.15m)
# =============================================================================

def park_flowerbed(mesh, typeface=None):
    # Beveled sandstone ground plinth & raised planter walls (exact 6.40 x 2.80m footprint)
    mesh.box((0.0, 0.0, 0.06), (6.40, 2.80, 0.12), "sandstone", 0.03)
    # Recessed limestone body wall
    mesh.box((0.0, 0.0, 0.32), (6.16, 2.56, 0.40), "limestone", 0.03)
    # Proud sandstone ornamental panels on all 4 sides (offset >= 0.025m)
    for sy in (-1, 1):
        for px in (-2.0, 0.0, 2.0):
            mesh.box((px, sy * 1.305, 0.32), (1.68, 0.05, 0.24), "sandstone", 0.01)
    for sx in (-1, 1):
        mesh.box((sx * 3.105, 0.0, 0.32), (0.05, 1.88, 0.24), "sandstone", 0.01)
    # Hollow warm-white beveled coping rim framing soil bed
    poly_ring(
        mesh,
        [(-3.18, -1.38, 0.52), (3.18, -1.38, 0.52), (3.18, 1.38, 0.52), (-3.18, 1.38, 0.52)],
        [(-3.14, -1.34, 0.60), (3.14, -1.34, 0.60), (3.14, 1.34, 0.60), (-3.14, 1.34, 0.60)],
        [(-2.82, -1.02, 0.52), (2.82, -1.02, 0.52), (2.82, 1.02, 0.52), (-2.82, 1.02, 0.52)],
        [(-2.82, -1.02, 0.60), (2.82, -1.02, 0.60), (2.82, 1.02, 0.60), (-2.82, 1.02, 0.60)],
        "warm_white",
    )
    # Rich dark soil mound inside planter
    mesh.box((0.0, 0.0, 0.54), (5.68, 2.08, 0.08), "dirt")

    # Layered overflowing green bushes (kept strictly inside [-3.16, +3.16] x [-1.36, +1.36], z <= 1.15m)
    bush_specs = [
        # Center taller spine
        (-2.25, 0.0, 0.74, 0.58, 0.54, 0.30, "leaf_deep"),
        (-1.15, 0.08, 0.78, 0.68, 0.58, 0.33, "leaf_mid"),
        (0.0, -0.04, 0.80, 0.76, 0.62, 0.34, "leaf_deep"),
        (1.18, 0.06, 0.78, 0.68, 0.58, 0.33, "leaf_mid"),
        (2.25, 0.0, 0.74, 0.58, 0.54, 0.30, "leaf_deep"),
        # Front & rear spilling border cushions
        (-2.55, -0.68, 0.67, 0.44, 0.38, 0.22, "leaf_mid"),
        (-1.55, -0.74, 0.69, 0.50, 0.40, 0.24, "leaf_bright"),
        (-0.52, -0.76, 0.70, 0.52, 0.40, 0.25, "leaf_mid"),
        (0.52, -0.76, 0.70, 0.52, 0.40, 0.25, "leaf_bright"),
        (1.55, -0.74, 0.69, 0.50, 0.40, 0.24, "leaf_mid"),
        (2.55, -0.68, 0.67, 0.44, 0.38, 0.22, "leaf_bright"),
        (-2.55, 0.68, 0.67, 0.44, 0.38, 0.22, "leaf_bright"),
        (-1.55, 0.74, 0.69, 0.50, 0.40, 0.24, "leaf_mid"),
        (-0.52, 0.76, 0.70, 0.52, 0.40, 0.25, "leaf_bright"),
        (0.52, 0.76, 0.70, 0.52, 0.40, 0.25, "leaf_mid"),
        (1.55, 0.74, 0.69, 0.50, 0.40, 0.24, "leaf_bright"),
        (2.55, 0.68, 0.67, 0.44, 0.38, 0.22, "leaf_mid"),
    ]
    for idx, (bx, by, bz, rx, ry, rz, lmat) in enumerate(bush_specs):
        foliage_puff(mesh, (bx, by, bz), (rx, ry, rz), lmat, seed=idx * 2.13, sides=9, rings=5, lump=0.12)

    # Dense multicolor blossom drifts (coral, yellow, ivory, teal) peaking at ~1.15m
    blossoms = [
        (-2.55, -0.52, 0.87, "blossom_coral"), (-2.10, 0.32, 0.99, "blossom_yellow"),
        (-1.75, -0.66, 0.91, "blossom_ivory"), (-1.40, 0.56, 0.93, "blossom_teal"),
        (-1.12, -0.10, 1.07, "blossom_coral"), (-0.75, -0.68, 0.93, "blossom_yellow"),
        (-0.62, 0.62, 0.95, "blossom_ivory"), (-0.18, 0.14, 1.09, "blossom_teal"),
        (0.18, -0.22, 1.08, "blossom_yellow"), (0.55, -0.66, 0.94, "blossom_coral"),
        (0.68, 0.64, 0.94, "blossom_coral"), (1.15, 0.08, 1.06, "blossom_ivory"),
        (1.52, -0.64, 0.92, "blossom_teal"), (1.68, 0.54, 0.92, "blossom_yellow"),
        (2.12, -0.26, 0.98, "blossom_coral"), (2.52, 0.46, 0.88, "blossom_ivory"),
        (-2.62, 0.52, 0.87, "blossom_teal"), (2.56, -0.54, 0.87, "blossom_yellow"),
        (0.0, 0.0, 1.10, "blossom_coral"), (-1.92, -0.22, 0.97, "blossom_teal"),
        (1.88, 0.18, 0.98, "blossom_magenta"), (-0.42, -0.34, 1.03, "blossom_ivory"),
        (0.86, -0.28, 1.02, "blossom_yellow"), (-0.88, 0.28, 1.04, "blossom_magenta"),
    ]
    for idx, (fx, fy, fz, fmat) in enumerate(blossoms):
        rr = 0.14 + 0.03 * (idx % 3)
        mesh.ellipsoid((fx, fy, min(fz, 1.15 - rr * 0.55)), (rr, rr * 0.92, rr * 0.62), fmat, 8, 5)


# =============================================================================
# 7. PARK KIOSK — QUẦY GIẢI KHÁT "CÀ PHÊ VƯỜN" (~6.8 x 5.6 x 3.9m)
# =============================================================================

def park_kiosk(mesh, typeface=None):
    # Stone terrace base (exact 6.80 x 5.60m footprint, z = 0.0..0.16)
    mesh.box((0.0, 0.0, 0.08), (6.80, 5.60, 0.16), "sandstone", 0.035)
    mesh.box((0.0, 0.0, 0.095), (6.52, 5.32, 0.15), "pavement", 0.02)
    # Decorative courtyard terrace pavers proud by 0.02m
    for ix in range(6):
        for iy in range(4):
            if (ix + iy) % 2 == 0:
                mesh.box((-2.50 + ix * 1.00, -1.80 + iy * 1.18, 0.175), (0.92, 1.08, 0.018), "pavement_alt")

    # Charming Wood-and-Teal Garden Pavilion Kiosk (rear-left/center: kx=-0.75, ky=0.98, kw=3.60, kd=2.42)
    kx, ky = -0.75, 0.98
    kw, kd = 3.60, 2.42
    y_front = ky - kd * 0.5  # -0.23
    y_back = ky + kd * 0.5   # +2.19

    # Lower wainscot base wall in bay-teal with vertical oiled-wood battens
    mesh.box((kx, ky, 0.68), (kw, kd, 1.04), "plaster_teal", 0.04)
    for k in range(9):
        bx = kx - kw * 0.44 + kw * 0.88 * (k / 8.0)
        mesh.box((bx, y_front - 0.025, 0.68), (0.06, 0.04, 0.96), "wood")
        mesh.box((bx, y_back + 0.025, 0.68), (0.06, 0.04, 0.96), "wood")
    # Upper pavilion core & 4 corner oiled-wood timber columns
    mesh.box((kx, ky + 0.08, 1.88), (kw - 0.12, kd - 0.18, 1.38), "warm_white", 0.04)
    for sx in (-1, 1):
        for sy in (-1, 1):
            mesh.box((kx + sx * (kw * 0.5 - 0.10), ky + sy * (kd * 0.5 - 0.10), 1.40),
                     (0.20, 0.20, 2.48), "wood_dark", 0.02)

    # Wide front serving counter window facing -Y + overhanging oiled-wood counter ledge
    mesh.box((kx, y_front + 0.02, 1.72), (2.92, 0.24, 1.06), "recess")
    mesh.box((kx, y_front + 0.10, 1.72), (2.78, 0.06, 0.96), "glass_dark")
    # Warm glowing interior menu & coffee bar accent
    mesh.box((kx, y_front + 0.04, 2.02), (2.25, 0.04, 0.22), "lamp")
    # Espresso bar silhouette on counter
    mesh.box((kx - 0.68, y_front - 0.04, 1.38), (0.52, 0.28, 0.36), "hardware", 0.02)
    mesh.box((kx + 0.55, y_front - 0.06, 1.36), (0.58, 0.26, 0.32), "glass_light", 0.02)
    # Overhanging oiled-wood serving counter shelf
    mesh.box((kx, y_front - 0.22, 1.18), (3.32, 0.48, 0.09), "wood_warm", 0.02)
    for bx in (kx - 1.25, kx, kx + 1.25):
        mesh.tube((bx, y_front - 0.02, 0.92), (bx, y_front - 0.36, 1.14), 0.032, "wood_dark", sides=6)

    # Side window & garden service door
    side_windows(mesh, kx + kw * 0.5, (ky,), (1.72,), width=1.22, height=0.98)
    side_windows_west(mesh, kx - kw * 0.5, (ky,), (1.72,), width=1.22, height=0.98)
    rear_panel(mesh, kx, y_back, 1.72, 2.20, 1.00, "glass", "wood_dark", 3)

    # 2 Cozy Bar Stools tucked in front of serving counter
    for sx in (kx - 0.85, kx + 0.65):
        mesh.tube((sx, y_front - 0.58, 0.16), (sx, y_front - 0.58, 0.78), 0.036, "dark", sides=8)
        mesh.tube((sx, y_front - 0.58, 0.16), (sx, y_front - 0.58, 0.21), 0.19, "dark", 0.15, 10)
        mesh.tube((sx, y_front - 0.58, 0.76), (sx, y_front - 0.58, 0.82), 0.18, "wood_warm", 0.18, 12)

    # Striped Coral & Cream 3D Awning over serving counter
    striped_awning(mesh, kx, y_front - 0.06, 2.54, 3.56, 0.88, "fabric_coral")

    # Timber fascia & Crisp Vietnamese Hero Sign: "CÀ PHÊ VƯỜN" mounted proudly on front roof eave fascia (100% unobstructed!)
    rx_eave = kw * 0.5 + 0.46
    ry_eave = kd * 0.5 + 0.46
    mesh.box((kx, ky, 2.74), (kw + 0.88, kd + 0.88, 0.26), "wood_dark", 0.03)
    sign_board_clean(
        mesh, "CÀ PHÊ VƯỜN", kx, ky - ry_eave - 0.08, 2.86,
        board_w=3.52, board_h=0.54, size=0.38,
        bg="dark", fg="white", depth=0.10, accent="gold_trim", typeface=typeface,
    )

    # Tiered Terracotta Garden Pavilion Hipped Roof + Finial reaching exact H = 3.90m
    poly_prism(
        mesh,
        [(kx - rx_eave, ky - ry_eave, 2.86), (kx + rx_eave, ky - ry_eave, 2.86),
         (kx + rx_eave, ky + ry_eave, 2.86), (kx - rx_eave, ky + ry_eave, 2.86)],
        [(kx - 0.75, ky - 0.28, 3.72), (kx + 0.75, ky - 0.28, 3.72),
         (kx + 0.75, ky + 0.28, 3.72), (kx - 0.75, ky + 0.28, 3.72)],
        "roof",
    )
    # 4 terracotta hip ridge rolls + top ridge beam + twin bronze/gold finials
    for sx in (-1, 1):
        for sy in (-1, 1):
            mesh.tube((kx + sx * rx_eave, ky + sy * ry_eave, 2.88),
                      (kx + sx * 0.75, ky + sy * 0.28, 3.74), 0.055, "roof", 0.045, 8)
    mesh.tube((kx - 0.78, ky, 3.74), (kx + 0.78, ky, 3.74), 0.068, "roof", sides=8)
    for sx in (-0.68, 0.68):
        mesh.tube((kx + sx, ky, 3.74), (kx + sx, ky, 3.90), 0.042, "gold_trim", 0.015, 8)

    # 2 Patio Café Tables with Striped Parasols & Chairs (staying cleanly inside [-3.4,+3.4] x [-2.8,+2.8])
    patio_cafe_set(mesh, -1.75, -1.58, 0.16, parasol_mat="fabric_teal", table_yaw=0.35)
    patio_cafe_set(mesh, 2.02, -0.82, 0.16, parasol_mat="fabric_coral", table_yaw=-0.50)

    # Charming Menu Chalkboard A-frame & Potted Garden Shrub on East Terrace
    mesh.box((1.55, 0.92, 0.78), (0.64, 0.12, 1.06), "wood_dark", 0.02)
    mesh.box((1.55, 0.84, 0.84), (0.50, 0.04, 0.72), "slate_dark")
    for lz in (1.02, 0.86, 0.70):
        mesh.box((1.55, 0.81, lz), (0.34, 0.02, 0.04), "warm_white")
    # Potted shrub in back-right corner (x=2.55, y=1.82)
    mesh.box((2.55, 1.82, 0.44), (0.88, 0.88, 0.56), "sandstone", 0.04)
    foliage_puff(mesh, (2.55, 1.82, 1.02), (0.48, 0.48, 0.42), "leaf_mid", seed=4.2, sides=9, rings=5)
    mesh.ellipsoid((2.40, 1.65, 1.24), (0.14, 0.14, 0.11), "blossom_coral", 7, 4)
    mesh.ellipsoid((2.70, 1.88, 1.20), (0.13, 0.13, 0.10), "blossom_yellow", 7, 4)


# =============================================================================
# 8. PARK EXERCISE SET & STONE CHESS TABLE (~7.0 x 4.8 x 2.4m)
# =============================================================================

def park_exercise_set(mesh, typeface=None):
    # Paved pad with stone curb border (exact 7.00 x 4.80m footprint, z = 0.0..0.12)
    mesh.box((0.0, 0.0, 0.06), (7.00, 4.80, 0.12), "sandstone", 0.03)
    # Fitness rubberized pad left zone (x in [-3.34, +0.46]) + stone chess terrace right zone (x in [+0.56, +3.34])
    mesh.box((-1.44, 0.0, 0.075), (3.80, 4.46, 0.11), "soft_pad_teal", 0.015)
    mesh.box((1.95, 0.0, 0.075), (2.78, 4.46, 0.11), "pavement", 0.015)
    mesh.box((0.51, 0.0, 0.08), (0.14, 4.46, 0.11), "limestone")

    # 1. Multi-Height Pull-Up & Parallel Dip Bars (x in [-3.05, -0.35], y = +1.35)
    bar_y = 1.35
    posts = [(-2.98, 2.40), (-1.70, 2.40), (-0.42, 1.98)]
    for px, ph in posts:
        mesh.tube((px, bar_y, 0.12), (px, bar_y, 0.20), 0.14, "dark", 0.11, 10)
        mesh.tube((px, bar_y, 0.18), (px, bar_y, ph - 0.05), 0.058, "teal_bright", 0.055, 10)
        mesh.ellipsoid((px, bar_y, ph - 0.04), (0.062, 0.062, 0.042), "yellow", 10, 5)
    # High pull-up bar (z=2.26), mid pull-up bar (z=1.88), monkey ladder rungs
    mesh.tube((-2.98, bar_y, 2.26), (-1.70, bar_y, 2.26), 0.032, "yellow", sides=8)
    mesh.tube((-1.70, bar_y, 1.88), (-0.42, bar_y, 1.88), 0.032, "yellow", sides=8)
    # Parallel dip bars projecting forward on left bay
    for dy in (-0.34, 0.34):
        mesh.tube((-2.98, bar_y + dy, 0.12), (-2.98, bar_y + dy, 1.24), 0.040, "teal_bright", sides=8)
        mesh.tube((-1.98, bar_y + dy, 0.12), (-1.98, bar_y + dy, 1.24), 0.040, "teal_bright", sides=8)
        mesh.tube((-2.98, bar_y + dy, 1.24), (-1.98, bar_y + dy, 1.24), 0.034, "yellow", sides=8)

    # 2. Twin Air-Walker (Máy đi bộ trên không đôi) at (-2.28, -0.92)
    aw_x, aw_y = -2.28, -0.92
    mesh.box((aw_x, aw_y, 0.16), (1.36, 0.72, 0.08), "dark", 0.02)
    # Central arched support frame
    curved_tube(mesh, [
        (aw_x - 0.56, aw_y + 0.16, 0.18),
        (aw_x - 0.38, aw_y + 0.16, 1.38),
        (aw_x, aw_y + 0.16, 1.46),
        (aw_x + 0.38, aw_y + 0.16, 1.38),
        (aw_x + 0.56, aw_y + 0.16, 0.18),
    ], 0.048, "teal_bright", sides=8)
    # Twin swinging pendulum foot-walkers + front handlebars
    for idx_s, sx in enumerate((aw_x - 0.28, aw_x + 0.28)):
        swing_y = 0.24 if idx_s == 0 else -0.22
        mesh.tube((sx, aw_y + 0.16, 1.38), (sx, aw_y + swing_y, 0.36), 0.030, "yellow", sides=8)
        mesh.box((sx, aw_y + swing_y, 0.34), (0.18, 0.38, 0.05), "dark", 0.015)
    mesh.tube((aw_x - 0.52, aw_y - 0.24, 0.18), (aw_x - 0.42, aw_y - 0.26, 1.26), 0.036, "teal_bright", sides=8)
    mesh.tube((aw_x + 0.52, aw_y - 0.24, 0.18), (aw_x + 0.42, aw_y - 0.26, 1.26), 0.036, "teal_bright", sides=8)
    mesh.tube((aw_x - 0.46, aw_y - 0.26, 1.24), (aw_x + 0.46, aw_y - 0.26, 1.24), 0.032, "yellow", sides=8)

    # 3. Double Waist Twister (Bàn xoay eo) at (-0.42, -0.92)
    wt_x, wt_y = -0.42, -0.92
    mesh.tube((wt_x, wt_y, 0.12), (wt_x, wt_y, 0.20), 0.18, "dark", 0.15, 10)
    mesh.tube((wt_x, wt_y, 0.18), (wt_x, wt_y, 1.48), 0.062, "teal_bright", 0.056, 10)
    mesh.ellipsoid((wt_x, wt_y, 1.50), (0.07, 0.07, 0.05), "yellow", 10, 5)
    # 2 side rotating footplates & circular grab handles
    for side_s in (-1, 1):
        px = wt_x + side_s * 0.44
        mesh.tube((wt_x, wt_y, 0.22), (px, wt_y, 0.22), 0.036, "teal_bright", sides=8)
        mesh.tube((px, wt_y, 0.14), (px, wt_y, 0.27), 0.23, "dark", 0.23, 14)
        mesh.tube((px, wt_y, 0.27), (px, wt_y, 0.30), 0.19, "yellow", 0.19, 14)
        mesh.tube((wt_x, wt_y, 1.26), (wt_x + side_s * 0.36, wt_y, 1.26), 0.028, "yellow", sides=6)
        mesh.tube((wt_x + side_s * 0.36, wt_y - 0.22, 1.26), (wt_x + side_s * 0.36, wt_y + 0.22, 1.26),
                  0.028, "dark", sides=8)

    # 4. Carved Stone Chess Table with 8x8 Chessboard Top & 4 Stone Stools (right zone, centered at x=1.96, y=0.0)
    tx, ty = 1.96, 0.0
    # Sculpted marble pedestal
    mesh.loft([
        (tx, ty, 0.12, 0.38, 0.38),
        (tx, ty, 0.24, 0.28, 0.28),
        (tx, ty, 0.48, 0.20, 0.20),
        (tx, ty, 0.66, 0.32, 0.32),
        (tx, ty, 0.74, 0.44, 0.44),
    ], "marble", sides=12)
    # Thick chamfered stone tabletop (1.16 x 1.16m, z = 0.74..0.84)
    mesh.box((tx, ty, 0.79), (1.16, 1.16, 0.10), "marble", 0.03)
    # Gold border frame + inlaid 8x8 Chessboard proud by 0.024m (z = 0.84..0.864)
    mesh.box((tx, ty, 0.850), (0.86, 0.86, 0.020), "gold_trim")
    cell = 0.098
    for r in range(8):
        for c in range(8):
            cx = tx - 3.5 * cell + c * cell
            cy = ty - 3.5 * cell + r * cell
            cmat = "slate_dark" if (r + c) % 2 == 0 else "warm_white"
            mesh.box((cx, cy, 0.862), (cell - 0.004, cell - 0.004, 0.018), cmat)

    # 4 Carved Round Stone Stools around chess table
    for dx, dy in ((-0.94, 0.0), (0.94, 0.0), (0.0, -0.94), (0.0, 0.94)):
        sx, sy = tx + dx, ty + dy
        mesh.loft([
            (sx, sy, 0.12, 0.22, 0.22),
            (sx, sy, 0.22, 0.15, 0.15),
            (sx, sy, 0.42, 0.18, 0.18),
            (sx, sy, 0.46, 0.26, 0.26),
            (sx, sy, 0.52, 0.26, 0.26),
        ], "marble", sides=12)
        poly_prism(mesh, reg_poly(sx, sy, 0.515, 0.21, 12),
                   reg_poly(sx, sy, 0.538, 0.20, 12), "sandstone", smooth_sides=True)


# =============================================================================
# 9. PARK SHADE TREE — CÂY CỔ THỤ BÓNG MÁT TÁN RỘNG (~7.4 x 7.4 x 8.2m)
# =============================================================================

def park_shade_tree(mesh, typeface=None):
    # 5 Sculptural grounded root flares anchored cleanly at z = 0.000
    for i in range(5):
        ang = math.tau * i / 5.0 + 0.24
        ca, sa = math.cos(ang), math.sin(ang)
        root_pts = [
            (0.92 * ca, 0.92 * sa, 0.06),
            (0.56 * ca, 0.56 * sa, 0.22),
            (0.28 * ca, 0.28 * sa, 0.62),
            (0.08 * ca, 0.08 * sa, 1.05),
        ]
        curved_tube(mesh, root_pts, [0.09, 0.14, 0.19, 0.22], "bark", sides=7)
        # Flat-bottom root foot anchor pad so exact min_z = 0.000 with wide contact
        poly_prism(mesh, reg_poly(0.76 * ca, 0.76 * sa, 0.00, 0.18, 8),
                   reg_poly(0.76 * ca, 0.76 * sa, 0.14, 0.12, 8), "bark", smooth_sides=True)

    # Sturdy gently curved main trunk (z = 0.00..3.15)
    trunk_pts = [
        (0.00, 0.00, 0.00),
        (0.06, -0.04, 0.85),
        (-0.04, 0.05, 1.80),
        (0.02, 0.02, 2.75),
        (0.00, 0.00, 3.25),
    ]
    curved_tube(mesh, trunk_pts, [0.46, 0.36, 0.32, 0.30, 0.26], "bark", sides=11)
    # Subtle bark-ridge accents on lower trunk
    for i in range(4):
        ang = math.tau * i / 4.0 + 0.55
        curved_tube(mesh, [
            (0.32 * math.cos(ang), 0.32 * math.sin(ang), 0.18),
            (0.26 * math.cos(ang + 0.15), 0.26 * math.sin(ang + 0.15), 1.45),
            (0.22 * math.cos(ang + 0.25), 0.22 * math.sin(ang + 0.25), 2.45),
        ], [0.08, 0.065, 0.05], "bark_light", sides=6)

    # 4 Spreading Main Limbs + Secondary Sub-branches supporting wide umbrella broadleaf crown
    limbs = [
        # (angle, reach, top_z, mid_lift, sub_angles)
        (0.35, 2.25, 5.15, 0.35, (-0.55, 0.45)),
        (1.92, 2.15, 5.35, 0.40, (-0.48, 0.52)),
        (3.48, 2.30, 5.05, 0.32, (-0.52, 0.48)),
        (5.02, 2.05, 5.45, 0.38, (-0.45, 0.55)),
    ]
    for l_idx, (ang, reach, top_z, lift, subs) in enumerate(limbs):
        ca, sa = math.cos(ang), math.sin(ang)
        pts = [
            (0.06 * ca, 0.06 * sa, 2.65 + 0.10 * (l_idx % 2)),
            (0.78 * ca, 0.78 * sa, 3.45 + lift * 0.5),
            (1.52 * ca, 1.52 * sa, 4.25 + lift),
            (reach * ca, reach * sa, top_z),
        ]
        curved_tube(mesh, pts, [0.22, 0.17, 0.13, 0.085], "bark", sides=8)
        # Twin secondary forked limbs lifting higher into canopy
        fork_pt = Vector(pts[2])
        for s_off in subs:
            sa_ang = ang + s_off
            s_end = fork_pt + Vector((1.15 * math.cos(sa_ang), 1.15 * math.sin(sa_ang), 1.35))
            s_mid = fork_pt.lerp(s_end, 0.5) + Vector((0, 0, 0.22))
            curved_tube(mesh, [fork_pt, s_mid, s_end], [0.11, 0.08, 0.055], "bark", sides=6)

    # Central leader limb lifting to upper crown core
    curved_tube(mesh, [(0.0, 0.0, 2.85), (0.14, -0.10, 4.45), (-0.08, 0.12, 6.15)], [0.20, 0.14, 0.08], "bark", sides=8)

    # Rich Multi-Layered Broadleaf Green Canopy (~7.4 x 7.4m spread, top at ~8.20m)
    # Tier 1: Wide shaded lower canopy billows (leaf_deep, z ~ 5.05..5.75m so spreading limbs show cleanly!)
    for i in range(8):
        ang = math.tau * i / 8.0 + 0.18
        rr = 2.26 + 0.18 * math.sin(i * 2.1)
        cx, cy = rr * math.cos(ang), rr * math.sin(ang)
        cz = 5.18 + 0.22 * math.cos(i * 1.7)
        foliage_puff(mesh, (cx, cy, cz), (1.36, 1.38, 0.84), "leaf_deep", seed=i * 1.9, sides=10, rings=6, lump=0.13)

    # Tier 2: Lush mid-canopy broadleaf domes (leaf_mid, z ~ 5.8..6.8m)
    for i in range(7):
        ang = math.tau * i / 7.0 + 0.55
        rr = 1.65 + 0.16 * math.cos(i * 2.5)
        cx, cy = rr * math.cos(ang), rr * math.sin(ang)
        cz = 6.08 + 0.26 * math.sin(i * 1.9)
        foliage_puff(mesh, (cx, cy, cz), (1.42, 1.36, 1.02), "leaf_mid", seed=10.0 + i * 2.3, sides=10, rings=6, lump=0.13)

    # Tier 3: Sunlit upper crown billows reaching ~8.20m (leaf_bright)
    crown_top = [
        (0.0, 0.0, 7.12, 1.62, 1.56, 1.04, "leaf_bright"),
        (0.95, 0.62, 6.82, 1.24, 1.18, 0.88, "leaf_bright"),
        (-0.98, 0.55, 6.86, 1.26, 1.16, 0.90, "leaf_bright"),
        (0.18, -1.05, 6.78, 1.22, 1.18, 0.86, "leaf_bright"),
        (-0.62, -0.82, 6.72, 1.14, 1.10, 0.82, "leaf_mid"),
    ]
    for idx, (cx, cy, cz, rx, ry, rz, mat) in enumerate(crown_top):
        foliage_puff(mesh, (cx, cy, cz), (rx, ry, rz), mat, seed=25.0 + idx * 3.1, sides=11, rings=6, lump=0.11)


# =============================================================================
# 10. MOUNTAIN ROCK CLUSTER (~9.6 x 7.4 x 5.4m)
# =============================================================================

def mountain_rock_cluster(mesh, typeface=None):
    # Broad flat-bottomed granite bedrock apron + multi-boulder craggy outcrop
    # Every boulder sits flat and wide on z = 0.000 so even sunk -0.65m on steep slopes there are ZERO gaps!
    boulders = [
        # (center_x, center_y, center_z, rx, ry, rz, mat, seed, yaw, crag)
        # Main towering granite crag peak (reaches z ~ 5.40m)
        (-0.45, 0.35, 2.35, 2.55, 2.15, 3.05, "granite_mid", 1.3, 0.25, 0.20),
        # Steep weathered sandstone/granite cliff buttress right
        (1.85, -0.35, 1.75, 2.35, 1.95, 2.25, "granite_warm", 2.7, -0.40, 0.22),
        # Dark rugged granite boulder left shoulder
        (-2.55, -0.45, 1.45, 2.10, 1.85, 1.85, "granite_dark", 4.1, 0.65, 0.21),
        # Broad rear supporting outcrop mass
        (0.45, 1.80, 1.65, 2.65, 1.75, 2.15, "granite_dark", 5.9, -0.20, 0.19),
        # Front-left stepped granite shelf
        (-1.40, -1.95, 0.92, 1.95, 1.45, 1.25, "granite_mid", 7.3, 0.35, 0.18),
        # Front-right rocky foot slab
        (2.45, -1.75, 0.85, 1.75, 1.35, 1.10, "granite_dark", 8.8, -0.55, 0.20),
        # Far-east low scree boulder extending width to ~9.6m
        (3.55, 0.55, 0.72, 1.35, 1.45, 1.05, "granite_mid", 10.2, 0.15, 0.18),
        # Far-west grounded boulder
        (-3.65, 0.75, 0.82, 1.25, 1.35, 1.22, "granite_warm", 11.6, -0.30, 0.19),
    ]
    for cx, cy, cz, rx, ry, rz, mat, seed, yaw, crag in boulders:
        deformed_boulder(mesh, (cx, cy, cz), (rx, ry, rz), mat, seed=seed,
                         sides=12, rings=6, flat_bottom_z=0.0, crag=crag, yaw=yaw)

    # Mossy crevice pads hugging front, side & crown ledges
    moss_pads = [
        (-1.35, -0.75, 2.05, 0.92, 0.72, 0.28),
        (0.75, -0.85, 2.65, 0.98, 0.68, 0.28),
        (-2.25, 0.55, 2.25, 0.84, 0.72, 0.25),
        (2.20, 0.65, 2.10, 0.86, 0.68, 0.25),
        (-0.35, 1.15, 3.65, 0.80, 0.62, 0.24),
        (1.15, -1.45, 1.48, 0.82, 0.60, 0.24),
        (-0.45, -1.65, 1.62, 0.76, 0.58, 0.24),
        (2.35, -1.35, 1.55, 0.74, 0.56, 0.24),
    ]
    for idx, (mx, my, mz, rx, ry, rz) in enumerate(moss_pads):
        foliage_puff(mesh, (mx, my, mz), (rx, ry, rz), "moss", seed=20.0 + idx * 1.7, sides=9, rings=5, lump=0.14)

    # Hardy highland mountain shrubs tucked in rock crevices
    shrubs = [
        (-1.85, -1.25, 1.78, 0.62, 0.52, 0.46, "pine_dark"),
        (0.95, -1.25, 1.88, 0.68, 0.56, 0.48, "leaf_deep"),
        (-0.95, 1.45, 2.85, 0.58, 0.52, 0.44, "pine_light"),
        (2.65, -0.95, 1.65, 0.56, 0.48, 0.42, "pine_dark"),
        (-2.95, -0.15, 2.15, 0.54, 0.48, 0.40, "leaf_mid"),
        (1.65, 1.35, 2.55, 0.58, 0.52, 0.42, "leaf_deep"),
    ]
    for idx, (sx, sy, sz, rx, ry, rz, smat) in enumerate(shrubs):
        foliage_puff(mesh, (sx, sy, sz), (rx, ry, rz), smat, seed=35.0 + idx * 2.1, sides=8, rings=5, lump=0.16)
        if idx % 2 == 0:
            mesh.ellipsoid((sx + 0.14, sy - 0.12, sz + rz * 0.72), (0.12, 0.12, 0.09), "blossom_yellow", 7, 4)


# =============================================================================
# 11. MOUNTAIN OVERLOOK LODGE (W=18.0, D=12.0, H~8.8, front_plinth_y=-6.00)
# =============================================================================

def mountain_overlook_lodge(mesh, typeface=None):
    w, d = 18.0, 12.0
    hw, hd = w * 0.5, d * 0.5  # 9.0, 6.0

    # Solid rustic granite stone foundation plinth (exact [-9,+9] x [-6,+6], zero coplanar step faces!)
    # Rear & main plinth block (y in [-5.30, +6.00]) + flanking front apron wings (y in [-6.00, -5.30])
    mesh.box((0.0, 0.35, 0.26), (w, 11.30, 0.52), "granite_mid", 0.03)
    for side_s in (-1, 1):
        mesh.box((side_s * 5.60, -5.65, 0.26), (6.80, 0.70, 0.52), "granite_mid", 0.025)
    mesh.box((0.0, 0.35, 0.53), (w - 0.16, 11.14, 0.04), "sandstone")
    # Porch timber deck planking across front veranda (y in [-5.88, -2.50], raised cleanly above plinth!)
    for k in range(12):
        py = -5.74 + k * 0.28
        mesh.box((0.0, py, 0.58), (17.20, 0.24, 0.05), "wood_warm" if k % 2 == 0 else "wood")
    # Welcoming broad stone front steps strictly tucked in central recess (x in [-2.20, +2.20], y in [-6.00, -5.30])
    mesh.box((0.0, -5.82, 0.13), (4.36, 0.36, 0.26), "sandstone", 0.02)
    mesh.box((0.0, -5.48, 0.26), (4.36, 0.32, 0.52), "limestone", 0.02)

    # Main Mountain Chalet Hall (x in [-8.3, +8.3], y in [-2.60, +5.40], z = 0.52..5.08)
    body_w, body_d = 16.60, 8.00
    body_cy = 1.40  # spans [-2.60, +5.40]
    y_wall_front = -2.60
    y_wall_back = 5.40

    # Lower rustic stone masonry wainscoting (z = 0.52..1.92)
    mesh.box((0.0, body_cy, 1.22), (body_w + 0.14, body_d + 0.14, 1.40), "granite_warm", 0.04)
    # Stone ashlar corner quoins on all 4 chalet corners
    for sx in (-1, 1):
        for sy_pos in (y_wall_front, y_wall_back):
            for qz in (0.78, 1.22, 1.66):
                mesh.box((sx * (body_w * 0.5 + 0.04), sy_pos, qz), (0.46, 0.46, 0.34),
                         "granite_dark" if int(qz * 10) % 2 else "sandstone", 0.02)
    # Upper warm chalet stucco & heavy-timber framed wall (z = 1.92..5.06)
    mesh.box((0.0, body_cy, 3.49), (body_w, body_d, 3.14), "warm_white", 0.04)
    # Heavy-timber horizontal belt beams & rustic log/wood siding band
    mesh.box((0.0, body_cy, 1.96), (body_w + 0.24, body_d + 0.24, 0.18), "wood_dark", 0.02)
    mesh.box((0.0, body_cy, 4.96), (body_w + 0.24, body_d + 0.24, 0.22), "wood_dark", 0.02)
    # Vertical heavy-timber half-timbered wall pilasters around all 4 sides
    for px in (-8.22, -5.50, -2.75, 2.75, 5.50, 8.22):
        mesh.box((px, y_wall_front - 0.05, 3.48), (0.24, 0.14, 3.04), "wood_dark", 0.015)
        mesh.box((px, y_wall_back + 0.05, 3.48), (0.24, 0.14, 3.04), "wood_dark", 0.015)
    for py in (-1.20, 1.40, 4.00):
        for sx in (-1, 1):
            mesh.box((sx * (body_w * 0.5 + 0.05), py, 3.48), (0.14, 0.24, 3.04), "wood_dark", 0.015)

    # Chalet Front Entry Double Timber-and-Glass Doors (cleanly stepped layers, zero coplanar faces!)
    mesh.box((0.0, y_wall_front - 0.05, 2.12), (2.96, 0.14, 3.08), "wood_dark", 0.02)
    mesh.box((0.0, y_wall_front - 0.14, 2.08), (2.52, 0.06, 2.84), "wood_warm", 0.015)
    mesh.box((0.0, y_wall_front - 0.18, 2.08), (0.08, 0.04, 2.80), "wood_dark")
    for dx in (-0.62, 0.62):
        mesh.box((dx, y_wall_front - 0.19, 2.40), (0.92, 0.04, 1.44), "glass_light")
        mesh.box((dx, y_wall_front - 0.19, 1.15), (0.88, 0.03, 0.72), "wood")
        mesh.box((dx * 0.24, y_wall_front - 0.22, 1.56), (0.05, 0.05, 0.34), "gold_trim")
    # Warm chalet front panoramic windows flanking the entry
    for wx in (-6.85, -4.12, 4.12, 6.85):
        panel(mesh, wx, y_wall_front, 2.84, 2.04, 1.88, "glass_light", "wood_dark", 3)
        # Timber window flower box under each front window
        mesh.box((wx, y_wall_front - 0.26, 1.80), (1.92, 0.32, 0.28), "wood", 0.02)
        for fi in range(4):
            fx = wx - 0.62 + fi * 0.41
            mesh.ellipsoid((fx, y_wall_front - 0.26, 2.02), (0.20, 0.16, 0.16),
                           "leaf_mid" if fi % 2 else "leaf_bright", 7, 4)
            mesh.ellipsoid((fx, y_wall_front - 0.32, 2.12), (0.10, 0.09, 0.08),
                           "blossom_coral" if fi % 2 else "blossom_yellow", 6, 4)

    # Side & Rear Alpine Chalet Windows
    side_windows(mesh, body_w * 0.5, (-0.85, 1.40, 3.65), (2.95,), width=1.65, height=1.75)
    side_windows_west(mesh, -body_w * 0.5, (-0.85, 1.40, 3.65), (2.95,), width=1.65, height=1.75)
    for rx in (-6.0, -2.0, 2.0, 6.0):
        rear_panel(mesh, rx, y_wall_back, 2.95, 2.65, 1.85, "glass", "wood_dark", 3)

    # Covered Front Lantern Porch (y_col = -5.56, 6 heavy-timber columns on stone pedestals)
    porch_y = -5.56
    porch_xs = (-8.25, -5.20, -2.25, 2.25, 5.20, 8.25)
    for px in porch_xs:
        # Rustic stone column base pedestal
        mesh.box((px, porch_y, 0.92), (0.58, 0.58, 0.80), "granite_mid", 0.03)
        mesh.box((px, porch_y, 1.35), (0.66, 0.66, 0.08), "sandstone", 0.02)
        # Heavy-timber column post rising to porch beam
        mesh.box((px, porch_y, 2.66), (0.28, 0.28, 2.62), "wood_dark", 0.02)
        # Sculpted diagonal knee braces
        mesh.tube((px, porch_y, 3.22), (px, porch_y + 0.68, 3.84), 0.065, "wood_dark", sides=6)
        if px > -8.0:
            mesh.tube((px, porch_y, 3.28), (px - 0.56, porch_y, 3.84), 0.065, "wood_dark", sides=6)
        if px < 8.0:
            mesh.tube((px, porch_y, 3.28), (px + 0.56, porch_y, 3.84), 0.065, "wood_dark", sides=6)

    # Heavy-timber porch header beam & rafters
    mesh.box((0.0, porch_y, 3.92), (17.20, 0.34, 0.30), "wood_dark", 0.025)
    for rx in range(-8, 9, 2):
        mesh.tube((float(rx), porch_y - 0.25, 3.96), (float(rx), y_wall_front, 4.96), 0.085, "wood_dark", sides=6)

    # Porch Timber Balustrades (leaving central [-2.25, +2.25] entrance completely clear!)
    for bx0, bx1 in ((-8.25, -5.20), (-5.20, -2.25), (2.25, 5.20), (5.20, 8.25)):
        mx = 0.5 * (bx0 + bx1)
        span = bx1 - bx0 - 0.30
        mesh.box((mx, porch_y, 1.48), (span, 0.14, 0.08), "wood_dark")
        mesh.box((mx, porch_y, 0.72), (span, 0.12, 0.08), "wood_dark")
        # Alpine X-cross railing infill
        mesh.tube((bx0 + 0.22, porch_y, 0.74), (bx1 - 0.22, porch_y, 1.46), 0.045, "wood", sides=6)
        mesh.tube((bx1 - 0.22, porch_y, 0.74), (bx0 + 0.22, porch_y, 1.46), 0.045, "wood", sides=6)
        # Side porch balustrades at ends
    for sx in (-8.25, 8.25):
        mesh.box((sx, -4.08, 1.48), (0.14, 2.75, 0.08), "wood_dark")
        mesh.box((sx, -4.08, 0.72), (0.12, 2.75, 0.08), "wood_dark")
        mesh.tube((sx, -5.35, 0.74), (sx, -2.80, 1.46), 0.045, "wood", sides=6)
        mesh.tube((sx, -2.80, 0.74), (sx, -5.35, 1.46), 0.045, "wood", sides=6)

    # 5 Warm Glowing Mountain Porch Lanterns suspended from header beam
    for lx in (-6.72, -3.72, 0.0, 3.72, 6.72):
        mesh.tube((lx, porch_y + 0.06, 3.44), (lx, porch_y + 0.06, 3.82), 0.022, "dark", sides=6)
        mesh.box((lx, porch_y + 0.06, 3.28), (0.28, 0.28, 0.34), "dark", 0.025)
        mesh.box((lx, porch_y + 0.06, 3.28), (0.20, 0.20, 0.24), "lamp", 0.015)

    # Cozy Rustic Timber Porch Benches on left & right veranda wings
    for bx in (-6.65, 6.65):
        mesh.box((bx, -4.25, 0.96), (2.10, 0.48, 0.07), "wood_warm", 0.015)
        mesh.box((bx, -4.02, 1.24), (2.10, 0.07, 0.30), "wood_warm", 0.015)
        for lx in (-0.82, 0.82):
            mesh.box((bx + lx, -4.25, 0.75), (0.12, 0.44, 0.44), "wood_dark", 0.015)

    # Grand Sweeping Pitched Terracotta & Heavy-Timber Mountain Chalet Roof
    # Ridge runs along X at y = +0.55, z = 8.42m; front slope drops gracefully over porch to y = -5.92, z = 3.96m!
    # Rear slope drops to y = +5.92, z = 4.62m! Strictly inside [-8.96, +8.96] x [-5.98, +5.98]!
    rx_roof = 8.84
    y_ridge = 0.55
    z_ridge = 8.42
    y_eave_f, z_eave_f = -5.92, 3.96
    y_eave_b, z_eave_b = 5.92, 4.62
    rthick = 0.16

    # Front terracotta roof plane (solid watertight prism)
    prism(
        mesh,
        [(-rx_roof, y_eave_f, z_eave_f - rthick), (rx_roof, y_eave_f, z_eave_f - rthick),
         (rx_roof, y_ridge, z_ridge - rthick), (-rx_roof, y_ridge, z_ridge - rthick)],
        [(-rx_roof, y_eave_f, z_eave_f), (rx_roof, y_eave_f, z_eave_f),
         (rx_roof, y_ridge, z_ridge), (-rx_roof, y_ridge, z_ridge)],
        "roof",
    )
    # Rear terracotta roof plane
    prism(
        mesh,
        [(-rx_roof, y_ridge, z_ridge - rthick), (rx_roof, y_ridge, z_ridge - rthick),
         (rx_roof, y_eave_b, z_eave_b - rthick), (-rx_roof, y_eave_b, z_eave_b - rthick)],
        [(-rx_roof, y_ridge, z_ridge), (rx_roof, y_ridge, z_ridge),
         (rx_roof, y_eave_b, z_eave_b), (-rx_roof, y_eave_b, z_eave_b)],
        "roof",
    )
    # Terracotta standing tile ribs on both roof slopes + heavy ridge beam
    for k in range(25):
        tx = -rx_roof + 0.12 + (2.0 * rx_roof - 0.24) * (k / 24.0)
        mesh.tube((tx, y_eave_f, z_eave_f + 0.03), (tx, y_ridge, z_ridge + 0.03), 0.055, "roof", sides=6)
        mesh.tube((tx, y_ridge, z_ridge + 0.03), (tx, y_eave_b, z_eave_b + 0.03), 0.055, "roof", sides=6)
    mesh.tube((-rx_roof, y_ridge, z_ridge + 0.08), (rx_roof, y_ridge, z_ridge + 0.08), 0.11, "roof", sides=8)
    # Heavy-timber eaves fascia boards
    mesh.box((0.0, y_eave_f + 0.04, z_eave_f - 0.10), (2.0 * rx_roof, 0.14, 0.22), "wood_dark", 0.02)
    mesh.box((0.0, y_eave_b - 0.04, z_eave_b - 0.10), (2.0 * rx_roof, 0.14, 0.22), "wood_dark", 0.02)

    # Side Alpine Gable Walls & Exposed Decorative Timber Gable Trusses (x = +-8.30)
    for sx in (-1, 1):
        gx = sx * (body_w * 0.5)
        # Solid watertight gable triangle infill
        tri_prism(
            mesh,
            (gx, y_wall_front, 5.02),
            (gx, y_wall_back, 5.02),
            (gx, y_ridge, z_ridge - 0.14),
            0.16,
            "wood",
        )
        # Alpine king-post gable truss & decorative bargeboards
        vx = sx * (rx_roof - 0.06)
        mesh.tube((vx, y_eave_f, z_eave_f - 0.04), (vx, y_ridge, z_ridge - 0.02), 0.13, "wood_dark", sides=6)
        mesh.tube((vx, y_ridge, z_ridge - 0.02), (vx, y_eave_b, z_eave_b - 0.04), 0.13, "wood_dark", sides=6)
        mesh.tube((gx + sx * 0.08, y_ridge, 5.04), (gx + sx * 0.08, y_ridge, z_ridge - 0.18), 0.12, "wood_dark", sides=6)
        mesh.tube((gx + sx * 0.08, y_ridge, 5.80), (gx + sx * 0.08, y_ridge - 1.65, 6.75), 0.08, "wood_dark", sides=6)
        mesh.tube((gx + sx * 0.08, y_ridge, 5.80), (gx + sx * 0.08, y_ridge + 1.65, 6.75), 0.08, "wood_dark", sides=6)
        # Cozy attic gable window
        mesh.box((gx + sx * 0.06, y_ridge, 6.35), (0.14, 1.35, 1.10), "wood_dark", 0.02)
        mesh.box((gx + sx * 0.12, y_ridge, 6.35), (0.05, 1.08, 0.84), "glass_light")

    # Central Projecting Alpine Entry Dormer Gable above Porch (x in [-3.5, +3.5], y in [-5.88, -1.6])
    dw = 3.50
    z_d_eave = 4.65
    z_d_peak = 6.95
    for side_s in (-1, 1):
        ex = side_s * (dw + 0.35)
        prism(
            mesh,
            [(ex, -5.92, z_d_eave - 0.14), (0.0, -5.92, z_d_peak - 0.14),
             (0.0, -1.45, z_d_peak - 0.14), (ex, -1.45, z_d_eave - 0.14)]
            if side_s < 0 else
            [(0.0, -5.92, z_d_peak - 0.14), (ex, -5.92, z_d_eave - 0.14),
             (ex, -1.45, z_d_eave - 0.14), (0.0, -1.45, z_d_peak - 0.14)],
            [(ex, -5.92, z_d_eave), (0.0, -5.92, z_d_peak),
             (0.0, -1.45, z_d_peak), (ex, -1.45, z_d_eave)]
            if side_s < 0 else
            [(0.0, -5.92, z_d_peak), (ex, -5.92, z_d_eave),
             (ex, -1.45, z_d_eave), (0.0, -1.45, z_d_peak)],
            "roof",
        )
    mesh.tube((0.0, -5.94, z_d_peak + 0.06), (0.0, -1.45, z_d_peak + 0.06), 0.09, "roof", sides=8)
    # Dormer front timber gable tympanum + decorative wood truss + attic chalet window
    tri_prism(
        mesh,
        (-dw, -5.60, z_d_eave - 0.08),
        (dw, -5.60, z_d_eave - 0.08),
        (0.0, -5.60, z_d_peak - 0.12),
        0.16,
        "warm_white",
    )
    mesh.tube((-dw - 0.32, -5.88, z_d_eave - 0.02), (0.0, -5.88, z_d_peak - 0.02), 0.11, "wood_dark", sides=6)
    mesh.tube((dw + 0.32, -5.88, z_d_eave - 0.02), (0.0, -5.88, z_d_peak - 0.02), 0.11, "wood_dark", sides=6)
    mesh.box((0.0, -5.62, 5.55), (1.85, 0.18, 0.96), "wood_dark", 0.02)
    mesh.box((0.0, -5.70, 5.55), (1.56, 0.06, 0.72), "glass_light")

    # Crisp Vietnamese Hero Sign: "TRẠM DỪNG ĐÈO RỪNG THÔNG" (proud on front porch fascia, y_text = -5.96)
    sign_board_clean(
        mesh, "TRẠM DỪNG ĐÈO RỪNG THÔNG", 0.0, -5.96, 4.30,
        board_w=11.40, board_h=0.92, size=0.64,
        bg="wood_dark", fg="white", depth=0.14, accent="gold_trim", typeface=typeface,
    )

    # Massive Rustic Stone Fireplace Chimney rising through roof to exact H = 8.80m (x=6.45, y=2.25)
    ch_x, ch_y = 6.45, 2.25
    poly_prism(
        mesh,
        [(ch_x - 0.95, ch_y - 0.95, 0.52), (ch_x + 0.95, ch_y - 0.95, 0.52),
         (ch_x + 0.95, ch_y + 0.95, 0.52), (ch_x - 0.95, ch_y + 0.95, 0.52)],
        [(ch_x - 0.74, ch_y - 0.74, 8.26), (ch_x + 0.74, ch_y - 0.74, 8.26),
         (ch_x + 0.74, ch_y + 0.74, 8.26), (ch_x - 0.74, ch_y + 0.74, 8.26)],
        "granite_mid",
    )
    mesh.box((ch_x, ch_y, 8.34), (1.68, 1.68, 0.16), "sandstone", 0.03)
    # Chimney steel rain-hood cap reaching exact 8.80m
    for sx in (-0.52, 0.52):
        for sy in (-0.52, 0.52):
            mesh.tube((ch_x + sx, ch_y + sy, 8.40), (ch_x + sx, ch_y + sy, 8.70), 0.032, "dark", sides=6)
    cone_cap(
        mesh,
        [(ch_x - 0.68, ch_y - 0.68, 8.66), (ch_x + 0.68, ch_y - 0.68, 8.66),
         (ch_x + 0.68, ch_y + 0.68, 8.66), (ch_x - 0.68, ch_y + 0.68, 8.66)],
        (ch_x, ch_y, 8.80),
        "dark",
    )


# =============================================================================
# 12. MOUNTAIN VIEWING DECK (W=14.0, D=6.8, H~4.8, front_plinth_y=-3.40)
# =============================================================================

def mountain_viewing_deck(mesh, typeface=None):
    w, d = 14.0, 6.8
    hw, hd = w * 0.5, d * 0.5  # 7.0, 3.4

    # Solid Stone-and-Timber Lookout Base Plinth (exact [-7,+7] x [-3.4,+3.4], recessed rear entry bay -> zero coplanar!)
    mesh.box((0.0, -0.32, 0.36), (w, 6.16, 0.72), "granite_mid", 0.035)
    for side_s in (-1, 1):
        mesh.box((side_s * 4.82, 3.08, 0.36), (4.36, 0.64, 0.72), "granite_mid", 0.025)
    # Stone masonry corner pilasters & top sandstone coping curb (strictly flush within [-7,+7] x [-3.4,+3.4])
    for sx in (-1, 1):
        for sy in (-1, 1):
            mesh.box((sx * (hw - 0.26), sy * (hd - 0.26), 0.38), (0.52, 0.52, 0.76), "granite_dark", 0.03)
    mesh.box((0.0, -0.32, 0.74), (w - 0.12, 6.06, 0.06), "sandstone", 0.02)

    # Heavy oiled-wood deck rim joists + individual warm timber deck planks (z = 0.78..0.85)
    mesh.box((0.0, 0.0, 0.80), (w - 0.24, d - 0.24, 0.06), "wood_dark")
    n_planks = 20
    plank_d = (d - 0.44) / n_planks
    for k in range(n_planks):
        py = -(hd - 0.22) + plank_d * (k + 0.5)
        mesh.box((0.0, py, 0.855), (w - 0.34, plank_d - 0.03, 0.045), "wood_warm" if k % 2 == 0 else "wood")

    # Rear (+Y) Wide Entry Steps nestled cleanly in central rear bay (x in [-2.60, +2.60], y in [+2.76, +3.40])
    mesh.box((0.0, 3.24, 0.19), (5.16, 0.32, 0.38), "sandstone", 0.02)
    mesh.box((0.0, 2.92, 0.38), (5.16, 0.32, 0.76), "limestone", 0.02)

    # Wooden Lookout Safety Railings along -Y Scenic Front, -X West, +X East, and +Y Wing Flanks
    rail_z_top = 1.88
    rail_z_mid = 1.38
    rail_z_bot = 0.98
    y_front_rail = -hd + 0.22  # -3.18
    y_back_rail = hd - 0.22    # +3.18
    x_side_rail = hw - 0.22    # +-6.78

    # Front scenic railing (-Y, full span)
    front_posts = (-6.78, -4.52, -2.26, 0.0, 2.26, 4.52, 6.78)
    for px in front_posts:
        mesh.box((px, y_front_rail, 1.36), (0.16, 0.16, 1.08), "wood_dark", 0.015)
        mesh.box((px, y_front_rail, 1.93), (0.20, 0.20, 0.05), "wood_warm", 0.01)
    mesh.box((0.0, y_front_rail, rail_z_top), (13.68, 0.16, 0.08), "wood_warm", 0.015)
    mesh.box((0.0, y_front_rail, rail_z_mid), (13.56, 0.09, 0.07), "wood_dark")
    mesh.box((0.0, y_front_rail, rail_z_bot), (13.56, 0.09, 0.07), "wood_dark")
    # Vertical balusters along front scenic rail
    for k in range(36):
        bx = -6.58 + 13.16 * (k / 35.0)
        if any(abs(bx - fp) < 0.14 for fp in front_posts):
            continue
        mesh.box((bx, y_front_rail, 1.43), (0.045, 0.045, 0.86), "wood")

    # Left (-X) and Right (+X) side railings
    for sx in (-x_side_rail, x_side_rail):
        for py in (-1.06, 1.06, y_back_rail):
            mesh.box((sx, py, 1.36), (0.16, 0.16, 1.08), "wood_dark", 0.015)
        mesh.box((sx, 0.0, rail_z_top), (0.16, 6.46, 0.08), "wood_warm", 0.015)
        mesh.box((sx, 0.0, rail_z_mid), (0.09, 6.32, 0.07), "wood_dark")
        mesh.box((sx, 0.0, rail_z_bot), (0.09, 6.32, 0.07), "wood_dark")
        for k in range(16):
            by = -2.92 + 5.84 * (k / 15.0)
            mesh.box((sx, by, 1.43), (0.045, 0.045, 0.86), "wood")

    # Rear (+Y) Wing Railings flanking the central 5.2m wide entry opening
    for side_s in (-1, 1):
        x0, x1 = side_s * 2.65, side_s * x_side_rail
        mx = 0.5 * (x0 + x1)
        span = abs(x1 - x0)
        mesh.box((x0, y_back_rail, 1.36), (0.18, 0.18, 1.08), "wood_dark", 0.015)
        mesh.box((mx, y_back_rail, rail_z_top), (span, 0.16, 0.08), "wood_warm", 0.015)
        mesh.box((mx, y_back_rail, rail_z_mid), (span, 0.09, 0.07), "wood_dark")
        mesh.box((mx, y_back_rail, rail_z_bot), (span, 0.09, 0.07), "wood_dark")
        for k in range(9):
            bx = min(x0, x1) + 0.24 + (span - 0.48) * (k / 8.0)
            mesh.box((bx, y_back_rail, 1.43), (0.045, 0.045, 0.86), "wood")

    # Shaded Heavy-Timber Pergola Pavilion Roof (central 9.6m x 4.8m zone, z = 0.84..4.80m)
    perg_xs = (-4.52, 0.0, 4.52)
    perg_ys = (-2.15, 2.15)
    for px in perg_xs:
        for py in perg_ys:
            # Stone post shoe + massive timber column
            mesh.box((px, py, 1.06), (0.40, 0.40, 0.44), "granite_mid", 0.025)
            mesh.box((px, py, 2.38), (0.24, 0.24, 2.62), "wood_dark", 0.02)
            # Diagonal alpine knee braces
            for dy in (-1, 1):
                if (py < 0 and dy > 0) or (py > 0 and dy < 0):
                    mesh.tube((px, py, 3.04), (px, py + dy * 0.62, 3.66), 0.058, "wood_dark", sides=6)
            if px > -4.0:
                mesh.tube((px, py, 3.04), (px - 0.62, py, 3.66), 0.058, "wood_dark", sides=6)
            if px < 4.0:
                mesh.tube((px, py, 3.04), (px + 0.62, py, 3.66), 0.058, "wood_dark", sides=6)

    # Heavy longitudinal timber girders & pitched alpine pergola trusses
    for py in perg_ys:
        mesh.box((0.0, py, 3.74), (10.30, 0.26, 0.24), "wood_dark", 0.02)
    # 7 pitched timber rafters + terracotta weather-shelter center canopy + open timber pergola slats
    z_p_eave = 3.84
    z_p_peak = 4.74
    y_p_eave = 2.68
    for k in range(7):
        rx = -4.65 + 9.30 * (k / 6.0)
        mesh.tube((rx, -y_p_eave, z_p_eave), (rx, 0.0, z_p_peak), 0.085, "wood_dark", sides=6)
        mesh.tube((rx, 0.0, z_p_peak), (rx, y_p_eave, z_p_eave), 0.085, "wood_dark", sides=6)
        # Tie beam on main column frames
        if k in (0, 3, 6):
            mesh.box((rx, 0.0, 3.78), (0.18, 4.40, 0.18), "wood_dark")
            mesh.tube((rx, 0.0, 3.84), (rx, 0.0, z_p_peak - 0.04), 0.08, "wood_dark", sides=6)

    # Central terracotta shingle rain-shelter strip over seating (y in [-1.55, +1.55]) + warm timber shade purlins outside
    for side_s in (-1, 1):
        ye = side_s * 1.62
        ze = z_p_peak - (z_p_peak - z_p_eave) * (1.62 / y_p_eave)
        prism(
            mesh,
            [(-5.05, ye, ze - 0.08), (5.05, ye, ze - 0.08),
             (5.05, 0.0, z_p_peak - 0.08), (-5.05, 0.0, z_p_peak - 0.08)]
            if side_s < 0 else
            [(-5.05, 0.0, z_p_peak - 0.08), (5.05, 0.0, z_p_peak - 0.08),
             (5.05, ye, ze - 0.08), (-5.05, ye, ze - 0.08)],
            [(-5.05, ye, ze + 0.04), (5.05, ye, ze + 0.04),
             (5.05, 0.0, z_p_peak + 0.04), (-5.05, 0.0, z_p_peak + 0.04)]
            if side_s < 0 else
            [(-5.05, 0.0, z_p_peak + 0.04), (5.05, 0.0, z_p_peak + 0.04),
             (5.05, ye, ze + 0.04), (-5.05, ye, ze + 0.04)],
            "roof",
        )
        # Open timber pergola sun-slats along outer eaves (y in [1.78..2.62])
        for u in (1.84, 2.12, 2.40, 2.64):
            zp = z_p_peak - (z_p_peak - z_p_eave) * (u / y_p_eave) + 0.05
            mesh.box((0.0, side_s * u, zp), (10.28, 0.11, 0.07), "wood_warm", 0.01)
    mesh.tube((-5.12, 0.0, z_p_peak + 0.06), (5.12, 0.0, z_p_peak + 0.06), 0.075, "roof", sides=8)

    # Warm Hanging Pergola Lanterns
    for lx in (-2.26, 2.26):
        mesh.tube((lx, -1.95, 3.26), (lx, -1.95, 3.66), 0.022, "dark", sides=6)
        mesh.box((lx, -1.95, 3.12), (0.26, 0.26, 0.30), "dark", 0.02)
        mesh.box((lx, -1.95, 3.12), (0.18, 0.18, 0.22), "lamp", 0.015)

    # Crisp Vietnamese Lookout Fascia Sign: "ĐÀI VỌNG CẢNH" mounted proudly on OUTER front pergola eave (100% unobstructed!)
    mesh.box((0.0, -y_p_eave - 0.02, 3.86), (10.30, 0.14, 0.36), "wood_dark", 0.02)
    sign_board_clean(
        mesh, "ĐÀI VỌNG CẢNH", 0.0, -y_p_eave - 0.19, 3.88,
        board_w=5.20, board_h=0.66, size=0.44,
        bg="wood_dark", fg="white", depth=0.10, accent="gold_trim", typeface=typeface,
    )

    # Twin Panoramic Sightseeing Binoculars along Front Scenic Edge (x = -3.30 and +3.30, y = -2.55)
    for bx in (-3.30, 3.30):
        by = -2.55
        mesh.tube((bx, by, 0.87), (bx, by, 0.96), 0.28, "dark", 0.22, 12)
        mesh.tube((bx, by, 0.95), (bx, by, 2.02), 0.082, "hardware", 0.068, 10)
        # Swivel yoke & twin bronze binocular optical barrels aimed out over scenic -Y valley
        mesh.box((bx, by, 2.06), (0.20, 0.20, 0.14), "dark", 0.02)
        for dx in (-0.10, 0.10):
            mesh.tube((bx + dx, by + 0.20, 2.18), (bx + dx, by - 0.30, 2.10), 0.072, "bronze", 0.095, 10)
            mesh.tube((bx + dx, by - 0.29, 2.10), (bx + dx, by - 0.33, 2.095), 0.078, "glass_light", 0.078, 10)
            mesh.tube((bx + dx, by + 0.20, 2.18), (bx + dx, by + 0.28, 2.19), 0.044, "dark", 0.040, 8)
        # Side grip handles
        mesh.tube((bx - 0.22, by + 0.04, 2.12), (bx + 0.22, by + 0.04, 2.12), 0.026, "dark", sides=6)

    # Illustrated Mountain Trail Map Board (west deck wing, x = -5.58, y = 0.65, facing -Y)
    mx, my = -5.58, 0.65
    for dx in (-0.78, 0.78):
        mesh.box((mx + dx, my, 1.72), (0.13, 0.13, 1.78), "wood_dark", 0.015)
    # Mini terracotta shingle rain hood over trail map
    prism(
        mesh,
        [(mx - 0.98, my - 0.34, 2.52), (mx + 0.98, my - 0.34, 2.52),
         (mx + 0.98, my + 0.34, 2.66), (mx - 0.98, my + 0.34, 2.66)],
        [(mx - 0.98, my - 0.34, 2.60), (mx + 0.98, my - 0.34, 2.60),
         (mx + 0.98, my + 0.34, 2.74), (mx - 0.98, my + 0.34, 2.74)],
        "roof",
    )
    # Framed map board & raised stylized topographic trail map illustration (proud >= 0.025m!)
    mesh.box((mx, my, 1.82), (1.52, 0.12, 1.12), "wood_dark", 0.02)
    mesh.box((mx, my - 0.07, 1.82), (1.36, 0.03, 0.96), "warm_white")
    # Stylized Aurora Island graphic map (bay, green mountain ridge, winding orange pass route, red summit pin)
    mesh.box((mx, my - 0.095, 1.50), (1.22, 0.02, 0.24), "water_turquoise")
    mesh.box((mx, my - 0.095, 1.80), (1.22, 0.02, 0.34), "leaf_mid")
    # Winding pass line in coral/terracotta
    map_pts = [
        (mx - 0.48, my - 0.115, 1.66),
        (mx - 0.18, my - 0.115, 1.84),
        (mx + 0.15, my - 0.115, 1.76),
        (mx + 0.45, my - 0.115, 1.92),
    ]
    curved_tube(mesh, map_pts, 0.024, "fabric_coral", sides=6)
    mesh.ellipsoid((mx + 0.44, my - 0.125, 1.92), (0.05, 0.03, 0.05), "red", 8, 5)
    add_text_fit_clean(mesh, "BẢN ĐỒ ĐÈO", mx, my - 0.115, 2.14, 1.20, 0.18, 0.14, "dark", typeface=typeface)

    # 2 Scenic Heavy-Timber Mountain Benches facing -Y panoramic view
    for bx in (-2.05, 2.05):
        by = 0.85
        for lx in (-0.82, 0.82):
            mesh.box((bx + lx, by, 1.06), (0.12, 0.48, 0.44), "wood_dark", 0.015)
        for dy in (-0.15, 0.0, 0.15):
            mesh.box((bx, by + dy, 1.31), (2.15, 0.12, 0.055), "wood_warm", 0.012)
        for dz in (1.52, 1.70):
            mesh.box((bx, by + 0.24, dz), (2.15, 0.055, 0.12), "wood_warm", 0.012)
        for lx in (-0.82, 0.82):
            mesh.tube((bx + lx, by + 0.22, 1.28), (bx + lx, by + 0.26, 1.78), 0.038, "wood_dark", sides=6)

    # Decorative Mountain Stone Planter Box on East Deck Wing (x = +5.65, y = 0.65)
    mesh.box((5.65, 0.65, 1.15), (1.28, 1.18, 0.62), "granite_warm", 0.04)
    mesh.box((5.65, 0.65, 1.48), (1.36, 1.26, 0.06), "sandstone", 0.02)
    foliage_puff(mesh, (5.65, 0.65, 1.78), (0.62, 0.56, 0.42), "pine_dark", seed=6.4, sides=9, rings=5)
    foliage_puff(mesh, (5.48, 0.48, 1.92), (0.38, 0.36, 0.30), "leaf_bright", seed=9.1, sides=8, rings=5)
    mesh.ellipsoid((5.78, 0.52, 2.06), (0.14, 0.14, 0.11), "blossom_yellow", 7, 4)


# =============================================================================
# REGISTRY
# =============================================================================

ASSETS = [
    ("Park_Fountain", ASSET_SPECS["Park_Fountain"]["label"], ASSET_SPECS["Park_Fountain"]["group"], park_fountain),
    ("Park_Gazebo", ASSET_SPECS["Park_Gazebo"]["label"], ASSET_SPECS["Park_Gazebo"]["group"], park_gazebo),
    ("Park_Pergola", ASSET_SPECS["Park_Pergola"]["label"], ASSET_SPECS["Park_Pergola"]["group"], park_pergola),
    ("Park_Playground", ASSET_SPECS["Park_Playground"]["label"], ASSET_SPECS["Park_Playground"]["group"], park_playground),
    ("Park_Sculpture", ASSET_SPECS["Park_Sculpture"]["label"], ASSET_SPECS["Park_Sculpture"]["group"], park_sculpture),
    ("Park_Flowerbed", ASSET_SPECS["Park_Flowerbed"]["label"], ASSET_SPECS["Park_Flowerbed"]["group"], park_flowerbed),
    ("Park_Kiosk", ASSET_SPECS["Park_Kiosk"]["label"], ASSET_SPECS["Park_Kiosk"]["group"], park_kiosk),
    ("Park_Exercise_Set", ASSET_SPECS["Park_Exercise_Set"]["label"], ASSET_SPECS["Park_Exercise_Set"]["group"], park_exercise_set),
    ("Park_Shade_Tree", ASSET_SPECS["Park_Shade_Tree"]["label"], ASSET_SPECS["Park_Shade_Tree"]["group"], park_shade_tree),
    ("Mountain_Rock_Cluster", ASSET_SPECS["Mountain_Rock_Cluster"]["label"], ASSET_SPECS["Mountain_Rock_Cluster"]["group"], mountain_rock_cluster),
    ("Mountain_Overlook_Lodge", ASSET_SPECS["Mountain_Overlook_Lodge"]["label"], ASSET_SPECS["Mountain_Overlook_Lodge"]["group"], mountain_overlook_lodge),
    ("Mountain_Viewing_Deck", ASSET_SPECS["Mountain_Viewing_Deck"]["label"], ASSET_SPECS["Mountain_Viewing_Deck"]["group"], mountain_viewing_deck),
]
