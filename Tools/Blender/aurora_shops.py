"""16 distinct specialty shops & coastal residences for Aurora Island. All dimensions are metres.

Coordinate & ground contract (matching FBX export axis_forward="-Z", axis_up="Y"):
- Blender +Z is UP with ground strictly at z = 0.000 (abs(min_z) < 1e-5).
- -Y is FRONT (street-facing facade); +Y is REAR (back_depth_y = +D/2).
- X is centered width [-W/2, +W/2] across ALL floors so adjacent town lots never collide.
- Ground-level walls/plinths (z < 2.60m) sit strictly at min_y = front_plinth_y (-D/2, +-0.02m).
- Upper awnings, canopies, signs, and balconies (z >= 2.65m) may overhang past front_plinth_y
  by up to 0.86m (strictly <= 0.90m).
- Decorative panels, frames, trim, louvers, and signs are offset >= 0.02m from host walls.
- All 4 Residence_* models are purely residential with ZERO commercial signage or branding.
"""

import math
from pathlib import Path

import bpy
from mathutils import Vector

from aurora_geometry import material


# =============================================================================
# EXTENDED MATERIAL PALETTE (in-memory extension without touching aurora_geometry.py)
# =============================================================================
EXTRA_PALETTE_ENTRIES = {
    "cream": ("Kem vani ấm", "F6ECDA", 0.64),
    "terracotta_rose": ("Đất nung hồng", "C96E5B", 0.68),
    "mint": ("Xanh bạc hà pastel", "84C2B1", 0.62),
    "pastel_peach": ("Hồng đào kem", "E8A78E", 0.64),
    "emerald": ("Xanh ngọc lục bảo", "1D7A5B", 0.50),
    "navy": ("Xanh hải quân", "233C56", 0.56),
    "champagne_gold": ("Vàng champagne", "D8B67A", 0.28, 0.68),
    "cyan_glass": ("Kính xanh công nghệ", "3DA4B8", 0.18, 0.36),
    "slate_roof": ("Mái đá phiến xanh than", "3B4852", 0.58, 0.12),
    "race_red": ("Đỏ thể thao", "C82B2B", 0.40, 0.16),
    "olive_shutter": ("Gỗ chớp xanh ô-liu", "556F59", 0.68),
    "floral_pink": ("Hoa hồng phấn", "DF6F88", 0.64),
    "floral_gold": ("Hoa cúc vàng", "E9B949", 0.64),
    "floral_lavender": ("Hoa oải hương", "9D7EC2", 0.64),
    "warm_wood": ("Gỗ sồi mật ong", "B67F52", 0.60),
    "charcoal": ("Thép đen mờ", "1E262B", 0.40, 0.42),
    "brick_warm": ("Gạch đất nung cổ", "A8533F", 0.74),
    "warm_glow": ("Đèn trưng bày ấm", "FFE19A", 0.22, 0.02, 0.80),
}


def extend_palette(palette):
    """Extend a build_palette() dict in memory with specialty shop & residence materials."""
    extended = dict(palette)
    for key, props in EXTRA_PALETTE_ENTRIES.items():
        extended[key] = material(*props)
    return extended


# =============================================================================
# MODEL SPECIFICATIONS
# =============================================================================
SHOP_SPECS = {
    "Shop_Bakery": {
        "label": "Tiệm bánh Aurora",
        "kind": "shop",
        "sign_text": "TIỆM BÁNH AURORA",
        "width": 8.6,
        "depth": 8.6,
        "target_height": 9.8,
        "front_plinth_y": -4.30,
        "back_depth_y": 4.30,
        "floors": 2,
    },
    "Shop_Bookstore": {
        "label": "Nhà sách Hải Vân",
        "kind": "shop",
        "sign_text": "NHÀ SÁCH HẢI VÂN",
        "width": 9.4,
        "depth": 8.8,
        "target_height": 10.6,
        "front_plinth_y": -4.40,
        "back_depth_y": 4.40,
        "floors": 3,
    },
    "Shop_Pharmacy": {
        "label": "Nhà thuốc An Khang",
        "kind": "shop",
        "sign_text": "NHÀ THUỐC AN KHANG",
        "width": 8.2,
        "depth": 8.4,
        "target_height": 11.2,
        "front_plinth_y": -4.20,
        "back_depth_y": 4.20,
        "floors": 3,
    },
    "Shop_Seafood_Bistro": {
        "label": "Nhà hàng Biển Xanh",
        "kind": "shop",
        "sign_text": "NHÀ HÀNG BIỂN XANH",
        "width": 12.4,
        "depth": 9.6,
        "target_height": 9.4,
        "front_plinth_y": -4.80,
        "back_depth_y": 4.80,
        "floors": 2,
    },
    "Shop_Fashion_Boutique": {
        "label": "Thời trang Ánh Dương",
        "kind": "shop",
        "sign_text": "THỜI TRANG ÁNH DƯƠNG",
        "width": 10.2,
        "depth": 9.0,
        "target_height": 12.8,
        "front_plinth_y": -4.50,
        "back_depth_y": 4.50,
        "floors": 3,
    },
    "Shop_EV_Showroom": {
        "label": "Showroom Xe Điện",
        "kind": "shop",
        "sign_text": "SHOWROOM XE ĐIỆN",
        "width": 13.6,
        "depth": 10.0,
        "target_height": 8.8,
        "front_plinth_y": -5.00,
        "back_depth_y": 5.00,
        "floors": 2,
    },
    "Shop_Gelato_Tea": {
        "label": "Trà & Kem Ven Vịnh",
        "kind": "shop",
        "sign_text": "TRÀ & KEM VEN VỊNH",
        "width": 8.0,
        "depth": 8.2,
        "target_height": 8.9,
        "front_plinth_y": -4.10,
        "back_depth_y": 4.10,
        "floors": 2,
    },
    "Shop_Convenience": {
        "label": "Siêu thị Mini 24H",
        "kind": "shop",
        "sign_text": "SIÊU THỊ MINI 24H",
        "width": 10.6,
        "depth": 8.8,
        "target_height": 11.6,
        "front_plinth_y": -4.40,
        "back_depth_y": 4.40,
        "floors": 3,
    },
    "Shop_Electronics": {
        "label": "Trung tâm Công nghệ",
        "kind": "shop",
        "sign_text": "TRUNG TÂM CÔNG NGHỆ",
        "width": 11.4,
        "depth": 9.2,
        "target_height": 13.4,
        "front_plinth_y": -4.60,
        "back_depth_y": 4.60,
        "floors": 3,
    },
    "Shop_Florist_Studio": {
        "label": "Tiệm hoa Đảo Ngọc",
        "kind": "shop",
        "sign_text": "TIỆM HOA ĐẢO NGỌC",
        "width": 8.4,
        "depth": 8.4,
        "target_height": 9.6,
        "front_plinth_y": -4.20,
        "back_depth_y": 4.20,
        "floors": 2,
    },
    "Shop_Art_Gallery": {
        "label": "Phòng tranh Aurora",
        "kind": "shop",
        "sign_text": "PHÒNG TRANH AURORA",
        "width": 10.8,
        "depth": 9.0,
        "target_height": 10.4,
        "front_plinth_y": -4.50,
        "back_depth_y": 4.50,
        "floors": 2,
    },
    "Shop_Sport_Moto": {
        "label": "Thể thao Tốc độ",
        "kind": "shop",
        "sign_text": "THỂ THAO TỐC ĐỘ",
        "width": 11.8,
        "depth": 9.4,
        "target_height": 11.0,
        "front_plinth_y": -4.70,
        "back_depth_y": 4.70,
        "floors": 3,
    },
    "Residence_Limestone_Villa": {
        "label": "Biệt thự phố đá vôi",
        "kind": "residence",
        "sign_text": None,
        "width": 8.8,
        "depth": 9.0,
        "target_height": 11.4,
        "front_plinth_y": -4.50,
        "back_depth_y": 4.50,
        "floors": 3,
    },
    "Residence_Terracotta_Row": {
        "label": "Nhà phố đất nung 4 tầng",
        "kind": "residence",
        "sign_text": None,
        "width": 7.8,
        "depth": 8.8,
        "target_height": 14.2,
        "front_plinth_y": -4.40,
        "back_depth_y": 4.40,
        "floors": 4,
    },
    "Residence_Modern_Loft": {
        "label": "Nhà phố đương đại 4 tầng",
        "kind": "residence",
        "sign_text": None,
        "width": 9.6,
        "depth": 9.2,
        "target_height": 14.8,
        "front_plinth_y": -4.60,
        "back_depth_y": 4.60,
        "floors": 4,
    },
    "Residence_Corner_Midrise": {
        "label": "Chung cư ven vịnh 5 tầng",
        "kind": "residence",
        "sign_text": None,
        "width": 15.6,
        "depth": 11.0,
        "target_height": 18.2,
        "front_plinth_y": -5.50,
        "back_depth_y": 5.50,
        "floors": 5,
    },
}


# =============================================================================
# SHARED GEOMETRY & ARCHITECTURAL PRIMITIVES
# =============================================================================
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


def _newell_area2(pts, idx):
    nx = ny = nz = 0.0
    m = len(idx)
    for k in range(m):
        p0 = pts[idx[k]]
        p1 = pts[idx[(k + 1) % m]]
        nx += (p0[1] - p1[1]) * (p0[2] + p1[2])
        ny += (p0[2] - p1[2]) * (p0[0] + p1[0])
        nz += (p0[0] - p1[0]) * (p0[1] + p1[1])
    return math.sqrt(nx * nx + ny * ny + nz * nz)


def add_text_fit(mesh, label, center_x, y_plane, center_z, max_w, max_h, size, mat, typeface=None):
    """Create crisp Vietnamese font mesh facing -Y centered at (center_x, y_plane, center_z)."""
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
            if len(idx) < 3 or len(set(idx)) != len(idx):
                continue
            if _newell_area2(transformed, idx) > 2e-6:
                valid_faces.append(idx)
        if valid_faces:
            mesh.add(transformed, valid_faces, mat)
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(font)


def sign_board(mesh, label, x, y_text, z, board_w, board_h, size,
               bg="dark", fg="white", depth=0.14, accent=None, typeface=None):
    """Sign backing board + proud text (0.035m proud of board front) + optional top/bottom trim rails."""
    board_front = y_text + 0.035
    board_cy = board_front + depth * 0.5
    mesh.box((x, board_cy, z), (board_w, depth, board_h), bg, min(0.03, depth * 0.22))
    if accent is not None:
        rail_y = board_front - 0.014
        for edge in (-1, 1):
            mesh.box((x, rail_y, z + edge * (board_h * 0.5 - 0.04)), (board_w - 0.06, 0.028, 0.055), accent)
    add_text_fit(
        mesh, label, x, y_text, z,
        max_w=board_w - 0.44, max_h=board_h - 0.20,
        size=size, mat=fg, typeface=typeface,
    )


def ground_plinth(mesh, w, d, height=0.28, mat="sandstone", cap_mat="limestone"):
    """Exact sidewalk-flush plinth [-w/2, +w/2] x [-d/2, +d/2] sitting dead flat at z = 0.000."""
    mesh.box((0.0, 0.0, height * 0.5), (w, d, height), mat, bevel=0.0)
    if cap_mat is not None:
        mesh.box((0.0, 0.0, height + 0.025), (w - 0.04, d - 0.04, 0.05), cap_mat, bevel=0.0)


def front_window(mesh, x, y_wall, z, width, height, glass="glass", frame="dark",
                 divisions=2, sill_mat="warm_white", transom=True):
    """Front (-Y) recessed window projecting max 0.18m forward from y_wall (safe inside front_plinth_y)."""
    mesh.box((x, y_wall - 0.03, z), (width + 0.14, 0.08, height + 0.14), "recess")
    mesh.box((x, y_wall - 0.09, z), (width, 0.035, height), glass)
    mesh.box((x, y_wall - 0.13, z + height * 0.5), (width + 0.10, 0.08, 0.055), frame)
    mesh.box((x, y_wall - 0.13, z - height * 0.5), (width + 0.10, 0.08, 0.055), frame)
    for i in range(divisions + 1):
        xx = x - width * 0.5 + width * i / divisions
        mesh.box((xx, y_wall - 0.13, z), (0.052, 0.08, height), frame)
    if transom and height > 1.35:
        mesh.box((x, y_wall - 0.12, z + height * 0.28), (width, 0.06, 0.04), frame)
    if sill_mat is not None:
        mesh.box((x, y_wall - 0.135, z - height * 0.5 - 0.045), (width + 0.22, 0.11, 0.075), sill_mat)


def mullioned_shop_window(mesh, x, y_wall, z, width, height, glass="glass_light", frame="wood",
                          cols=4, rows=3, sill_mat="sandstone"):
    """Classic multi-pane mullioned bookshop/conservatory display window (projects max 0.18m)."""
    mesh.box((x, y_wall - 0.03, z), (width + 0.16, 0.08, height + 0.16), "recess")
    mesh.box((x, y_wall - 0.085, z), (width, 0.035, height), glass)
    # Outer frame
    mesh.box((x, y_wall - 0.13, z + height * 0.5), (width + 0.12, 0.09, 0.07), frame)
    mesh.box((x, y_wall - 0.13, z - height * 0.5), (width + 0.12, 0.09, 0.07), frame)
    for i in range(cols + 1):
        xx = x - width * 0.5 + width * i / cols
        thick = 0.065 if i in (0, cols) else 0.036
        mesh.box((xx, y_wall - 0.13, z), (thick, 0.08, height), frame)
    for r in range(1, rows):
        zz = z - height * 0.5 + height * r / rows
        mesh.box((x, y_wall - 0.125, zz), (width, 0.06, 0.034), frame)
    if sill_mat is not None:
        mesh.box((x, y_wall - 0.14, z - height * 0.5 - 0.05), (width + 0.22, 0.12, 0.08), sill_mat)


def arched_window(mesh, x, y_wall, z_bot, width, rect_h, arch_r=None, glass="glass_light",
                  frame="dark", surround="cream", divisions=2, segs=8, sill_mat="sandstone"):
    """True segmented semi-circular arched window + stone surround (projects max 0.18m from y_wall)."""
    if arch_r is None:
        arch_r = width * 0.5
    z_spring = z_bot + rect_h
    # Lower rectangular recessed backing & glass
    mesh.box((x, y_wall - 0.03, z_bot + rect_h * 0.5), (width + 0.14, 0.08, rect_h + 0.06), "recess")
    mesh.box((x, y_wall - 0.085, z_bot + rect_h * 0.5), (width, 0.035, rect_h), glass)
    # Vertical jambs & mullions on rect portion
    for i in range(divisions + 1):
        xx = x - width * 0.5 + width * i / divisions
        mesh.box((xx, y_wall - 0.125, z_bot + rect_h * 0.5), (0.05, 0.075, rect_h), frame)
    mesh.box((x, y_wall - 0.125, z_spring), (width + 0.08, 0.075, 0.05), frame)
    mesh.box((x, y_wall - 0.125, z_bot), (width + 0.08, 0.075, 0.05), frame)
    # Side masonry surround piers
    for side in (-1, 1):
        mesh.box((x + side * (width * 0.5 + 0.09), y_wall - 0.135, z_bot + rect_h * 0.5),
                 (0.14, 0.10, rect_h + 0.04), surround)
    # Semi-circular glass fanlight & stone arch voussoir ring (watertight prisms!)
    inner_r = width * 0.5
    outer_r = inner_r + 0.16
    for k in range(segs):
        a0 = math.pi * (1.0 - k / segs)
        a1 = math.pi * (1.0 - (k + 1) / segs)
        ix0, iz0 = x + inner_r * math.cos(a0), z_spring + arch_r * math.sin(a0)
        ix1, iz1 = x + inner_r * math.cos(a1), z_spring + arch_r * math.sin(a1)
        ox0, oz0 = x + outer_r * math.cos(a0), z_spring + (arch_r + 0.16) * math.sin(a0)
        ox1, oz1 = x + outer_r * math.cos(a1), z_spring + (arch_r + 0.16) * math.sin(a1)
        # Glass fanlight wedge (built as clean 4-corner prism from spring center band to arc)
        cx0 = x + 0.04 * math.cos(a0)
        cx1 = x + 0.04 * math.cos(a1)
        prism(
            mesh,
            [(cx0, y_wall - 0.10, z_spring), (cx1, y_wall - 0.10, z_spring),
             (cx1, y_wall - 0.06, z_spring), (cx0, y_wall - 0.06, z_spring)],
            [(ix0, y_wall - 0.10, iz0), (ix1, y_wall - 0.10, iz1),
             (ix1, y_wall - 0.06, iz1), (ix0, y_wall - 0.06, iz0)],
            glass,
        )
        # Stone arch surround ring
        prism(
            mesh,
            [(ix0, y_wall - 0.17, iz0), (ix1, y_wall - 0.17, iz1),
             (ix1, y_wall - 0.06, iz1), (ix0, y_wall - 0.06, iz0)],
            [(ox0, y_wall - 0.17, oz0), (ox1, y_wall - 0.17, oz1),
             (ox1, y_wall - 0.06, oz1), (ox0, y_wall - 0.06, oz0)],
            surround,
        )
        # Inner dark frame tube following arch
        mesh.tube((ix0, y_wall - 0.13, iz0), (ix1, y_wall - 0.13, iz1), 0.028, frame, sides=6)
    # Keystone accent at apex
    mesh.box((x, y_wall - 0.15, z_spring + arch_r + 0.09), (0.18, 0.10, 0.22), surround)
    if sill_mat is not None:
        mesh.box((x, y_wall - 0.14, z_bot - 0.05), (width + 0.34, 0.11, 0.08), sill_mat)


