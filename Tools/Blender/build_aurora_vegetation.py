"""Fix Pine.fbx LOD foliage visibility and build 6 GPU-instancable tropical vegetation FBXs."""
import argparse
import hashlib
import json
import math
import random
import sys
from pathlib import Path

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from aurora_geometry import MeshBuffer, material

PINE_OUT = ROOT / "Assets/05_DiaHinh/Art/Pine.fbx"
MANIFEST_PATH = ROOT / "Assets/05_DiaHinh/Realism/Manifest.json"
VEG_OUT = ROOT / "Assets/05_DiaHinh/Resources/AuroraVegetation"
PREVIEW = ROOT / "Art/AuroraIsland/Preview/12-Cay-Coi-Dao-Aurora.png"


def make_palette():
    return {
        "AR_pine_trunk_d1c51b5": material("AR_pine_trunk_d1c51b5", "594535", .90, 0),
        "AR_bark_cc86fbe": material("AR_bark_cc86fbe", "6D543D", .88, 0),
        "AR_leaf_olive_59cc205": material("AR_leaf_olive_59cc205", "395C3A", .68, 0),
        "AR_leaf_green_65737e0": material("AR_leaf_green_65737e0", "2D5234", .66, 0),
        "AR_leaf_sun_4c75c2d": material("AR_leaf_sun_4c75c2d", "4E7342", .64, 0),
        "blossom_flamboyant": material("Veg_BlossomFlamboyant", "E04428", .54, 0),
        "blossom_gold": material("Veg_BlossomGold", "F2C236", .52, 0),
        "blossom_coral": material("Veg_BlossomCoral", "DF4E76", .55, 0),
    }


def add_bough_fan(mesh, center, direction, width, length, thickness, mat_a, mat_b, rng):
    """Sculpted 3D overlapping evergreen bough cushion so LODs never turn trees bald."""
    d = direction.normalized()
    up = Vector((0, 0, 1))
    side = d.cross(up)
    if side.length < 1e-4:
        side = Vector((1, 0, 0))
    else:
        side.normalize()
    ortho = side.cross(d).normalized()
    c = Vector(center)
    # 3 crossed diamond/ridge fronds forming a lush 3D needle volume
    for k, roll in enumerate((-0.42, 0.0, 0.42)):
        s = side * math.cos(roll) + ortho * math.sin(roll)
        n = ortho * math.cos(roll) - side * math.sin(roll)
        p0 = c - d * (length * .12)
        p1 = c + d * (length * .42) + s * (width * .52) + n * (thickness * .25)
        p2 = c + d * length - up * (thickness * .18)
        p3 = c + d * (length * .42) - s * (width * .52) + n * (thickness * .25)
        ridge = c + d * (length * .48) + n * (thickness * .55)
        mat = mat_a if (k % 2 == 0 or rng.random() < .6) else mat_b
        verts = [tuple(p) for p in (p0, p1, p2, p3, ridge)]
        faces = [
            (0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4),
            (4, 1, 0), (4, 2, 1), (4, 3, 2), (4, 0, 3),
        ]
        mesh.add(verts, faces, mat, smooth=True)


def add_leaf_blade(mesh, start, end, width, mat):
    a, b = Vector(start), Vector(end)
    direction = b - a
    if direction.length < 1e-4:
        return
    ref = Vector((0, 0, 1)) if abs(direction.normalized().z) < .9 else Vector((0, 1, 0))
    side = direction.cross(ref).normalized()
    mid = a.lerp(b, .48)
    ridge = mid + direction.cross(side).normalized() * width * .16
    verts = [tuple(a), tuple(mid + side * (width * .5)), tuple(b), tuple(mid - side * (width * .5)), tuple(ridge)]
    mesh.add(verts, [(0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4), (4, 1, 0), (4, 2, 1), (4, 3, 2), (4, 0, 3)], mat, smooth=True)


def add_canopy_cluster(mesh, center, rx, ry, rz, count, mat_choices, rng):
    """Lush, soft, full tropical foliage & blossom clusters."""
    c = Vector(center)
    for _ in range(count * 3):
        az = rng.uniform(0, math.tau)
        elev = rng.uniform(-.55, .90)
        rad = rng.random() ** .45
        p = c + Vector((
            rx * rad * math.cos(az) * math.cos(elev),
            ry * rad * math.sin(az) * math.cos(elev),
            rz * rad * math.sin(elev),
        ))
        length = rng.uniform(.32, .52)
        d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-.15, .85)))
        if d.length < .05:
            d = Vector((0, 0, 1))
        d = d.normalized() * length
        add_leaf_blade(mesh, p, p + d, length * .62, rng.choice(mat_choices))


