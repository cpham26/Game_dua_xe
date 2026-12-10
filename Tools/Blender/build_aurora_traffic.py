"""Build the road, marine and air traffic fleet with Blender (no external assets)."""
import argparse
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from aurora_geometry import MeshBuffer, material

OUT = ROOT / "Assets/03_Xe/Resources/AuroraTraffic"
ART = ROOT / "Art/AuroraIsland"
SOURCE = ART / "Aurora-Traffic.blend"
PREVIEW = ART / "Preview/10-Phuong-Tien-Giao-Thong.png"
CATALOG = ART / "Traffic-Catalog.json"

COLORS = {
    "enamel": ("235E74", .18, .42),
    "pearl": ("ECEFE9", .20, .20),
    "coral": ("C94A38", .18, .36),
    "ochre": ("E8AA30", .20, .28),
    "sea": ("22897E", .18, .34),
    "navy": ("1F375B", .20, .38),
    "silver": ("BAC3CA", .18, .55),
    "graphite": ("383F48", .20, .44),
    "crimson": ("B82227", .18, .40),
    "lime": ("5E9A3C", .20, .28),
    "glass": ("2B4858", .08, .28),
    "glassLight": ("547B8E", .10, .24),
    "trim": ("1B2026", .48, .14),
    "rubber": ("16191E", .84, .0),
    "alloy": ("C4CDD4", .22, .82),
    "steel": ("707B80", .36, .64),
    "caliper": ("CE3228", .26, .38),
    "wood": ("9A6D48", .68, .0),
    "leather": ("8E5E3E", .54, .0),
    "cabinDark": ("22272E", .70, .06),
    "lamp": ("FFF6DA", .12, .08, .75),
    "red": ("D42E28", .18, .18, .35),
    "blue": ("2B86E0", .18, .20, .35),
    "orange": ("F49D3A", .20, .18, .32),
}
PALETTE = {}


# ---------------------------------------------------------------------------
# Smooth automotive geometry helpers
# Blender coordinates -> Unity FBX (axis_forward="-Z", axis_up="Y"):
#   -Y_B = Unity +Z (forward / nose)
#   +Y_B = Unity -Z (backward / tail)
#   +Z_B = Unity +Y (up)
#   +X_B = Unity -X (LEFT / LHD driver side)
#   -X_B = Unity +X (RIGHT / passenger & curb side)
# ---------------------------------------------------------------------------

def _clamp(v, lo, hi):
    return lo if v < lo else (hi if v > hi else v)


def _lerp(a, b, t):
    return a + (b - a) * t