def shuttered_window(mesh, x, y_wall, z, width, height, shutter_mat="olive_shutter",
                     glass="glass_light", frame="wood", sill_mat="warm_white"):
    """Coastal residential window with flanking louvered wooden shutters (projects max 0.18m)."""
    front_window(mesh, x, y_wall, z, width, height, glass=glass, frame=frame, divisions=2, sill_mat=sill_mat)
    shutter_w = min(0.42, width * 0.36)
    slat_count = max(6, int(height / 0.18))
    for side in (-1, 1):
        sx = x + side * (width * 0.5 + shutter_w * 0.5 + 0.09)
        mesh.box((sx, y_wall - 0.07, z), (shutter_w, 0.06, height), shutter_mat)
        for k in range(slat_count):
            sz = z - height * 0.43 + (height * 0.86) * k / (slat_count - 1)
            mesh.box((sx, y_wall - 0.115, sz), (shutter_w - 0.07, 0.03, 0.035), "warm_white")


def colorful_flowerbox(mesh, x, y, z_bot, width, box_mat="roof",
                       bloom_mats=("floral_pink", "floral_gold", "floral_lavender")):
    """Lively coastal window flowerbox with layered foliage and vibrant blossom clusters."""
    bh = 0.26
    mesh.box((x, y, z_bot + bh * 0.5), (width, 0.28, bh), box_mat, 0.03)
    mesh.box((x, y, z_bot + bh + 0.018), (width + 0.05, 0.31, 0.036), "sandstone")
    count = max(4, int(width / 0.22))
    for i in range(count):
        t = (i / (count - 1) - 0.5) if count > 1 else 0.0
        xx = x + t * (width - 0.18)
        mesh.ellipsoid(
            (xx, y, z_bot + bh + 0.14 + 0.03 * (i % 2)),
            (0.13, 0.14, 0.13),
            "palm_light" if i % 2 else "palm_dark",
            7, 5,
        )
        bmat = bloom_mats[i % len(bloom_mats)]
        mesh.ellipsoid(
            (xx + 0.03 * (1 if i % 2 else -1), y - 0.05, z_bot + bh + 0.22 + 0.03 * ((i + 1) % 2)),
            (0.08, 0.08, 0.075),
            bmat,
            6, 4,
        )


def upper_awning(mesh, x, y_wall, z_top, width, depth, mat1, mat2="cream", stripes=11):
    """Watertight 3D striped coastal awning. Keep z_top >= 3.20m so lowest vertex >= 2.70m > 2.65m."""
    w = width / stripes
    thick = 0.045
    drop = 0.26
    for i in range(stripes):
        left = x - width * 0.5 + w * i
        key = mat1 if i % 2 == 0 else mat2
        prism(
            mesh,
            [(left, y_wall - depth, z_top - drop - thick), (left + w, y_wall - depth, z_top - drop - thick),
             (left + w, y_wall, z_top - thick), (left, y_wall, z_top - thick)],
            [(left, y_wall - depth, z_top - drop), (left + w, y_wall - depth, z_top - drop),
             (left + w, y_wall, z_top), (left, y_wall, z_top)],
            key,
        )
        mesh.box((left + w * 0.5, y_wall - depth, z_top - drop - 0.09), (w, 0.05, 0.16), key)
    mesh.tube((x - width * 0.5, y_wall - depth, z_top - drop - 0.02),
              (x + width * 0.5, y_wall - depth, z_top - drop - 0.02), 0.024, "dark", sides=8)
    for xx in (x - width * 0.5 + 0.14, x + width * 0.5 - 0.14):
        mesh.tube((xx, y_wall, z_top - 0.48), (xx, y_wall - depth, z_top - drop - 0.02), 0.022, "hardware", sides=8)


def wrought_balcony(mesh, x, y_wall, z_slab, width, depth=0.72, deck_mat="cement",
                    rail_mat="dark", flowers=False, bloom_mats=("floral_pink", "floral_gold")):
    """Wrought-iron upper balcony (z_slab >= 3.10m). Front reaches y_wall - depth."""
    front = y_wall - depth
    mesh.box((x, y_wall - depth * 0.5, z_slab), (width, depth + 0.08, 0.18), deck_mat, 0.025)
    mesh.box((x, y_wall - depth * 0.5, z_slab + 0.10), (width - 0.08, depth - 0.04, 0.04), "sandstone")
    rail_z = z_slab + 0.94
    mid_z = z_slab + 0.22
    mesh.box((x, front, rail_z), (width, 0.055, 0.055), rail_mat)
    mesh.box((x, front, mid_z), (width, 0.045, 0.04), rail_mat)
    posts = max(7, int(width / 0.34) + 1)
    for i in range(posts):
        xx = x - width * 0.5 + 0.04 + (width - 0.08) * i / (posts - 1)
        mesh.box((xx, front, z_slab + 0.55), (0.030, 0.030, 0.78), rail_mat)
    for side in (-1, 1):
        xx = x + side * (width * 0.5 - 0.03)
        mesh.box((xx, y_wall - depth * 0.5, rail_z), (0.052, depth, 0.052), rail_mat)
        for k in range(3):
            yy = y_wall - depth * (k + 0.5) / 3.0
            mesh.box((xx, yy, z_slab + 0.55), (0.030, 0.030, 0.76), rail_mat)
    if flowers:
        colorful_flowerbox(mesh, x, front + 0.19, z_slab + 0.12, min(width * 0.48, 1.35),
                           box_mat="roof", bloom_mats=bloom_mats)


def pitched_tile_roof(mesh, w, d, z_eave, ridge_h, roof_mat="roof", gable_mat="cream",
                      fascia_mat="warm_wood", overhang_front=0.36):
    """Watertight pitched coastal tile roof with ridge running along X, strictly within [-w/2, +w/2] & y <= +d/2."""
    hx = w * 0.5 - 0.02
    y_front = -d * 0.5 - overhang_front
    y_back = d * 0.5 - 0.02
    y_ridge = 0.5 * (y_front + y_back)
    z_top = z_eave + ridge_h
    thick = 0.16
    # Front slope (-Y)
    prism(
        mesh,
        [(-hx, y_front, z_eave - thick), (hx, y_front, z_eave - thick),
         (hx, y_ridge, z_top - thick), (-hx, y_ridge, z_top - thick)],
        [(-hx, y_front, z_eave), (hx, y_front, z_eave),
         (hx, y_ridge, z_top), (-hx, y_ridge, z_top)],
        roof_mat,
    )
    # Rear slope (+Y)
    prism(
        mesh,
        [(-hx, y_ridge, z_top - thick), (hx, y_ridge, z_top - thick),
         (hx, y_back, z_eave - thick), (-hx, y_back, z_eave - thick)],
        [(-hx, y_ridge, z_top), (hx, y_ridge, z_top),
         (hx, y_back, z_eave), (-hx, y_back, z_eave)],
        roof_mat,
    )
    # Standing tile ribs
    rib_count = max(14, int(w / 0.42))
    for i in range(rib_count):
        rx = -hx + 0.18 + (2 * hx - 0.36) * i / (rib_count - 1)
        mesh.tube((rx, y_front + 0.05, z_eave + 0.02), (rx, y_ridge, z_top + 0.02), 0.042, roof_mat, sides=6)
        mesh.tube((rx, y_back - 0.05, z_eave + 0.02), (rx, y_ridge, z_top + 0.02), 0.042, roof_mat, sides=6)
    mesh.tube((-hx + 0.04, y_ridge, z_top + 0.05), (hx - 0.04, y_ridge, z_top + 0.05), 0.085, roof_mat, sides=8)
    # Solid watertight gable end walls
    for side in (-1, 1):
        gx_in = side * (hx - 0.34)
        gx_out = side * (hx - 0.08)
        xa, xb = (gx_in, gx_out) if side > 0 else (gx_out, gx_in)
        prism(
            mesh,
            [(xa, y_front + 0.25, z_eave - thick), (xb, y_front + 0.25, z_eave - thick),
             (xb, y_back - 0.20, z_eave - thick), (xa, y_back - 0.20, z_eave - thick)],
            [(xa, y_ridge - 0.12, z_top - 0.08), (xb, y_ridge - 0.12, z_top - 0.08),
             (xb, y_ridge + 0.12, z_top - 0.08), (xa, y_ridge + 0.12, z_top - 0.08)],
            gable_mat,
        )
    # Timber eave fascia boards
    mesh.box((0.0, y_front + 0.05, z_eave - 0.12), (2 * hx, 0.10, 0.16), fascia_mat)
    mesh.box((0.0, y_back - 0.05, z_eave - 0.12), (2 * hx, 0.10, 0.16), fascia_mat)


def hipped_mansard_roof(mesh, w, d, z_eave, height, roof_mat="slate_roof",
                        trim_mat="warm_white", top_inset=1.35):
    """Watertight 4-sided pitched mansard / hipped cap strictly within [-w/2, +w/2] x [-d/2, +d/2]."""
    hx, hy = w * 0.5 - 0.03, d * 0.5 - 0.03
    tx = max(0.5, hx - top_inset)
    ty = max(0.5, hy - top_inset)
    prism(
        mesh,
        [(-hx, -hy, z_eave), (hx, -hy, z_eave), (hx, hy, z_eave), (-hx, hy, z_eave)],
        [(-tx, -ty, z_eave + height), (tx, -ty, z_eave + height),
         (tx, ty, z_eave + height), (-tx, ty, z_eave + height)],
        roof_mat,
    )
    mesh.box((0.0, 0.0, z_eave + height + 0.04), (tx * 2.0 + 0.14, ty * 2.0 + 0.14, 0.08), trim_mat)


def side_windows_both(mesh, half_w_body, stations, levels, width=1.05, height=1.50,
                      glass="glass", frame="dark", sill="cement"):
    """Side windows on both +X and -X walls (projects 0.17m outward; keep half_w_body <= W/2 - 0.19)."""
    for side in (-1, 1):
        xw = side * half_w_body
        for z in levels:
            for i, y in enumerate(stations):
                mesh.box((xw + side * 0.03, y, z), (0.08, width + 0.14, height + 0.14), "recess")
                mesh.box((xw + side * 0.085, y, z), (0.035, width, height),
                         glass if i % 2 == 0 else "glass_dark")
                for edge in (-1, 1):
                    mesh.box((xw + side * 0.12, y + edge * width * 0.5, z), (0.065, 0.045, height), frame)
                mesh.box((xw + side * 0.12, y, z + height * 0.5), (0.065, width + 0.08, 0.045), frame)
                mesh.box((xw + side * 0.125, y, z - height * 0.5 - 0.04), (0.09, width + 0.18, 0.08), sill)


def rear_windows_grid(mesh, rear_wall_y, xs, levels, width=1.35, height=1.50,
                      glass="glass", frame="dark", sill="cement"):
    """Finished +Y rear elevation windows (projects +0.17m; keep rear_wall_y <= +D/2 - 0.19)."""
    for z in levels:
        for i, x in enumerate(xs):
            mesh.box((x, rear_wall_y + 0.03, z), (width + 0.14, 0.08, height + 0.14), "recess")
            mesh.box((x, rear_wall_y + 0.085, z), (width, 0.035, height),
                     glass if i % 2 == 0 else "glass_dark")
            for edge in (-1, 1):
                mesh.box((x + edge * width * 0.5, rear_wall_y + 0.12, z), (0.045, 0.065, height), frame)
            mesh.box((x, rear_wall_y + 0.12, z + height * 0.5), (width + 0.08, 0.065, 0.045), frame)
            mesh.box((x, rear_wall_y + 0.125, z - height * 0.5 - 0.04), (width + 0.18, 0.09, 0.08), sill)


def checkered_strip(mesh, x_start, y_front, z_bottom, cols, rows, tile_w, tile_h):
    """Crisp black-and-white motorsport checkered graphic proud on -Y face."""
    depth = 0.032
    y_center = y_front + depth * 0.5
    for c in range(cols):
        for r in range(rows):
            mat = "charcoal" if (c + r) % 2 == 0 else "white"
            mesh.box(
                (x_start + (c + 0.5) * tile_w, y_center, z_bottom + (r + 0.5) * tile_h),
                (tile_w - 0.004, depth, tile_h - 0.004),
                mat,
            )


# =============================================================================
# 1. SHOP_BAKERY ("TIỆM BÁNH AURORA") — W=8.6, D=8.6, H~9.8, front=-4.30
# =============================================================================
def shop_bakery(mesh, typeface=None):
    w, d = 8.6, 8.6
    fy = -d * 0.5  # -4.30
    ground_plinth(mesh, w, d, 0.28, "sandstone", "cream")

    # Ground floor body (recessed 0.20m in front so arched display frames sit flush inside fy!)
    y_gf = fy + 0.22  # -4.08
    mesh.box((0.0, 0.02, 1.88), (w - 0.36, d - 0.44, 3.20), "cream", 0.04)
    # Corner & bay masonry piers flush at fy = -4.30
    for px, pw in ((-3.95, 0.70), (1.05, 0.52), (3.95, 0.70)):
        mesh.box((px, fy + 0.22, 1.88), (pw, 0.44, 3.20), "cream")
        mesh.box((px, fy + 0.05, 0.65), (pw - 0.04, 0.10, 0.70), "sandstone")
    # Stallriser masonry apron under pastry windows flush at fy + 0.06
    mesh.box((-1.45, fy + 0.14, 0.58), (4.40, 0.24, 0.60), "terracotta_rose")

    # Two charming arched pastry display windows with warm backlit bakery shelves
    for wx in (-2.55, -0.35):
        arched_window(mesh, wx, y_gf, 0.88, width=1.65, rect_h=1.22, arch_r=0.72,
                      glass="glass_light", frame="warm_wood", surround="terracotta_rose",
                      divisions=2, segs=8, sill_mat="sandstone")
        # Warm backlit pastry display strip visible right behind the glass
        mesh.box((wx, y_gf - 0.06, 1.38), (1.42, 0.03, 0.12), "warm_glow")
        mesh.box((wx, y_gf - 0.06, 1.76), (1.42, 0.03, 0.10), "warm_glow")

    # Arched bakery entrance door on the right (x = 2.50)
    arched_window(mesh, 2.50, y_gf, 0.32, width=1.42, rect_h=1.78, arch_r=0.62,
                  glass="glass_dark", frame="wood", surround="terracotta_rose",
                  divisions=2, segs=8, sill_mat=None)
    mesh.box((2.10, y_gf - 0.16, 1.18), (0.045, 0.045, 0.34), "champagne_gold")

    # Coral-white striped awning strictly at z >= 2.74m (overhanging 0.78m past fy)
    upper_awning(mesh, -1.45, fy + 0.02, 3.22, width=4.85, depth=0.78,
                 mat1="fabric_coral", mat2="cream", stripes=11)

    # Belt cornice + Hero Sign "TIỆM BÁNH AURORA" (high contrast, cleanly clear of Floor 2 balcony!)
    mesh.box((0.0, -0.02, 3.52), (w - 0.10, d - 0.12, 0.24), "sandstone", 0.025)
    sign_board(mesh, "TIỆM BÁNH AURORA", 0.0, fy - 0.34, 3.68,
               board_w=6.50, board_h=0.64, size=0.44,
               bg="dark", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)

    # Floor 2 (z in [3.64, 6.95]) warm cream with terracotta corner quoins & wrought-iron balcony
    mesh.box((0.0, 0.02, 5.30), (w - 0.40, d - 0.44, 3.32), "cream", 0.05)
    for side in (-1, 1):
        for q in range(4):
            mesh.box((side * (w * 0.5 - 0.24), fy + 0.20, 4.25 + q * 0.72),
                     (0.36, 0.16, 0.40), "terracotta_rose")
    # Center French doors + wrought-iron balcony raised cleanly above sign top (z_slab = 4.30m)
    arched_window(mesh, 0.0, y_gf, 4.38, width=2.40, rect_h=1.35, arch_r=0.72,
                  glass="glass", frame="warm_wood", surround="terracotta_rose", divisions=3, sill_mat=None)
    wrought_balcony(mesh, 0.0, fy + 0.05, 4.30, width=3.80, depth=0.62,
                    deck_mat="sandstone", rail_mat="dark", flowers=True,
                    bloom_mats=("floral_pink", "floral_gold"))
    for fx in (-2.85, 2.85):
        front_window(mesh, fx, y_gf, 5.38, 1.28, 1.48, glass="glass_light", frame="warm_wood",
                     divisions=2, sill_mat="sandstone")
        colorful_flowerbox(mesh, fx, fy - 0.04, 4.32, 1.18, box_mat="roof",
                           bloom_mats=("floral_gold", "floral_pink"))

    # Upper cornice & pitched terracotta tile roof with arched gable oculus & brick chimney
    mesh.box((0.0, -0.02, 7.02), (w - 0.08, d - 0.08, 0.24), "warm_white", 0.025)
    pitched_tile_roof(mesh, w, d, z_eave=7.18, ridge_h=2.48, roof_mat="roof",
                      gable_mat="cream", fascia_mat="warm_wood", overhang_front=0.38)
    # Charming brick bakery chimney rising to exact H ~ 9.80m
    mesh.box((2.55, 1.45, 8.75), (0.86, 0.86, 2.04), "brick_warm", 0.025)
    mesh.box((2.55, 1.45, 9.78), (0.98, 0.98, 0.10), "sandstone")

    # Side & rear elevations
    side_windows_both(mesh, w * 0.5 - 0.20, (-2.0, 0.6, 2.6), (1.95, 5.25), width=1.10, height=1.45,
                      glass="glass", frame="warm_wood")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.4, 0.0, 2.4), (1.95, 5.25), width=1.35, height=1.45,
                      glass="glass_dark", frame="warm_wood")