def build_pine(palette):
    rng = random.Random(202612)
    mesh = MeshBuffer(palette)
    h = 8.4
    steps = 14
    path = [Vector((.10 * math.sin(i * .25), .05 * math.cos(i * .35), h * i / steps)) for i in range(steps + 1)]
    for i, (a, b) in enumerate(zip(path, path[1:])):
        r0 = .25 * (1.0 - i / (steps + 2.5))
        r1 = .25 * (1.0 - (i + 1) / (steps + 2.5))
        mesh.tube(a, b, r0, "AR_pine_trunk_d1c51b5", r1, sides=10, cap=i == 0)

    # Root flare
    for k in range(5):
        a = k * math.tau / 5
        mesh.tube((0, 0, .42), (math.cos(a) * .42, math.sin(a) * .42, 0.0), .12, "AR_pine_trunk_d1c51b5", .04, sides=6)

    # 8 tiers of branches with full 3D evergreen needle boughs (~5000 tris total, LOD-safe!)
    for tier in range(8):
        z = 2.35 + tier * .68
        t_h = (z - 2.2) / (h - 2.2)
        count = 6 if tier < 5 else (5 if tier < 7 else 4)
        for br in range(count):
            angle = br * math.tau / count + tier * 1.15 + rng.uniform(-.18, .18)
            radial = Vector((math.cos(angle), math.sin(angle), 0))
            reach = (2.35 * (1.0 - .74 * t_h) + .45) * rng.uniform(.88, 1.12)
            a = Vector((.08 * math.sin(tier), 0, z))
            mid = a + radial * (reach * .55) + Vector((0, 0, -.18))
            tip = a + radial * reach + Vector((0, 0, .10 if tier > 5 else -.06))
            mesh.tube(a, mid, .062 * (1.0 - tier * .06), "AR_bark_cc86fbe", .030, sides=6)
            mesh.tube(mid, tip, .030, "AR_bark_cc86fbe", .012, sides=5)

            side = Vector((-radial.y, radial.x, 0))
            for idx, u in enumerate((.38, .62, .84, 1.0)):
                pos = a.lerp(tip, u)
                fan_w = (0.76 - 0.28 * t_h) * (1.05 - 0.18 * (idx == 3))
                fan_l = (0.92 - 0.32 * t_h)
                add_bough_fan(mesh, pos, radial + Vector((0, 0, .06)), fan_w, fan_l, .28,
                              "AR_leaf_green_65737e0", "AR_leaf_olive_59cc205", rng)
                if idx < 3:
                    for sgn in (-1, 1):
                        lat_dir = (radial * .65 + side * (sgn * .75) + Vector((0, 0, .08))).normalized()
                        add_bough_fan(mesh, pos + side * (sgn * .16), lat_dir,
                                      fan_w * .78, fan_l * .78, .22,
                                      "AR_leaf_olive_59cc205", "AR_leaf_sun_4c75c2d", rng)

    # Crown spire
    for k in range(5):
        ang = k * math.tau / 5
        d = Vector((math.cos(ang) * .45, math.sin(ang) * .45, .85)).normalized()
        add_bough_fan(mesh, (0, 0, h - .75), d, .48, .72, .20, "AR_leaf_green_65737e0", "AR_leaf_sun_4c75c2d", rng)
    add_bough_fan(mesh, (0, 0, h - .25), Vector((0, 0, 1)), .36, .62, .18, "AR_leaf_sun_4c75c2d", "AR_leaf_green_65737e0", rng)
    return mesh


def build_flamboyant(palette):
    rng = random.Random(101)
    mesh = MeshBuffer(palette)
    trunk = [Vector((0, 0, 0)), Vector((.08, -.04, 1.1)), Vector((.12, .05, 2.2)), Vector((.04, 0, 3.1))]
    for i, (a, b) in enumerate(zip(trunk, trunk[1:])):
        mesh.tube(a, b, .30 - i * .045, "AR_bark_cc86fbe", .255 - i * .045, sides=9, cap=i == 0)
    crown = trunk[-1]
    for br in range(7):
        ang = br * math.tau / 7 + rng.uniform(-.15, .15)
        rad = Vector((math.cos(ang), math.sin(ang), 0))
        mid = crown + rad * 1.45 + Vector((0, 0, 1.15))
        tip = crown + rad * rng.uniform(2.6, 3.2) + Vector((0, 0, 1.65 + rng.uniform(-.1, .25)))
        mesh.tube(crown, mid, .14, "AR_bark_cc86fbe", .075, sides=7)
        mesh.tube(mid, tip, .075, "AR_bark_cc86fbe", .028, sides=6)
        add_canopy_cluster(mesh, tip, 1.25, 1.25, .48, 12,
                           ("AR_leaf_green_65737e0", "AR_leaf_olive_59cc205", "blossom_flamboyant", "blossom_flamboyant"), rng)
    add_canopy_cluster(mesh, crown + Vector((0, 0, 2.0)), 1.5, 1.5, .52, 14,
                       ("blossom_flamboyant", "AR_leaf_sun_4c75c2d", "AR_leaf_green_65737e0"), rng)
    return mesh