def _smoothstep(t):
    t = _clamp(t, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _face_normal_and_center(verts, face):
    p0 = Vector(verts[face[0]])
    p1 = Vector(verts[face[1]])
    p2 = Vector(verts[face[2]])
    n = (p1 - p0).cross(p2 - p0)
    center = sum((Vector(verts[i]) for i in face), Vector()) / len(face)
    return n, center


def _signed_volume(verts, faces):
    vol = 0.0
    for f in faces:
        v0 = Vector(verts[f[0]])
        for k in range(1, len(f) - 1):
            v1 = Vector(verts[f[k]])
            v2 = Vector(verts[f[k + 1]])
            vol += v0.dot(v1.cross(v2))
    return vol


def add_grid_surface(m, grid, finish, smooth=True, flip=False, two_sided=False, outward=None):
    rows = len(grid)
    cols = len(grid[0])
    verts = [p for row in grid for p in row]
    faces = []
    for r in range(rows - 1):
        b0 = r * cols
        b1 = (r + 1) * cols
        for c in range(cols - 1):
            # (b0+c) -> (b1+c) is +dRow, (b0+c) -> (b0+c+1) is +dCol; normal = dRow x dCol
            q = (b0 + c, b1 + c, b1 + c + 1, b0 + c + 1)
            if flip:
                q = (q[0], q[3], q[2], q[1])
            faces.append(q)
    if outward is not None and faces:
        score = 0.0
        is_fn = callable(outward)
        ov_const = None if is_fn else Vector(outward)
        for q in faces:
            n, ctr = _face_normal_and_center(verts, q)
            ov = Vector(outward(ctr)) if is_fn else ov_const
            score += n.dot(ov)
        if score < 0.0:
            faces = [(q[0], q[3], q[2], q[1]) for q in faces]
    if two_sided:
        faces = faces + [(q[0], q[3], q[2], q[1]) for q in faces]
    m.add(verts, faces, finish, smooth=smooth)


def add_closed_loft(m, rings, finish, smooth=True, cap_start=True, cap_end=True, flip=False, ensure_outward=True):
    n = len(rings[0])
    verts = [p for ring in rings for p in ring]
    faces = []
    for r in range(len(rings) - 1):
        a = r * n
        b = (r + 1) * n
        for j in range(n):
            jn = (j + 1) % n
            q = (a + j, b + j, b + jn, a + jn)
            if flip:
                q = (q[0], q[3], q[2], q[1])
            faces.append(q)
    if cap_start:
        c0 = tuple(range(n))
        faces.append(tuple(reversed(c0)) if flip else c0)
    if cap_end:
        base = (len(rings) - 1) * n
        c1 = tuple(reversed(range(base, base + n)))
        faces.append(tuple(reversed(c1)) if flip else c1)
    if ensure_outward and cap_start and cap_end and faces:
        if _signed_volume(verts, faces) < 0.0:
            faces = [tuple(reversed(f)) for f in faces]
    m.add(verts, faces, finish, smooth=smooth)


def add_chamfer_box(m, center, size, finish, bevel=0.020, smooth=True):
    """Lightweight chamfered automotive box with guaranteed outward winding."""
    x, y, z = center
    a, b, c = size[0] * 0.5, size[1] * 0.5, size[2] * 0.5
    r = min(bevel, 0.45 * min(a, b, c))
    if r <= 0.004:
        m.box(center, size, finish, 0)
        return
    verts = []
    for zz, inset in ((-c, r * 0.72), (-c + r * 0.85, 0.0), (c - r * 0.85, 0.0), (c, r * 0.72)):
        u, v = a - inset, b - inset
        verts.extend([
            (x - u, y - v, z + zz), (x + u, y - v, z + zz),
            (x + u, y + v, z + zz), (x - u, y + v, z + zz),
        ])
    faces = [(3, 2, 1, 0), (12, 13, 14, 15)]
    for base in (0, 4, 8):
        for i in range(4):
            faces.append((base + i, base + (i + 1) % 4, base + (i + 1) % 4 + 4, base + i + 4))
    if _signed_volume(verts, faces) < 0.0:
        faces = [tuple(reversed(f)) for f in faces]
    m.add(verts, faces, finish, smooth=smooth)


def add_revolved_profile(m, profile_xr, axis_origin, finish, segments=18, smooth=True, outward_radial=True):
    """Revolve (x_off, radius) around X axis with exact vertex at bottom (-Z) and verified outward normals."""
    ox, oy, oz = axis_origin
    rings = []
    for px, pr in profile_xr:
        ring = []
        for i in range(segments):
            a = -math.pi * 0.5 + math.tau * i / segments
            ring.append((ox + px, oy + pr * math.cos(a), oz + pr * math.sin(a)))
        rings.append(ring)
    # Build quad faces directly and check radial orientation on outermost ring!
    n = segments
    verts = [p for ring in rings for p in ring]
    faces = []
    for r in range(len(rings) - 1):
        a = r * n
        b = (r + 1) * n
        for j in range(n):
            jn = (j + 1) % n
            faces.append((a + j, b + j, b + jn, a + jn))
    # Verify outer-ring radial alignment (tread faces point outward from axle; inner barrel points inward if requested)
    if faces:
        max_r = max(pr for _, pr in profile_xr)
        score = 0.0
        for r in range(len(rings) - 1):
            rmid = 0.5 * (profile_xr[r][1] + profile_xr[r + 1][1])
            if abs(rmid - max_r) < 0.08 * max(max_r, 0.05):
                for j in range(n):
                    q = faces[r * n + j]
                    fn, ctr = _face_normal_and_center(verts, q)
                    radial = Vector((0.0, ctr.y - oy, ctr.z - oz))
                    score += fn.dot(radial)
        if (outward_radial and score < 0.0) or ((not outward_radial) and score > 0.0):
            faces = [tuple(reversed(f)) for f in faces]
    m.add(verts, faces, finish, smooth=smooth)


def add_curved_fender(m, wheel_y, wheel_r, a_start, a_end, half_w, clearance, finish, segs=10, edge_drop=0.022):
    """Silky-smooth double-curved solid-thickness mudguard with guaranteed outward outer normals."""
    outer_grid = []
    inner_grid = []
    lat = [-1.0, -0.55, 0.0, 0.55, 1.0]
    r_arch = wheel_r + clearance
    thick = 0.008
    for i in range(segs + 1):
        a = a_start + (a_end - a_start) * (i / segs)
        cs, sn = math.cos(a), math.sin(a)
        row_out, row_in = [], []
        for u in lat:
            rad = r_arch - edge_drop * (u * u)
            row_out.append((u * half_w, wheel_y - rad * cs, wheel_r + rad * sn))
            rad_in = rad - thick
            row_in.append((u * (half_w - 0.003), wheel_y - rad_in * cs, wheel_r + rad_in * sn))
        outer_grid.append(row_out)
        inner_grid.append(row_in)
    add_grid_surface(m, outer_grid, finish, smooth=True,
                     outward=lambda p: (0.0, p.y - wheel_y, p.z - wheel_r))
    add_grid_surface(m, inner_grid, "trim", smooth=True,
                     outward=lambda p: (0.0, wheel_y - p.y, wheel_r - p.z))


def add_curved_arch_liner(m, side, x_in, x_out, axle_y, center_z, radius, finish, ground_z, segs=10):
    """Curved dark wheel-well liner guaranteed to stay above ground_z with verified inward wheel-facing normals."""
    min_sin = _clamp((ground_z + 0.02 - center_z) / max(radius, 0.05), -0.42, 0.25)
    a0 = math.asin(min_sin)
    a1 = math.pi - a0
    grid = []
    for i in range(segs + 1):
        a = a0 + (a1 - a0) * (i / segs)
        py = axle_y - radius * math.cos(a)
        pz = max(ground_z + 0.015, center_z + radius * math.sin(a))
        grid.append([(side * x_in, py, pz), (side * x_out, py, pz)])
    add_grid_surface(m, grid, finish, smooth=True,
                     outward=lambda p: (0.0, axle_y - p.y, center_z - p.z))
    back = [(side * x_in, axle_y, max(ground_z + 0.02, center_z))]
    for i in range(segs + 1):
        a = a0 + (a1 - a0) * (i / segs)
        back.append((side * x_in, axle_y - radius * math.cos(a), max(ground_z + 0.015, center_z + radius * math.sin(a))))
    faces = [(0, i, i + 1) if side < 0 else (0, i + 1, i) for i in range(1, segs + 1)]
    # Verify backplate faces outward toward wheel (+side * X)
    n0, _ = _face_normal_and_center(back, faces[len(faces) // 2])
    if n0.x * side < 0.0:
        faces = [tuple(reversed(f)) for f in faces]
    m.add(back, faces, finish, smooth=False)


def add_laminated_glass(m, grid, finish, offset_vec, outward_vec):
    """Emit outer glass + 4mm offset inner pane with guaranteed outward/inward normals (ZERO z-fighting!)."""
    ox, oy, oz = offset_vec
    inner = [[(p[0] + ox, p[1] + oy, p[2] + oz) for p in row] for row in grid]
    ov = Vector(outward_vec)
    add_grid_surface(m, grid, finish, smooth=True, outward=ov)
    add_grid_surface(m, inner, finish, smooth=True, outward=-ov)


def add_curved_fascia_strip(m, base_y, bow_y, half_w, u_lo, u_hi, z_lo, z_hi, offset_y, finish,
                            is_rear=False, cols=4, bevel_z=0.0):
    """Curved flush fascia panel (headlight, grille, splitter, taillamp) with guaranteed outward normals!"""
    sign_out = 1.0 if is_rear else -1.0
    us = [_lerp(u_lo, u_hi, i / cols) for i in range(cols + 1)]
    z_rows = [z_lo, z_hi] if bevel_z <= 0.0 else [z_lo, z_lo + bevel_z, z_hi - bevel_z, z_hi]

    def pt(u, z, extra_out):
        px = u * half_w
        curve = (-bow_y if is_rear else bow_y) * (u * u)
        py = base_y + curve + sign_out * extra_out
        return (px, py, z)

    front_grid = [[pt(u, z, offset_y) for u in us] for z in z_rows]
    add_grid_surface(m, front_grid, finish, smooth=True, outward=(0.0, sign_out, 0.0))
    top_ret = [[pt(u, z_hi, offset_y), pt(u, z_hi, -0.018)] for u in us]
    bot_ret = [[pt(u, z_lo, -0.018), pt(u, z_lo, offset_y)] for u in us]
    add_grid_surface(m, top_ret, finish, smooth=False, outward=(0.0, 0.0, 1.0))
    add_grid_surface(m, bot_ret, finish, smooth=False, outward=(0.0, 0.0, -1.0))
    for u_end, sign_x in ((u_lo, -1.0), (u_hi, 1.0)):
        cap = [[pt(u_end, z_lo, -0.018), pt(u_end, z_lo, offset_y)],
               [pt(u_end, z_hi, -0.018), pt(u_end, z_hi, offset_y)]]
        add_grid_surface(m, cap, finish, smooth=False, outward=(sign_x, 0.0, 0.0))


def add_sculpted_pillar(m, p_bot_f, p_bot_b, p_top_f, p_top_b, side, finish, thick=0.032, camber=0.018):
    """Aerodynamic sculpted automotive A/B/C/D pillar ribbon with guaranteed outward outer normals!"""
    mid_f = (
        _lerp(p_bot_f[0], p_top_f[0], 0.5) + side * camber,
        _lerp(p_bot_f[1], p_top_f[1], 0.5),
        _lerp(p_bot_f[2], p_top_f[2], 0.5),
    )
    mid_b = (
        _lerp(p_bot_b[0], p_top_b[0], 0.5) + side * camber,
        _lerp(p_bot_b[1], p_top_b[1], 0.5),
        _lerp(p_bot_b[2], p_top_b[2], 0.5),
    )
    outer = [[p_bot_f, p_bot_b], [mid_f, mid_b], [p_top_f, p_top_b]]
    add_grid_surface(m, outer, finish, smooth=True, outward=(side, 0.0, 0.15))
    in_off = -side * thick
    inner = [[(p[0] + in_off, p[1], p[2]) for p in row] for row in outer]
    add_grid_surface(m, inner, "cabinDark", smooth=True, outward=(-side, 0.0, -0.15))
    front_edge = [[outer[r][0], inner[r][0]] for r in range(3)]
    back_edge = [[outer[r][1], inner[r][1]] for r in range(3)]
    add_grid_surface(m, front_edge, "trim", smooth=False, outward=(0.0, -1.0, 0.0))
    add_grid_surface(m, back_edge, "trim", smooth=False, outward=(0.0, 1.0, 0.0))


def add_contoured_seat(m, sx, seat_y, floor_z, hip_z, roof_z, seat_mat):
    """Lightweight sculpted 1-piece contoured automotive bucket seat + headrest (~130 tris total!)."""
    cz = hip_z - 0.055
    # Pedestal
    m.box((sx, seat_y + 0.02, (floor_z + cz - 0.04) * 0.5), (0.32, 0.34, max(0.06, cz - 0.04 - floor_z)), "trim", 0)
    # Continuous contoured bucket seat shell (front thigh -> seat pan -> lower lumbar -> shoulder bolster)
    pts_yz = [
        (seat_y - 0.23, cz + 0.01, 0.215),
        (seat_y - 0.10, cz - 0.005, 0.220),
        (seat_y + 0.12, cz + 0.005, 0.215),
        (seat_y + 0.20, cz + 0.14, 0.210),
        (seat_y + 0.25, cz + 0.34, 0.200),
        (seat_y + 0.27, cz + 0.49, 0.165),
    ]
    rings = []
    for py, pz, hw in pts_yz:
        # 6-point cross-section (thick bucket cushion + raised side bolsters!)
        rings.append([
            (sx - hw, py - 0.02, pz + 0.025),
            (sx - hw * 0.65, py - 0.01, pz + 0.005),
            (sx + hw * 0.65, py - 0.01, pz + 0.005),
            (sx + hw, py - 0.02, pz + 0.025),
            (sx + hw * 0.92, py + 0.075, pz - 0.055),
            (sx - hw * 0.92, py + 0.075, pz - 0.055),
        ])
    add_closed_loft(m, rings, seat_mat, smooth=True, cap_start=True, cap_end=True, flip=True)
    # Headrest kept well below roof
    hr_z = min(roof_z - 0.22, cz + 0.58)
    for bs in (-0.048, 0.048):
        m.tube((sx + bs, seat_y + 0.26, cz + 0.46), (sx + bs, seat_y + 0.265, hr_z - 0.04), 0.007, "alloy", sides=5)
    add_chamfer_box(m, (sx, seat_y + 0.26, hr_z), (0.19, 0.078, 0.13), seat_mat, 0.026)


def label(m, words, pos, size, paint, yaw=0.0):
    lettering = MeshBuffer(PALETTE)
    lettering.text(words, (0, 0, 0), size, paint)
    cs, sn = math.cos(yaw), math.sin(yaw)
    vertices = [
        (pos[0] + cs * x - sn * y, pos[1] + sn * x + cs * y, pos[2] + z)
        for x, y, z in lettering.vertices
    ]
    m.add(vertices, lettering.faces, paint, smooth=False)


def finalize_mesh(obj, split_angle_deg=44.0):
    mesh = obj.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    threshold = math.radians(split_angle_deg)
    to_split = []
    for edge in bm.edges:
        if len(edge.link_faces) != 2:
            continue
        f0, f1 = edge.link_faces[0], edge.link_faces[1]
        if f0.material_index != f1.material_index or f0.smooth != f1.smooth:
            to_split.append(edge)
        elif f0.smooth and edge.calc_face_angle(0.0) > threshold:
            to_split.append(edge)
    if to_split:
        bmesh.ops.split_edges(bm, edges=to_split)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()


# ---------------------------------------------------------------------------
# Asset container with exact unsuffixed anchor FBX export & compact detailed wheels
# ---------------------------------------------------------------------------

class Asset:
    def __init__(self, name):
        self.name = name
        self.collection = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(self.collection)
        self.root = bpy.data.objects.new(name, None)
        self.collection.objects.link(self.root)
        self.body = MeshBuffer(PALETTE)
        self._generic_objects = []

    def part(self, geometry, name, pivot, parent=None, split_angle=44.0, generic_export_name=None):
        obj = geometry.finish(name, self.collection)
        finalize_mesh(obj, split_angle_deg=split_angle)
        obj.parent = parent or self.root
        obj.location = pivot
        if generic_export_name:
            self._generic_objects.append((obj, generic_export_name))
        return obj

    def anchor(self, name, pos, parent=None, rot_euler=None):
        empty = bpy.data.objects.new(name, None)
        self.collection.objects.link(empty)
        empty.parent = parent or self.root
        empty.location = pos
        if rot_euler is not None:
            empty.rotation_euler = rot_euler
        empty.empty_display_size = 0.08
        self._generic_objects.append((empty, name))
        return empty

    def wheel(self, tag, x, y, radius, thickness, spoked=False, heavy=False, sport=False):
        """Compact, detailed wheel resting EXACTLY at z=0.000 (~380-460 tris/wheel!)."""
        m = MeshBuffer(PALETTE)
        if spoked:
            steps = 20
            tube_r = thickness * 0.50
            rim_inner = radius - tube_r * 2.10
            tire_rings = []
            for j in range(7):
                phi = math.tau * j / 6
                px = math.sin(phi) * tube_r
                pr = (radius - tube_r) + math.cos(phi) * tube_r
                tire_rings.append([
                    (px, pr * math.cos(-math.pi * 0.5 + math.tau * i / steps),
                     pr * math.sin(-math.pi * 0.5 + math.tau * i / steps))
                    for i in range(steps)
                ])
            add_closed_loft(m, tire_rings, "rubber", smooth=True, cap_start=False, cap_end=False, ensure_outward=False)
            rim_prof = [
                (-tube_r * 0.62, radius - tube_r * 1.12),
                (-tube_r * 0.42, rim_inner),
                (tube_r * 0.42, rim_inner),
                (tube_r * 0.62, radius - tube_r * 1.12),
            ]
            add_revolved_profile(m, rim_prof, (0, 0, 0), "alloy", segments=steps, smooth=True, outward_radial=False)
            for i in range(14):
                a = math.tau * i / 14
                hub_x = 0.015 if (i & 1) == 0 else -0.015
                m.tube((hub_x, 0, 0),
                       (0, math.sin(a) * (rim_inner + 0.006), math.cos(a) * (rim_inner + 0.006)),
                       0.0038, "alloy", sides=4)
            m.tube((-thickness * 0.78, 0, 0), (thickness * 0.78, 0, 0), 0.025, "steel", sides=8)
            m.tube((thickness * 0.44, 0, 0), (thickness * 0.56, 0, 0), 0.070, "alloy", sides=12)
        else:
            t = thickness * 0.5
            r_rim = radius * (0.64 if sport else (0.58 if heavy else 0.62))
            segs = 18
            tire_prof = [
                (-t * 0.85, r_rim * 0.99),
                (-t * 0.99, radius * 0.84),
                (-t * 0.82, radius),
                (t * 0.82, radius),
                (t * 0.99, radius * 0.84),
                (t * 0.85, r_rim * 0.99),
            ]
            add_revolved_profile(m, tire_prof, (0, 0, 0), "rubber", segments=segs, smooth=True, outward_radial=True)

            barrel_prof = [
                (-t * 0.82, r_rim * 0.99),
                (-t * 0.56, r_rim * 0.87),
                (t * 0.56, r_rim * 0.87),
                (t * 0.82, r_rim * 0.99),
            ]
            add_revolved_profile(m, barrel_prof, (0, 0, 0), "trim", segments=segs, smooth=True, outward_radial=False)

            out_sides = (-1, 1) if abs(x) < 0.05 else (1 if x > 0 else -1,)
            for s in out_sides:
                lip_prof = [
                    (s * t * 0.86, r_rim * 1.00),
                    (s * t * 0.88, r_rim * 0.90),
                    (s * t * 0.64, r_rim * 0.86),
                ]
                add_revolved_profile(m, lip_prof, (0, 0, 0), "alloy", segments=segs, smooth=True, outward_radial=False)

                hub_x = s * t * 0.68
                rim_x = s * t * 0.84
                m.tube((s * t * 0.44, 0, 0), (s * t * 0.78, 0, 0), r_rim * 0.25, "alloy",
                       end_radius=r_rim * 0.20, sides=10)
                m.tube((s * t * 0.77, 0, 0), (s * t * 0.80, 0, 0), r_rim * 0.11, "trim", sides=8)
                spoke_count = 6 if heavy else 5
                if heavy:
                    for i in range(spoke_count):
                        a = math.tau * i / spoke_count
                        m.tube(
                            (hub_x, r_rim * 0.19 * math.sin(a), r_rim * 0.19 * math.cos(a)),
                            (rim_x, r_rim * 0.91 * math.sin(a), r_rim * 0.91 * math.cos(a)),
                            r_rim * 0.085, "alloy", end_radius=r_rim * 0.068, sides=4,
                        )
                else:
                    for i in range(spoke_count):
                        a = math.tau * i / spoke_count
                        for da in (-0.15, 0.15):
                            m.tube(
                                (hub_x, r_rim * 0.18 * math.sin(a + da * 0.45), r_rim * 0.18 * math.cos(a + da * 0.45)),
                                (rim_x, r_rim * 0.91 * math.sin(a + da), r_rim * 0.91 * math.cos(a + da)),
                                r_rim * 0.052, "alloy", end_radius=r_rim * 0.042, sides=4,
                            )

            # Ventilated steel brake disc + colored brake caliper behind spokes
            m.tube((-t * 0.18, 0, 0), (t * 0.18, 0, 0), r_rim * 0.73, "steel", sides=14)
            m.box((0.0, r_rim * 0.50, r_rim * 0.22),
                  (thickness * 0.36, r_rim * 0.26, r_rim * 0.40),
                  "steel" if heavy else "caliper", 0)

        self.part(m, "Wheel_" + self.name + "_" + tag, (x, y, radius), split_angle=48.0)

    def export(self):
        for obj, clean_name in self._generic_objects:
            if obj.name != clean_name:
                existing = bpy.data.objects.get(clean_name)
                if existing is not None and existing != obj:
                    existing.name = clean_name + "_prev"
                obj.name = clean_name

        self.part(self.body, "Body_" + self.name, (0, 0, 0), split_angle=44.0)
        bpy.ops.object.select_all(action="DESELECT")
        for obj in self.collection.objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = self.root
        bpy.ops.export_scene.fbx(
            filepath=str(OUT / (self.name + ".fbx")),
            use_selection=True,
            object_types={"MESH", "EMPTY"},
            axis_forward="-Z",
            axis_up="Y",
            apply_scale_options="FBX_SCALE_UNITS",
            bake_anim=False,
        )
        return self.root

    def disambiguate_scene_names(self):
        for obj, clean_name in self._generic_objects:
            obj.name = f"{clean_name}_{self.name}"


def place_axles(a, width, positions, radius, heavy=False, sport=False):
    thick = (0.31 if radius >= 0.42 else 0.27) if heavy else (0.27 if sport else 0.24)
    inset = thick * 0.5 + 0.005
    for i, y in enumerate(positions):
        tag = ["F", "R", "T"][i]
        for side, c in [(1, "L"), (-1, "R")]:
            a.wheel(tag + c, side * (width * 0.5 - inset), y, radius, thick, heavy=heavy, sport=sport)


# ---------------------------------------------------------------------------
# Watertight curved automotive lower body shell + genuine hollow cabin tub
# ---------------------------------------------------------------------------

def sculpt_car_body(
    m, length, width, wheel_r, axles, finish,
    nose_z=0.60, hood_peak_z=0.90, belt_front_z=0.90, belt_rear_z=0.93, deck_z=0.93,
    ground_z=0.19, cab_f=-0.74, cab_b=1.32,
    nose_curve=0.16, tail_curve=0.11, hood_crown=0.042, haunch_flare=0.030,
    waist_pinch=0.014, fascia_style="modern", hollow_bed=False, bed_front=0.45,
    two_tone_doors=None,
):
    end = length * 0.5
    arch_r = wheel_r + 0.065
    floor_z = ground_z + 0.04

    raw_ys = [
        -end, -end + 0.14, -end + 0.36,
        cab_f - 0.16, cab_f,
        (cab_f + cab_b) * 0.5,
        cab_b, cab_b + 0.16,
        end - 0.36, end - 0.14, end,
    ]
    if hollow_bed:
        raw_ys.extend([bed_front, end - 0.12])
    for ax in axles:
        for k in range(9):
            raw_ys.append(ax - arch_r * math.cos(math.pi * k / 8))
    mandatory = {-end, cab_f, cab_b, end}
    if hollow_bed:
        mandatory.add(bed_front)
    sorted_ys = sorted(y for y in raw_ys if -end - 1e-4 <= y <= end + 1e-4)
    ys = []
    for y in sorted_ys:
        if not ys or abs(y - ys[-1]) > 0.028 or y in mandatory:
            if ys and abs(y - ys[-1]) <= 0.016 and ys[-1] not in mandatory:
                ys[-1] = y
            else:
                ys.append(y)

    def eval_station(y):
        uf = _clamp((y - (-end)) / 0.58, 0.0, 1.0)
        ur = _clamp((end - y) / 0.52, 0.0, 1.0)
        taper_f = 0.80 + 0.20 * (1.0 - (1.0 - uf) ** 2.2)
        taper_r = 0.84 + 0.16 * (1.0 - (1.0 - ur) ** 2.1)
        base_w = width * 0.5 * min(taper_f, taper_r)

        mid_u = _clamp((y - cab_f) / max(0.2, cab_b - cab_f), 0.0, 1.0)
        waist = -waist_pinch * math.sin(math.pi * mid_u) if cab_f <= y <= cab_b else 0.0

        lower = ground_z
        arch_lip = 0.0
        for ax in axles:
            off = abs(y - ax)
            if off < arch_r:
                arc = math.sqrt(max(0.0, arch_r * arch_r - off * off))
                z_arc = wheel_r + arc
                if z_arc > lower:
                    lower = z_arc
                arch_lip = max(arch_lip, haunch_flare * (arc / arch_r))

        w = base_w + waist + arch_lip

        if y <= cab_f:
            u = _clamp((y - (-end)) / max(0.08, cab_f - (-end)), 0.0, 1.0)
            top = nose_z + (hood_peak_z - nose_z) * (u ** 0.62)
            if uf < 0.20:
                top -= (1.0 - uf / 0.20) ** 2 * 0.055
        elif y >= cab_b:
            u = _clamp((y - cab_b) / max(0.08, end - cab_b), 0.0, 1.0)
            top = _lerp(belt_rear_z, deck_z, _smoothstep(min(1.0, u * 1.35)))
            if ur < 0.20:
                top -= (1.0 - ur / 0.20) ** 2 * 0.048
        else:
            u = _clamp((y - cab_f) / max(0.1, cab_b - cab_f), 0.0, 1.0)
            top = _lerp(belt_front_z, belt_rear_z, u)

        top = max(lower + 0.075, top)
        bow = nose_curve * ((1.0 - uf) ** 1.8) - tail_curve * ((1.0 - ur) ** 1.8)
        return w, lower, top, bow

    station_data = [eval_station(y) for y in ys]

    def side_profile(y, w, lower, top, bow, side):
        h = top - lower
        def pt(x_mag, z_val):
            frac = _clamp(x_mag / max(0.2, width * 0.5), 0.0, 1.0)
            return (side * x_mag, y + bow * (frac * frac), z_val)
        return [
            pt(max(0.12, w - 0.11), lower),
            pt(max(0.14, w - 0.022), lower + min(0.038, h * 0.14)),
            pt(w + 0.004, lower + h * 0.28),
            pt(w + 0.026, lower + h * 0.58),
            pt(w + 0.014, lower + h * 0.82),
            pt(w - 0.020, top - min(0.030, h * 0.12)),
            pt(w - 0.076, top),
        ]

    # 1. Continuous sculpted left (+1) and right (-1) outer body flank skins
    for side in (1, -1):
        if two_tone_doors is not None:
            idx_f = min(range(len(ys)), key=lambda i: abs(ys[i] - cab_f))
            idx_b = min(range(len(ys)), key=lambda i: abs(ys[i] - cab_b))
            segs = [(0, idx_f, finish), (idx_f, idx_b, two_tone_doors), (idx_b, len(ys) - 1, finish)]
        else:
            segs = [(0, len(ys) - 1, finish)]
        for s0, s1, mat in segs:
            grid = [side_profile(ys[i], *station_data[i], side) for i in range(s0, s1 + 1)]
            add_grid_surface(m, grid, mat, smooth=True, outward=(side, 0.0, 0.0))

    # 2. Smooth crowned hood deck (-end -> cab_f) welded cleanly to side_profile[6]
    lat_u = [-1.0, -0.68, -0.32, 0.0, 0.32, 0.68, 1.0]
    hood_indices = [i for i, y in enumerate(ys) if y <= cab_f + 1e-4]
    hood_grid = []
    for idx in hood_indices:
        y = ys[idx]
        w, lower, top, bow = station_data[idx]
        edge_x = w - 0.076
        u_long = _clamp((y - (-end)) / max(0.08, cab_f - (-end)), 0.0, 1.0)
        crown_s = math.sin(math.pi * _clamp(u_long * 0.86 + 0.14, 0.0, 1.0))
        row = []
        for u in lat_u:
            px = u * edge_x
            frac = abs(px) / max(0.2, width * 0.5)
            py = y + bow * (frac * frac)
            dome = hood_crown * crown_s * (1.0 - u * u)
            if abs(u) < 0.38:
                dome += 0.011 * crown_s * (1.0 - (u / 0.38) ** 2)
            row.append((px, py, top + dome))
        hood_grid.append(row)
    add_grid_surface(m, hood_grid, finish, smooth=True, outward=(0.0, 0.0, 1.0))

    # 3. Crowned rear deck OR hollow ribbed Pickup bed
    if hollow_bed:
        bw = width - 0.24
        bed_z = floor_z + 0.28
        m.box((0, (bed_front + end - 0.10) * 0.5, bed_z), (bw, end - bed_front - 0.14, 0.05), "trim", 0)
        for rib in (-2, -1, 0, 1, 2):
            m.box((rib * bw * 0.15, (bed_front + end - 0.10) * 0.5, bed_z + 0.032),
                  (0.04, end - bed_front - 0.26, 0.020), "trim", 0)
        m.box((0, bed_front + 0.04, (bed_z + deck_z) * 0.5), (bw, 0.07, deck_z - bed_z), "trim", 0)
        add_chamfer_box(m, (0, end - 0.06, (bed_z + deck_z) * 0.5), (bw + 0.06, 0.10, deck_z - bed_z + 0.02), finish, 0.025)
        add_chamfer_box(m, (0, end + 0.005, deck_z - 0.08), (0.24, 0.04, 0.05), "trim", 0.010)
        for side in (1, -1):
            m.box((side * (bw * 0.5 + 0.04), (bed_front + end - 0.08) * 0.5, (bed_z + deck_z) * 0.5),
                  (0.08, end - bed_front - 0.10, deck_z - bed_z), "trim", 0)
            add_chamfer_box(m, (side * (width * 0.5 - 0.07), (bed_front + end - 0.08) * 0.5, deck_z + 0.01),
                            (0.14, end - bed_front - 0.10, 0.042), "trim", 0.012)
    else:
        rear_indices = [i for i, y in enumerate(ys) if y >= cab_b - 1e-4]
        if len(rear_indices) >= 2:
            rear_grid = []
            for idx in rear_indices:
                y = ys[idx]
                w, lower, top, bow = station_data[idx]
                edge_x = w - 0.076
                row = []
                for u in lat_u:
                    px = u * edge_x
                    frac = abs(px) / max(0.2, width * 0.5)
                    py = y + bow * (frac * frac)
                    row.append((px, py, top + 0.026 * (1.0 - u * u)))
                rear_grid.append(row)
            add_grid_surface(m, rear_grid, finish, smooth=True, outward=(0.0, 0.0, 1.0))

    # 4. WATERTIGHT curved wrap-around front & rear fascias matching exact side_profile[0..6] corners!
    def build_end_fascia(idx, is_rear):
        y0 = ys[idx]
        w0, l0, t0, b0 = station_data[idx]
        right_edge = side_profile(y0, w0, l0, t0, b0, -1)  # 7 pts bottom->top at -X
        left_edge = side_profile(y0, w0, l0, t0, b0, +1)   # 7 pts bottom->top at +X
        sign_out = 1.0 if is_rear else -1.0
        grid = []
        for k in range(7):
            pr = right_edge[k]
            pl = left_edge[k]
            bulge = sign_out * (0.036 * math.sin(math.pi * (k / 6.0)))
            crown_z = (hood_crown * 0.25 if not is_rear else 0.026) if k == 6 else 0.0
            row = []
            for u in lat_u:
                t_u = (u + 1.0) * 0.5
                px = _lerp(pr[0], pl[0], t_u)
                frac = abs(px) / max(0.2, width * 0.5)
                py = y0 + b0 * (frac * frac) + bulge * (1.0 - u * u)
                pz = _lerp(pr[2], pl[2], t_u) + crown_z * (1.0 - u * u)
                row.append((px, py, pz))
            grid.append(row)
        add_grid_surface(m, grid, finish, smooth=True, outward=(0.0, sign_out, 0.0))
        return w0, l0, t0, b0

    wf0, lf0, tf0, bf0 = build_end_fascia(0, is_rear=False)
    wr0, lr0, tr0, br0 = build_end_fascia(-1, is_rear=True)

    # 5. Hollow cabin inner door ledges, dark door cards, sunken floor pan & firewalls
    cab_indices = [i for i, y in enumerate(ys) if cab_f - 1e-4 <= y <= cab_b + 1e-4]
    inner_x = width * 0.5 - 0.14
    for side in (1, -1):
        ledge_grid, inner_grid = [], []
        for idx in cab_indices:
            y = ys[idx]
            w, _, top, _ = station_data[idx]
            ledge_grid.append([(side * (w - 0.076), y, top), (side * inner_x, y, top - 0.015)])
            inner_grid.append([(side * inner_x, y, top - 0.015), (side * inner_x, y, floor_z)])
        add_grid_surface(m, ledge_grid, two_tone_doors or finish, smooth=True, outward=(0.0, 0.0, 1.0))
        add_grid_surface(m, inner_grid, "cabinDark", smooth=False, outward=(-side, 0.0, 0.0))

    cab_len = max(0.8, cab_b - cab_f)
    m.box((0.0, (cab_f + cab_b) * 0.5, floor_z - 0.02), (inner_x * 2.04, cab_len + 0.06, 0.04), "cabinDark", 0)
    wf_cab = station_data[hood_indices[-1]]
    m.box((0.0, cab_f - 0.02, (floor_z + wf_cab[2]) * 0.5), (inner_x * 2.04, 0.06, max(0.15, wf_cab[2] - floor_z)), "cabinDark", 0)
    wb_idx = min(range(len(ys)), key=lambda i: abs(ys[i] - cab_b))
    wb_cab = station_data[wb_idx]
    m.box((0.0, cab_b + 0.02, (floor_z + wb_cab[2]) * 0.5), (inner_x * 2.04, 0.06, max(0.15, wb_cab[2] - floor_z)), "cabinDark", 0)

    # Dark underbody pan + sporty lower rocker sill trim + upper wheel-well arch liners
    m.box((0.0, 0.0, ground_z + 0.018), (width - 0.52, length - 0.28, 0.036), "trim", 0)
    sill_f = axles[0] + arch_r + 0.02
    sill_b = axles[-1] - arch_r - 0.02
    if sill_b > sill_f + 0.30:
        for side in (1, -1):
            add_chamfer_box(
                m, (side * (width * 0.5 - 0.045), (sill_f + sill_b) * 0.5, ground_z + 0.040),
                (0.082, sill_b - sill_f, 0.068), "trim", 0.016,
            )
    for side in (1, -1):
        for ax in axles:
            add_curved_arch_liner(
                m, side, width * 0.5 - 0.34, width * 0.5 - 0.02,
                ax, wheel_r, arch_r - 0.012, "trim", ground_z, segs=10,
            )

    # 6. FLUSH CURVED FRONT SPLITTER, GRILLE, INTAKES & REAR DIFFUSER (zero sticking-out corners!)
    # Curved lower chin splitter hugging exact front nose curve
    add_curved_fascia_strip(m, -end, bf0, wf0, -0.84, 0.84, ground_z + 0.005, ground_z + 0.044,
                            0.036, "trim", is_rear=False, cols=6)
    # Curved lower aero intake
    add_curved_fascia_strip(m, -end, bf0, wf0, -0.68, 0.68, ground_z + 0.065, ground_z + 0.165,
                            0.042, "trim", is_rear=False, cols=4)
    # Curved upper signature radiator grille + metallic horizontal bars
    grille_z = _lerp(ground_z + 0.19, nose_z - 0.06, 0.56)
    grille_h = _clamp((nose_z - ground_z) * 0.32, 0.10, 0.24)
    g_u = 0.44 if fascia_style == "sport" else 0.48
    add_curved_fascia_strip(m, -end, bf0, wf0, -g_u, g_u, grille_z - grille_h * 0.5, grille_z + grille_h * 0.5,
                            0.046, "trim", is_rear=False, cols=4)
    bar_count = 3 if grille_h > 0.16 else 2
    for bi in range(bar_count):
        bz = grille_z - grille_h * 0.26 + (grille_h * 0.52) * (bi / max(1, bar_count - 1))
        add_curved_fascia_strip(m, -end, bf0, wf0, -g_u * 0.88, g_u * 0.88, bz - 0.008, bz + 0.008,
                                0.056, "alloy", is_rear=False, cols=4)
    # Front license plate sitting flush on curved bumper
    add_curved_fascia_strip(m, -end, bf0, wf0, -0.18, 0.18, ground_z + 0.08, ground_z + 0.165,
                            0.055, "pearl", is_rear=False, cols=2)

    # Curved rear diffuser + twin chrome exhaust tips + rear plate
    add_curved_fascia_strip(m, end, -br0, wr0, -0.78, 0.78, ground_z + 0.015, ground_z + 0.135,
                            0.036, "trim", is_rear=True, cols=6)
    for fin in (-0.22, -0.075, 0.075, 0.22):
        add_chamfer_box(m, (fin * width, end + 0.038, ground_z + 0.070), (0.020, 0.032, 0.095), "trim", 0.005)
    for side in (1, -1):
        px_ex = side * width * 0.26
        py_ex = end + br0 * ((abs(px_ex) / (width * 0.5)) ** 2)
        m.tube((px_ex, py_ex - 0.04, ground_z + 0.072), (px_ex, py_ex + 0.055, ground_z + 0.072), 0.034, "alloy", sides=9)
        m.tube((px_ex, py_ex + 0.040, ground_z + 0.072), (px_ex, py_ex + 0.058, ground_z + 0.072), 0.024, "trim", sides=8)
    add_curved_fascia_strip(m, end, -br0, wr0, -0.18, 0.18, ground_z + 0.22, ground_z + 0.305,
                            0.044, "pearl", is_rear=True, cols=2)

    return floor_z, eval_station, (wf0, bf0, wr0, br0)


def add_flush_lamps(m, length, fascia_info, head_z, tail_z, supercar=False):
    """Flush wrap-around curved LED headlights & taillamp bar hugging the exact curved nose/tail!"""
    end = length * 0.5
    wf0, bf0, wr0, br0 = fascia_info
    hl_h = 0.068 if supercar else 0.088
    tl_h = 0.070 if supercar else 0.090

    for side in (1, -1):
        u0, u1 = (0.48, 0.92) if side > 0 else (-0.92, -0.48)
        u_drl0, u_drl1 = (0.50, 0.88) if side > 0 else (-0.88, -0.50)
        u_amb0, u_amb1 = (0.83, 0.94) if side > 0 else (-0.94, -0.83)
        # Flush curved headlamp dark bezel + bright LED projector + crisp DRL + amber outer signal
        add_curved_fascia_strip(m, -end, bf0, wf0, u0, u1, head_z - hl_h * 0.5, head_z + hl_h * 0.5,
                                0.038, "trim", is_rear=False, cols=3)
        add_curved_fascia_strip(m, -end, bf0, wf0, u_drl0, u_drl1, head_z - hl_h * 0.26, head_z + hl_h * 0.28,
                                0.046, "lamp", is_rear=False, cols=3)
        add_curved_fascia_strip(m, -end, bf0, wf0, u0, u1, head_z + hl_h * 0.26, head_z + hl_h * 0.44,
                                0.048, "lamp", is_rear=False, cols=3)
        add_curved_fascia_strip(m, -end, bf0, wf0, u_amb0, u_amb1, head_z - hl_h * 0.34, head_z + hl_h * 0.24,
                                0.048, "orange", is_rear=False, cols=2)

        # Flush curved rear LED taillamp cluster + amber turn outer corner
        add_curved_fascia_strip(m, end, -br0, wr0, u0, u1, tail_z - tl_h * 0.5, tail_z + tl_h * 0.5,
                                0.036, "trim", is_rear=True, cols=3)
        add_curved_fascia_strip(m, end, -br0, wr0, u_drl0, u_drl1, tail_z - tl_h * 0.28, tail_z + tl_h * 0.32,
                                0.044, "red", is_rear=True, cols=3)
        add_curved_fascia_strip(m, end, -br0, wr0, u_amb0, u_amb1, tail_z - tl_h * 0.34, tail_z + tl_h * 0.20,
                                0.046, "orange", is_rear=True, cols=2)

    # Modern slim flush rear LED connecting light bar
    add_curved_fascia_strip(m, end, -br0, wr0, -0.50, 0.50, tail_z + tl_h * 0.02, tail_z + tl_h * 0.28,
                            0.042, "red", is_rear=True, cols=4)


# ---------------------------------------------------------------------------
# Curved sculpted greenhouse + aerodynamic ribbon pillars + ergonomic interior
# ---------------------------------------------------------------------------

def sculpt_greenhouse_and_interior(
    a, m, width, floor_z, cab_f, cab_b, belt_f, belt_b, roof_z,
    front_slope, back_slope, finish,
    hip_z, driver_x, seat_y=None,
    panes=2, open_top=False, wheel_tilt_deg=24.0,
    add_rear_bench=True, seat_mat="cabinDark",
    tumble=0.20, windshield_bow=0.072, roof_arch=0.030, roof_crown=0.028,
    pillar_paint=None, fastback=False, roof_spoiler=False,
    c_pillar_w=0.18, roof_brow_drop=0.0,
    sw_forward=0.30, sw_up=0.33, closed_rear_wall=False,
):
    w_belt = width * 0.5 - 0.072
    w_roof = max(0.32, w_belt - tumble)
    nf = cab_f + front_slope
    nb = cab_b - back_slope
    pillar_mat = pillar_paint or finish
    cab_len = max(0.9, cab_b - cab_f)

    if seat_y is None:
        seat_y = cab_f + (0.76 if cab_len >= 1.75 else cab_len * 0.52)

    # Sculpted curved dashboard + gauge hood + center screen + console
    dash_y = cab_f + 0.18
    dash_top = belt_f + 0.030
    add_chamfer_box(m, (0.0, dash_y, (floor_z + dash_top) * 0.5 + 0.12),
                    (w_belt * 1.88, 0.32, max(0.20, dash_top - floor_z - 0.24)), "cabinDark", 0.04)
    add_chamfer_box(m, (driver_x, dash_y + 0.04, dash_top + 0.032), (0.34, 0.20, 0.088), "trim", 0.024)
    add_chamfer_box(m, (0.0, dash_y + 0.11, dash_top + 0.028), (0.19, 0.030, 0.118), "glassLight", 0.006)
    console_len = min(0.86, cab_len * 0.48)
    add_chamfer_box(m, (0.0, dash_y + 0.14 + console_len * 0.5, floor_z + 0.15),
                    (0.21, console_len, 0.24), "cabinDark", 0.028)
    m.tube((0.0, dash_y + 0.34, floor_z + 0.26), (0.0, dash_y + 0.36, floor_z + 0.35), 0.015, "alloy", sides=6)

    # Contoured 1-piece front bucket seats (driver at +driver_x = Unity -X LEFT!)
    for sx in (driver_x, -driver_x):
        add_contoured_seat(m, sx, seat_y, floor_z, hip_z, roof_z, seat_mat)

    if add_rear_bench and cab_len > 1.80:
        ry = cab_b - 0.48
        cz = hip_z - 0.05
        add_chamfer_box(m, (0.0, ry, cz), (w_belt * 1.72, 0.44, 0.11), seat_mat, 0.032)
        add_chamfer_box(m, (0.0, ry + 0.19, cz + 0.26), (w_belt * 1.68, 0.10, 0.44), seat_mat, 0.032)

    def roof_pt(u, v):
        y = _lerp(nf, nb, v)
        rw_v = w_roof * (1.0 - 0.035 * (1.0 - math.sin(math.pi * _clamp(v * 0.8 + 0.1, 0.0, 1.0))))
        px = u * rw_v
        bow_y = -windshield_bow * 0.65 * (1.0 - u * u) * (1.0 - v) + windshield_bow * 0.45 * (1.0 - u * u) * v
        z_arch = roof_arch * math.sin(math.pi * v)
        z_lat = roof_crown * (1.0 - u * u)
        return (px, y + bow_y, roof_z + z_arch + z_lat)

    # Curved windshield (4 lateral × 2 vertical curved segments -> super smooth, low tri count!)
    ws_us = [-1.0, -0.54, 0.0, 0.54, 1.0]
    ws_top_z_off = roof_brow_drop + 0.018
    ws_grid = []
    for vv in (0.0, 0.5, 1.0):
        row = []
        for u in ws_us:
            x_bot = u * (w_belt - 0.025)
            y_bot = cab_f - windshield_bow * (1.0 - u * u)
            z_bot = belt_f + 0.012 * (1.0 - u * u)
            rx, ry, rz = roof_pt(u, 0.0)
            # If roof_brow_drop > 0 (e.g. Sprinter van), windshield top sits gracefully below painted header brow!
            ry_top = ry - roof_brow_drop * 0.28
            rz_top = rz - ws_top_z_off
            camber = 0.020 * math.sin(math.pi * vv)
            row.append((_lerp(x_bot, rx * 0.98, vv), _lerp(y_bot, ry_top, vv) - camber, _lerp(z_bot, rz_top, vv) + camber * 0.35))
        ws_grid.append(row)
    add_laminated_glass(m, ws_grid, "glass", (0.0, 0.005, -0.002), outward_vec=(0.0, -0.85, 0.55))

    # Sculpted painted windshield brow header (gives DeliveryVan/Ambulance/Bus/Truck authentic modern brow!)
    if roof_brow_drop > 0.01:
        brow_grid = []
        for vv in (0.0, 1.0):
            row = []
            for u in ws_us:
                rx, ry, rz = roof_pt(u, 0.0)
                ry_bot = ry - roof_brow_drop * 0.28
                rz_bot = rz - roof_brow_drop
                row.append((rx, _lerp(ry_bot, ry, vv), _lerp(rz_bot, rz, vv)))
            brow_grid.append(row)
        add_grid_surface(m, brow_grid, finish, smooth=True, outward=(0.0, -1.0, 0.35))

    # Sculpted sleek ribbon A-pillars flanking windshield
    for side in (1, -1):
        p_bf = (side * (w_belt - 0.012), cab_f + 0.005, belt_f - 0.01)
        p_bb = (side * (w_belt - 0.012), cab_f + 0.085, belt_f - 0.01)
        rx, ry, rz = roof_pt(side, 0.0)
        p_tf = (rx, ry - 0.01, rz)
        p_tb = (rx, ry + 0.075, rz)
        add_sculpted_pillar(m, p_bf, p_bb, p_tf, p_tb, side, pillar_mat, thick=0.032, camber=0.016)

    if open_top:
        # Clean curved painted windshield header molding (smooth quad strip instead of bumpy pipes!)
        hdr_top = [roof_pt(u, 0.0) for u in ws_us]
        hdr_bot = [(p[0], p[1] - 0.012, p[2] - 0.044) for p in hdr_top]
        hdr_back = [(p[0], p[1] + 0.036, p[2] - 0.010) for p in hdr_top]
        add_grid_surface(m, [hdr_bot, hdr_top], pillar_mat, smooth=True, outward=(0.0, -1.0, 0.2))
        add_grid_surface(m, [hdr_top, hdr_back], pillar_mat, smooth=True, outward=(0.0, 0.0, 1.0))
        add_grid_surface(m, [hdr_back, hdr_bot], "cabinDark", smooth=True, outward=(0.0, 1.0, -0.4))
        m.box((0.0, nf + 0.04, roof_z - 0.05), (0.15, 0.032, 0.045), "trim", 0)
        add_chamfer_box(m, (0.0, cab_b + 0.02, belt_b + 0.02), (w_belt * 1.94, 0.28, 0.088), finish, 0.030)
        for sx in (driver_x, -driver_x):
            m.ellipsoid((sx, cab_b + 0.06, belt_b + 0.068), (0.23, 0.21, 0.080), finish, 12, 6)
            for ds in (-0.105, 0.105):
                m.tube((sx + ds, cab_b - 0.10, belt_b - 0.02), (sx + ds * 0.85, cab_b - 0.06, belt_b + 0.27),
                       0.022, "alloy", sides=7)
            m.tube((sx - 0.09, cab_b - 0.06, belt_b + 0.27), (sx + 0.09, cab_b - 0.06, belt_b + 0.27),
                   0.022, "alloy", sides=7)
    else:
        # Smooth arched curved roof outer shell + seamless folded cant-rails & front/rear headers (ZERO bumpy pipes!)
        roof_vs = [0.0, 0.25, 0.50, 0.75, 1.0]
        roof_top_grid = [[roof_pt(u, v) for u in ws_us] for v in roof_vs]
        roof_bot_grid = [[(p[0] * 0.96, p[1], p[2] - 0.038) for p in row] for row in roof_top_grid]
        add_grid_surface(m, roof_top_grid, finish, smooth=True, outward=(0.0, 0.0, 1.0))
        add_grid_surface(m, roof_bot_grid, "cabinDark", smooth=True, outward=(0.0, 0.0, -1.0))
        # Seamless smooth folded roof side rails
        for side in (1, -1):
            col_idx = -1 if side > 0 else 0
            rail_grid = [[roof_top_grid[r][col_idx], roof_bot_grid[r][col_idx]] for r in range(len(roof_vs))]
            add_grid_surface(m, rail_grid, pillar_mat, smooth=True, outward=(side, 0.0, 0.15))
        # Seamless smooth folded front & rear roof headers
        add_grid_surface(m, [roof_bot_grid[0], roof_top_grid[0]], pillar_mat, smooth=True, outward=(0.0, -1.0, 0.25))
        add_grid_surface(m, [roof_bot_grid[-1], roof_top_grid[-1]], pillar_mat, smooth=True, outward=(0.0, 1.0, 0.25))

        # Sleek shark-fin antenna at rear center of roof
        rx0, ry0, rz0 = roof_pt(0.0, 0.85)
        add_chamfer_box(m, (rx0, ry0, rz0 + 0.028), (0.036, 0.13, 0.060), "trim", 0.010)

        if roof_spoiler:
            sp_top = roof_pt(0.0, 1.0)
            add_chamfer_box(m, (0.0, sp_top[1] + 0.065, sp_top[2] - 0.008),
                            (w_roof * 1.94, 0.15, 0.042), finish, 0.014)

        if closed_rear_wall:
            # Solid dark interior rear cab bulkhead for commercial box-trucks / vans / ambulances
            m.box((0.0, cab_b - 0.02, (floor_z + roof_z) * 0.5),
                  (w_belt * 1.92, 0.06, roof_z - floor_z - 0.04), "cabinDark", 0)
        else:
            # Curved rear window
            rw_grid = []
            for vv in (0.0, 0.5, 1.0):
                row = []
                for u in ws_us:
                    x_bot = u * (w_belt - 0.04)
                    y_bot = cab_b + windshield_bow * 0.60 * (1.0 - u * u)
                    z_bot = belt_b + 0.014 * (1.0 - u * u)
                    rx, ry, rz = roof_pt(u, 1.0)
                    camber = (0.028 if fastback else 0.016) * math.sin(math.pi * vv)
                    row.append((_lerp(x_bot, rx * 0.97, vv), _lerp(y_bot, ry, vv) + camber, _lerp(z_bot, rz - 0.018, vv) + camber * 0.4))
                rw_grid.append(row)
            add_laminated_glass(m, rw_grid, "glass", (0.0, -0.005, -0.002), outward_vec=(0.0, 0.85, 0.55))

        # Sculpted aerodynamic C-pillar sails + cambered side glazing + slim dark B-pillars!
        for side in (1, -1):
            p_cb_f = (side * (w_belt - 0.012), cab_b - c_pillar_w, belt_b - 0.01)
            p_cb_b = (side * (w_belt - 0.012), cab_b + 0.005, belt_b - 0.01)
            rx, ry, rz = roof_pt(side, 1.0)
            p_ct_f = (rx, ry - c_pillar_w * 0.72, rz)
            p_ct_b = (rx, ry + 0.015, rz)
            add_sculpted_pillar(m, p_cb_f, p_cb_b, p_ct_f, p_ct_b, side, pillar_mat, thick=0.038, camber=0.018)

            side_glass_grid = []
            for sv in (0.05, 0.35, 0.65, 0.92):
                y_bot = _lerp(cab_f + 0.04, cab_b - c_pillar_w * 0.80, sv)
                z_bot = _lerp(belt_f, belt_b, sv) + 0.008
                rx_s, ry_s, rz_s = roof_pt(side, sv * 0.94 + 0.03)
                col = []
                for vv in (0.0, 0.5, 1.0):
                    camber = 0.024 * math.sin(math.pi * vv)
                    col.append((
                        _lerp(side * (w_belt - 0.028), rx_s - side * 0.018, vv) + side * camber,
                        _lerp(y_bot, ry_s, vv),
                        _lerp(z_bot, rz_s - 0.020, vv),
                    ))
                side_glass_grid.append(col)
            add_laminated_glass(m, side_glass_grid, "glass", (-side * 0.005, 0.0, 0.0), outward_vec=(side, 0.0, 0.25))

            if panes == 2:
                dividers = [0.56]
            elif panes == 3:
                dividers = [0.40, 0.72]
            elif panes > 3:
                dividers = [i / panes for i in range(1, panes)]
            else:
                dividers = []
            for t_div in dividers:
                yb = _lerp(cab_f, cab_b, t_div)
                zb = _lerp(belt_f, belt_b, t_div)
                rx_d, ry_d, rz_d = roof_pt(side, t_div)
                add_sculpted_pillar(
                    m,
                    (side * (w_belt - 0.014), yb - 0.030, zb),
                    (side * (w_belt - 0.014), yb + 0.030, zb),
                    (rx_d - side * 0.006, ry_d - 0.026, rz_d - 0.008),
                    (rx_d - side * 0.006, ry_d + 0.026, rz_d - 0.008),
                    side, "trim", thick=0.020, camber=0.020,
                )

            m.tube((side * (w_belt - 0.010), cab_f + 0.04, belt_f + 0.004),
                   (side * (w_belt - 0.010), cab_b - 0.04, belt_b + 0.004), 0.014, "trim", sides=5)

        rm = roof_pt(0.0, 0.07)
        m.box((0.0, rm[1] + 0.06, rm[2] - 0.085), (0.16, 0.032, 0.044), "trim", 0)

    # Separate rotating SteeringWheel child + grounded steering column shroud
    sw_pos = (driver_x, seat_y - sw_forward, hip_z + sw_up)
    # Fixed steering column housing connecting wheel down cleanly into dashboard/floor
    m.tube((driver_x, sw_pos[1] - 0.04, sw_pos[2] - 0.03),
           (driver_x, dash_y + 0.02, max(floor_z + 0.14, sw_pos[2] - 0.24)), 0.034, "trim", sides=7)

    sw_mesh = MeshBuffer(PALETTE)
    rim_r = 0.165
    segs = 16
    for i in range(segs):
        a0 = math.tau * i / segs
        a1 = math.tau * (i + 1) / segs
        sw_mesh.tube(
            (rim_r * math.cos(a0), 0.0, rim_r * math.sin(a0)),
            (rim_r * math.cos(a1), 0.0, rim_r * math.sin(a1)),
            0.017, "trim", sides=5,
        )
    add_chamfer_box(sw_mesh, (0.0, 0.01, 0.0), (0.092, 0.040, 0.080), "trim", 0.015)
    for sx, sz in ((-rim_r, 0.0), (rim_r, 0.0), (0.0, -rim_r)):
        sw_mesh.tube((0.0, 0.0, 0.0), (sx * 0.90, 0.0, sz * 0.90), 0.013, "alloy", sides=5)
    sw_mesh.tube((0.0, -0.14, 0.0), (0.0, 0.015, 0.0), 0.024, "trim", sides=6)

    sw_obj = a.part(sw_mesh, "SteeringWheel_" + a.name, sw_pos, split_angle=48.0)
    sw_obj.rotation_euler = (math.radians(+wheel_tilt_deg), 0.0, 0.0)
    a.anchor("DriverSeat", (driver_x, seat_y, hip_z))
    return seat_y, hip_z


def add_mirrors_and_handles(m, width, cab_f, cab_b, belt_f, belt_b, paint, panes=2, dark_mirrors=False):
    for side in (1, -1):
        my = cab_f + 0.18
        mz = belt_f + 0.01
        m.tube((side * (width * 0.5 - 0.05), my, mz),
               (side * (width * 0.5 + 0.045), my + 0.04, mz + 0.068), 0.016, "trim", sides=5)
        m.ellipsoid((side * (width * 0.5 + 0.088), my + 0.055, mz + 0.078),
                    (0.068, 0.044, 0.038), "trim" if dark_mirrors else paint, 10, 5)
        handle_ys = [cab_f + 0.80]
        if panes >= 2 and cab_b - cab_f > 1.75:
            handle_ys.append(cab_f + 1.54)
        for hy in handle_ys:
            if hy < cab_b - 0.14:
                t = _clamp((hy - cab_f) / max(0.2, cab_b - cab_f), 0.0, 1.0)
                hz = _lerp(belt_f, belt_b, t) - 0.12
                m.box((side * (width * 0.5 + 0.006), hy, hz), (0.024, 0.145, 0.028), "alloy", 0)


def add_aerodynamic_lightbar(a, m, y_pos, roof_z, width_bar=0.96, colors=("red", "blue"), add_beacons=True):
    for side in (1, -1):
        m.box((side * width_bar * 0.42, y_pos, roof_z + 0.014), (0.07, 0.12, 0.034), "trim", 0)
    add_chamfer_box(m, (0.0, y_pos, roof_z + 0.040), (width_bar, 0.16, 0.032), "trim", 0.010)
    add_chamfer_box(m, (0.0, y_pos, roof_z + 0.068), (width_bar * 0.16, 0.14, 0.050), "pearl", 0.014)
    pod_w = width_bar * 0.38
    pod_x = width_bar * 0.28
    add_chamfer_box(m, (+pod_x, y_pos, roof_z + 0.068), (pod_w, 0.15, 0.056), colors[0], 0.018)
    add_chamfer_box(m, (-pod_x, y_pos, roof_z + 0.068), (pod_w, 0.15, 0.056), colors[1], 0.018)
    if add_beacons:
        a.anchor("Beacon_L", (+pod_x, y_pos, roof_z + 0.070))
        a.anchor("Beacon_R", (-pod_x, y_pos, roof_z + 0.070))


# ---------------------------------------------------------------------------
# 10 Passenger Cars
# ---------------------------------------------------------------------------

def passenger_car(name, paint):
    a = Asset(name)
    m = a.body

    # (len, wid, wheel_r, nose_z, hood_z, belt_f, belt_b, deck_z, roof_z,
    #  cab_f, cab_b, f_slope, b_slope, hip_z, ground_z, nose_c, tail_c,
    #  tumble, panes, open_top, is_pickup, fastback, spoiler, rails, sport, c_pw)
    specs = {
        "Sedan":       (4.56, 1.86, 0.330, 0.64, 0.90, 0.89, 0.93, 0.92, 1.45, -0.74, 1.32, 0.68, 0.56, 0.60, 0.18, 0.16, 0.12, 0.21, 2, False, False, False, False, False, False, 0.20),
        "PoliceCar":   (4.62, 1.88, 0.335, 0.65, 0.91, 0.90, 0.94, 0.93, 1.46, -0.76, 1.34, 0.68, 0.55, 0.60, 0.18, 0.15, 0.11, 0.20, 2, False, False, False, False, False, True,  0.20),
        "Taxi":        (4.54, 1.86, 0.330, 0.64, 0.90, 0.89, 0.93, 0.92, 1.45, -0.74, 1.32, 0.68, 0.55, 0.60, 0.18, 0.16, 0.12, 0.21, 2, False, False, False, False, False, False, 0.20),
        "Hatchback":   (4.08, 1.82, 0.315, 0.64, 0.90, 0.89, 0.94, 0.94, 1.48, -0.62, 1.66, 0.66, 0.32, 0.62, 0.18, 0.15, 0.11, 0.19, 2, False, False, False, True,  False, False, 0.24),
        "Coupe":       (4.56, 1.90, 0.335, 0.56, 0.84, 0.84, 0.88, 0.88, 1.35, -0.64, 1.34, 0.78, 0.82, 0.52, 0.16, 0.19, 0.13, 0.24, 1, False, False, True,  False, False, True,  0.26),
        "Convertible": (4.46, 1.88, 0.325, 0.56, 0.83, 0.83, 0.86, 0.86, 1.31, -0.64, 1.06, 0.72, 0.30, 0.52, 0.16, 0.18, 0.13, 0.22, 1, True,  False, False, False, False, True,  0.14),
        "Supercar":    (4.56, 2.00, 0.340, 0.44, 0.75, 0.76, 0.82, 0.84, 1.22, -0.62, 1.18, 0.86, 0.76, 0.42, 0.13, 0.24, 0.15, 0.29, 1, False, False, True,  False, False, True,  0.22),
        "Suv":         (4.86, 1.96, 0.380, 0.80, 1.06, 1.04, 1.08, 1.08, 1.70, -0.82, 1.96, 0.68, 0.34, 0.80, 0.25, 0.13, 0.10, 0.19, 3, False, False, False, True,  True,  False, 0.28),
        "Minivan":     (4.96, 1.96, 0.345, 0.74, 0.99, 0.98, 1.01, 1.01, 1.69, -1.16, 2.12, 0.76, 0.28, 0.76, 0.20, 0.15, 0.09, 0.18, 3, False, False, False, True,  True,  False, 0.24),
        "Pickup":      (5.30, 1.98, 0.400, 0.86, 1.10, 1.08, 1.10, 1.08, 1.78, -0.92, 0.54, 0.62, 0.14, 0.84, 0.27, 0.12, 0.07, 0.17, 2, False, True,  False, False, False, False, 0.18),
    }

    (length, width, r, nose_z, hood_z, belt_f, belt_b, deck_z, roof_z,
     cab_f, cab_b, f_slope, b_slope, hip_z, ground_z, nose_c, tail_c,
     tumble, panes, open_top, is_pickup, fastback, spoiler, rails, sport, c_pw) = specs[name]

    ys = [-length * 0.305, length * 0.305]
    floor_z, eval_st, fascia_info = sculpt_car_body(
        m, length, width, r, ys, paint,
        nose_z=nose_z, hood_peak_z=hood_z, belt_front_z=belt_f, belt_rear_z=belt_b, deck_z=deck_z,
        ground_z=ground_z, cab_f=cab_f, cab_b=cab_b,
        nose_curve=nose_c, tail_curve=tail_c,
        hood_crown=0.050 if sport else 0.038,
        haunch_flare=0.042 if name == "Supercar" else (0.032 if sport else 0.025),
        waist_pinch=0.020 if sport else 0.012,
        fascia_style="sport" if sport else "modern",
        hollow_bed=is_pickup, bed_front=cab_b + 0.04,
        two_tone_doors="pearl" if name == "PoliceCar" else None,
    )

    driver_x = min(0.41, width * 0.205)
    seat_mat = "leather" if name in ("Convertible", "Supercar", "Coupe") else "cabinDark"
    seat_y, _ = sculpt_greenhouse_and_interior(
        a, m, width, floor_z, cab_f, cab_b, belt_f, belt_b, roof_z,
        f_slope, b_slope, paint,
        hip_z=hip_z, driver_x=driver_x,
        panes=panes, open_top=open_top,
        wheel_tilt_deg=19.0 if name == "Supercar" else (22.0 if sport else 25.0),
        add_rear_bench=not open_top and name not in ("Supercar", "Pickup"),
        seat_mat=seat_mat,
        tumble=tumble,
        windshield_bow=0.080 if sport else 0.065,
        roof_arch=0.036 if fastback else 0.026,
        roof_crown=0.028,
        pillar_paint="trim" if name == "Supercar" else paint,
        fastback=fastback,
        roof_spoiler=spoiler,
        c_pillar_w=c_pw,
    )

    if name in ("Convertible", "Suv", "Minivan"):
        a.anchor("PassengerSeat", (-driver_x, seat_y, hip_z))

    add_mirrors_and_handles(m, width, cab_f, cab_b, belt_f, belt_b, paint,
                            panes=panes, dark_mirrors=(name in ("Supercar", "PoliceCar")))

    if rails:
        rw_rail = (width * 0.5 - 0.072 - tumble) * 0.86
        for side in (1, -1):
            m.tube((side * rw_rail, cab_f + f_slope + 0.14, roof_z + 0.048),
                   (side * rw_rail, cab_b - b_slope - 0.12, roof_z + 0.048), 0.020, "alloy", sides=6)
            for py in (cab_f + f_slope + 0.18, (cab_f + cab_b) * 0.5, cab_b - b_slope - 0.16):
                m.tube((side * rw_rail, py, roof_z + 0.01), (side * rw_rail, py, roof_z + 0.048), 0.014, "trim", sides=5)

    if name == "Pickup":
        for side in (1, -1):
            m.tube((side * (width * 0.41), cab_b + 0.10, deck_z),
                   (side * (width * 0.37), cab_b + 0.22, roof_z - 0.06), 0.034, "trim", sides=7)
            m.tube((side * (width * 0.37), cab_b + 0.22, roof_z - 0.06),
                   (side * (width * 0.41), cab_b + 0.88, deck_z), 0.030, "trim", sides=7)
        m.tube((-width * 0.37, cab_b + 0.22, roof_z - 0.06),
               (width * 0.37, cab_b + 0.22, roof_z - 0.06), 0.034, "trim", sides=7)

    if name == "Supercar":
        wing_y = length * 0.455
        add_chamfer_box(m, (0.0, wing_y, deck_z + 0.23), (width * 0.86, 0.23, 0.032), "trim", 0.012)
        for side in (1, -1):
            add_chamfer_box(m, (side * width * 0.43, wing_y, deck_z + 0.22), (0.022, 0.26, 0.10), paint, 0.006)
            m.box((side * 0.34, wing_y - 0.04, deck_z + 0.12), (0.032, 0.15, 0.21), "trim", 0)
            add_chamfer_box(m, (side * (width * 0.5 + 0.002), 0.46, belt_b - 0.22), (0.072, 0.56, 0.27), "trim", 0.020)
        for li in range(4):
            ly = 1.24 + li * 0.18
            m.box((0.0, ly, deck_z + 0.032), (0.84 - li * 0.05, 0.08, 0.022), "trim", 0)

    if name == "Coupe":
        add_chamfer_box(m, (0.0, length * 0.465, deck_z + 0.030), (width * 0.72, 0.10, 0.044), paint, 0.015)

    if name == "Taxi":
        rz_top = roof_z + 0.052
        add_chamfer_box(m, (0.0, 0.10, rz_top + 0.018), (0.54, 0.22, 0.032), "trim", 0.010)
        add_chamfer_box(m, (0.0, 0.10, rz_top + 0.082), (0.48, 0.20, 0.125), "ochre", 0.036)
        label(m, "TAXI", (0.0, -0.008, rz_top + 0.048), 0.102, "trim", yaw=0.0)
        label(m, "TAXI", (0.0, 0.208, rz_top + 0.048), 0.102, "trim", yaw=math.pi)
        for side in (1, -1):
            m.box((side * (width * 0.5 + 0.012), 0.12, belt_f - 0.26), (0.020, 1.72, 0.052), "trim", 0)

    if name == "PoliceCar":
        end = length * 0.5
        for side in (1, -1):
            add_chamfer_box(m, (side * 0.34, -end - 0.080, ground_z + 0.24), (0.050, 0.10, 0.35), "trim", 0.012)
        for bz in (ground_z + 0.14, ground_z + 0.33):
            m.tube((-0.36, -end - 0.108, bz), (0.36, -end - 0.108, bz), 0.020, "trim", sides=6)
        w_door, _, _, _ = eval_st(0.18)
        for side in (1, -1):
            m.box((side * (w_door + 0.022), 0.18, belt_f - 0.32), (0.014, 1.90, 0.062), "navy", 0)
            label(m, "POLICE", (side * (w_door + 0.032), 0.16, belt_f - 0.21), 0.145, "navy", yaw=side * math.pi * 0.5)
        add_aerodynamic_lightbar(a, m, 0.12, roof_z + 0.050, width_bar=0.96, colors=("red", "blue"), add_beacons=True)

    head_z_map = {
        "Sedan": 0.695, "Taxi": 0.695, "PoliceCar": 0.695,
        "Hatchback": 0.66, "Coupe": 0.61, "Convertible": 0.61,
        "Supercar": 0.52, "Suv": 0.845, "Minivan": 0.76, "Pickup": 0.86,
    }
    lz = head_z_map[name]
    add_flush_lamps(m, length, fascia_info, lz, lz, supercar=(name == "Supercar"))
    place_axles(a, width, ys, r, heavy=(name in ("Pickup", "Suv")), sport=sport)
    return a


# ---------------------------------------------------------------------------
# 5 Commercial & Emergency Vehicles
# ---------------------------------------------------------------------------

def open_bus_doorway(mesh, center_y):
    """Subtract the aisle-side doorway from the non-manifold body panels, preserving material slots."""
    rebuilt = MeshBuffer(mesh.palette)
    rebuilt.vertices=list(mesh.vertices)
    cut_vertices={}
    planes = [(0,-1,.70),(1,1,center_y-.57),(1,-1,-center_y-.57),(2,1,.39),(2,-1,-2.55)]
    def clip(poly, axis, sign, bound):
        inside, outside = [], []
        for i, a in enumerate(poly):
            b = poly[(i+1)%len(poly)]
            da, db = sign*a[axis]-bound, sign*b[axis]-bound
            (inside if da >= 0 else outside).append(a)
            if (da >= 0) != (db >= 0):
                hit = a.lerp(b,da/(da-db))
                inside.append(hit)
                outside.append(hit)
        return inside,outside
    for face,mat,smooth in zip(mesh.faces,mesh.face_material,mesh.face_smooth):
        poly=[Vector(mesh.vertices[i]) for i in face]
        if any(all(sign*p[axis]<bound for p in poly) for axis,sign,bound in planes):
            rebuilt.faces.append(face)
            rebuilt.face_material.append(mat)
            rebuilt.face_smooth.append(smooth)
            continue
        original={tuple(p):i for p,i in zip(poly,face)}
        for axis,sign,bound in planes:
            poly,off=clip(poly,axis,sign,bound)
            if len(off)>=3:
                indices=[]
                for p in off:
                    key=tuple(p)
                    index=original.get(key,cut_vertices.get(key))
                    if index is None:
                        index=len(rebuilt.vertices)
                        cut_vertices[key]=index
                        rebuilt.vertices.append(p)
                    indices.append(index)
                rebuilt.faces.append(tuple(indices))
                rebuilt.face_material.append(mat)
                rebuilt.face_smooth.append(smooth)
            if len(poly)<3: break
    return rebuilt


def commercial(name):
    a = Asset(name)
    m = a.body
    bus = name == "Bus"
    heavy = name in ("Truck", "FireEngine")
    length, width, r, belt_z = (
        (10.64, 2.48, 0.48, 1.24) if bus else
        (8.44, 2.44, 0.46, 1.24) if heavy else
        (5.44, 2.06, 0.35, 1.12)
    )
    ys = [-length * (0.315 if bus else 0.33), length * 0.32]
    front, back = -length * 0.5, length * 0.5
    paint = {
        "Bus": "sea", "Truck": "ochre", "FireEngine": "crimson",
        "DeliveryVan": "enamel", "Ambulance": "pearl",
    }[name]

    cab_f = front + (0.10 if bus else (0.12 if heavy else 0.42))
    cab_b = (back - 0.14) if bus else (front + 2.30 if heavy else front + 2.02)
    nose_z = belt_z - (0.08 if (bus or heavy) else 0.24)
    ground_z = 0.28 if (bus or heavy) else 0.22

    floor_z, _, fascia_info = sculpt_car_body(
        m, length, width, r, ys, paint,
        nose_z=nose_z, hood_peak_z=belt_z, belt_front_z=belt_z, belt_rear_z=belt_z, deck_z=belt_z,
        ground_z=ground_z, cab_f=cab_f, cab_b=cab_b,
        nose_curve=0.08 if (bus or heavy) else 0.12,
        tail_curve=0.06,
        hood_crown=0.022,
        haunch_flare=0.016,
        waist_pinch=0.0,
        fascia_style="modern",
    )

    driver_x = min(0.62, width * 0.255)
    if bus:
        sculpt_greenhouse_and_interior(
            a, m, width, floor_z, cab_f, cab_b, belt_z, belt_z, 2.88,
            0.22, 0.14, "pearl",
            hip_z=1.24, driver_x=driver_x, seat_y=front + 0.96,
            panes=7, open_top=False, wheel_tilt_deg=36.0,
            add_rear_bench=False, seat_mat="navy",
            tumble=0.09, windshield_bow=0.075, roof_arch=0.018, roof_crown=0.022,
            pillar_paint="trim", c_pillar_w=0.16, roof_brow_drop=0.22,
            sw_forward=0.33, sw_up=0.38,
        )
        add_chamfer_box(m, (0.0, 0.2, 2.98), (1.66, 3.80, 0.20), "alloy", 0.07)
        add_chamfer_box(m, (0.0, front + 0.16, 2.74), (1.96, 0.12, 0.22), "trim", 0.03)
        a.anchor("BusHeadSign",(0.0,front+.085,2.74))
        for side in (1, -1):
            m.box((side * (width * 0.5 + 0.012), 0.0, 1.06), (0.020, length - 0.50, 0.14), "pearl", 0)
        for r_idx in range(6):
            ry = front + 2.20 + r_idx * 1.18
            for sx in (-0.66, 0.66):
                if sx<0 and abs(ry-.90)<1.30: continue
                m.box((sx, ry, 1.16), (0.68, 0.44, 0.11), "navy", 0)
                m.box((sx, ry + 0.18, 1.44), (0.66, 0.10, 0.46), "navy", 0)
        a.anchor("PassengerSeat", (-0.66, front + 2.20, 1.24))
        a.anchor("PassengerSeat_2", (0.66, front + 3.38, 1.24))
        a.anchor("PassengerSeat_3", (-0.66, front + 4.56, 1.24))
        # Keep the driver's glazed partition clear above the belt line.
        for dy in (-.27,.27):
            y=front+1.05+dy
            for edge in (-.23,.23):
                m.box((-(width*.5+.012),y+edge,1.60),(.035,.035,1.99),"trim")
            for z in (.61,2.59):
                m.box((-(width*.5+.012),y,z),(.035,.49,.055),"trim")
            m.box((-(width*.5+.024),y,1.95),(.018,.415,1.20),"glass")
        label(m, "AURORA  •  TRANSIT", (width * 0.5 + 0.024, 0.2, 1.00), 0.18, "trim", yaw=math.pi * 0.5)
        door_y = .90
        a.body = m = open_bus_doorway(m,door_y)
        for y in (door_y-.59,door_y+.59):
            m.box((-1.20,y,1.48),(.075,.065,2.18),"trim")
        for i in range(3):
            m.box((-1.15+i*.19,door_y,.40+i*.17),(.23,1.15,.07),"alloy")
        for side,tag in ((-1,"Front"),(1,"Rear")):
            door=MeshBuffer(PALETTE)
            for z,h in ((.12,.24),(1.93,.17)):
                door.box((0,0,z),(.05,.55,h),"sea")
            for y in (-.256,.256):
                door.box((0,y,1.04),(.055,.035,1.83),"trim")
            door.box((0,0,1.04),(.021,.48,1.65),"glass")
            a.part(door,"BusDoor"+tag,(-1.265,door_y+side*.28,.41))
        a.anchor("BusDoorSill",(-1.23,door_y,.42))
        mirror_y, mirror_z = cab_f + 0.22, belt_z + 0.45

    elif heavy:
        sculpt_greenhouse_and_interior(
            a, m, width - 0.04, floor_z, cab_f, cab_b, belt_z, belt_z, 2.70,
            0.30, 0.06, paint,
            hip_z=1.24, driver_x=driver_x, seat_y=front + 1.02,
            panes=2, open_top=False, wheel_tilt_deg=36.0,
            add_rear_bench=False, seat_mat="cabinDark",
            tumble=0.11, windshield_bow=0.055, roof_arch=0.018, roof_crown=0.020,
            c_pillar_w=0.18, roof_brow_drop=0.22,
            sw_forward=0.33, sw_up=0.38, closed_rear_wall=True,
        )
        if name == "Truck":
            add_chamfer_box(m, (0.0, cab_b - 0.35, 2.98), (width - 0.22, 0.88, 0.50), paint, 0.12)
            add_chamfer_box(m, (0.0, (cab_b + back) * 0.5, 2.22), (width - 0.02, back - cab_b - 0.12, 2.38), "pearl", 0.07)
            for i in range(10):
                y = cab_b + 0.28 + i * (back - cab_b - 0.56) / 9
                for side in (1, -1):
                    m.box((side * (width * 0.5 - 0.004), y, 2.22), (0.024, 0.040, 2.16), "alloy", 0)
            for side in (1, -1):
                m.box((side * (width * 0.5 + 0.005), (cab_b + back) * 0.5, 1.12),
                      (0.022, back - cab_b - 0.18, 0.12), "ochre", 0)
                m.box((side * (width * 0.47), 0.35, 0.52), (0.045, 2.60, 0.095), "alloy", 0)
        else:
            add_chamfer_box(m, (0.0, (cab_b + back) * 0.5, 1.78), (width - 0.04, back - cab_b - 0.12, 1.54), "crimson", 0.06)
            for i in range(4):
                y = cab_b + 0.20 + (i + 0.5) * (back - cab_b - 0.44) / 4
                for side in (1, -1):
                    add_chamfer_box(m, (side * (width * 0.5 - 0.008), y, 1.72), (0.034, 1.18, 0.92), "alloy", 0.018)
                    for j in range(4):
                        m.box((side * (width * 0.5 + 0.012), y, 1.44 + j * 0.18), (0.014, 1.12, 0.016), "steel")
            for side in (1, -1):
                m.box((side * 0.36, 0.35, 2.86), (0.072, length - 1.20, 0.095), "alloy", 0)
            for k in range(16):
                m.box((0.0, front + 0.92 + k * 0.42, 2.87), (0.74, 0.032, 0.044), "steel", 0)
            add_aerodynamic_lightbar(a, m, front + 0.85, 2.72, width_bar=1.56, colors=("red", "red"), add_beacons=True)
        mirror_y, mirror_z = cab_f + 0.32, belt_z + 0.42

    else:
        # DeliveryVan / Ambulance: authentic Euro Sprinter proportions with sleek painted upper roof brow!
        sculpt_greenhouse_and_interior(
            a, m, width - 0.06, floor_z, cab_f, cab_b, belt_z, belt_z, 2.24,
            0.62, 0.04, paint,
            hip_z=0.92, driver_x=driver_x, seat_y=cab_f + 0.72,
            panes=1, open_top=False, wheel_tilt_deg=30.0,
            add_rear_bench=False, seat_mat="cabinDark",
            tumble=0.14, windshield_bow=0.060, roof_arch=0.02, roof_crown=0.024,
            c_pillar_w=0.14, roof_brow_drop=0.22,
            sw_forward=0.32, sw_up=0.36, closed_rear_wall=True,
        )
        box_h = 1.38 if name == "Ambulance" else 1.34
        box_cz = 1.66
        add_chamfer_box(m, (0.0, (cab_b + back) * 0.5, box_cz), (width - 0.03, back - cab_b - 0.08, box_h), paint, 0.10)
        stripe_col = "orange" if name == "Ambulance" else "sea"
        for side in (1, -1):
            m.box((side * (width * 0.5 - 0.004), (cab_b + back) * 0.5, 1.28),
                  (0.026, back - cab_b - 0.20, 0.14), stripe_col, 0)
            if name == "Ambulance":
                m.box((side * (width * 0.5 + 0.006), 0.72, 1.82), (0.024, 0.56, 0.17), "red", 0)
                m.box((side * (width * 0.5 + 0.008), 0.72, 1.82), (0.024, 0.17, 0.56), "red", 0)
            else:
                label(m, "BAY POST", (side * (width * 0.5 + 0.012), 0.72, 1.72), 0.27, "pearl", yaw=side * math.pi * 0.5)
        if name == "Ambulance":
            add_aerodynamic_lightbar(a, m, cab_b + 0.16, box_cz + box_h * 0.5 - 0.02,
                                     width_bar=1.28, colors=("red", "blue"), add_beacons=True)
        mirror_y, mirror_z = cab_f + 0.34, belt_z + 0.36

    # Commercial mirrors firmly anchored onto the A-pillar / door frame (never floating!)
    for side in (1, -1):
        m.tube((side * (width * 0.5 - 0.10), mirror_y, mirror_z - 0.06),
               (side * (width * 0.5 + 0.08), mirror_y - 0.02, mirror_z), 0.016, "trim", sides=5)
        m.tube((side * (width * 0.5 - 0.11), mirror_y + 0.06, mirror_z + 0.16),
               (side * (width * 0.5 + 0.08), mirror_y - 0.02, mirror_z + 0.12), 0.015, "trim", sides=5)
        add_chamfer_box(m, (side * (width * 0.5 + 0.09), mirror_y - 0.02, mirror_z + 0.06), (0.10, 0.14, 0.26), "trim", 0.022)

    lz = 1.07 if bus else (1.04 if heavy else 0.77)
    add_flush_lamps(m, length, fascia_info, lz, lz)
    place_axles(a, width, ys, r, heavy=True)
    return a


# ---------------------------------------------------------------------------
# 3 Two-Wheelers: Bicycle, Modern Vespa/SH Scooter, Modern Sport-Naked Motorcycle
# ---------------------------------------------------------------------------

def two_wheeler(name):
    a = Asset(name)
    m = a.body
    bicycle = name == "Bicycle"
    scooter = name == "Scooter"
    r = 0.335 if bicycle else (0.230 if scooter else 0.305)
    wheelbase = 1.12 if bicycle else (1.34 if scooter else 1.44)
    front, back = -wheelbase * 0.5, wheelbase * 0.5

    for tag, y in [("F", front), ("R", back)]:
        a.wheel(tag, 0.0, y, r, 0.044 if bicycle else (0.125 if scooter else 0.155),
                spoked=bicycle, sport=(not bicycle and not scooter))

    if bicycle:
        crank = (0.0, 0.06, 0.31)
        head_bot = (0.0, front + 0.13, 0.68)
        head_top = (0.0, front + 0.17, 0.84)
        seat_junc = (0.0, 0.18, 0.74)
        seat_top = (0.0, 0.20, 0.83)
        m.tube(head_bot, head_top, 0.020, "sea", sides=10)
        m.tube(head_top, seat_junc, 0.016, "sea", sides=10)
        m.tube(head_bot, crank, 0.019, "sea", sides=10)
        m.tube(crank, seat_junc, 0.017, "sea", sides=10)
        m.tube(seat_junc, seat_top, 0.013, "alloy", sides=8)
        for s in (1, -1):
            m.tube((s * 0.042, back, r), (s * 0.014, seat_junc[1], seat_junc[2]), 0.010, "sea", sides=7)
            m.tube((s * 0.042, back, r), (s * 0.020, crank[1], crank[2]), 0.012, "sea", sides=7)
            m.tube((s * 0.045, front, r), (s * 0.020, head_bot[1], head_bot[2]), 0.013, "sea", sides=7)

        # Silky-smooth double-curved commuter mudguards!
        add_curved_fender(m, front, r, 0.55, 2.35, 0.032, 0.024, "trim", segs=10, edge_drop=0.012)
        add_curved_fender(m, back, r, 0.65, 2.65, 0.032, 0.024, "trim", segs=10, edge_drop=0.012)

        stem_top = (0.0, front + 0.22, 1.00)
        m.tube(head_top, stem_top, 0.015, "alloy", sides=7)
        m.tube(stem_top, (0.0, -0.29, 1.02), 0.015, "alloy", sides=7)
        grip_y, grip_z = -0.26, 1.03
        for s in (1, -1):
            m.tube((0.0, -0.29, 1.02), (s * 0.15, -0.28, 1.03), 0.012, "alloy", sides=7)
            m.tube((s * 0.15, -0.28, 1.03), (s * 0.26, grip_y, grip_z), 0.015, "trim", sides=7)

        m.ellipsoid((0.0, 0.20, 0.85), (0.085, 0.135, 0.028), "trim", 12, 6)
        m.ellipsoid((0.0, front + 0.10, 0.87), (0.032, 0.036, 0.030), "lamp", 10, 5)
        add_chamfer_box(m, (0.0, back + 0.05, 0.72), (0.030, 0.032, 0.052), "red", 0.008)
        m.tube((-0.025, crank[1], crank[2]), (-0.012, crank[1], crank[2]), 0.085, "alloy", sides=14)

        crank_mesh = MeshBuffer(PALETTE)
        crank_mesh.tube((-0.145, 0.0, 0.0), (0.145, 0.0, 0.0), 0.018, "steel", sides=8)
        crank_mesh.tube((0.12, 0.0, 0.0), (0.12, -0.155, 0.0), 0.013, "alloy", sides=6)
        crank_mesh.tube((-0.12, 0.0, 0.0), (-0.12, 0.155, 0.0), 0.013, "alloy", sides=6)
        add_chamfer_box(crank_mesh, (0.155, -0.155, 0.0), (0.088, 0.092, 0.022), "trim", 0.006)
        add_chamfer_box(crank_mesh, (-0.155, 0.155, 0.0), (0.088, 0.092, 0.022), "trim", 0.006)
        crank_obj = a.part(crank_mesh, "PedalCrank", crank, generic_export_name="PedalCrank")

        a.anchor("RiderSeat", (0.0, 0.20, 0.86))
        a.anchor("LeftGrip", (0.24, grip_y, grip_z))
        a.anchor("RightGrip", (-0.24, grip_y, grip_z))
        a.anchor("LeftFoot", (0.155, -0.155, 0.02), parent=crank_obj)
        a.anchor("RightFoot", (-0.155, 0.155, 0.02), parent=crank_obj)

    elif scooter:
        # Sleek modern Vespa / Honda SH city scooter with continuous flowing bodywork!
        paint = "coral"
        # 1. Sculpted curved front legshield / apron loft
        apron_rings = []
        for y_a, z_a, rx, ry in (
            (front + 0.15, 0.22, 0.17, 0.09),
            (front + 0.10, 0.42, 0.225, 0.12),
            (front + 0.12, 0.64, 0.23, 0.12),
            (front + 0.18, 0.82, 0.195, 0.10),
            (front + 0.26, 0.94, 0.135, 0.08),
        ):
            ring = []
            for i in range(14):
                ang = math.tau * i / 14
                px = rx * math.cos(ang)
                py_off = ry * math.sin(ang) * (0.45 if math.sin(ang) > 0 else 1.0)
                ring.append((px, y_a + py_off, z_a))
            apron_rings.append(ring)
        add_closed_loft(m, apron_rings, paint, smooth=True)
        # Vespa front chrome crest + intake + amber front turn lamps
        add_chamfer_box(m, (0.0, front + 0.005, 0.66), (0.064, 0.044, 0.28), "alloy", 0.014)
        add_chamfer_box(m, (0.0, front - 0.010, 0.56), (0.092, 0.030, 0.062), "trim", 0.010)
        for s in (1, -1):
            add_chamfer_box(m, (s * 0.145, front + 0.055, 0.84), (0.052, 0.038, 0.052), "orange", 0.010)

        # Silky-smooth curved front mudguard hugging the front tire!
        add_curved_fender(m, front, r, 0.48, 2.15, 0.082, 0.048, paint, segs=10, edge_drop=0.032)

        # 2. Continuous step-through floorboard flowing cleanly INTO the sculpted rear body!
        add_chamfer_box(m, (0.0, -0.16, 0.242), (0.39, 0.56, 0.062), "trim", 0.018)
        for s in (1, -1):
            add_chamfer_box(m, (s * 0.182, -0.12, 0.212), (0.064, 0.64, 0.090), paint, 0.024)

        # Sculpted seamless under-seat spine & sweeping Vespa teardrop rear bodywork!
        # Smooth contoured transition from floorboard up into sleek sculpted side cowls (ZERO flat drum cap!)
        rear_rings = []
        for y_r, z_lo, z_hi, rx in (
            (0.01, 0.25, 0.62, 0.085),
            (0.05, 0.23, 0.67, 0.165),
            (0.14, 0.25, 0.70, 0.210),
            (0.32, 0.34, 0.72, 0.235),
            (0.54, 0.44, 0.72, 0.220),
            (0.72, 0.52, 0.71, 0.160),
            (0.84, 0.58, 0.68, 0.078),
        ):
            zc = (z_lo + z_hi) * 0.5
            rz = (z_hi - z_lo) * 0.5
            rear_rings.append([
                (rx * math.cos(math.tau * i / 14), y_r, zc + rz * math.sin(math.tau * i / 14))
                for i in range(14)
            ])
        add_closed_loft(m, rear_rings, paint, smooth=True)
        # Clean dark under-seat front spine panel connecting floorboard cleanly to seat front
        add_chamfer_box(m, (0.0, 0.06, 0.44), (0.28, 0.10, 0.38), "trim", 0.032)

        # Sculpted smooth 1-piece contoured Vespa comfort leather saddle hugging body cleanly!
        saddle_rings = []
        for y_s, z_s, rx, rz in (
            (0.01, 0.68, 0.115, 0.036),
            (0.10, 0.71, 0.160, 0.056),
            (0.28, 0.72, 0.168, 0.060),
            (0.48, 0.73, 0.155, 0.056),
            (0.64, 0.72, 0.115, 0.044),
        ):
            saddle_rings.append([
                (rx * math.cos(math.tau * i / 12), y_s, z_s + rz * math.sin(math.tau * i / 12))
                for i in range(12)
            ])
        add_closed_loft(m, saddle_rings, "leather", smooth=True)
        # Brushed chrome rear grab rail
        for s in (1, -1):
            m.tube((s * 0.140, 0.54, 0.74), (s * 0.125, 0.78, 0.76), 0.014, "alloy", sides=7)
        m.tube((-0.125, 0.78, 0.76), (0.125, 0.78, 0.76), 0.014, "alloy", sides=7)

        # Front fork + rear drivetrain/shock + chrome-tipped muffler
        for s in (1, -1):
            m.tube((s * 0.072, front, r), (s * 0.072, front + 0.18, 0.68), 0.023, "alloy", sides=7)
            m.tube((s * 0.095, back, r), (s * 0.095, 0.18, 0.34), 0.026, "steel", sides=7)
            m.tube((s * 0.122, back - 0.04, r + 0.04), (s * 0.125, 0.46, 0.56), 0.020, "alloy", sides=7)
        m.tube((-0.14, 0.24, 0.24), (-0.165, back + 0.12, 0.36), 0.040, "trim", end_radius=0.050, sides=9)
        m.tube((-0.165, back + 0.10, 0.35), (-0.17, back + 0.17, 0.38), 0.034, "alloy", sides=8)

        # Sculpted handlebar nacelle + round Vespa LED headlamp + sleek flush dark visor brow + mirrors (NO floating glass!)
        grip_y, grip_z = -0.24, 1.01
        m.ellipsoid((0.0, front + 0.21, 0.985), (0.155, 0.105, 0.072), paint, 14, 7)
        m.tube((0.0, front + 0.12, 0.94), (0.0, front + 0.015, 0.94), 0.076, "alloy", end_radius=0.080, sides=14)
        m.ellipsoid((0.0, front + 0.015, 0.94), (0.070, 0.035, 0.070), "lamp", 12, 6)
        # Small sleek dark instrument cowl sitting flush on top of nacelle
        add_chamfer_box(m, (0.0, front + 0.22, 1.045), (0.16, 0.09, 0.036), "trim", 0.012)
        for s in (1, -1):
            m.tube((s * 0.12, front + 0.25, 1.00), (s * 0.29, grip_y, grip_z), 0.016, "trim", sides=7)
            m.tube((s * 0.18, grip_y - 0.02, grip_z + 0.02), (s * 0.28, grip_y, grip_z + 0.17), 0.009, "alloy", sides=5)
            m.ellipsoid((s * 0.29, grip_y + 0.01, grip_z + 0.185), (0.054, 0.020, 0.036), "alloy", 10, 5)

        add_chamfer_box(m, (0.0, back + 0.145, 0.63), (0.135, 0.042, 0.064), "red", 0.014)
        m.box((0.0, back + 0.13, 0.48), (0.14, 0.020, 0.095), "pearl", 0)

        a.anchor("RiderSeat", (0.0, 0.14, 0.79))
        a.anchor("LeftGrip", (0.26, grip_y, grip_z))
        a.anchor("RightGrip", (-0.26, grip_y, grip_z))
        a.anchor("LeftFoot", (0.16, -0.18, 0.29))
        a.anchor("RightFoot", (-0.16, -0.18, 0.29))

    else:
        # Sleek modern naked / sport streetfighter Motorcycle!
        paint = "navy"
        # 1. Sculpted muscular fuel tank loft with knee cutouts
        tank_rings = []
        for y_t, z_t, rx, rz in (
            (-0.42, 0.80, 0.10, 0.08),
            (-0.30, 0.86, 0.205, 0.14),
            (-0.14, 0.86, 0.220, 0.145),
            (0.02, 0.78, 0.155, 0.105),
            (0.11, 0.73, 0.115, 0.065),
        ):
            tank_rings.append([
                (rx * math.cos(math.tau * i / 14), y_t, z_t + rz * math.sin(math.tau * i / 14))
                for i in range(14)
            ])
        add_closed_loft(m, tank_rings, paint, smooth=True)
        m.tube((0.0, -0.22, 0.985), (0.0, -0.22, 1.005), 0.042, "alloy", sides=10)

        # Sporty painted angular radiator side shrouds flanking front of tank (guaranteed outward normals!)
        for s in (1, -1):
            shroud = [
                [(s * 0.16, -0.44, 0.60), (s * 0.21, -0.28, 0.70), (s * 0.17, -0.12, 0.68)],
                [(s * 0.14, -0.42, 0.76), (s * 0.21, -0.26, 0.84), (s * 0.18, -0.10, 0.78)],
            ]
            shroud_in = [[(p[0] - s * 0.010, p[1], p[2]) for p in row] for row in shroud]
            add_grid_surface(m, shroud, paint, smooth=True, outward=(s, 0.0, 0.1))
            add_grid_surface(m, shroud_in, "trim", smooth=True, outward=(-s, 0.0, -0.1))

        # 2. Continuous sculpted subframe + side-panels + upswept sport tail + thick 2-step rider saddle (ZERO gap!)
        subframe_rings = []
        for y_s, z_lo, z_hi, rx in (
            (0.02, 0.58, 0.76, 0.135),
            (0.16, 0.60, 0.77, 0.148),
            (0.32, 0.66, 0.81, 0.155),
            (0.54, 0.73, 0.86, 0.152),
            (0.74, 0.80, 0.90, 0.110),
            (0.88, 0.85, 0.91, 0.052),
        ):
            zc = (z_lo + z_hi) * 0.5
            rz = (z_hi - z_lo) * 0.5
            subframe_rings.append([
                (rx * math.cos(math.tau * i / 12), y_s, zc + rz * math.sin(math.tau * i / 12))
                for i in range(12)
            ])
        add_closed_loft(m, subframe_rings, paint, smooth=True)
        # Dark mechanical side airbox/subframe infill panels closing the triangle beneath the rider seat!
        add_chamfer_box(m, (0.0, 0.16, 0.62), (0.25, 0.34, 0.18), "trim", 0.036)

        # Contoured 2-step sport motorcycle saddle meeting RiderSeat (z=0.80) flush with ZERO hover gap!
        moto_saddle = []
        for y_s, z_s, rx, rz in (
            (0.01, 0.755, 0.115, 0.038),
            (0.12, 0.775, 0.155, 0.052),
            (0.24, 0.785, 0.158, 0.052),
            (0.36, 0.815, 0.145, 0.048),
            (0.54, 0.865, 0.125, 0.044),
            (0.68, 0.875, 0.095, 0.034),
        ):
            moto_saddle.append([
                (rx * math.cos(math.tau * i / 12), y_s, z_s + rz * math.sin(math.tau * i / 12))
                for i in range(12)
            ])
        add_closed_loft(m, moto_saddle, "trim", smooth=True)

        # 3. Sculpted dark twin-cylinder engine + alloy crankcase covers + compact dark V-chin cowl (NO flat blue board!)
        m.ellipsoid((0.0, -0.04, 0.45), (0.145, 0.19, 0.13), "trim", 12, 6)
        m.tube((0.0, -0.06, 0.46), (0.0, -0.18, 0.68), 0.115, "steel", end_radius=0.105, sides=10)
        m.tube((0.0, -0.02, 0.46), (0.0, 0.08, 0.66), 0.105, "steel", end_radius=0.095, sides=10)
        for s in (1, -1):
            m.ellipsoid((s * 0.145, -0.04, 0.42), (0.045, 0.13, 0.095), "alloy", 10, 6)
        # Compact narrow dark engine oil-pan / chin spoiler (tucked tightly under crankcase, NOT wide like a floorboard!)
        add_chamfer_box(m, (0.0, -0.08, 0.30), (0.17, 0.34, 0.095), "trim", 0.028)
        m.box((0.0, -0.32, 0.56), (0.26, 0.05, 0.22), "trim", 0)

        # Exposed tubular trellis frame + inverted forks + swingarm + mono-shock + triangulated rear-set footpegs
        for s in (1, -1):
            m.tube((s * 0.12, -0.38, 0.78), (s * 0.13, 0.12, 0.50), 0.017, "alloy", sides=7)
            m.tube((s * 0.12, -0.38, 0.78), (s * 0.12, 0.22, 0.72), 0.017, "alloy", sides=7)
            m.tube((s * 0.12, 0.12, 0.50), (s * 0.12, 0.22, 0.72), 0.015, "alloy", sides=6)
            m.tube((s * 0.095, front, r), (s * 0.095, front + 0.26, 0.94), 0.027, "alloy", end_radius=0.031, sides=8)
            m.tube((s * 0.105, back, r), (s * 0.12, 0.12, 0.44), 0.032, "steel", sides=7)
            # Rear-set alloy footpeg hanger bracket + knurled peg right under rider boot!
            m.tube((s * 0.13, 0.12, 0.48), (s * 0.155, 0.06, 0.34), 0.014, "alloy", sides=6)
            m.tube((s * 0.155, 0.06, 0.34), (s * 0.255, 0.06, 0.34), 0.015, "trim", sides=6)
        m.tube((0.0, 0.18, 0.46), (0.0, 0.30, 0.68), 0.030, "caliper", sides=8)

        # Silky-smooth curved front sport mudguard!
        add_curved_fender(m, front, r, 0.72, 1.98, 0.088, 0.032, paint, segs=9, edge_drop=0.028)

        # Curved exhaust header & upswept sport canister
        m.tube((-0.11, -0.22, 0.42), (-0.15, 0.14, 0.30), 0.026, "alloy", sides=7)
        m.tube((-0.15, 0.14, 0.30), (-0.19, back + 0.12, 0.56), 0.046, "alloy", end_radius=0.058, sides=9)
        m.tube((-0.19, back + 0.09, 0.55), (-0.195, back + 0.15, 0.58), 0.040, "trim", sides=8)

        # Sleek streetfighter headlamp cowl + flush dark instrument brow (NO floating vertical glass!)
        m.ellipsoid((0.0, front + 0.12, 0.90), (0.125, 0.105, 0.095), paint, 12, 6)
        m.ellipsoid((0.0, front + 0.02, 0.91), (0.085, 0.048, 0.068), "lamp", 12, 6)
        # Flush dark matte sport meter visor angled cleanly onto headlamp cowl
        visor_grid = [
            [(-0.095, front + 0.06, 0.96), (0.0, front + 0.03, 0.96), (0.095, front + 0.06, 0.96)],
            [(-0.082, front + 0.16, 1.05), (0.0, front + 0.13, 1.07), (0.082, front + 0.16, 1.05)],
        ]
        add_grid_surface(m, visor_grid, "trim", smooth=True, outward=(0.0, -0.7, 0.7))
        visor_back = [[(p[0], p[1] + 0.012, p[2] - 0.008) for p in row] for row in visor_grid]
        add_grid_surface(m, visor_back, "trim", smooth=True, outward=(0.0, 0.7, -0.7))

        grip_y, grip_z = -0.26, 0.99
        m.tube((0.0, front + 0.25, 0.93), (0.0, -0.32, 0.98), 0.026, "trim", sides=7)
        for s in (1, -1):
            m.tube((0.0, -0.32, 0.98), (s * 0.18, -0.30, 0.99), 0.015, "alloy", sides=7)
            m.tube((s * 0.18, -0.30, 0.99), (s * 0.32, grip_y, grip_z), 0.017, "trim", sides=7)
            m.tube((s * 0.22, grip_y - 0.02, grip_z + 0.01), (s * 0.31, grip_y, grip_z + 0.15), 0.009, "trim", sides=5)
            add_chamfer_box(m, (s * 0.33, grip_y + 0.01, grip_z + 0.165), (0.10, 0.030, 0.056), "trim", 0.012)

        m.tube((0.0, 0.72, 0.80), (0.0, back + 0.10, 0.62), 0.020, "trim", sides=6)
        add_chamfer_box(m, (0.0, back + 0.125, 0.63), (0.140, 0.040, 0.058), "red", 0.012)
        m.box((0.0, back + 0.13, 0.50), (0.14, 0.020, 0.095), "pearl", 0)

        a.anchor("RiderSeat", (0.0, 0.18, 0.80))
        a.anchor("LeftGrip", (0.28, grip_y, grip_z))
        a.anchor("RightGrip", (-0.28, grip_y, grip_z))
        a.anchor("LeftFoot", (0.20, 0.06, 0.34))
        a.anchor("RightFoot", (-0.20, 0.06, 0.34))

    return a


# ---------------------------------------------------------------------------
# Marine & Air Vehicles
# ---------------------------------------------------------------------------

def boat(name):
    a = Asset(name)
    m = a.body
    ferry = name == "Ferry"
    length, beam, depth = (16.0, 4.6, 0.75) if ferry else (9.0, 3.3, 0.56)
    deck = 0.81 if ferry else 0.72
    rows = []
    for y, k in [(-0.50, 0.045), (-0.445, 0.47), (-0.34, 0.82), (-0.18, 0.995), (0.31, 1.0), (0.46, 0.92), (0.50, 0.82)]:
        w = beam * 0.5 * k
        sheer = deck + max(0.0, (-y - 0.18) * 0.94)
        rows.append([
            (-w * 0.40, y * length, -depth), (w * 0.40, y * length, -depth),
            (w * 0.86, y * length, -depth * 0.43), (w, y * length, sheer),
            (-w, y * length, sheer), (-w * 0.86, y * length, -depth * 0.43),
        ])
    add_closed_loft(m, rows, "navy" if ferry else "sea", smooth=True)
    for s in (1, -1):
        for i in range(len(rows) - 1):
            p = rows[i][3 if s == 1 else 4]
            q = rows[i + 1][3 if s == 1 else 4]
            m.tube(p, q, 0.058, "pearl", sides=7)
            m.tube((p[0] * 0.982, p[1], p[2] - 0.17), (q[0] * 0.982, q[1], q[2] - 0.17), 0.052, "orange", sides=7)
        rail_w = beam * (0.44 if ferry else 0.40)
        low_y, high_y = (-length * 0.28, length * 0.40)
        for i in range(12):
            y = low_y + (high_y - low_y) * i / 11
            m.tube((s * rail_w, y, deck), (s * rail_w, y, deck + 0.73), 0.023, "alloy", sides=5)
        for h in (0.40, 0.73):
            m.tube((s * rail_w, low_y, deck + h), (s * rail_w, high_y, deck + h), 0.029, "alloy", sides=7)

    if ferry:
        add_chamfer_box(m, (0.0, 0.38, deck + 0.59), (3.86, 9.70, 1.18), "pearl", 0.10)
        sculpt_greenhouse_and_interior(
            a, m, 3.74, deck + 1.00, -4.40, 5.00, deck + 1.17, deck + 1.17, deck + 2.22,
            0.58, 0.22, "pearl",
            hip_z=deck + 1.38, driver_x=0.80, seat_y=-3.40,
            panes=8, open_top=False, wheel_tilt_deg=35.0,
            add_rear_bench=False, seat_mat="navy", tumble=0.14, windshield_bow=0.06,
        )
        add_chamfer_box(m, (0.0, 1.94, 3.16), (2.35, 3.00, 0.24), "sea", 0.08)
        add_chamfer_box(m, (0.0, -2.36, 3.54), (2.52, 2.75, 0.93), "sea", 0.07)
        m.tube((0.0, -0.94, 3.50), (0.0, -0.94, 5.53), 0.065, "alloy", 0.038)
        m.tube((-0.65, -0.94, 4.88), (0.65, -0.94, 4.88), 0.042, "alloy")
        for s in (1, -1):
            label(m, "AURORA FERRY", (s * 1.945, 0.42, 1.22), 0.38, "navy", s * math.pi * 0.5)
            for y in (-3.1, 2.8):
                m.ellipsoid((s * 2.24, y, 0.53), (0.135, 0.22, 0.37), "rubber")
    else:
        add_chamfer_box(m, (0.0, -1.38, 1.29), (2.23, 2.63, 1.16), "pearl", 0.08)
        sculpt_greenhouse_and_interior(
            a, m, 2.18, 1.65, -2.60, -0.10, 1.86, 1.86, 2.66,
            0.32, 0.10, "coral",
            hip_z=1.96, driver_x=0.35, seat_y=-1.60,
            panes=3, open_top=False, wheel_tilt_deg=35.0,
            add_rear_bench=False, seat_mat="cabinDark", tumble=0.10, windshield_bow=0.04,
        )
        for y in (0.89, 1.65, 2.41):
            add_chamfer_box(m, (0.44, y, 0.99), (0.83, 0.62, 0.48), "wood", 0.03)
            add_chamfer_box(m, (0.44, y, 1.25), (0.87, 0.64, 0.064), "ochre", 0.02)
        for s in (1, -1):
            m.tube((s * 1.13, 2.65, deck), (s * 0.75, 1.95, 3.42), 0.065, "ochre")
        m.tube((-0.80, 1.95, 3.42), (0.80, 1.95, 3.42), 0.069, "ochre")
        m.tube((0.0, 1.95, 3.42), (0.0, 3.23, 1.52), 0.019, "steel")
    return a


def helicopter():
    a = Asset("Helicopter")
    m = a.body
    rows = []
    for y, rx, rz, z in [
        (-3.22, 0.12, 0.16, 1.26), (-2.98, 0.65, 0.56, 1.44), (-2.18, 0.99, 0.82, 1.59),
        (-1.00, 1.08, 0.91, 1.64), (0.79, 1.03, 0.82, 1.63), (1.52, 0.80, 0.62, 1.61),
        (2.13, 0.36, 0.37, 1.73), (6.00, 0.13, 0.18, 2.06),
    ]:
        rows.append([(rx * math.cos(j * math.tau / 16), y, z + rz * math.sin(j * math.tau / 16)) for j in range(16)])
    add_closed_loft(m, rows, "sea", smooth=True)
    for k in range(3):
        for j in range(8):
            p = [rows[k][j], rows[k + 1][j], rows[k + 1][j + 1], rows[k][j + 1]]
            center = sum((Vector(v) for v in p), Vector()) / 4
            inset = []
            for v in p:
                v = center.lerp(Vector(v), 0.93)
                v.x *= 1.017
                v.z = 0.025 + v.z
                inset.append(tuple(v))
            m.add(inset, [(0, 1, 2, 3)], "glassLight" if j < 4 else "glass", smooth=True)
    for s in (1, -1):
        m.tube((s * 0.73, -1.24, 1.0), (s * 1.15, -1.24, 0.21), 0.068, "alloy")
        m.tube((s * 0.72, 0.91, 0.98), (s * 1.15, 0.91, 0.21), 0.068, "alloy")
        m.tube((s * 1.15, -2.10, 0.17), (s * 1.15, 1.77, 0.17), 0.075, "trim")
        m.tube((s * 1.15, -2.10, 0.17), (s * 1.15, -2.44, 0.34), 0.075, "trim", 0.059)
        add_chamfer_box(m, (s * 1.005, 0.14, 1.67), (0.055, 1.09, 0.63), "glass", 0.04)
    m.ellipsoid((0.0, -0.08, 2.37), (0.69, 1.08, 0.42), "pearl")
    m.tube((0.0, -0.36, 2.53), (0.0, -0.36, 3.08), 0.115, "steel")
    m.tube((0.0, 5.78, 1.98), (0.0, 6.01, 3.14), 0.17, "sea", 0.09)
    add_chamfer_box(m, (0.0, 4.80, 2.02), (2.46, 0.48, 0.09), "pearl", 0.03)
    for tail in (False, True):
        rotor = MeshBuffer(PALETTE)
        radius = 0.73 if tail else 4.88
        for k in range(3 if tail else 4):
            ang = k * math.tau / (3 if tail else 4)
            cs, sn = math.cos(ang), math.sin(ang)
            def blade(u, v, z):
                return (z, cs * u - sn * v, sn * u + cs * v) if tail else (cs * u - sn * v, sn * u + cs * v, z)
            for lo, hi, paint in [(0.07, 0.92, "trim"), (0.92, 1.0, "ochre")]:
                w = 0.075 if tail else 0.15
                face = [
                    blade(radius * lo, -w, 0.005), blade(radius * hi, -w * 0.73, 0.005),
                    blade(radius * hi, w * 0.53, 0.005), blade(radius * lo, w, 0.005),
                ]
                rotor.add(face, [(0, 1, 2, 3), (3, 2, 1, 0)], paint)
        rotor.ellipsoid((0, 0, 0), (0.085, 0.09, 0.09) if tail else (0.22, 0.22, 0.11), "alloy")
        a.part(rotor, "TailRotor" if tail else "MainRotor", (0.205, 5.98, 2.84) if tail else (0.0, -0.36, 3.08))
    return a


# ---------------------------------------------------------------------------
# Metrics, Studio Showcase & Closeups
# ---------------------------------------------------------------------------

def _asset_metrics(asset, category):
    meshes = [o for o in asset.collection.objects if o.type == "MESH"]
    verts, tris = [], 0
    for mesh_obj in meshes:
        mesh_obj.data.calc_loop_triangles()
        tris += len(mesh_obj.data.loop_triangles)
        for v in mesh_obj.data.vertices:
            verts.append(mesh_obj.matrix_local @ v.co)
    xs = [v.x for v in verts]
    ys = [v.y for v in verts]
    zs = [v.z for v in verts]
    dims = [round(max(xs) - min(xs), 3), round(max(ys) - min(ys), 3), round(max(zs) - min(zs), 3)]
    moving = sorted(
        o.name for o in asset.collection.objects
        if o.name.startswith(("Wheel_", "SteeringWheel_")) or o.name in ("MainRotor", "TailRotor", "PedalCrank")
    )
    return {
        "id": asset.name,
        "category": category,
        "file": f"Assets/03_Xe/Resources/AuroraTraffic/{asset.name}.fbx",
        "dimensions_m": dims,
        "min_z_m": round(min(zs), 3),
        "vertices": len(verts),
        "triangles": tris,
        "moving_parts": moving,
    }


def _studio_material(name, hex_rgb, roughness=0.55, metallic=0.0):
    return material(name, hex_rgb, roughness, metallic)


def _look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def _setup_studio_scene(scene_name, samples):
    scene = bpy.data.scenes.new(scene_name)
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1920
    scene.render.resolution_y = 1080
    scene.render.resolution_percentage = 100
    if hasattr(scene, "eevee"):
        scene.eevee.taa_render_samples = max(16, min(64, samples))
    scene.view_settings.view_transform = (
        "AgX" if "AgX" in bpy.types.ColorManagedViewSettings.bl_rna.properties["view_transform"].enum_items else "Filmic"
    )
    scene.view_settings.exposure = 0.15

    world = bpy.data.worlds.new(scene_name + "_World")
    scene.world = world
    bg_tree = getattr(world, "node_tree", None)
    if bg_tree and bg_tree.nodes.get("Background"):
        bg = bg_tree.nodes["Background"]
        bg.inputs[0].default_value = (0.76, 0.84, 0.91, 1.0)
        bg.inputs[1].default_value = 0.90

    for name, loc, energy, color, target in (
        ("KeySun", (-20.0, -28.0, 30.0), 3.3, (1.0, 0.95, 0.88), (0.0, 0.0, 1.0)),
        ("FillSun", (26.0, -18.0, 20.0), 1.45, (0.80, 0.90, 1.0), (0.0, 0.0, 1.0)),
        ("RimSun", (0.0, 32.0, 18.0), 1.55, (0.92, 0.97, 1.0), (0.0, 0.0, 1.0)),
    ):
        ldata = bpy.data.lights.new(scene_name + "_" + name, "SUN")
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new(scene_name + "_" + name, ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        _look_at(lobj, target)
    return scene


def build_showcase_scene(assets_by_id, samples):
    scene = _setup_studio_scene("01 • Đội phương tiện Aurora", samples)
    plinth_mat = _studio_material("Showcase Plinth", "D4CFC7", 0.62, 0.0)
    trim_mat = _studio_material("Showcase Trim", "9FA7AD", 0.42, 0.08)
    water_mat = _studio_material("Showcase BayWater", "2B6E82", 0.22, 0.10)
    pad_mat = _studio_material("Showcase Helipad", "566068", 0.58, 0.05)

    stage = MeshBuffer({"plinth": plinth_mat, "trim": trim_mat, "water": water_mat, "pad": pad_mat})
    stage.box((0.0, 5.5, -0.25), (56.0, 52.0, 0.50), "plinth")
    stage.box((-11.0, 22.5, -0.04), (17.5, 14.5, 0.12), "water")
    stage.box((-11.0, 15.2, 0.01), (18.0, 0.35, 0.08), "trim")
    stage.tube((12.5, 22.8, 0.0), (12.5, 22.8, 0.09), 5.6, "pad", sides=36)
    stage.finish("Showcase Stage", scene.collection)

    placements = [
        ("Bicycle", (-16.0, -13.5, 0.0), -22.0),
        ("Scooter", (-12.5, -13.5, 0.0), -22.0),
        ("Motorcycle", (-9.0, -13.5, 0.0), -22.0),
        ("Hatchback", (-4.2, -13.2, 0.0), -20.0),
        ("Sedan", (0.8, -13.2, 0.0), -20.0),
        ("Coupe", (5.8, -13.2, 0.0), -20.0),
        ("Convertible", (10.8, -13.2, 0.0), -20.0),
        ("Supercar", (16.0, -13.2, 0.0), -20.0),
        ("Suv", (-15.0, -3.5, 0.0), -18.0),
        ("Minivan", (-9.8, -3.5, 0.0), -18.0),
        ("Pickup", (-4.2, -3.5, 0.0), -18.0),
        ("Taxi", (1.2, -3.5, 0.0), -18.0),
        ("PoliceCar", (6.5, -3.5, 0.0), -18.0),
        ("DeliveryVan", (12.0, -3.5, 0.0), -18.0),
        ("Ambulance", (-13.0, 7.0, 0.0), -18.0),
        ("Bus", (-5.0, 7.2, 0.0), -18.0),
        ("Truck", (4.0, 7.0, 0.0), -18.0),
        ("FireEngine", (12.2, 7.0, 0.0), -18.0),
        ("FishingBoat", (-15.5, 22.0, -0.08), -20.0),
        ("Ferry", (-7.0, 22.8, -0.10), -20.0),
        ("Helicopter", (12.5, 22.8, 1.35), -24.0),
    ]
    for model_id, loc, yaw_deg in placements:
        inst = bpy.data.objects.new("Showcase_" + model_id, None)
        scene.collection.objects.link(inst)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = assets_by_id[model_id].collection
        inst.empty_display_size = 0.25
        inst.location = loc
        inst.rotation_euler = (0.0, 0.0, math.radians(yaw_deg))

    cam_data = bpy.data.cameras.new("FleetCam")
    cam_data.lens = 32.0
    cam_data.clip_end = 400.0
    cam = bpy.data.objects.new("FleetCam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = (0.5, -43.5, 21.5)
    _look_at(cam, (0.5, 3.8, 1.0))
    scene.camera = cam
    scene.render.filepath = str(PREVIEW)
    return scene


def render_closeup_sheet(assets_by_id, out_path, placements, cam_loc, cam_target, lens, samples):
    scene = _setup_studio_scene("CloseupTemp_" + out_path.stem, samples)
    road_mat = _studio_material("CloseupRoad", "5A6168", 0.72, 0.0)
    stage = MeshBuffer({"road": road_mat})
    stage.box((0.0, 0.0, -0.25), (60.0, 50.0, 0.50), "road")
    stage.finish("CloseupStage", scene.collection)

    for model_id, loc, yaw_deg in placements:
        inst = bpy.data.objects.new("Close_" + model_id, None)
        scene.collection.objects.link(inst)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = assets_by_id[model_id].collection
        inst.empty_display_size = 0.2
        inst.location = loc
        inst.rotation_euler = (0.0, 0.0, math.radians(yaw_deg))

    cam_data = bpy.data.cameras.new("CloseCam")
    cam_data.lens = lens
    cam_data.clip_end = 250.0
    cam = bpy.data.objects.new("CloseCam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = cam_loc
    _look_at(cam, cam_target)
    scene.camera = cam
    scene.render.filepath = str(out_path)
    bpy.context.window.scene = scene
    bpy.ops.render.render(write_still=True)
    bpy.data.scenes.remove(scene)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--bus-only", action="store_true")
    parser.add_argument("--samples", type=int, default=32)
    parser.add_argument("--closeups-dir", type=Path, default=None)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    source = bpy.context.scene
    source.name = "00 • Tài sản gốc"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1
    PALETTE.update({k: material("Fleet " + k, *v) for k, v in COLORS.items()})
    for gkey, alpha in (("glass", 0.28), ("glassLight", 0.36)):
        gmat = PALETTE[gkey]
        if hasattr(gmat, "blend_method"):
            gmat.blend_method = "BLEND"
        bsdf = gmat.node_tree.nodes.get("Principled BSDF")
        if bsdf and "Alpha" in bsdf.inputs:
            bsdf.inputs["Alpha"].default_value = alpha

    OUT.mkdir(parents=True, exist_ok=True)
    if args.bus_only:
        commercial("Bus").export()
        return
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)

    builders = (
        [(lambda k=k: two_wheeler(k), "two_wheeler") for k in ("Bicycle", "Scooter", "Motorcycle")]
        + [(lambda k=k, p=p: passenger_car(k, p), "passenger") for k, p in [
            ("Hatchback", "sea"), ("Sedan", "coral"), ("Coupe", "silver"),
            ("Convertible", "crimson"), ("Supercar", "ochre"), ("Suv", "enamel"),
            ("Minivan", "graphite"), ("Pickup", "lime"), ("Taxi", "ochre"), ("PoliceCar", "navy"),
        ]]
        + [(lambda k=k: commercial(k), "commercial") for k in ("DeliveryVan", "Ambulance", "Bus", "Truck", "FireEngine")]
        + [(lambda: boat("FishingBoat"), "marine"), (lambda: boat("Ferry"), "marine"), (helicopter, "air")]
    )

    paint_mats = {
        "Fleet enamel", "Fleet pearl", "Fleet coral", "Fleet ochre", "Fleet sea",
        "Fleet navy", "Fleet silver", "Fleet graphite", "Fleet crimson", "Fleet lime",
    }

    def verify_outward_paint_normals(asset, category):
        if category not in ("passenger", "commercial", "two_wheeler"):
            return
        body_obj = next((o for o in asset.collection.objects if o.type == "MESH" and o.name.startswith("Body_")), None)
        if body_obj is None:
            return
        mesh = body_obj.data
        mats = [mat.name if mat else "" for mat in mesh.materials]
        active_paint = paint_mats - ({"Fleet pearl"} if category == "two_wheeler" else set())
        paint_polys = [p for p in mesh.polygons if p.material_index < len(mats) and mats[p.material_index] in active_paint]
        if not paint_polys:
            return
        xs = [p.center.x for p in paint_polys]
        ys = [p.center.y for p in paint_polys]
        zs = [p.center.z for p in paint_polys]
        min_x, max_x = min(xs), max(xs)
        min_y, max_y = min(ys), max(ys)
        min_z, max_z = min(zs), max(zs)
        cx, cy, cz = 0.5 * (min_x + max_x), 0.5 * (min_y + max_y), 0.5 * (min_z + max_z)

        if category in ("passenger", "commercial"):
            checks = [
                ("top",   [p for p in paint_polys if p.center.z > max_z - 0.022 and abs(p.normal.z) > 0.6], lambda p: p.normal.z > 0.3),
                ("front", [p for p in paint_polys if p.center.y < min_y + 0.020 and abs(p.normal.y) > 0.6], lambda p: p.normal.y < -0.3),
                ("rear",  [p for p in paint_polys if p.center.y > max_y - 0.020 and abs(p.normal.y) > 0.6], lambda p: p.normal.y > 0.3),
                ("left",  [p for p in paint_polys if p.center.x > max_x - 0.014 and abs(p.normal.x) > 0.6], lambda p: p.normal.x > 0.3),
                ("right", [p for p in paint_polys if p.center.x < min_x + 0.014 and abs(p.normal.x) > 0.6], lambda p: p.normal.x < -0.3),
            ]
        else:
            checks = [
                ("front", [p for p in paint_polys if p.center.y < min_y + 0.030 and abs(p.normal.y) > 0.6], lambda p: p.normal.y < -0.3),
                ("rear",  [p for p in paint_polys if p.center.y > max_y - 0.030 and abs(p.normal.y) > 0.6], lambda p: p.normal.y > 0.3),
            ]
        for tag, group, pred in checks:
            if not group:
                continue
            total_area = sum(p.area for p in group)
            ok_area = sum(p.area for p in group if pred(p))
            if total_area > 1e-6 and (ok_area / total_area) < 0.85:
                raise RuntimeError(
                    f"INVERTED EXTERIOR NORMALS on {asset.name} ({tag}): only {ok_area / total_area * 100:.1f}% painted area points outward!"
                )
        total_paint_area = sum(p.area for p in paint_polys)
        radial_ok_area = sum(
            p.area for p in paint_polys
            if p.normal.dot(Vector((p.center.x - cx, p.center.y - cy, p.center.z - cz))) > -0.15
        )
        ratio = radial_ok_area / max(total_paint_area, 1e-6)
        print(f"  [normal-audit] {asset.name:12s}: {ratio * 100:.1f}% painted exterior area outward OK")
        min_ratio = 0.88 if category == "passenger" else 0.78
        if category in ("passenger", "commercial") and ratio < min_ratio:
            raise RuntimeError(f"Low outward paint area ratio on {asset.name}: {ratio:.2%}")

    catalog_rows = []
    assets_by_id = {}
    for i, (fn, cat) in enumerate(builders):
        a = fn()
        root = a.export()
        verify_outward_paint_normals(a, cat)
        catalog_rows.append(_asset_metrics(a, cat))
        a.disambiguate_scene_names()
        offset = (i % 6 * 12, i // 6 * 22, 0)
        root.location = offset
        a.collection.instance_offset = offset
        assets_by_id[a.name] = a

    catalog_data = {
        "collection": "Aurora Island Traffic, Marine & Air Fleet",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "count": len(catalog_rows),
        "assets": catalog_rows,
    }
    CATALOG.write_text(json.dumps(catalog_data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    showcase = build_showcase_scene(assets_by_id, args.samples)
    bpy.context.window.scene = showcase
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE), compress=True)
    if args.render:
        bpy.ops.render.render(write_still=True)
        if args.closeups_dir:
            args.closeups_dir.mkdir(parents=True, exist_ok=True)
            render_closeup_sheet(
                assets_by_id,
                args.closeups_dir / "blender_closeup_cars.png",
                [
                    ("PoliceCar", (-5.4, -1.6, 0.0), -26.0),
                    ("Sedan", (-1.8, -1.6, 0.0), -26.0),
                    ("Hatchback", (1.8, -1.6, 0.0), -26.0),
                    ("Coupe", (5.4, -1.6, 0.0), -26.0),
                    ("Convertible", (-5.4, 4.4, 0.0), -26.0),
                    ("Supercar", (-1.6, 4.4, 0.0), -26.0),
                    ("Taxi", (2.2, 4.4, 0.0), -26.0),
                    ("Suv", (6.0, 4.4, 0.0), -26.0),
                ],
                cam_loc=(0.0, -15.4, 4.1),
                cam_target=(0.1, 1.4, 0.78),
                lens=32.0,
                samples=args.samples,
            )
            render_closeup_sheet(
                assets_by_id,
                args.closeups_dir / "blender_closeup_rear.png",
                [
                    ("PoliceCar", (-5.2, -1.6, 0.0), 152.0),
                    ("Sedan", (-1.7, -1.6, 0.0), 152.0),
                    ("Hatchback", (1.8, -1.6, 0.0), 152.0),
                    ("Supercar", (5.3, -1.6, 0.0), 152.0),
                    ("Pickup", (-4.0, 4.5, 0.0), 152.0),
                    ("Coupe", (0.2, 4.5, 0.0), 152.0),
                    ("Convertible", (4.2, 4.5, 0.0), 152.0),
                ],
                cam_loc=(0.2, -14.8, 3.8),
                cam_target=(0.1, 1.4, 0.80),
                lens=33.0,
                samples=args.samples,
            )
            render_closeup_sheet(
                assets_by_id,
                args.closeups_dir / "blender_closeup_twowheelers.png",
                [
                    ("Bicycle", (-2.2, -0.4, 0.0), -34.0),
                    ("Scooter", (0.0, -0.4, 0.0), -34.0),
                    ("Motorcycle", (2.2, -0.4, 0.0), -34.0),
                    ("Bicycle", (-2.2, 2.2, 0.0), -86.0),
                    ("Scooter", (0.0, 2.2, 0.0), -86.0),
                    ("Motorcycle", (2.2, 2.2, 0.0), -86.0),
                ],
                cam_loc=(0.0, -5.8, 2.0),
                cam_target=(0.0, 0.8, 0.65),
                lens=42.0,
                samples=args.samples,
            )
            render_closeup_sheet(
                assets_by_id,
                args.closeups_dir / "blender_closeup_commercial.png",
                [
                    ("Pickup", (-6.2, -2.5, 0.0), -26.0),
                    ("Minivan", (-2.2, -2.5, 0.0), -26.0),
                    ("DeliveryVan", (2.0, -2.5, 0.0), -26.0),
                    ("Ambulance", (6.2, -2.5, 0.0), -26.0),
                    ("Bus", (-6.2, 5.8, 0.0), -24.0),
                    ("Truck", (0.5, 5.8, 0.0), -24.0),
                    ("FireEngine", (6.8, 5.8, 0.0), -24.0),
                ],
                cam_loc=(0.5, -16.5, 5.2),
                cam_target=(0.2, 2.0, 1.3),
                lens=34.0,
                samples=args.samples,
            )
    print(f"Exported {len(builders)} traffic models to {OUT}, catalog {CATALOG}, and {SOURCE}")


if __name__ == "__main__":
    main()