# =============================================================================
# 2. SHOP_BOOKSTORE ("NHÀ SÁCH HẢI VÂN") — W=9.4, D=8.8, H~10.6, front=-4.40
# =============================================================================
def shop_bookstore(mesh, typeface=None):
    w, d = 9.4, 8.8
    fy = -d * 0.5  # -4.40
    ground_plinth(mesh, w, d, 0.28, "sandstone", "wood")

    # Classic oiled-wood ground bookshop storefront (y_gf recessed 0.22m so mullioned frames stay inside fy)
    y_gf = fy + 0.22  # -4.18
    mesh.box((0.0, 0.02, 1.94), (w - 0.36, d - 0.44, 3.32), "wood", 0.04)
    # Carved oiled-wood pilasters flush at fy = -4.40
    for px in (-4.42, -1.25, 1.25, 4.42):
        pw = 0.56 if abs(px) > 3.0 else 0.42
        mesh.box((px, fy + 0.20, 1.94), (pw, 0.40, 3.32), "wood")
        mesh.box((px, fy + 0.03, 0.60), (pw - 0.04, 0.06, 0.64), "dark")
    # Classic timber wainscoted stallrisers beneath display bays
    for sx in (-2.85, 2.85):
        mesh.box((sx, fy + 0.12, 0.58), (2.75, 0.20, 0.60), "wood")
        mesh.box((sx, fy + 0.015, 0.58), (2.40, 0.03, 0.36), "warm_wood")
        mullioned_shop_window(mesh, sx, y_gf, 1.96, width=2.55, height=2.12,
                              glass="glass_light", frame="warm_wood", cols=4, rows=3, sill_mat="wood")
        # Warm bookshelf silhouette strips behind glass
        for sz in (1.35, 1.85, 2.35):
            mesh.box((sx, y_gf - 0.055, sz), (2.30, 0.025, 0.10), "warm_glow")

    # Recessed central bookshop double entry doors
    mullioned_shop_window(mesh, 0.0, y_gf + 0.18, 1.52, width=1.85, height=2.45,
                          glass="glass_dark", frame="warm_wood", cols=2, rows=3, sill_mat=None)
    for dx in (-0.12, 0.12):
        mesh.box((dx, y_gf + 0.02, 1.20), (0.04, 0.045, 0.36), "champagne_gold")

    # Heavy timber entablature + Hero Sign "NHÀ SÁCH HẢI VÂN" + 3 brass goose-neck lamps (z >= 3.60m)
    mesh.box((0.0, -0.06, 3.68), (w - 0.06, d - 0.08, 0.36), "wood", 0.03)
    sign_board(mesh, "NHÀ SÁCH HẢI VÂN", 0.0, fy - 0.28, 3.84,
               board_w=7.20, board_h=0.72, size=0.48,
               bg="dark", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)
    for lx in (-2.4, 0.0, 2.4):
        mesh.tube((lx, fy - 0.10, 4.28), (lx, fy - 0.56, 4.44), 0.025, "champagne_gold", sides=6)
        mesh.tube((lx, fy - 0.56, 4.44), (lx, fy - 0.56, 4.30), 0.085, "dark", 0.04, 10)
        mesh.ellipsoid((lx, fy - 0.56, 4.26), (0.06, 0.06, 0.04), "warm_glow", 8, 5)

    # Floors 2 & 3 (z in [3.86, 9.25]): Bay-teal plaster + limestone pilasters & mullioned windows
    mesh.box((0.0, 0.02, 6.56), (w - 0.40, d - 0.44, 5.40), "plaster_teal", 0.05)
    mesh.box((0.0, 0.0, 6.55), (w - 0.24, d - 0.28, 0.20), "limestone")
    for px in (-4.42, -1.55, 1.55, 4.42):
        mesh.box((px, fy + 0.16, 6.56), (0.34, 0.18, 5.30), "limestone")
    for floor_z in (5.25, 7.90):
        for wx in (-2.98, 0.0, 2.98):
            mullioned_shop_window(mesh, wx, y_gf, floor_z, width=1.82, height=1.75,
                                  glass="glass" if floor_z < 6.5 else "glass_light",
                                  frame="warm_wood", cols=3, rows=2, sill_mat="limestone")
            # Slim wrought-iron Juliette bar + window planter on Floor 2
            mesh.box((wx, fy - 0.06, floor_z - 0.48), (1.92, 0.04, 0.04), "dark")
            for k in range(5):
                mesh.box((wx - 0.84 + k * 0.42, fy - 0.06, floor_z - 0.68), (0.028, 0.028, 0.40), "dark")

    # Signature carved bracketed timber cornice overhanging 0.55m forward + steeped slate hipped cap (H = 10.60m)
    mesh.box((0.0, -0.26, 9.38), (w - 0.04, d + 0.46, 0.28), "wood", 0.03)
    mesh.box((0.0, -0.30, 9.56), (w - 0.02, d + 0.52, 0.14), "warm_wood")
    for k in range(11):
        cx = -4.25 + k * 0.85
        mesh.box((cx, fy - 0.24, 9.10), (0.14, 0.42, 0.34), "wood")
    hipped_mansard_roof(mesh, w - 0.12, d - 0.16, z_eave=9.62, height=0.88,
                        roof_mat="slate_roof", trim_mat="champagne_gold", top_inset=1.45)
    # Brass rooftop skylight crest reaching 10.60m
    mesh.box((0.0, 0.0, 10.56), (3.60, 1.40, 0.08), "champagne_gold")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.2, 0.2, 2.4), (1.95, 5.25, 7.90),
                      width=1.12, height=1.45, glass="glass", frame="warm_wood")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.8, 0.0, 2.8), (1.95, 5.25, 7.90),
                      width=1.40, height=1.45, glass="glass_dark", frame="warm_wood")


# =============================================================================
# 3. SHOP_PHARMACY ("NHÀ THUỐC AN KHANG") — W=8.2, D=8.4, H~11.2, front=-4.20
# =============================================================================
def shop_pharmacy(mesh, typeface=None):
    w, d = 8.2, 8.4
    fy = -d * 0.5  # -4.20
    ground_plinth(mesh, w, d, 0.26, "cement", "white")

    y_gf = fy + 0.22  # -3.98
    # Ground clean medical retail volume (z in [0.26, 3.65])
    mesh.box((0.0, 0.02, 1.96), (w - 0.36, d - 0.44, 3.40), "white", 0.04)
    # Crisp emerald & white flush corner piers at fy = -4.20
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.32), fy + 0.22, 1.96), (0.64, 0.44, 3.40), "white")
        mesh.box((side * (w * 0.5 - 0.32), fy + 0.02, 1.96), (0.18, 0.04, 3.15), "emerald")

    # Wide bright glazed pharmacy storefront with brushed aluminum frames & central sliding doors
    front_window(mesh, -2.18, y_gf, 1.85, 2.35, 2.55, glass="glass_light", frame="hardware",
                 divisions=2, sill_mat="cement")
    front_window(mesh, 2.18, y_gf, 1.85, 2.35, 2.55, glass="glass_light", frame="hardware",
                 divisions=2, sill_mat="cement")
    front_window(mesh, 0.0, y_gf, 1.68, 1.82, 2.68, glass="glass", frame="hardware",
                 divisions=2, sill_mat=None)
    # Illuminated pharmacy counter header behind glass
    mesh.box((0.0, y_gf - 0.06, 2.98), (6.40, 0.03, 0.14), "lamp")

    # Sleek cantilevered white & emerald canopy (strictly z >= 3.24m, overhang 0.74m)
    mesh.box((0.0, fy - 0.34, 3.40), (w - 0.16, 0.80, 0.26), "white", 0.025)
    mesh.box((0.0, fy - 0.75, 3.40), (w - 0.18, 0.04, 0.12), "emerald")

    # Hero Sign "NHÀ THUỐC AN KHANG" above canopy (z = 3.96m)
    sign_board(mesh, "NHÀ THUỐC AN KHANG", 0.0, fy - 0.34, 3.98,
               board_w=6.80, board_h=0.72, size=0.44,
               bg="emerald", fg="white", depth=0.14, accent="white", typeface=typeface)

    # Floors 2 & 3 (z in [3.65, 10.15]): Crisp white clinical facade with emerald accent bands
    mesh.box((0.0, 0.02, 6.90), (w - 0.40, d - 0.44, 6.50), "warm_white", 0.05)
    # Vertical emerald architectural spine on west bay
    mesh.box((-3.25, fy + 0.14, 6.90), (1.15, 0.18, 6.35), "emerald")
    # Prominent Projecting 3D Illuminated Green Pharmacy Cross Emblem + Front-Facing Cross Plaque
    cross_x = -3.35
    cross_z = 5.55
    mesh.box((cross_x, fy - 0.04, cross_z), (0.14, 0.56, 0.14), "hardware")
    mesh.box((cross_x, fy - 0.48, cross_z), (0.16, 0.62, 0.96), "white", 0.03)
    mesh.box((cross_x, fy - 0.48, cross_z), (0.20, 0.20, 0.68), "reflect_green")
    mesh.box((cross_x, fy - 0.48, cross_z), (0.20, 0.54, 0.20), "reflect_green")
    # Front-facing glowing white+emerald medical cross emblem mounted proud on emerald spine (z = 8.35)
    mesh.box((-3.25, fy + 0.02, 8.35), (0.92, 0.10, 0.92), "white", 0.02)
    mesh.box((-3.25, fy - 0.06, 8.35), (0.24, 0.05, 0.68), "reflect_green")
    mesh.box((-3.25, fy - 0.06, 8.35), (0.68, 0.05, 0.24), "reflect_green")
    # Front-facing wall emerald cross emblem on upper parapet (x = 0, z = 10.62)
    mesh.box((0.0, fy + 0.10, 10.62), (0.96, 0.12, 0.96), "white", 0.02)
    mesh.box((0.0, fy + 0.01, 10.62), (0.24, 0.06, 0.72), "reflect_green")
    mesh.box((0.0, fy + 0.01, 10.62), (0.72, 0.06, 0.24), "reflect_green")

    # Clean ribbon clinic windows + brushed-metal sun visors on Floors 2 & 3
    for fz in (5.35, 8.35):
        front_window(mesh, 0.72, y_gf, fz, 5.20, 1.72, glass="glass_light", frame="hardware",
                     divisions=4, sill_mat="cement")
        # Cantilevered sleek sun-visor blade above ribbon window
        mesh.box((0.72, fy - 0.22, fz + 1.02), (5.45, 0.48, 0.10), "hardware")
        mesh.box((0.72, fy - 0.47, fz + 1.02), (5.45, 0.03, 0.05), "emerald")

    # Modern stepped medical parapet crown reaching H = 11.20m + tucked HVAC screen
    mesh.box((0.0, 0.0, 10.22), (w - 0.12, d - 0.16, 0.24), "white", 0.025)
    mesh.box((0.0, fy + 0.20, 10.68), (w - 0.24, 0.30, 0.92), "white", 0.025)
    mesh.box((0.0, fy + 0.02, 11.12), (w - 0.28, 0.06, 0.12), "emerald")
    mesh.box((0.0, d * 0.5 - 0.24, 10.60), (w - 0.24, 0.26, 0.74), "white")
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.24), 0.0, 10.60), (0.26, d - 0.40, 0.74), "white")
    mesh.box((0.6, 1.4, 10.68), (3.4, 2.2, 0.88), "cement", 0.04)

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.0, 0.4, 2.6), (1.90, 5.35, 8.35),
                      width=1.18, height=1.50, glass="glass_light", frame="hardware")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.2, 0.0, 2.2), (1.90, 5.35, 8.35),
                      width=1.40, height=1.50, glass="glass", frame="hardware")