def build_trumpet_gold(palette):
    rng = random.Random(202)
    mesh = MeshBuffer(palette)
    trunk = [Vector((0, 0, 0)), Vector((-.06, .03, 1.2)), Vector((0, -.02, 2.5))]
    for i, (a, b) in enumerate(zip(trunk, trunk[1:])):
        mesh.tube(a, b, .22 - i * .035, "AR_bark_cc86fbe", .185 - i * .035, sides=8, cap=i == 0)
    crown = trunk[-1]
    for br in range(6):
        ang = br * math.tau / 6 + .4
        rad = Vector((math.cos(ang), math.sin(ang), 0))
        tip = crown + rad * rng.uniform(1.6, 2.1) + Vector((0, 0, 1.7 + rng.uniform(-.1, .35)))
        mesh.tube(crown, tip, .09, "AR_bark_cc86fbe", .028, sides=6)
        add_canopy_cluster(mesh, tip, .95, .95, .62, 12,
                           ("blossom_gold", "blossom_gold", "AR_leaf_sun_4c75c2d", "AR_leaf_green_65737e0"), rng)
    add_canopy_cluster(mesh, crown + Vector((0, 0, 2.2)), 1.15, 1.15, .68, 14,
                       ("blossom_gold", "blossom_gold", "AR_leaf_sun_4c75c2d"), rng)
    return mesh


def build_banyan_shade(palette):
    rng = random.Random(303)
    mesh = MeshBuffer(palette)
    for i in range(3):
        mesh.tube((0, 0, i * .95), (.06 * math.sin(i), 0, (i + 1) * .95), .36 - i * .04, "AR_bark_cc86fbe", .32 - i * .04, sides=10, cap=i == 0)
    for k in range(6):
        ang = k * math.tau / 6
        mesh.tube((0, 0, .55), (math.cos(ang) * .65, math.sin(ang) * .65, 0), .14, "AR_bark_cc86fbe", .05, sides=6)
    crown = Vector((0, 0, 2.8))
    for br in range(8):
        ang = br * math.tau / 8 + .2
        rad = Vector((math.cos(ang), math.sin(ang), 0))
        tip = crown + rad * rng.uniform(2.1, 2.8) + Vector((0, 0, 1.5 + rng.uniform(0, .5)))
        mesh.tube(crown, tip, .13, "AR_bark_cc86fbe", .035, sides=6)
        add_canopy_cluster(mesh, tip, 1.18, 1.18, .66, 12,
                           ("AR_leaf_green_65737e0", "AR_leaf_olive_59cc205", "AR_leaf_sun_4c75c2d"), rng)
    add_canopy_cluster(mesh, crown + Vector((0, 0, 2.2)), 1.6, 1.6, .85, 16,
                       ("AR_leaf_green_65737e0", "AR_leaf_sun_4c75c2d", "AR_leaf_olive_59cc205"), rng)
    return mesh


def build_flowering_bush(palette):
    rng = random.Random(404)
    mesh = MeshBuffer(palette)
    add_canopy_cluster(mesh, (0, 0, .52), .88, .88, .54, 24,
                       ("AR_leaf_green_65737e0", "AR_leaf_olive_59cc205", "AR_leaf_sun_4c75c2d",
                        "blossom_coral", "blossom_coral", "blossom_gold"), rng)
    return mesh


def build_coastal_fern(palette):
    rng = random.Random(505)
    mesh = MeshBuffer(palette)
    for i in range(14):
        ang = i * math.tau / 14 + rng.uniform(-.12, .12)
        reach = rng.uniform(.75, 1.15)
        lift = rng.uniform(.32, .68)
        d = Vector((math.cos(ang) * reach, math.sin(ang) * reach, lift))
        mat = ("AR_leaf_green_65737e0", "AR_leaf_olive_59cc205", "AR_leaf_sun_4c75c2d")[i % 3]
        add_bough_fan(mesh, (0, 0, .06), d, .34, reach, .14, mat, "AR_leaf_sun_4c75c2d", rng)
    return mesh