# =============================================================================
# 4. SHOP_SEAFOOD_BISTRO ("NHÀ HÀNG BIỂN XANH") — W=12.4, D=9.6, H~9.4, front=-4.80
# =============================================================================
def shop_seafood_bistro(mesh, typeface=None):
    w, d = 12.4, 9.6
    fy = -d * 0.5  # -4.80
    ground_plinth(mesh, w, d, 0.30, "sandstone", "limestone")

    y_gf = fy + 0.22  # -4.58
    # Ground coastal stone bistro hall (z in [0.30, 3.65])
    mesh.box((0.0, 0.02, 1.98), (w - 0.36, d - 0.44, 3.35), "sandstone", 0.05)
    # Heavy rusticated sandstone piers flush at fy = -4.80
    for px in (-5.82, -2.05, 2.05, 5.82):
        pw = 0.76 if abs(px) > 4.0 else 0.58
        mesh.box((px, fy + 0.22, 1.98), (pw, 0.44, 3.35), "sandstone")
        mesh.box((px, fy + 0.025, 0.68), (pw - 0.04, 0.05, 0.72), "navy")
    # Folding timber bistro windows flanking central marine double doors
    for sx in (-3.94, 3.94):
        mesh.box((sx, fy + 0.14, 0.62), (3.10, 0.22, 0.64), "sandstone")
        mullioned_shop_window(mesh, sx, y_gf, 1.95, width=2.85, height=2.02,
                              glass="glass_light", frame="wood", cols=4, rows=2, sill_mat="warm_wood")
        mesh.box((sx, y_gf - 0.055, 2.55), (2.60, 0.025, 0.10), "warm_glow")
    # Central marine timber entry door with twin brass porthole accents
    front_window(mesh, 0.0, y_gf, 1.65, 2.60, 2.65, glass="glass_dark", frame="navy",
                 divisions=2, sill_mat=None)
    for dx in (-0.65, 0.65):
        mesh.tube((dx, y_gf - 0.13, 1.80), (dx, y_gf - 0.18, 1.80), 0.24, "champagne_gold", sides=14)
        mesh.tube((dx, y_gf - 0.15, 1.80), (dx, y_gf - 0.19, 1.80), 0.18, "glass_light", sides=14)

    # Navy-and-white striped bistro awnings over left & right dining bays (z >= 2.74m, overhang 0.76m)
    for sx in (-3.94, 3.94):
        upper_awning(mesh, sx, fy + 0.02, 3.22, width=3.20, depth=0.76,
                     mat1="navy", mat2="warm_white", stripes=9)

    # Second-floor Veranda Slab & Hero Sign "NHÀ HÀNG BIỂN XANH" (z = 3.74m)
    mesh.box((0.0, -0.06, 3.74), (w - 0.04, d + 0.12, 0.28), "warm_white", 0.03)
    sign_board(mesh, "NHÀ HÀNG BIỂN XANH", 0.0, fy - 0.34, 3.84,
               board_w=7.60, board_h=0.76, size=0.48,
               bg="navy", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)

    # FLOOR 2: Rear enclosed dining hall (y in [-1.80, +4.58]) + FRONT OPEN-AIR DINING VERANDA (y in [-4.72, -1.80])!
    mesh.box((0.0, 1.38, 5.65), (w - 0.42, 6.38, 3.55), "warm_white", 0.05)
    mesh.box((0.0, 1.38, 5.65), (w - 0.36, 0.22, 3.55), "navy")  # subtle band
    # Wide open-veranda French doors from dining room onto terrace (at y = -1.80)
    for dx in (-3.80, 0.0, 3.80):
        front_window(mesh, dx, -1.80, 5.25, 2.70, 2.45, glass="glass_light", frame="navy",
                     divisions=3, sill_mat=None)

    # Open Dining Veranda coastal wood balustrades along front y = fy - 0.02 and sides
    ver_y = fy - 0.04
    mesh.box((0.0, ver_y, 4.86), (w - 0.12, 0.10, 0.08), "warm_white")
    mesh.box((0.0, ver_y, 4.02), (w - 0.12, 0.08, 0.08), "navy")
    for i in range(29):
        bx = -5.95 + 11.90 * i / 28.0
        mesh.box((bx, ver_y, 4.44), (0.045, 0.045, 0.80), "warm_white")
    for side in (-1, 1):
        sx = side * (w * 0.5 - 0.12)
        mesh.box((sx, -3.32, 4.86), (0.10, 3.00, 0.08), "warm_white")
        for k in range(7):
            mesh.box((sx, -4.65 + k * 0.45, 4.44), (0.045, 0.045, 0.80), "warm_white")

    # Veranda Dining Tables & Chairs visible inside the open 2nd-floor terrace!
    for tx in (-3.8, 0.0, 3.8):
        ty = -3.35
        mesh.tube((tx, ty, 3.88), (tx, ty, 4.62), 0.05, "dark", sides=8)
        mesh.tube((tx, ty, 4.62), (tx, ty, 4.68), 0.56, "warm_wood", sides=14)
        for cx in (-0.82, 0.82):
            mesh.box((tx + cx, ty, 4.30), (0.38, 0.38, 0.06), "navy")
            mesh.box((tx + cx + (0.17 if cx > 0 else -0.17), ty, 4.58), (0.05, 0.38, 0.52), "navy")
            mesh.tube((tx + cx, ty, 3.88), (tx + cx, ty, 4.28), 0.03, "dark", sides=6)

    # Full-width Timber Pergola over the 2nd-floor dining veranda (overhanging 0.52m forward) + 7 glowing coastal lanterns!
    for px in (-5.92, -2.96, 0.0, 2.96, 5.92):
        mesh.box((px, ver_y + 0.06, 5.65), (0.24, 0.24, 3.55), "wood", 0.02)
    # Main longitudinal & front pergola beams
    mesh.box((0.0, ver_y - 0.08, 7.46), (w - 0.06, 0.28, 0.26), "wood", 0.02)
    mesh.box((0.0, -1.85, 7.46), (w - 0.06, 0.26, 0.24), "wood", 0.02)
    # Rhythmic warm-wood pergola rafters projecting cleanly to fy - 0.52
    for i in range(19):
        rx = -5.95 + 11.90 * i / 18.0
        mesh.box((rx, -3.50, 7.66), (0.12, 3.65, 0.16), "warm_wood")
    # 7 Warm Glowing Hanging Coastal Lanterns under the front veranda pergola!
    for lx in (-4.8, -3.2, -1.6, 0.0, 1.6, 3.2, 4.8):
        mesh.tube((lx, ver_y + 0.14, 7.40), (lx, ver_y + 0.14, 6.72), 0.018, "dark", sides=6)
        mesh.ellipsoid((lx, ver_y + 0.14, 6.50), (0.20, 0.20, 0.25), "warm_glow", 10, 6)
        mesh.tube((lx, ver_y + 0.14, 6.70), (lx, ver_y + 0.14, 6.77), 0.14, "navy", sides=8)

    # Coastal pitched terracotta roof over the rear 2nd-floor dining hall rising to exact H ~ 9.40m
    hx = w * 0.5 - 0.04
    y_rf, y_rb = -2.10, d * 0.5 - 0.04
    y_rm = 0.5 * (y_rf + y_rb)
    z_re, z_rt = 7.48, 9.35
    prism(mesh,
          [(-hx, y_rf, z_re - 0.15), (hx, y_rf, z_re - 0.15), (hx, y_rm, z_rt - 0.15), (-hx, y_rm, z_rt - 0.15)],
          [(-hx, y_rf, z_re), (hx, y_rf, z_re), (hx, y_rm, z_rt), (-hx, y_rm, z_rt)], "roof")
    prism(mesh,
          [(-hx, y_rm, z_rt - 0.15), (hx, y_rm, z_rt - 0.15), (hx, y_rb, z_re - 0.15), (-hx, y_rb, z_re - 0.15)],
          [(-hx, y_rm, z_rt), (hx, y_rm, z_rt), (hx, y_rb, z_re), (-hx, y_rb, z_re)], "roof")
    mesh.tube((-hx + 0.05, y_rm, z_rt + 0.04), (hx - 0.05, y_rm, z_rt + 0.04), 0.08, "roof", sides=8)
    for side in (-1, 1):
        xa, xb = (side * (hx - 0.34), side * (hx - 0.08)) if side > 0 else (side * (hx - 0.08), side * (hx - 0.34))
        prism(mesh,
              [(xa, y_rf + 0.15, z_re - 0.12), (xb, y_rf + 0.15, z_re - 0.12),
               (xb, y_rb - 0.15, z_re - 0.12), (xa, y_rb - 0.15, z_re - 0.12)],
              [(xa, y_rm - 0.12, z_rt - 0.06), (xb, y_rm - 0.12, z_rt - 0.06),
               (xb, y_rm + 0.12, z_rt - 0.06), (xa, y_rm + 0.12, z_rt - 0.06)], "warm_white")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.2, 0.6, 3.0), (1.95,), width=1.40, height=1.55,
                      glass="glass_light", frame="wood")
    side_windows_both(mesh, w * 0.5 - 0.21, (0.2, 2.8), (5.55,), width=1.40, height=1.55,
                      glass="glass", frame="navy")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-4.0, -1.3, 1.3, 4.0), (1.95, 5.55),
                      width=1.55, height=1.50, glass="glass_dark", frame="wood")


# =============================================================================
# 5. SHOP_FASHION_BOUTIQUE ("THỜI TRANG ÁNH DƯƠNG") — W=10.2, D=9.0, H~12.8, front=-4.50
# =============================================================================
def shop_fashion_boutique(mesh, typeface=None):
    w, d = 10.2, 9.0
    fy = -d * 0.5  # -4.50
    ground_plinth(mesh, w, d, 0.30, "charcoal", "champagne_gold")

    y_gf = fy + 0.22  # -4.28
    # Grand double-height-feel couture ground floor (z in [0.30, 4.35])
    mesh.box((0.0, 0.02, 2.32), (w - 0.36, d - 0.44, 4.05), "limestone", 0.05)
    # Fluted limestone pilasters with champagne-gold capitals flush at fy = -4.50
    for px in (-4.72, -1.55, 1.55, 4.72):
        pw = 0.72 if abs(px) > 3.0 else 0.52
        mesh.box((px, fy + 0.22, 2.32), (pw, 0.44, 4.05), "limestone")
        mesh.box((px, fy + 0.03, 4.18), (pw + 0.04, 0.06, 0.20), "champagne_gold")
        mesh.box((px, fy + 0.03, 0.48), (pw + 0.04, 0.06, 0.32), "charcoal")

    # Tall couture showcase vitrines flanking grand central boutique portal
    for sx in (-3.14, 3.14):
        front_window(mesh, sx, y_gf, 2.18, 2.42, 3.30, glass="glass_dark", frame="champagne_gold",
                     divisions=1, sill_mat="charcoal", transom=False)
        # Couture display pedestal & golden backlit silhouette inside vitrine
        mesh.box((sx, y_gf - 0.06, 0.72), (1.40, 0.04, 0.36), "cream")
        mesh.box((sx, y_gf - 0.06, 3.55), (2.10, 0.03, 0.08), "warm_glow")
    # Tall gilded central entrance door
    front_window(mesh, 0.0, y_gf, 2.02, 2.32, 3.40, glass="glass_light", frame="champagne_gold",
                 divisions=2, sill_mat=None, transom=True)

    # Sleek matte-charcoal cantilevered boutique canopy edged in champagne gold (z = 3.82m, overhang 0.84m!)
    mesh.box((0.0, fy - 0.40, 3.84), (w - 0.24, 0.88, 0.22), "charcoal", 0.02)
    mesh.box((0.0, fy - 0.85, 3.84), (w - 0.20, 0.04, 0.09), "champagne_gold")
    for lx in (-3.2, -1.1, 1.1, 3.2):
        mesh.box((lx, fy - 0.44, 3.71), (0.36, 0.14, 0.025), "warm_glow")

    # Belt cornice + Haute Couture Sign "THỜI TRANG ÁNH DƯƠNG" (z = 4.52m)
    mesh.box((0.0, -0.02, 4.44), (w - 0.08, d - 0.10, 0.28), "limestone", 0.025)
    sign_board(mesh, "THỜI TRANG ÁNH DƯƠNG", 0.0, fy - 0.28, 4.56,
               board_w=8.10, board_h=0.74, size=0.45,
               bg="charcoal", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)

    # Floors 2 & 3 (z in [4.58, 11.45]): Parisian coastal limestone & cream atelier floors
    mesh.box((0.0, 0.02, 8.02), (w - 0.40, d - 0.44, 6.88), "cream", 0.05)
    mesh.box((0.0, 0.0, 8.02), (w - 0.18, d - 0.20, 0.22), "limestone")
    for px in (-4.72, -1.62, 1.62, 4.72):
        mesh.box((px, fy + 0.18, 8.02), (0.42, 0.18, 6.76), "limestone")
        mesh.box((px, fy + 0.07, 8.02), (0.06, 0.04, 6.60), "champagne_gold")
    for floor_i, fz in enumerate((6.32, 9.75)):
        for wx in (-3.18, 0.0, 3.18):
            front_window(mesh, wx, y_gf, fz, 2.05, 2.38 if floor_i == 0 else 2.15,
                         glass="glass_dark" if wx == 0 else "glass_light",
                         frame="champagne_gold", divisions=2, sill_mat="limestone")
            # Delicate French gold-and-charcoal Juliette railing
            rz = fz - (0.72 if floor_i == 0 else 0.65)
            mesh.box((wx, fy - 0.08, rz + 0.36), (2.20, 0.045, 0.045), "champagne_gold")
            for k in range(7):
                mesh.box((wx - 0.96 + k * 0.32, fy - 0.08, rz), (0.028, 0.028, 0.70), "charcoal")

    # Classical molded cornice + stone balustrade + sculpted arched crown pediment (H = 12.80m!)
    mesh.box((0.0, -0.08, 11.58), (w - 0.02, d + 0.10, 0.30), "limestone", 0.03)
    mesh.box((0.0, fy - 0.14, 11.74), (w - 0.06, 0.05, 0.07), "champagne_gold")
    # Classical front balustrade (z in [11.73, 12.42])
    mesh.box((0.0, fy + 0.16, 12.38), (w - 0.24, 0.24, 0.12), "limestone")
    for k in range(21):
        bx = -4.65 + 9.30 * k / 20.0
        if abs(bx) < 1.35:
            continue
        mesh.box((bx, fy + 0.16, 12.04), (0.12, 0.14, 0.56), "cream")
    # Sculpted arched central pediment crown rising to exact 12.80m
    mesh.box((0.0, fy + 0.16, 12.24), (2.90, 0.28, 0.96), "limestone", 0.03)
    mesh.box((0.0, fy + 0.16, 12.74), (3.08, 0.32, 0.12), "champagne_gold")
    mesh.tube((0.0, fy + 0.02, 12.24), (0.0, fy - 0.04, 12.24), 0.34, "champagne_gold", sides=14)
    # Side & rear parapet rails
    mesh.box((0.0, d * 0.5 - 0.20, 12.10), (w - 0.24, 0.24, 0.72), "limestone")
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.20), 0.0, 12.10), (0.24, d - 0.40, 0.72), "limestone")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.2, 0.4, 2.8), (2.25, 6.32, 9.75),
                      width=1.25, height=1.75, glass="glass", frame="charcoal")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-3.1, 0.0, 3.1), (2.25, 6.32, 9.75),
                      width=1.60, height=1.75, glass="glass_dark", frame="charcoal")


# =============================================================================
# 6. SHOP_EV_SHOWROOM ("SHOWROOM XE ĐIỆN") — W=13.6, D=10.0, H~8.8, front=-5.00
# =============================================================================
def shop_ev_showroom(mesh, typeface=None):
    w, d = 13.6, 10.0
    fy = -d * 0.5  # -5.00
    ground_plinth(mesh, w, d, 0.28, "charcoal", "hardware")

    y_gf = fy + 0.24  # -4.76
    # Main automotive gallery shell (z in [0.28, 8.15])
    mesh.box((0.0, 0.06, 4.22), (w - 0.38, d - 0.50, 7.88), "charcoal", 0.05)

    # Signature Monumental Angled Dark-Steel Architectural Portal flush at fy = -5.00
    for side in (-1, 1):
        # Outer tapered steel portal legs (ground flush at fy = -5.00, x inside [-6.80, +6.80])
        mesh.box((side * 6.38, fy + 0.28, 2.88), (0.84, 0.56, 5.20), "dark")
        mesh.box((side * 6.38, fy + 0.025, 2.88), (0.14, 0.04, 4.90), "cyan_glass")

    # Floor-to-ceiling Panoramic Cyan-Glass Showroom Curtain Wall (11.6m wide x 4.75m tall!)
    mesh.box((0.0, y_gf - 0.02, 2.70), (11.80, 0.10, 4.78), "recess")
    n_bays = 5
    bay_w = 11.60 / n_bays
    for b in range(n_bays):
        bx = -5.80 + (b + 0.5) * bay_w
        mesh.box((bx, y_gf - 0.10, 2.70), (bay_w - 0.10, 0.04, 4.60),
                 "cyan_glass" if b % 2 == 0 else "glass_light")
    for b in range(n_bays + 1):
        mx = -5.80 + b * bay_w
        mesh.box((mx, y_gf - 0.14, 2.70), (0.09, 0.14, 4.72), "hardware")
    mesh.box((0.0, y_gf - 0.14, 3.72), (11.70, 0.12, 0.09), "hardware")
    # Glowing interior EV turntable strip & green EV charging totem accent behind cyan glass
    mesh.box((-1.80, y_gf - 0.06, 0.44), (5.20, 0.04, 0.10), "lamp")
    mesh.box((4.40, y_gf - 0.06, 1.45), (0.38, 0.04, 1.60), "reflect_green")

    # Sculptural Cantilevered Portal Brow Canopy (z = 5.38m, overhanging 0.85m past fy!)
    mesh.box((0.0, fy - 0.40, 5.44), (w - 0.04, 0.90, 0.48), "warm_white", 0.03)
    mesh.box((0.0, fy - 0.86, 5.44), (w - 0.06, 0.04, 0.14), "cyan_glass")
    mesh.box((0.0, fy - 0.46, 5.18), (11.20, 0.16, 0.03), "lamp")

    # Hero Sign "SHOWROOM XE ĐIỆN" prominently integrated on architectural portal fascia (z = 6.26m)
    sign_board(mesh, "SHOWROOM XE ĐIỆN", 0.0, fy - 0.52, 6.28,
               board_w=9.40, board_h=0.92, size=0.60,
               bg="charcoal", fg="white", depth=0.16, accent="cyan_glass", typeface=typeface)

    # Upper Mezzanine Lounge Ribbon Glazing (z in [5.68, 7.95])
    mesh.box((0.0, y_gf - 0.02, 7.28), (12.20, 0.08, 1.38), "recess")
    for b in range(6):
        bx = -5.00 + b * 2.00
        mesh.box((bx, y_gf - 0.09, 7.28), (1.88, 0.04, 1.24), "cyan_glass")
    for b in range(7):
        mesh.box((-6.00 + b * 2.00, y_gf - 0.13, 7.28), (0.08, 0.12, 1.34), "hardware")

    # Sculptural white roof coping frame + tilted rooftop solar-panel array reaching exact H = 8.80m
    mesh.box((0.0, -0.10, 8.24), (w - 0.04, d + 0.16, 0.24), "warm_white", 0.025)
    mesh.box((0.0, fy - 0.19, 8.24), (w - 0.08, 0.04, 0.08), "reflect_green")
    # 3 rows of tilted solar arrays tucked on roof (strictly z <= 8.80m)
    for ry in (-2.2, 0.4, 3.0):
        prism(
            mesh,
            [(-5.4, ry - 0.85, 8.36), (5.4, ry - 0.85, 8.36),
             (5.4, ry + 0.85, 8.70), (-5.4, ry + 0.85, 8.70)],
            [(-5.4, ry - 0.85, 8.44), (5.4, ry - 0.85, 8.44),
             (5.4, ry + 0.85, 8.78), (-5.4, ry + 0.85, 8.78)],
            "navy",
        )

    side_windows_both(mesh, w * 0.5 - 0.19, (-2.6, 0.2, 3.0), (2.70,),
                      width=2.20, height=3.60, glass="cyan_glass", frame="hardware")
    side_windows_both(mesh, w * 0.5 - 0.19, (-2.6, 0.2, 3.0), (7.20,),
                      width=2.20, height=1.20, glass="cyan_glass", frame="hardware")
    rear_windows_grid(mesh, d * 0.5 - 0.19, (-4.4, -1.5, 1.5, 4.4), (2.60, 7.20),
                      width=2.10, height=1.80, glass="glass_dark", frame="hardware")


# =============================================================================
# 7. SHOP_GELATO_TEA ("TRÀ & KEM VEN VỊNH") — W=8.0, D=8.2, H~8.9, front=-4.10
# =============================================================================
def shop_gelato_tea(mesh, typeface=None):
    w, d = 8.0, 8.2
    fy = -d * 0.5  # -4.10
    ground_plinth(mesh, w, d, 0.26, "warm_white", "mint")

    y_gf = fy + 0.22  # -3.88
    # Ground pastel mint & warm-white parlor (z in [0.26, 3.32])
    mesh.box((0.0, 0.02, 1.79), (w - 0.36, d - 0.44, 3.06), "warm_white", 0.04)
    # Mint corner piers flush at fy = -4.10
    for px, pw in ((-3.68, 0.64), (1.12, 0.46), (3.68, 0.64)):
        mesh.box((px, fy + 0.22, 1.79), (pw, 0.44, 3.06), "mint")
    # Walk-up gelato counter sill + pastel mint wainscot flush at fy + 0.01
    mesh.box((-1.28, fy + 0.12, 0.68), (4.20, 0.22, 0.84), "mint")
    mesh.box((-1.28, fy + 0.08, 1.12), (4.24, 0.14, 0.08), "warm_wood")
    # Walk-up gelato display & serving window (x = -1.28) + arched parlor door (x = 2.40)
    front_window(mesh, -1.28, y_gf, 2.02, 3.70, 1.70, glass="glass_light", frame="warm_white",
                 divisions=3, sill_mat=None)
    # Colorful pastel gelato tub accents behind glass
    for i, gmat in enumerate(("floral_pink", "mint", "floral_gold", "pastel_peach")):
        mesh.box((-2.45 + i * 0.78, y_gf - 0.055, 1.38), (0.56, 0.03, 0.26), gmat)
    arched_window(mesh, 2.40, y_gf, 0.30, width=1.40, rect_h=1.74, arch_r=0.58,
                  glass="glass", frame="warm_wood", surround="mint", divisions=2, sill_mat=None)

    # Cheerful Mint-and-Cream Striped Awning (z >= 2.74m, overhang 0.80m!)
    upper_awning(mesh, -1.28, fy + 0.02, 3.22, width=4.55, depth=0.80,
                 mat1="mint", mat2="cream", stripes=11)

    # Belt trim + Hero Sign "TRÀ & KEM VEN VỊNH" (high-contrast navy plaque cleanly below Floor 2 balcony!)
    mesh.box((0.0, -0.02, 3.42), (w - 0.08, d - 0.10, 0.22), "warm_white", 0.02)
    sign_board(mesh, "TRÀ & KEM VEN VỊNH", 0.0, fy - 0.34, 3.60,
               board_w=6.55, board_h=0.62, size=0.42,
               bg="navy", fg="white", depth=0.14, accent="mint", typeface=typeface)

    # Floor 2 (z in [3.53, 6.45]): Sun-kissed pastel peach facade + arched mint windows & floral balcony
    mesh.box((0.0, 0.02, 4.99), (w - 0.40, d - 0.44, 2.92), "pastel_peach", 0.05)
    for wx in (-2.25, 2.25):
        arched_window(mesh, wx, y_gf, 4.30, width=1.48, rect_h=0.98, arch_r=0.52,
                      glass="glass_light", frame="warm_white", surround="mint", divisions=2, sill_mat="warm_white")
    front_window(mesh, 0.0, y_gf, 5.12, 1.62, 1.72, glass="glass", frame="warm_white",
                 divisions=2, sill_mat=None)
    wrought_balcony(mesh, 0.0, fy + 0.05, 4.24, width=2.75, depth=0.58,
                    deck_mat="warm_white", rail_mat="mint", flowers=True,
                    bloom_mats=("floral_pink", "floral_gold"))

    # ROOFTOP OPEN-AIR PARASOL TERRACE (z in [6.45, 8.90], exact H ~ 8.90m!)
    mesh.box((0.0, -0.02, 6.52), (w - 0.06, d - 0.08, 0.18), "warm_white", 0.025)
    # Crisp coastal mint & white picket terrace railing around front & sides
    mesh.box((0.0, fy + 0.12, 7.42), (w - 0.22, 0.08, 0.08), "warm_white")
    mesh.box((0.0, fy + 0.12, 6.72), (w - 0.22, 0.08, 0.08), "mint")
    for k in range(19):
        rx = -3.65 + 7.30 * k / 18.0
        mesh.box((rx, fy + 0.12, 7.06), (0.045, 0.045, 0.68), "warm_white")
    for side in (-1, 1):
        sx = side * (w * 0.5 - 0.16)
        mesh.box((sx, 0.0, 7.42), (0.08, d - 0.34, 0.08), "warm_white")
        for k in range(12):
            mesh.box((sx, -3.7 + k * 0.67, 7.06), (0.045, 0.045, 0.68), "warm_white")
    # Neat rear stair bulkhead tucked back at y in [1.4, 3.8]
    mesh.box((0.0, 2.55, 7.45), (3.40, 2.30, 1.72), "pastel_peach", 0.04)
    mesh.box((0.0, 2.55, 8.36), (3.65, 2.55, 0.14), "mint")
    # Twin Sculpted Coastal Café Parasols (alternating coral/cream and mint/cream) reaching z = 8.90m!
    for px, py, pmat in ((-1.85, -1.65, "fabric_coral"), (1.85, -1.65, "mint")):
        # Cafe table + pole
        mesh.tube((px, py, 6.60), (px, py, 7.34), 0.045, "dark", sides=8)
        mesh.tube((px, py, 7.34), (px, py, 7.40), 0.52, "warm_wood", sides=14)
        mesh.tube((px, py, 7.40), (px, py, 8.84), 0.04, "warm_wood", sides=8)
        # 8-segment faceted parasol canopy (solid prisms!)
        r_can = 1.38
        z_rim, z_peak = 8.32, 8.86
        for s in range(8):
            a0 = math.tau * s / 8.0
            a1 = math.tau * (s + 1) / 8.0
            p0 = (px + r_can * math.cos(a0), py + r_can * math.sin(a0))
            p1 = (px + r_can * math.cos(a1), py + r_can * math.sin(a1))
            c0 = (px + 0.08 * math.cos(a0), py + 0.08 * math.sin(a0))
            c1 = (px + 0.08 * math.cos(a1), py + 0.08 * math.sin(a1))
            prism(
                mesh,
                [(p0[0], p0[1], z_rim - 0.05), (p1[0], p1[1], z_rim - 0.05),
                 (c1[0], c1[1], z_peak - 0.05), (c0[0], c0[1], z_peak - 0.05)],
                [(p0[0], p0[1], z_rim), (p1[0], p1[1], z_rim),
                 (c1[0], c1[1], z_peak), (c0[0], c0[1], z_peak)],
                pmat if s % 2 == 0 else "cream",
            )
        mesh.ellipsoid((px, py, 8.86), (0.09, 0.09, 0.05), "champagne_gold", 8, 5)

    side_windows_both(mesh, w * 0.5 - 0.20, (-1.9, 0.5, 2.5), (1.85, 5.05),
                      width=1.05, height=1.35, glass="glass_light", frame="warm_white")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.1, 0.0, 2.1), (1.85, 5.05),
                      width=1.25, height=1.35, glass="glass", frame="warm_white")


# =============================================================================
# 8. SHOP_CONVENIENCE ("SIÊU THỊ MINI 24H") — W=10.6, D=8.8, H~11.6, front=-4.40
# =============================================================================
def shop_convenience(mesh, typeface=None):
    w, d = 10.6, 8.8
    fy = -d * 0.5  # -4.40
    ground_plinth(mesh, w, d, 0.26, "cement", "warm_white")

    y_gf = fy + 0.22  # -4.18
    # Modern bright 24H convenience ground retail floor (z in [0.26, 3.55])
    mesh.box((0.0, 0.02, 1.90), (w - 0.36, d - 0.44, 3.29), "warm_white", 0.04)
    # Crisp flush corner piers & retail frame columns at fy = -4.40
    for px, pw in ((-4.94, 0.72), (4.94, 0.72)):
        mesh.box((px, fy + 0.22, 1.90), (pw, 0.44, 3.29), "warm_white")
        mesh.box((px, fy + 0.02, 1.90), (0.16, 0.04, 3.05), "navy")
    # Wide bright full-height glass storefront + central sliding doors + backlit ceiling strip
    front_window(mesh, -2.92, y_gf, 1.80, 2.95, 2.50, glass="glass_light", frame="dark",
                 divisions=3, sill_mat="cement")
    front_window(mesh, 2.92, y_gf, 1.80, 2.95, 2.50, glass="glass_light", frame="dark",
                 divisions=3, sill_mat="cement")
    front_window(mesh, 0.0, y_gf, 1.66, 2.15, 2.66, glass="glass", frame="hardware",
                 divisions=2, sill_mat=None)
    mesh.box((0.0, y_gf - 0.06, 2.92), (8.60, 0.03, 0.14), "lamp")

    # Iconic Modern 24H Convenience Overhanging Fascia Box (strictly z >= 3.12m, overhang 0.72m)
    mesh.box((0.0, fy - 0.32, 3.58), (w - 0.08, 0.80, 0.90), "warm_white", 0.03)
    # Signature tri-color horizontal convenience stripes (emerald, coral, navy) on front edge
    mesh.box((0.0, fy - 0.73, 3.92), (w - 0.10, 0.04, 0.14), "emerald")
    mesh.box((0.0, fy - 0.73, 3.74), (w - 0.10, 0.04, 0.14), "fabric_coral")
    mesh.box((0.0, fy - 0.73, 3.22), (w - 0.10, 0.04, 0.14), "navy")
    # Hero Sign "SIÊU THỊ MINI 24H" proudly centered on fascia box
    sign_board(mesh, "SIÊU THỊ MINI 24H", 0.0, fy - 0.80, 3.56,
               board_w=7.60, board_h=0.66, size=0.45,
               bg="navy", fg="white", depth=0.10, accent="fabric_coral", typeface=typeface)

    # FLOORS 2 & 3 (z in [4.03, 10.60]): 2 Residential Upper Floors with Deeply Recessed Loggias!
    # Main upper block with recessed front balcony bays (wall back at y = -3.15 inside loggias)
    mesh.box((0.0, 0.72, 7.32), (w - 0.40, d - 1.84, 6.58), "warm_white", 0.05)
    # Side wing cheeks & central stair-core pier reaching forward to fy + 0.14 creating deep recessed loggias!
    for px, pw in ((-4.88, 0.76), (0.0, 1.38), (4.88, 0.76)):
        mesh.box((px, fy + 0.80, 7.32), (pw, 1.48, 6.58), "cement" if px == 0 else "warm_white", 0.03)
    # Central vertical stair-core glass window ribbon on central pier
    front_window(mesh, 0.0, fy + 0.24, 7.32, 0.72, 5.40, glass="glass_dark", frame="dark",
                 divisions=1, sill_mat=None, transom=False)
    # Recessed loggia floor slabs, wood soffits, glass doors & dark glass railings on Floors 2 & 3
    for floor_i, z_bot in enumerate((4.06, 7.35)):
        # Continuous crisp floor slab edge framing the loggias
        mesh.box((0.0, fy + 0.72, z_bot + 0.12), (w - 0.30, 1.56, 0.22), "warm_white")
        for lx in (-2.58, 2.58):
            # Warm wood acoustic soffit under ceiling of each loggia
            mesh.box((lx, fy + 0.72, z_bot + 3.06), (3.76, 1.32, 0.10), "warm_wood")
            # Recessed apartment sliding glass doors at y = -3.10
            front_window(mesh, lx, -3.10, z_bot + 1.56, 3.20, 2.38,
                         glass="glass" if (floor_i == 0) else "glass_light",
                         frame="dark", divisions=3, sill_mat=None)
            # Sleek loggia guardrail flush with loggia front opening
            mesh.box((lx, fy + 0.16, z_bot + 0.74), (3.70, 0.04, 0.88), "glass_dark")
            mesh.box((lx, fy + 0.16, z_bot + 1.20), (3.76, 0.07, 0.06), "dark")
            # Warm-wood privacy slat divider inside loggia
            mesh.box((lx + (1.65 if lx < 0 else -1.65), fy + 0.72, z_bot + 1.62),
                     (0.12, 1.24, 2.75), "warm_wood")

    # Modern Flat Parapet + Cantilevered Eyebrow Roof & Tucked Mechanical Volume (H = 11.60m)
    mesh.box((0.0, -0.12, 10.70), (w - 0.04, d + 0.18, 0.24), "warm_white", 0.025)
    mesh.box((0.0, fy + 0.18, 11.10), (w - 0.22, 0.26, 0.62), "cement")
    mesh.box((0.0, d * 0.5 - 0.22, 11.08), (w - 0.22, 0.24, 0.58), "cement")
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.22), 0.0, 11.08), (0.24, d - 0.40, 0.58), "cement")
    mesh.box((0.0, 1.80, 11.18), (4.40, 2.60, 0.84), "cement", 0.04)

    side_windows_both(mesh, w * 0.5 - 0.20, (-1.4, 1.0, 3.0), (1.90, 5.65, 8.95),
                      width=1.25, height=1.50, glass="glass", frame="dark")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-3.4, 0.0, 3.4), (1.90, 5.65, 8.95),
                      width=1.60, height=1.50, glass="glass_dark", frame="dark")


# =============================================================================
# 9. SHOP_ELECTRONICS ("TRUNG TÂM CÔNG NGHỆ") — W=11.4, D=9.2, H~13.4, front=-4.60
# =============================================================================
def shop_electronics(mesh, typeface=None):
    w, d = 11.4, 9.2
    fy = -d * 0.5  # -4.60
    ground_plinth(mesh, w, d, 0.28, "charcoal", "hardware")

    y_gf = fy + 0.24  # -4.36
    # Sleek high-tech ground floor dark-glass curtain storefront (z in [0.28, 4.10])
    mesh.box((0.0, 0.06, 2.19), (w - 0.36, d - 0.50, 3.82), "charcoal", 0.04)
    # Brushed steel & charcoal corner framing piers flush at fy = -4.60
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.36), fy + 0.24, 2.19), (0.72, 0.48, 3.82), "charcoal")
        mesh.box((side * (w * 0.5 - 0.36), fy + 0.02, 2.19), (0.12, 0.04, 3.55), "hardware")

    # Continuous dark-glass & cyan-glass storefront curtain wall
    mesh.box((0.0, y_gf - 0.02, 2.18), (9.80, 0.10, 3.60), "recess")
    for b in range(5):
        bx = -3.84 + b * 1.92
        mesh.box((bx, y_gf - 0.09, 2.18), (1.82, 0.04, 3.48),
                 "cyan_glass" if b == 2 else "glass_dark")
    for b in range(6):
        mesh.box((-4.80 + b * 1.92, y_gf - 0.14, 2.18), (0.075, 0.12, 3.56), "hardware")
    # Vertical LED entry framing light strips on center bay
    for lx in (-0.98, 0.98):
        mesh.box((lx, y_gf - 0.16, 2.05), (0.045, 0.04, 3.10), "lamp")

    # Cantilevered Tech Fascia Blade & Hero Sign "TRUNG TÂM CÔNG NGHỆ" (z >= 3.85m, overhang 0.78m)
    mesh.box((0.0, fy - 0.36, 4.24), (w - 0.08, 0.84, 0.76), "charcoal", 0.03)
    mesh.box((0.0, fy - 0.79, 4.58), (w - 0.10, 0.04, 0.08), "cyan_glass")
    mesh.box((0.0, fy - 0.79, 3.90), (w - 0.10, 0.04, 0.08), "hardware")
    sign_board(mesh, "TRUNG TÂM CÔNG NGHỆ", 0.0, fy - 0.84, 4.26,
               board_w=8.80, board_h=0.72, size=0.46,
               bg="charcoal", fg="white", depth=0.08, accent="cyan_glass", typeface=typeface)

    # FLOORS 2 & 3 (z in [4.62, 12.25]): Dark-glass curtain wall wrapped in signature VERTICAL LOUVERS!
    mesh.box((0.0, 0.06, 8.44), (w - 0.42, d - 0.52, 7.64), "cement", 0.05)
    # Full-height 2-story dark curtain wall behind louvers (at y = fy + 0.32)
    y_cw = fy + 0.32
    mesh.box((0.0, y_cw - 0.02, 8.44), (10.40, 0.12, 7.10), "recess")
    for fz in (6.52, 10.32):
        for b in range(5):
            bx = -4.00 + b * 2.00
            mesh.box((bx, y_cw - 0.10, fz), (1.88, 0.04, 3.10),
                     "cyan_glass" if (b == 2) else "glass_dark")
        mesh.box((0.0, y_cw - 0.14, fz - 1.68), (10.30, 0.14, 0.32), "charcoal")
    # Signature Rhythmic Vertical Architectural Louver Fins across Floors 2 & 3!
    # Denser fins on west/east wings, framed open tech showcase bay in the center
    louver_xs = [
        -5.25, -4.82, -4.39, -3.96, -3.53, -3.10, -2.67, -2.24, -1.81,
        1.81, 2.24, 2.67, 3.10, 3.53, 3.96, 4.39, 4.82, 5.25,
    ]
    for i, lx in enumerate(louver_xs):
        lmat = "hardware" if i % 3 == 0 else "charcoal"
        mesh.box((lx, fy + 0.02, 8.44), (0.09, 0.44, 7.52), lmat)
    # Sleek glowing horizontal cyan tech-frame accent around center showcase bay
    mesh.box((0.0, fy - 0.08, 12.14), (3.55, 0.24, 0.14), "cyan_glass")
    mesh.box((0.0, fy - 0.08, 8.44), (3.55, 0.24, 0.14), "hardware")
    for sx in (-1.70, 1.70):
        mesh.box((sx, fy - 0.08, 8.44), (0.14, 0.26, 7.52), "hardware")

    # Asymmetric Cantilevered Tech Blade Crown & Louvered Penthouse Screen reaching H = 13.40m!
    mesh.box((0.0, -0.16, 12.40), (w - 0.04, d + 0.24, 0.30), "charcoal", 0.03)
    mesh.box((-1.40, -0.06, 12.95), (8.20, d - 0.40, 0.88), "charcoal", 0.04)
    mesh.box((-1.40, fy + 0.14, 13.34), (8.24, 0.08, 0.12), "cyan_glass")
    # Side horizontal louver bars on rooftop screen
    for kz in (12.70, 12.98, 13.24):
        mesh.box((3.90, 0.40, kz), (2.20, 6.20, 0.08), "hardware")

    side_windows_both(mesh, w * 0.5 - 0.21, (-2.2, 0.4, 2.8), (2.20, 6.52, 10.32),
                      width=1.45, height=2.20, glass="glass_dark", frame="hardware")
    rear_windows_grid(mesh, d * 0.5 - 0.21, (-3.6, 0.0, 3.6), (2.20, 6.52, 10.32),
                      width=1.80, height=2.10, glass="glass", frame="hardware")