def build_grass_tuft(palette):
    rng = random.Random(606)
    mesh = MeshBuffer(palette)
    for i in range(16):
        ang = rng.uniform(0, math.tau)
        r = rng.uniform(0, .28)
        base = Vector((math.cos(ang) * r, math.sin(ang) * r, 0))
        h = rng.uniform(.26, .48)
        lean = Vector((math.cos(ang) * .18, math.sin(ang) * .18, h))
        side = Vector((-math.sin(ang), math.cos(ang), 0)) * .038
        tip = base + lean
        mat = "AR_leaf_sun_4c75c2d" if i % 3 else "AR_leaf_green_65737e0"
        if i in (2, 7, 13):
            mat = "blossom_gold" if i == 2 else "blossom_coral"
        verts = [tuple(base - side), tuple(base + side), tuple(tip)]
        mesh.add(verts, [(0, 1, 2), (2, 1, 0)], mat, smooth=True)
    return mesh


def export_fbx(mesh, root_name, mesh_name, out_path):
    col = bpy.data.collections.new(root_name)
    bpy.context.scene.collection.children.link(col)
    root = bpy.data.objects.new(root_name, None)
    col.objects.link(root)
    obj = mesh.finish(mesh_name, col)
    obj.data.name = mesh_name
    obj.parent = root

    bpy.ops.object.select_all(action="DESELECT")
    for o in col.objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=str(out_path),
        use_selection=True,
        object_types={"MESH", "EMPTY"},
        axis_forward="-Z",
        axis_up="Y",
        global_scale=1,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        use_custom_props=True,
    )
    obj.data.calc_loop_triangles()
    return col, root, len(obj.data.loop_triangles)


def _look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--samples", type=int, default=32)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    palette = make_palette()

    # 1. Replace bald Pine.fbx in-place (preserving exact hierarchy, materials & meta GUID)
    pine_mesh = build_pine(palette)
    pine_col, pine_root, pine_tris = export_fbx(pine_mesh, "Pine", "Pine · Mesh", PINE_OUT)
    if MANIFEST_PATH.exists():
        manifest = json.loads(MANIFEST_PATH.read_text("utf-8"))
        for row in manifest.get("models", []):
            if row.get("id") == "Pine":
                row["sha256"] = hashlib.sha256(PINE_OUT.read_bytes()).hexdigest()
                row["triangles"] = pine_tris
                break
        MANIFEST_PATH.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # 2. Export 6 new tropical beautification vegetation models
    veg_specs = [
        ("Tree_Flamboyant", build_flamboyant),
        ("Tree_TrumpetGold", build_trumpet_gold),
        ("Tree_BanyanShade", build_banyan_shade),
        ("Bush_Flowering", build_flowering_bush),
        ("Bush_CoastalFern", build_coastal_fern),
        ("Grass_Tuft", build_grass_tuft),
    ]
    roots = [("Pine", pine_root, (-8.5, 0, 0))]
    positions = [(-4.0, 0, 0), (0.5, 0, 0), (5.0, 0, 0), (-3.0, -3.6, 0), (0.0, -3.6, 0), (2.6, -3.6, 0)]
    for (name, fn), pos in zip(veg_specs, positions):
        m = fn(palette)
        _, r, tris = export_fbx(m, name, name + " · Mesh", VEG_OUT / (name + ".fbx"))
        roots.append((name, r, pos))
        print(f"Exported {name}: {tris} tris")
    print(f"Exported Pine: {pine_tris} tris")

    if args.render:
        for _, r, pos in roots:
            r.location = pos
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = 1600
        scene.render.resolution_y = 900
        if hasattr(scene, "eevee"):
            scene.eevee.taa_render_samples = max(16, min(64, args.samples))
        world = bpy.data.worlds.new("VegWorld")
        scene.world = world
        if world.node_tree and world.node_tree.nodes.get("Background"):
            bg = world.node_tree.nodes["Background"]
            bg.inputs[0].default_value = (0.76, 0.84, 0.90, 1.0)
            bg.inputs[1].default_value = 0.90
        plinth = MeshBuffer({"p": material("VegPlinth", "D5D2C9", .78, 0)})
        plinth.box((-1.5, -1.5, -.15), (24.0, 12.0, .30), "p")
        plinth.finish("PreviewStage", scene.collection)
        for name, loc, e, col in (
            ("Sun1", (-12, -16, 18), 3.2, (1, .95, .88)),
            ("Sun2", (14, -10, 12), 1.4, (.80, .90, 1)),
        ):
            ld = bpy.data.lights.new(name, "SUN")
            ld.energy = e
            ld.color = col
            lo = bpy.data.objects.new(name, ld)
            scene.collection.objects.link(lo)
            lo.location = loc
            _look_at(lo, (-1.5, -1.0, 2.5))
        cd = bpy.data.cameras.new("Cam")
        cd.lens = 35.0
        cam = bpy.data.objects.new("Cam", cd)
        scene.collection.objects.link(cam)
        cam.location = (-1.5, -16.5, 5.2)
        _look_at(cam, (-1.5, -1.0, 2.6))
        scene.camera = cam
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        scene.render.filepath = str(PREVIEW)
        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()