# =============================================================================
# 10. SHOP_FLORIST_STUDIO ("TIỆM HOA ĐẢO NGỌC") — W=8.4, D=8.4, H~9.6, front=-4.20
# =============================================================================
def shop_florist_studio(mesh, typeface=None):
    w, d = 8.4, 8.4
    fy = -d * 0.5  # -4.20
    ground_plinth(mesh, w, d, 0.28, "limestone", "olive_shutter")

    y_gf = fy + 0.22  # -3.98
    # Ground Botanical Timber-and-Glass Conservatory Storefront (z in [0.28, 3.50])
    mesh.box((0.0, 0.02, 1.89), (w - 0.36, d - 0.44, 3.22), "cream", 0.04)
    # Sage/olive painted timber corner & bay posts flush at fy = -4.20
    for px, pw in ((-3.88, 0.64), (-1.15, 0.34), (1.15, 0.34), (3.88, 0.64)):
        mesh.box((px, fy + 0.22, 1.89), (pw, 0.44, 3.22), "olive_shutter")
    # Multi-pane botanical conservatory windows with interior colorful flower buckets visible!
    for sx in (-2.52, 2.52):
        mesh.box((sx, fy + 0.12, 0.56), (2.30, 0.20, 0.56), "olive_shutter")
        mullioned_shop_window(mesh, sx, y_gf, 1.92, width=2.18, height=2.14,
                              glass="glass_light", frame="olive_shutter", cols=3, rows=3, sill_mat="warm_wood")
        # Colorful floral arrangements glowing inside conservatory glass
        for j, bmat in enumerate(("floral_pink", "floral_gold", "floral_lavender")):
            mesh.ellipsoid((sx - 0.62 + j * 0.62, y_gf - 0.055, 1.24), (0.18, 0.04, 0.20), bmat, 6, 4)
    # Central conservatory French glass doors
    mullioned_shop_window(mesh, 0.0, y_gf, 1.62, width=1.82, height=2.56,
                          glass="glass", frame="warm_wood", cols=2, rows=3, sill_mat=None)

    # Sloped Timber-and-Glass Greenhouse Canopy (strictly z >= 2.86m, overhang 0.76m!)
    z_top, z_bot = 3.42, 3.04
    prism(
        mesh,
        [(-3.95, fy - 0.74, z_bot - 0.05), (3.95, fy - 0.74, z_bot - 0.05),
         (3.95, fy + 0.02, z_top - 0.05), (-3.95, fy + 0.02, z_top - 0.05)],
        [(-3.95, fy - 0.74, z_bot), (3.95, fy - 0.74, z_bot),
         (3.95, fy + 0.02, z_top), (-3.95, fy + 0.02, z_top)],
        "glass_light",
    )
    for k in range(9):
        rx = -3.85 + 7.70 * k / 8.0
        mesh.tube((rx, fy + 0.02, z_top + 0.02), (rx, fy - 0.74, z_bot + 0.02), 0.035, "warm_wood", sides=6)
    mesh.box((0.0, fy - 0.74, z_bot - 0.04), (7.95, 0.08, 0.12), "olive_shutter")
    for bx in (-3.65, -1.15, 1.15, 3.65):
        mesh.tube((bx, fy + 0.02, 2.88), (bx, fy - 0.68, z_bot - 0.04), 0.026, "dark", sides=6)

    # Botanical Timber Sign "TIỆM HOA ĐẢO NGỌC" (z = 3.84m)
    sign_board(mesh, "TIỆM HOA ĐẢO NGỌC", 0.0, fy - 0.26, 3.84,
               board_w=6.50, board_h=0.68, size=0.44,
               bg="olive_shutter", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)

    # Floor 2 (z in [3.50, 6.72]): Soft cream botanical loft with 3 casement windows + OVERFLOWING COLORFUL FLOWERBOXES!
    mesh.box((0.0, 0.02, 5.11), (w - 0.40, d - 0.44, 3.22), "cream", 0.05)
    for side in (-1, 1):
        # Climbing greenery trellis strips on left & right facade edges
        tx = side * (w * 0.5 - 0.36)
        mesh.box((tx, fy + 0.16, 5.20), (0.32, 0.08, 2.80), "warm_wood")
        for k in range(5):
            mesh.ellipsoid((tx, fy + 0.08, 4.25 + k * 0.50), (0.18, 0.10, 0.18),
                           "palm_light" if k % 2 == 0 else "palm_dark", 6, 4)
    for idx, wx in enumerate((-2.32, 0.0, 2.32)):
        front_window(mesh, wx, y_gf, 5.32, 1.38, 1.56, glass="glass_light", frame="olive_shutter",
                     divisions=2, sill_mat="warm_wood")
        bloom_order = (
            ("floral_pink", "floral_gold", "floral_lavender"),
            ("floral_gold", "floral_pink", "floral_lavender"),
            ("floral_lavender", "floral_pink", "floral_gold"),
        )[idx]
        colorful_flowerbox(mesh, wx, fy - 0.04, 4.20, 1.52, box_mat="warm_wood", bloom_mats=bloom_order)

    # Steep Pitched Terracotta Tile Roof + Charming Greenhouse Dormer Window (H = 9.60m!)
    mesh.box((0.0, -0.02, 6.78), (w - 0.06, d - 0.08, 0.18), "warm_wood")
    pitched_tile_roof(mesh, w, d, z_eave=6.92, ridge_h=2.62, roof_mat="roof",
                      gable_mat="cream", fascia_mat="warm_wood", overhang_front=0.36)
    # Front greenhouse dormer projecting cleanly on roof slope (y in [-3.4, -1.6], z in [7.2, 9.05])
    mesh.box((0.0, -2.25, 7.95), (2.25, 1.75, 1.35), "cream", 0.03)
    front_window(mesh, 0.0, -3.12, 7.95, 1.48, 0.96, glass="glass_light", frame="olive_shutter",
                 divisions=3, sill_mat="warm_wood", transom=False)
    colorful_flowerbox(mesh, 0.0, -3.38, 7.22, 1.50, box_mat="roof",
                       bloom_mats=("floral_pink", "floral_gold", "floral_lavender"))
    # Dormer pitched miniature cap
    prism(mesh,
          [(-1.26, -3.35, 8.60), (0.0, -3.35, 9.10), (0.0, -1.25, 9.10), (-1.26, -1.25, 8.60)],
          [(-1.26, -3.35, 8.72), (0.0, -3.35, 9.22), (0.0, -1.25, 9.22), (-1.26, -1.25, 8.72)], "roof")
    prism(mesh,
          [(0.0, -3.35, 9.10), (1.26, -3.35, 8.60), (1.26, -1.25, 8.60), (0.0, -1.25, 9.10)],
          [(0.0, -3.35, 9.22), (1.26, -3.35, 8.72), (1.26, -1.25, 8.72), (0.0, -1.25, 9.22)], "roof")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.0, 0.4, 2.6), (1.92, 5.32),
                      width=1.10, height=1.42, glass="glass_light", frame="olive_shutter")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.3, 0.0, 2.3), (1.92, 5.32),
                      width=1.30, height=1.42, glass="glass", frame="olive_shutter")


# =============================================================================
# 11. SHOP_ART_GALLERY ("PHÒNG TRANH AURORA") — W=10.8, D=9.0, H~10.4, front=-4.50
# =============================================================================
def shop_art_gallery(mesh, typeface=None):
    w, d = 10.8, 9.0
    fy = -d * 0.5  # -4.50
    ground_plinth(mesh, w, d, 0.30, "sandstone", "limestone")

    y_gf = fy + 0.22  # -4.28
    # Sculptural monolithic sandstone & warm-white gallery lower mass (z in [0.30, 4.65])
    mesh.box((0.0, 0.02, 2.48), (w - 0.36, d - 0.44, 4.35), "sandstone", 0.05)
    # Flush carved sandstone corner & portal piers at fy = -4.50 (leaving flanking exhibition vitrines cleanly exposed!)
    for px, pw in ((-5.02, 0.76), (-2.18, 0.62), (2.18, 0.62), (5.02, 0.76)):
        mesh.box((px, fy + 0.22, 2.48), (pw, 0.44, 4.35), "sandstone")
    # GRAND SCULPTURAL ARCHED PORTAL centered at x = 0 (recessed deep architectural museum arch!)
    arched_window(mesh, 0.0, y_gf, 0.34, width=3.10, rect_h=2.45, arch_r=1.35,
                  glass="glass_dark", frame="charcoal", surround="warm_white",
                  divisions=2, segs=12, sill_mat=None)
    # Warm backlit museum exhibition wall glow visible inside the portal
    mesh.box((0.0, y_gf - 0.055, 1.95), (2.40, 0.025, 1.45), "warm_glow")

    # Twin Sculptural Recessed Exhibition Vitrines flanking the grand portal (cleanly visible between piers!)
    for sx, art_mat in ((-3.60, "terracotta_rose"), (3.60, "plaster_teal")):
        front_window(mesh, sx, y_gf, 2.20, 1.85, 2.38, glass="glass_light", frame="champagne_gold",
                     divisions=1, sill_mat="warm_white", transom=False)
        # Minimalist framed canvas artwork relief inside gallery vitrine
        mesh.box((sx, y_gf - 0.06, 2.22), (1.08, 0.025, 1.42), "warm_white")
        mesh.box((sx, y_gf - 0.075, 2.22), (0.86, 0.02, 1.18), art_mat)

    # Museum Frieze Band & Hero Sign "PHÒNG TRANH AURORA" (z = 4.98m)
    mesh.box((0.0, -0.04, 4.82), (w - 0.06, d - 0.08, 0.36), "warm_white", 0.03)
    mesh.box((0.0, fy - 0.05, 4.66), (w - 0.14, 0.04, 0.06), "champagne_gold")
    sign_board(mesh, "PHÒNG TRANH AURORA", 0.0, fy - 0.28, 5.04,
               board_w=7.60, board_h=0.72, size=0.46,
               bg="charcoal", fg="white", depth=0.14, accent="champagne_gold", typeface=typeface)

    # Floor 2 (z in [5.00, 8.50]): Sculptural warm-white museum gallery with carved sandstone fins & panoramic loggia
    mesh.box((0.0, 0.02, 6.75), (w - 0.40, d - 0.44, 3.50), "warm_white", 0.05)
    # Left half: rhythmic sculptural sandstone vertical shadow fins
    for i in range(9):
        fx = -4.85 + i * 0.56
        mesh.box((fx, fy + 0.04, 6.75), (0.20, 0.34, 3.20), "sandstone")
    # Right half: dramatic wide panoramic museum loggia window framed in champagne gold
    front_window(mesh, 2.45, y_gf, 6.78, 4.40, 2.15, glass="glass_light", frame="champagne_gold",
                 divisions=3, sill_mat="sandstone")
    mesh.box((2.45, fy - 0.04, 5.72), (4.55, 0.08, 0.06), "champagne_gold")

    # SIGNATURE ARCHITECTURAL CLERESTORY GALLERY ROOF (twin sawtooth skylight monitors reaching H = 10.40m!)
    mesh.box((0.0, -0.04, 8.60), (w - 0.06, d - 0.08, 0.24), "warm_white", 0.03)
    # Twin parallel clerestory skylight monitors (front monitor y in [-3.9, -0.4], rear monitor y in [0.4, 3.9])
    for y_lo, y_hi in ((-3.95, -0.35), (0.45, 4.05)):
        # Vertical clerestory glass strip facing -Y
        mesh.box((0.0, y_lo + 0.10, 9.48), (w - 0.56, 0.12, 1.48), "recess")
        for b in range(5):
            bx = -3.80 + b * 1.90
            mesh.box((bx, y_lo + 0.02, 9.48), (1.76, 0.04, 1.32), "glass_light")
        for b in range(6):
            mesh.box((-4.75 + b * 1.90, y_lo, 9.48), (0.07, 0.10, 1.44), "charcoal")
        # Solid side gable cheeks enclosing each sawtooth prism
        for side in (-1, 1):
            xa, xb = (side * 4.88, side * 5.14) if side > 0 else (side * 5.14, side * 4.88)
            prism(mesh,
                  [(xa, y_lo, 8.70), (xb, y_lo, 8.70), (xb, y_hi, 8.70), (xa, y_hi, 8.70)],
                  [(xa, y_lo, 10.22), (xb, y_lo, 10.22), (xb, y_hi, 8.85), (xa, y_hi, 8.85)],
                  "warm_white")
        # Sloping architectural gallery roof slab with front overhanging visor (peaking at exact 10.40m!)
        prism(
            mesh,
            [(-5.25, y_lo - 0.24, 10.18), (5.25, y_lo - 0.24, 10.18),
             (5.25, y_hi + 0.05, 8.78), (-5.25, y_hi + 0.05, 8.78)],
            [(-5.25, y_lo - 0.24, 10.38), (5.25, y_lo - 0.24, 10.38),
             (5.25, y_hi + 0.05, 8.98), (-5.25, y_hi + 0.05, 8.98)],
            "sandstone",
        )
        mesh.box((0.0, y_lo - 0.25, 10.28), (10.50, 0.04, 0.08), "champagne_gold")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.0, 0.6, 2.8), (2.40, 6.75),
                      width=1.25, height=1.80, glass="glass", frame="charcoal")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-3.2, 0.0, 3.2), (2.40, 6.75),
                      width=1.70, height=1.70, glass="glass_dark", frame="charcoal")


# =============================================================================
# 12. SHOP_SPORT_MOTO ("THỂ THAO TỐC ĐỘ") — W=11.8, D=9.4, H~11.0, front=-4.70
# =============================================================================
def shop_sport_moto(mesh, typeface=None):
    w, d = 11.8, 9.4
    fy = -d * 0.5  # -4.70
    ground_plinth(mesh, w, d, 0.28, "charcoal", "cement")

    y_gf = fy + 0.24  # -4.46
    # Architectural concrete & dark-steel flagship ground showroom (z in [0.28, 4.05])
    mesh.box((0.0, 0.06, 2.16), (w - 0.36, d - 0.50, 3.77), "cement", 0.04)
    # Bold dark-steel structural frame piers flush at fy = -4.70 with race-red racing stripes
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.42), fy + 0.24, 2.16), (0.84, 0.48, 3.77), "charcoal")
        mesh.box((side * (w * 0.5 - 0.42), fy + 0.02, 2.16), (0.20, 0.04, 3.55), "race_red")

    # Wide flagship motorsport showroom dark glass with steel mullions
    mesh.box((0.0, y_gf - 0.02, 2.14), (10.00, 0.10, 3.48), "recess")
    for b in range(4):
        bx = -3.72 + b * 2.48
        mesh.box((bx, y_gf - 0.09, 2.14), (2.36, 0.04, 3.34),
                 "glass_dark" if b in (0, 3) else "glass_light")
    for b in range(5):
        mesh.box((-4.96 + b * 2.48, y_gf - 0.14, 2.14), (0.09, 0.14, 3.44), "charcoal")
    # Glowing red & white motorsport display strip inside showroom
    mesh.box((0.0, y_gf - 0.06, 3.64), (9.40, 0.03, 0.10), "race_red")
    mesh.box((0.0, y_gf - 0.06, 0.48), (9.40, 0.03, 0.08), "lamp")

    # Aerodynamic Cantilevered Dark-Steel Wing Canopy (strictly z >= 3.56m, overhang 0.84m!)
    prism(
        mesh,
        [(-5.80, fy - 0.84, 3.76), (5.80, fy - 0.84, 3.76),
         (5.80, fy + 0.04, 3.60), (-5.80, fy + 0.04, 3.60)],
        [(-5.80, fy - 0.84, 3.96), (5.80, fy - 0.84, 3.96),
         (5.80, fy + 0.04, 4.08), (-5.80, fy + 0.04, 4.08)],
        "charcoal",
    )
    mesh.box((0.0, fy - 0.85, 3.86), (11.56, 0.04, 0.10), "race_red")

    # High-Impact Motorsport Sign "THỂ THAO TỐC ĐỘ" + Twin Checkered Flag Strips (z = 4.46m)
    sign_board(mesh, "THỂ THAO TỐC ĐỘ", 0.0, fy - 0.34, 4.48,
               board_w=7.40, board_h=0.80, size=0.52,
               bg="charcoal", fg="white", depth=0.16, accent="race_red", typeface=typeface)
    checkered_strip(mesh, -5.45, fy - 0.24, 4.18, cols=5, rows=2, tile_w=0.30, tile_h=0.28)
    checkered_strip(mesh, 3.95, fy - 0.24, 4.18, cols=5, rows=2, tile_w=0.30, tile_h=0.28)

    # FLOORS 2 & 3 (z in [4.05, 9.95]): Architectural Concrete + Overhanging Charcoal Steel Showcase Box + Red Accents
    mesh.box((0.0, 0.06, 7.00), (w - 0.42, d - 0.52, 5.90), "cement", 0.05)
    # Floor 2 dramatic framed dark-steel showcase box (z in [5.05, 7.55], projecting cleanly 0.38m past fy)
    mesh.box((0.0, fy + 0.02, 7.55), (10.60, 0.80, 0.22), "charcoal")
    mesh.box((0.0, fy + 0.02, 5.05), (10.60, 0.80, 0.22), "charcoal")
    for side in (-1, 1):
        mesh.box((side * 5.20, fy + 0.02, 6.30), (0.24, 0.80, 2.68), "charcoal")
    mesh.box((0.0, fy - 0.39, 7.55), (10.56, 0.04, 0.08), "race_red")
    front_window(mesh, 0.0, fy + 0.26, 6.30, 9.80, 2.20, glass="glass_dark", frame="charcoal",
                 divisions=5, sill_mat=None)
    # Dynamic diagonal race-red accent fins on left & right of Floor 2 showcase
    for fx in (-4.40, -3.95, 3.95, 4.40):
        mesh.tube((fx, fy - 0.24, 5.20), (fx + 0.32, fy - 0.24, 7.40), 0.045, "race_red", sides=6)

    # Floor 3 horizontal panoramic pit-loft strip window (z = 8.75m)
    front_window(mesh, 0.0, fy + 0.24, 8.75, 9.40, 1.55, glass="glass_light", frame="charcoal",
                 divisions=6, sill_mat="charcoal")

    # Sculpted Cantilevered Motorsport Wing Parapet & Aero-Fin Crown (exact H = 11.00m!)
    prism(
        mesh,
        [(-5.88, fy - 0.58, 10.12), (5.88, fy - 0.58, 10.12),
         (5.88, d * 0.5 - 0.06, 9.95), (-5.88, d * 0.5 - 0.06, 9.95)],
        [(-5.88, fy - 0.58, 10.46), (5.88, fy - 0.58, 10.46),
         (5.88, d * 0.5 - 0.06, 10.22), (-5.88, d * 0.5 - 0.06, 10.22)],
        "charcoal",
    )
    mesh.box((0.0, fy - 0.60, 10.30), (11.70, 0.04, 0.12), "race_red")
    # Sculptural steel rooftop aero ribs + race-red crown spoiler reaching 11.00m
    for rx in (-4.4, -2.2, 0.0, 2.2, 4.4):
        mesh.box((rx, 0.4, 10.60), (0.14, 7.20, 0.42), "hardware")
    mesh.box((0.0, 2.20, 10.88), (8.40, 1.20, 0.24), "race_red", 0.025)

    side_windows_both(mesh, w * 0.5 - 0.21, (-2.2, 0.4, 2.8), (2.20, 6.30, 8.75),
                      width=1.40, height=1.55, glass="glass_dark", frame="charcoal")
    rear_windows_grid(mesh, d * 0.5 - 0.21, (-3.6, 0.0, 3.6), (2.20, 6.30, 8.75),
                      width=1.70, height=1.55, glass="glass", frame="charcoal")


# =============================================================================
# 13. RESIDENCE_LIMESTONE_VILLA (UNBRANDED) — W=8.8, D=9.0, H~11.4, front=-4.50
# =============================================================================
def residence_limestone_villa(mesh, typeface=None):
    w, d = 8.8, 9.0
    fy = -d * 0.5  # -4.50
    ground_plinth(mesh, w, d, 0.30, "sandstone", "limestone")

    y_gf = fy + 0.22  # -4.28
    # Main 3-story residential limestone body (z in [0.30, 9.35])
    mesh.box((0.0, 0.02, 4.82), (w - 0.40, d - 0.44, 9.05), "limestone", 0.05)
    # Rusticated sandstone corner quoins flush at fy = -4.50 on ground & upper corners
    for side in (-1, 1):
        for k in range(11):
            qw = 0.44 if k % 2 == 0 else 0.32
            mesh.box((side * (w * 0.5 - qw * 0.5), fy + 0.22, 0.68 + k * 0.78),
                     (qw, 0.44, 0.42), "sandstone")

    # CLASSICAL RECESSED STONE ENTRANCE PORTICO centered at x = 0 (strictly domestic, ZERO signs!)
    # Paired stone portico columns sitting flush at fy = -4.50 (y_center = fy + 0.16, r = 0.16 -> front = fy!)
    for cx in (-1.06, 1.06):
        mesh.box((cx, fy + 0.17, 0.44), (0.38, 0.34, 0.28), "sandstone")
        mesh.tube((cx, fy + 0.17, 0.58), (cx, fy + 0.17, 3.05), 0.15, "warm_white", 0.135, 14)
        mesh.box((cx, fy + 0.17, 3.14), (0.40, 0.36, 0.18), "sandstone")
    # Portico classical entablature & triangular pediment strictly at z >= 3.22m (overhanging 0.28m)
    mesh.box((0.0, fy + 0.02, 3.34), (2.75, 0.60, 0.22), "warm_white", 0.02)
    prism(mesh,
          [(-1.42, fy - 0.28, 3.45), (1.42, fy - 0.28, 3.45), (1.42, fy + 0.26, 3.45), (-1.42, fy + 0.26, 3.45)],
          [(-0.08, fy - 0.28, 3.92), (0.08, fy - 0.28, 3.92), (0.08, fy + 0.26, 3.92), (-0.08, fy + 0.26, 3.92)],
          "sandstone")
    # Handsome Paneled Wooden Front Door cleanly proud of main limestone wall (-4.26) and recessed behind portico columns (-4.50)!
    mesh.box((0.0, fy + 0.22, 1.48), (1.40, 0.10, 2.38), "warm_white")
    mesh.box((0.0, fy + 0.16, 1.46), (1.22, 0.06, 2.30), "wood")
    for pz in (0.94, 1.86):
        for px in (-0.28, 0.28):
            mesh.box((px, fy + 0.115, pz), (0.38, 0.035, 0.64), "warm_wood")
    mesh.box((0.46, fy + 0.10, 1.32), (0.045, 0.045, 0.22), "champagne_gold")
    # Arched transom fanlight above wooden door cleanly visible on wall plane
    arched_window(mesh, 0.0, fy + 0.24, 2.60, width=1.22, rect_h=0.06, arch_r=0.44,
                  glass="glass_light", frame="wood", surround="warm_white", divisions=2, segs=8, sill_mat=None)

    # Flanking Ground-Floor Residential Living-Room Windows with Olive Louvered Shutters
    for wx in (-2.80, 2.80):
        shuttered_window(mesh, wx, y_gf, 1.88, width=1.25, height=1.68,
                         shutter_mat="olive_shutter", glass="glass_light", frame="wood", sill_mat="warm_white")

    # Crisp belt cornices between Floors 1/2 and 2/3
    for bz in (3.55, 6.48):
        mesh.box((0.0, 0.0, bz), (w - 0.14, d - 0.16, 0.20), "warm_white", 0.02)

    # Floors 2 & 3: Louvered shuttered casement windows + wrought-iron flower balconies
    for wx in (-2.80, 0.0, 2.80):
        # Floor 2 (z = 5.05m): center has flower balcony, sides have louvered shutters
        if wx == 0.0:
            front_window(mesh, 0.0, y_gf, 5.00, 1.85, 2.10, glass="glass", frame="wood",
                         divisions=2, sill_mat=None)
            wrought_balcony(mesh, 0.0, fy + 0.06, 3.88, width=2.75, depth=0.68,
                            deck_mat="sandstone", rail_mat="dark", flowers=True,
                            bloom_mats=("floral_pink", "floral_gold"))
        else:
            shuttered_window(mesh, wx, y_gf, 5.08, width=1.25, height=1.62,
                             shutter_mat="olive_shutter", glass="glass_light", frame="wood")
        # Floor 3 (z = 7.92m): flanking flower balconies + center shuttered window
        if wx != 0.0:
            front_window(mesh, wx, y_gf, 7.86, 1.48, 1.98, glass="glass", frame="wood",
                         divisions=2, sill_mat=None)
            wrought_balcony(mesh, wx, fy + 0.06, 6.80, width=2.15, depth=0.62,
                            deck_mat="sandstone", rail_mat="dark", flowers=True,
                            bloom_mats=("floral_gold", "floral_pink"))
        else:
            shuttered_window(mesh, 0.0, y_gf, 7.92, width=1.35, height=1.60,
                             shutter_mat="olive_shutter", glass="glass_light", frame="wood")

    # Upper cornice + pitched terracotta villa roof + stucco residential chimney (H = 11.40m!)
    mesh.box((0.0, -0.02, 9.40), (w - 0.06, d - 0.08, 0.24), "warm_white", 0.025)
    pitched_tile_roof(mesh, w, d, z_eave=9.56, ridge_h=1.76, roof_mat="roof",
                      gable_mat="limestone", fascia_mat="warm_wood", overhang_front=0.36)
    mesh.box((-2.45, 1.65, 10.68), (0.76, 0.76, 1.42), "limestone", 0.025)
    mesh.box((-2.45, 1.65, 11.40), (0.88, 0.88, 0.08), "roof")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.2, 0.4, 2.8), (1.92, 5.08, 7.92),
                      width=1.08, height=1.45, glass="glass", frame="wood")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.6, 0.0, 2.6), (1.92, 5.08, 7.92),
                      width=1.35, height=1.45, glass="glass_dark", frame="wood")


# =============================================================================
# 14. RESIDENCE_TERRACOTTA_ROW (UNBRANDED) — W=7.8, D=8.8, H~14.2, front=-4.40
# =============================================================================
def residence_terracotta_row(mesh, typeface=None):
    w, d = 7.8, 8.8
    fy = -d * 0.5  # -4.40
    ground_plinth(mesh, w, d, 0.30, "sandstone", "cream")

    y_gf = fy + 0.22  # -4.18
    # Ground floor ivory & sandstone domestic base (z in [0.30, 3.30], ZERO commercial signs!)
    mesh.box((0.0, 0.02, 1.80), (w - 0.36, d - 0.44, 3.00), "cream", 0.04)
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.34), fy + 0.22, 1.80), (0.68, 0.44, 3.00), "sandstone")
    # Arched wooden residential entry door on left (x = -2.20) + twin arched domestic windows on right
    arched_window(mesh, -2.20, y_gf, 0.34, width=1.24, rect_h=1.72, arch_r=0.56,
                  glass="wood", frame="warm_wood", surround="sandstone", divisions=1, segs=8, sill_mat=None)
    mesh.box((-1.80, y_gf - 0.14, 1.24), (0.04, 0.04, 0.24), "champagne_gold")
    for wx in (0.28, 2.28):
        arched_window(mesh, wx, y_gf, 0.92, width=1.30, rect_h=1.18, arch_r=0.56,
                      glass="glass_light", frame="dark", surround="sandstone", divisions=2, segs=8, sill_mat="sandstone")

    # FLOORS 2, 3 & 4 (z in [3.30, 12.15]): Slender 4-story Terracotta & Ivory Rowhouse!
    mesh.box((0.0, 0.02, 7.72), (w - 0.40, d - 0.44, 8.85), "terracotta_rose", 0.05)
    # Crisp ivory corner pilasters & floor belt courses
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.26), fy + 0.18, 7.72), (0.36, 0.18, 8.75), "cream")
    for bz in (3.34, 6.26, 9.20):
        mesh.box((0.0, 0.0, bz), (w - 0.14, d - 0.16, 0.20), "cream", 0.02)

    # 3 upper residential floors with true arched ivory-framed windows & alternating wrought-iron balconies!
    floor_bases = (3.44, 6.36, 9.30)
    for fi, zb in enumerate(floor_bases):
        for wx in (-1.72, 1.72):
            arched_window(mesh, wx, y_gf, zb + 0.30, width=1.68, rect_h=1.42, arch_r=0.66,
                          glass="glass" if fi % 2 == 0 else "glass_light",
                          frame="wood", surround="cream", divisions=2, segs=8, sill_mat=None)
        if fi in (0, 2):
            # Full-width wrought-iron rowhouse balcony on Floors 2 & 4
            wrought_balcony(mesh, 0.0, fy + 0.05, zb + 0.22, width=6.10, depth=0.72,
                            deck_mat="cream", rail_mat="dark", flowers=(fi == 0),
                            bloom_mats=("floral_gold", "floral_pink"))
        else:
            # Twin Juliette balconies with flowerboxes on Floor 3
            for wx in (-1.72, 1.72):
                wrought_balcony(mesh, wx, fy + 0.05, zb + 0.22, width=2.25, depth=0.58,
                                deck_mat="cream", rail_mat="dark", flowers=True,
                                bloom_mats=("floral_pink", "floral_gold"))

    # Upper ivory cornice + pitched coastal terracotta tile roof reaching H = 14.20m!
    mesh.box((0.0, -0.02, 12.22), (w - 0.06, d - 0.08, 0.24), "cream", 0.025)
    pitched_tile_roof(mesh, w, d, z_eave=12.38, ridge_h=1.74, roof_mat="roof",
                      gable_mat="terracotta_rose", fascia_mat="warm_wood", overhang_front=0.34)
    mesh.box((1.95, 1.40, 13.52), (0.68, 0.68, 1.34), "cream")
    mesh.box((1.95, 1.40, 14.20), (0.78, 0.78, 0.08), "roof")

    side_windows_both(mesh, w * 0.5 - 0.20, (-2.0, 0.5, 2.8), (1.85, 4.85, 7.80, 10.72),
                      width=1.02, height=1.45, glass="glass", frame="wood")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.1, 0.0, 2.1), (1.85, 4.85, 7.80, 10.72),
                      width=1.25, height=1.45, glass="glass_dark", frame="wood")


# =============================================================================
# 15. RESIDENCE_MODERN_LOFT (UNBRANDED) — W=9.6, D=9.2, H~14.8, front=-4.60
# =============================================================================
def residence_modern_loft(mesh, typeface=None):
    w, d = 9.6, 9.2
    fy = -d * 0.5  # -4.60
    ground_plinth(mesh, w, d, 0.28, "cement", "charcoal")

    y_gf = fy + 0.22  # -4.38
    # Ground architectural concrete domestic base (z in [0.28, 3.35], strictly residential, ZERO signs!)
    mesh.box((0.0, 0.02, 1.82), (w - 0.36, d - 0.44, 3.07), "cement", 0.04)
    # Concrete frame piers flush at fy = -4.60
    for px, pw in ((-4.44, 0.72), (1.42, 0.46), (4.44, 0.72)):
        mesh.box((px, fy + 0.22, 1.82), (pw, 0.44, 3.07), "cement")
    # Slatted warm-wood residential garage / courtyard gate on left (x = -1.52)
    mesh.box((-1.52, y_gf - 0.02, 1.60), (4.85, 0.08, 2.60), "charcoal")
    for k in range(11):
        mesh.box((-1.52, y_gf - 0.09, 0.46 + k * 0.225), (4.70, 0.05, 0.14), "warm_wood")
    # Private oak-and-glass residential lobby vestibule door on right (x = 2.92)
    front_window(mesh, 2.92, y_gf, 1.66, 2.10, 2.64, glass="glass_dark", frame="charcoal",
                 divisions=2, sill_mat=None)
    mesh.box((2.58, y_gf - 0.15, 1.24), (0.045, 0.045, 0.40), "warm_wood")

    # FLOORS 2, 3 & 4 (z in [3.35, 13.60]): Contemporary Town Residence with Asymmetric Recessed Glass Terraces & Wood-Slat Screens!
    # Main rear residential core (y in [-2.60, +4.38])
    mesh.box((0.0, 0.88, 8.48), (w - 0.40, 7.00, 10.25), "warm_white", 0.05)

    # Asymmetric interlocking architectural floor layout:
    # Floor 2 (z: 3.35..6.75): Recessed terrace on LEFT (x in [-4.5, +0.9]), solid wood-slat & glass bay on RIGHT (x in [+0.9, +4.5])
    # Floor 3 (z: 6.75..10.15): Solid bay + wood-slat screen on LEFT (x in [-4.5, -0.7]), recessed glass terrace on RIGHT (x in [-0.7, +4.5])
    # Floor 4 (z: 10.15..13.55): Wide penthouse glass terrace on LEFT/CENTER with timber screen on RIGHT!
    levels = [
        (3.35, 6.75, "left"),
        (6.75, 10.15, "right"),
        (10.15, 13.55, "left"),
    ]
    for fi, (zb, zt, terrace_side) in enumerate(levels):
        fh = zt - zb
        zm = 0.5 * (zb + zt)
        # Crisp cantilevered warm-white floor slab band framing front elevation (overhang 0.36m past fy)
        mesh.box((0.0, -0.18, zb + 0.14), (w - 0.08, d + 0.32, 0.28), "warm_white", 0.025)
        if terrace_side == "left":
            # Solid cantilevered apartment wing on RIGHT (wall front at fy + 0.20 so sleek window projects cleanly proud!)
            mesh.box((2.70, -3.45, zm), (3.80, 1.90, fh), "cement" if fi == 0 else "warm_white", 0.03)
            front_window(mesh, 2.75, fy + 0.20, zm + 0.06, 2.65, 2.15,
                         glass="glass_dark", frame="charcoal", divisions=2, sill_mat=None)
            # Vertical wood-slat architectural privacy screen across right-side edge & terrace divider
            for k in range(8):
                mesh.box((0.86 + k * 0.16, fy - 0.08, zm), (0.065, 0.18, fh - 0.26), "warm_wood")
            # Deeply recessed terrace on LEFT (x in [-4.55, +0.70]) with warm wood ceiling & frameless glass rail
            mesh.box((-1.92, -3.60, zt - 0.08), (5.20, 1.95, 0.10), "warm_wood")
            front_window(mesh, -1.92, -2.62, zm, 4.65, 2.55, glass="glass_light", frame="charcoal",
                         divisions=4, sill_mat=None)
            mesh.box((-1.92, fy - 0.26, zb + 0.78), (5.20, 0.04, 0.96), "glass_light")
            mesh.box((-1.92, fy - 0.26, zb + 1.28), (5.30, 0.07, 0.055), "charcoal")
            mesh.box((-4.58, -3.58, zm), (0.28, 2.25, fh), "warm_white")
            # Built-in terrace planter
            colorful_flowerbox(mesh, -3.65, fy + 0.04, zb + 0.28, 1.45, box_mat="cement",
                               bloom_mats=("palm_light", "palm_dark"))
        else:
            # Solid cantilevered apartment wing on LEFT (wall front at fy + 0.20 so window is cleanly visible!)
            mesh.box((-2.70, -3.45, zm), (3.80, 1.90, fh), "warm_white", 0.03)
            front_window(mesh, -2.75, fy + 0.20, zm + 0.06, 2.65, 2.15,
                         glass="glass", frame="charcoal", divisions=2, sill_mat=None)
            # Wood-slat screen shading left window & dividing terrace
            for k in range(8):
                mesh.box((-0.86 - k * 0.16, fy - 0.08, zm), (0.065, 0.18, fh - 0.26), "warm_wood")
            # Deeply recessed terrace on RIGHT (x in [-0.70, +4.55])
            mesh.box((1.92, -3.60, zt - 0.08), (5.20, 1.95, 0.10), "warm_wood")
            front_window(mesh, 1.92, -2.62, zm, 4.65, 2.55, glass="glass_light", frame="charcoal",
                         divisions=4, sill_mat=None)
            mesh.box((1.92, fy - 0.26, zb + 0.78), (5.20, 0.04, 0.96), "glass_light")
            mesh.box((1.92, fy - 0.26, zb + 1.28), (5.30, 0.07, 0.055), "charcoal")
            mesh.box((4.58, -3.58, zm), (0.28, 2.25, fh), "warm_white")
            colorful_flowerbox(mesh, 3.65, fy + 0.04, zb + 0.28, 1.45, box_mat="cement",
                               bloom_mats=("palm_light", "palm_dark"))

    # Crisp Minimalist Flat Parapet & Tucked Rooftop Shade Pergola (exact H = 14.80m!)
    mesh.box((0.0, -0.20, 13.70), (w - 0.04, d + 0.36, 0.28), "warm_white", 0.025)
    mesh.box((0.0, fy - 0.12, 14.20), (w - 0.14, 0.24, 0.78), "warm_white")
    mesh.box((0.0, fy - 0.26, 14.58), (w - 0.10, 0.08, 0.06), "charcoal")
    mesh.box((0.0, d * 0.5 - 0.22, 14.18), (w - 0.18, 0.24, 0.74), "warm_white")
    for side in (-1, 1):
        mesh.box((side * (w * 0.5 - 0.18), 0.0, 14.18), (0.24, d - 0.20, 0.74), "warm_white")
    # Rooftop stair bulkhead + subtle wood slat canopy reaching 14.80m
    mesh.box((-1.60, 1.85, 14.28), (4.20, 2.80, 0.96), "cement", 0.03)
    mesh.box((1.80, -1.60, 14.74), (4.20, 3.20, 0.10), "warm_wood")
    for px in (0.0, 3.60):
        for py in (-3.0, -0.2):
            mesh.box((px, py, 14.25), (0.14, 0.14, 0.92), "charcoal")

    side_windows_both(mesh, w * 0.5 - 0.20, (-1.2, 1.4, 3.2), (1.85, 5.05, 8.45, 11.85),
                      width=1.25, height=1.75, glass="glass", frame="charcoal")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-2.8, 0.0, 2.8), (1.85, 5.05, 8.45, 11.85),
                      width=1.65, height=1.75, glass="glass_dark", frame="charcoal")


# =============================================================================
# 16. RESIDENCE_CORNER_MIDRISE (UNBRANDED) — W=15.6, D=11.0, H~18.2, front=-5.50
# =============================================================================
def residence_corner_midrise(mesh, typeface=None):
    w, d = 15.6, 11.0
    fy = -d * 0.5  # -5.50
    ground_plinth(mesh, w, d, 0.34, "sandstone", "limestone")

    y_gf = fy + 0.22  # -5.28
    # Ground-Floor Dignified Residential Lobby Podium (z in [0.34, 3.65], ZERO commercial signs!)
    mesh.box((0.0, 0.02, 2.00), (w - 0.36, d - 0.44, 3.32), "limestone", 0.05)
    # Stone podium piers flush at fy = -5.50
    for px in (-7.42, -3.20, 3.20, 7.42):
        pw = 0.76 if abs(px) > 5.0 else 0.58
        mesh.box((px, fy + 0.22, 2.00), (pw, 0.44, 3.32), "sandstone")
    # Central Residential Lobby Glazed Entrance (x = 0, unbranded architectural wood & limestone canopy at z = 3.36m)
    front_window(mesh, 0.0, y_gf, 1.88, 4.60, 2.95, glass="glass_dark", frame="wood",
                 divisions=4, sill_mat=None)
    # Unbranded architectural lobby entrance canopy strictly at z >= 3.20m (overhang 0.72m)
    mesh.box((0.0, fy - 0.34, 3.38), (6.00, 0.76, 0.28), "limestone", 0.03)
    mesh.box((0.0, fy - 0.34, 3.22), (5.60, 0.64, 0.06), "warm_wood")
    for lx in (-1.8, 0.0, 1.8):
        mesh.box((lx, fy - 0.36, 3.18), (0.30, 0.10, 0.025), "warm_glow")
    # Flanking ground-floor residential windows with warm-wood privacy fins
    for sx in (-5.32, 5.32):
        front_window(mesh, sx, y_gf, 1.98, 2.95, 2.25, glass="glass_light", frame="dark",
                     divisions=3, sill_mat="sandstone")
        for dx in (-1.10, 0.0, 1.10):
            mesh.box((sx + dx, fy + 0.05, 1.98), (0.08, 0.08, 2.28), "warm_wood")

    # Podium transition cornice (z = 3.68m)
    mesh.box((0.0, 0.0, 3.68), (w - 0.06, d - 0.08, 0.26), "sandstone", 0.03)

    # FLOORS 2, 3, 4 & 5 (4 upper apartment floors @ 3.12m = 12.48m -> z in [3.80, 16.28])
    # Main tower mass recessed slightly on X (+-6.95 -> leaves 0.85m on BOTH sides for true WRAP-AROUND CORNER BALCONIES inside [-7.80, +7.80]!)
    tower_w = w - 1.72  # 13.88 (x in [-6.94, +6.94])
    tower_d = d - 0.70  # 10.30 (y in [-5.05, +5.25])
    mesh.box((0.0, 0.10, 10.04), (tower_w, tower_d, 12.48), "warm_white", 0.07)
    # Central bay-teal vertical architectural stair/bay accent spine
    mesh.box((0.0, -4.94, 10.04), (3.40, 0.34, 12.35), "plaster_teal")

    for floor in range(4):
        z_bot = 3.82 + floor * 3.12
        z_win = z_bot + 1.54
        # Central bay windows on teal spine
        front_window(mesh, 0.0, -5.06, z_win, 2.40, 2.05,
                     glass="glass_light" if floor % 2 == 0 else "glass",
                     frame="dark", divisions=2, sill_mat="warm_white")

        # SWEEPING WRAP-AROUND CORNER BALCONIES wrapping BOTH (-Y/-X) and (-Y/+X) corners!
        # Strictly within X in [-7.78, +7.78] (inside +-7.80!) and front Y = -6.22 (0.72m overhang <= 0.90m!)
        for side in (-1, 1):
            # Front balcony sliding glass doors on wing
            front_window(mesh, side * 4.55, -5.04, z_win, 3.65, 2.20,
                         glass="glass_dark" if (floor + (1 if side > 0 else 0)) % 2 == 0 else "glass",
                         frame="dark", divisions=3, sill_mat=None)
            # Side balcony sliding glass doors wrapping around +X / -X corner!
            side_x = side * (tower_w * 0.5)  # +-6.94
            mesh.box((side_x + side * 0.03, -2.55, z_win), (0.08, 3.20, 2.25), "recess")
            mesh.box((side_x + side * 0.08, -2.55, z_win), (0.035, 3.05, 2.15), "glass_light")
            for dy in (-1.52, -0.50, 0.50, 1.52):
                mesh.box((side_x + side * 0.12, -2.55 + dy, z_win), (0.06, 0.05, 2.18), "dark")

            # L-shaped Wrap-Around Balcony Deck Slab (front arm + side wrap arm meeting seamlessly at corner!)
            # Front arm: x in [1.95..7.76] (or mirrored), y in [-6.22..-4.98]
            fx_mid = side * 4.86
            mesh.box((fx_mid, -5.60, z_bot + 0.12), (5.82, 1.24, 0.20), "warm_white", 0.025)
            # Side wrap arm: x in [6.90..7.76], y in [-6.22..-0.40]
            sx_mid = side * 7.33
            mesh.box((sx_mid, -3.31, z_bot + 0.12), (0.86, 5.82, 0.20), "warm_white", 0.025)

            # Continuous dark-steel handrail & vertical pickets wrapping seamlessly around corner!
            rail_z = z_bot + 1.06
            # Front railing along y = -6.18
            mesh.box((fx_mid, -6.18, rail_z), (5.76, 0.055, 0.055), "dark")
            mesh.box((fx_mid, -6.18, z_bot + 0.30), (5.76, 0.04, 0.04), "dark")
            for k in range(13):
                px = side * (2.02 + 5.66 * k / 12.0)
                mesh.box((px, -6.18, z_bot + 0.66), (0.032, 0.032, 0.78), "dark")
            # Side corner-wrap railing along x = side * 7.72, y in [-6.18..-0.44]
            edge_x = side * 7.72
            mesh.box((edge_x, -3.31, rail_z), (0.055, 5.76, 0.055), "dark")
            mesh.box((edge_x, -3.31, z_bot + 0.30), (0.04, 5.76, 0.04), "dark")
            for k in range(13):
                py = -6.18 + 5.74 * k / 12.0
                mesh.box((edge_x, py, z_bot + 0.66), (0.032, 0.032, 0.78), "dark")
            # Return rail at rear of side wrap (y = -0.44)
            mesh.box((sx_mid, -0.44, rail_z), (0.82, 0.055, 0.055), "dark")
            # Warm-wood privacy slat accent screen on inner balcony divider
            mesh.box((side * 2.04, -5.60, z_bot + 1.58), (0.10, 1.05, 2.72), "warm_wood")
            # Built-in corner balcony greenery planter on alternating floors
            if floor % 2 == (0 if side < 0 else 1):
                colorful_flowerbox(mesh, side * 5.80, -5.94, z_bot + 0.22, 1.35,
                                   box_mat="sandstone", bloom_mats=("floral_gold", "floral_pink"))

        # Rear side & back apartment windows per floor
        side_windows_both(mesh, tower_w * 0.5, (1.2, 3.6), (z_win,),
                          width=1.65, height=1.80, glass="glass", frame="dark")
        rear_windows_grid(mesh, d * 0.5 - 0.24, (-4.8, -1.6, 1.6, 4.8), (z_win,),
                          width=2.10, height=1.80, glass="glass_dark", frame="dark")

    # Ground side & rear windows
    side_windows_both(mesh, w * 0.5 - 0.20, (-2.8, 0.2, 3.2), (1.98,),
                      width=1.80, height=1.85, glass="glass", frame="dark")
    rear_windows_grid(mesh, d * 0.5 - 0.20, (-4.8, -1.6, 1.6, 4.8), (1.98,),
                      width=2.10, height=1.85, glass="glass_dark", frame="dark")

    # Stepped Coastal Rooftop Parapet, Sky Lounge & Timber Pergola Crown reaching exact H = 18.20m!
    mesh.box((0.0, 0.0, 16.40), (tower_w + 0.56, tower_d + 0.56, 0.28), "warm_white", 0.03)
    mesh.box((0.0, -5.22, 16.40), (tower_w + 0.50, 0.06, 0.14), "plaster_teal")
    # Parapet walls
    mesh.box((0.0, -5.06, 16.92), (tower_w + 0.20, 0.28, 0.80), "warm_white")
    mesh.box((0.0, 5.14, 16.92), (tower_w + 0.20, 0.28, 0.80), "warm_white")
    for side in (-1, 1):
        mesh.box((side * (tower_w * 0.5 + 0.04), 0.04, 16.92), (0.28, tower_d + 0.10, 0.80), "warm_white")
    # Recessed rooftop residential sky-lounge volume
    mesh.box((0.0, 1.65, 17.32), (7.60, 4.80, 1.60), "limestone", 0.05)
    front_window(mesh, 0.0, -0.75, 17.35, 5.40, 1.05, glass="glass_light", frame="dark",
                 divisions=4, sill_mat=None, transom=False)
    # Open coastal rooftop timber pergola over front terrace reaching exact 18.20m
    for px in (-5.4, -1.8, 1.8, 5.4):
        for py in (-4.4, -1.2):
            mesh.box((px, py, 17.30), (0.22, 0.22, 1.56), "dark")
        mesh.box((px, -2.8, 18.08), (0.22, 3.55, 0.18), "dark")
    for py in (-4.4, -1.2):
        mesh.box((0.0, py, 18.08), (11.10, 0.22, 0.18), "dark")
    for i in range(13):
        ry = -4.2 + 2.8 * i / 12.0
        mesh.box((0.0, ry, 18.17), (10.90, 0.12, 0.06), "warm_wood")


# =============================================================================
# ORDERED BUILD REGISTRY (12 Specialty Shops + 4 Purely Residential Buildings)
# =============================================================================
SHOPS_AND_RESIDENCES = [
    ("Shop_Bakery", "Tiệm bánh Aurora", "building", shop_bakery),
    ("Shop_Bookstore", "Nhà sách Hải Vân", "building", shop_bookstore),
    ("Shop_Pharmacy", "Nhà thuốc An Khang", "building", shop_pharmacy),
    ("Shop_Seafood_Bistro", "Nhà hàng Biển Xanh", "building", shop_seafood_bistro),
    ("Shop_Fashion_Boutique", "Thời trang Ánh Dương", "building", shop_fashion_boutique),
    ("Shop_EV_Showroom", "Showroom Xe Điện", "building", shop_ev_showroom),
    ("Shop_Gelato_Tea", "Trà & Kem Ven Vịnh", "building", shop_gelato_tea),
    ("Shop_Convenience", "Siêu thị Mini 24H", "building", shop_convenience),
    ("Shop_Electronics", "Trung tâm Công nghệ", "building", shop_electronics),
    ("Shop_Florist_Studio", "Tiệm hoa Đảo Ngọc", "building", shop_florist_studio),
    ("Shop_Art_Gallery", "Phòng tranh Aurora", "building", shop_art_gallery),
    ("Shop_Sport_Moto", "Thể thao Tốc độ", "building", shop_sport_moto),
    ("Residence_Limestone_Villa", "Biệt thự phố đá vôi", "building", residence_limestone_villa),
    ("Residence_Terracotta_Row", "Nhà phố đất nung 4 tầng", "building", residence_terracotta_row),
    ("Residence_Modern_Loft", "Nhà phố đương đại 4 tầng", "building", residence_modern_loft),
    ("Residence_Corner_Midrise", "Chung cư ven vịnh 5 tầng", "building", residence_corner_midrise),
]
