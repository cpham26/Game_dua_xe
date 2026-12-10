"""Build 8 articulated wildlife & park animal FBXs for Aurora Island using Blender."""
import argparse
import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from aurora_geometry import MeshBuffer, material

OUT = ROOT / "Assets/05_DiaHinh/Resources/AuroraWildlife"
PREVIEW = ROOT / "Art/AuroraIsland/Preview/11-Dong-Vat-Dao-Aurora.png"

COLORS = {
    "gull_white": ("F2F4F5", .68, 0),
    "gull_wing": ("687985", .65, 0),
    "gull_tip": ("262B30", .66, 0),
    "beak_gold": ("E5A436", .44, 0),
    "pigeon_body": ("6F7B87", .70, 0),
    "pigeon_neck": ("3E6A60", .48, .12),
    "pigeon_wing": ("89949E", .68, 0),
    "golden_fur": ("CFA05B", .78, 0),
    "golden_belly": ("E5C58B", .80, 0),
    "shiba_fur": ("CA6B34", .76, 0),
    "shiba_cream": ("EFE2CB", .80, 0),
    "cat_orange": ("D28442", .74, 0),
    "cat_cream": ("EFE6D8", .76, 0),
    "cat_stripe": ("7B4925", .76, 0),
    "deer_coat": ("9A6238", .76, 0),
    "deer_spot": ("E7D4B6", .78, 0),
    "deer_antler": ("705842", .66, 0),
    "rabbit_fur": ("9D8B79", .82, 0),
    "rabbit_white": ("F2EDE4", .84, 0),
    "eye_dark": ("18171A", .16, .05),
    "nose_dark": ("221D1D", .35, 0),
    "pink_nose": ("D88B8C", .45, 0),
    "butterfly_orange": ("E87C28", .52, 0),
    "butterfly_dark": ("201D24", .58, 0),
    "butterfly_gold": ("F3C64F", .48, 0),
}
PALETTE = {}


def local_loft(m, pivot, rings, mat, sides=16):
    """Smooth longitudinal torso loft along Blender Y (each ring: x, y, z, rx, rz)."""
    px, py, pz = pivot
    verts = []
    for x, y, z, rx, rz in rings:
        for i in range(sides):
            a = math.tau * i / sides
            verts.append((x - px + rx * math.cos(a), y - py, z - pz + rz * math.sin(a)))
    last = (len(rings) - 1) * sides
    faces = [tuple(range(sides)), tuple(reversed(range(last, last + sides)))]
    faces.extend((base + i, base + (i + 1) % sides, base + (i + 1) % sides + sides, base + i + sides)
                 for base in range(0, last, sides) for i in range(sides))
    m.add(verts, faces, mat, [False, False] + [True] * (len(faces) - 2))


def local_tube(m, pivot, a, b, ra, mat, rb=None, sides=10):
    m.tube((a[0] - pivot[0], a[1] - pivot[1], a[2] - pivot[2]),
           (b[0] - pivot[0], b[1] - pivot[1], b[2] - pivot[2]),
           ra, mat, rb, sides=sides)


def local_ellipsoid(m, pivot, c, r, mat, sides=12, rings=7):
    m.ellipsoid((c[0] - pivot[0], c[1] - pivot[1], c[2] - pivot[2]), r, mat, sides=sides, rings=rings)


class WildlifeAsset:
    def __init__(self, name):
        self.name = name
        self.collection = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(self.collection)
        self.root = bpy.data.objects.new(name, None)
        self.collection.objects.link(self.root)
        self.parts = {}

    def part(self, part_name, pivot, parent=None):
        m = MeshBuffer(PALETTE)
        self.parts[part_name] = (m, pivot, parent)
        return m, pivot

    def export(self):
        created = {}
        for pname, (mbuf, pivot, parent_name) in self.parts.items():
            obj = mbuf.finish(f"{self.name}_{pname}", self.collection)
            obj.parent = created[parent_name] if parent_name and parent_name in created else self.root
            if parent_name and parent_name in self.parts:
                pp = self.parts[parent_name][1]
                obj.location = (pivot[0] - pp[0], pivot[1] - pp[1], pivot[2] - pp[2])
            else:
                obj.location = pivot
            created[pname] = obj

        bpy.ops.object.select_all(action="DESELECT")
        for obj in self.collection.objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = self.root
        OUT.mkdir(parents=True, exist_ok=True)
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


def build_quadruped(name, coat, belly, ear_type, tail_type, scale_cfg):
    (body_len, shoulder_z, hip_z, body_rx, body_rz,
     neck_len, head_r, muzzle_len, ear_h, leg_r, tail_len) = scale_cfg
    a = WildlifeAsset(name)
    bp = (0, 0, (shoulder_z + hip_z) * .5)
    body, _ = a.part("Body", bp)

    # Torso loft front (-Y) to back (+Y)
    fl = -body_len * .5
    bl = body_len * .5
    rings = [
        (0, fl * 1.02, shoulder_z - .01, body_rx * .42, body_rz * .45),
        (0, fl * .62, shoulder_z, body_rx * 1.00, body_rz * 1.04),
        (0, 0, (shoulder_z + hip_z) * .5 - .015, body_rx * .88, body_rz * .92),
        (0, bl * .62, hip_z, body_rx * .94, body_rz * .96),
        (0, bl * 1.02, hip_z - .015, body_rx * .40, body_rz * .42),
    ]
    local_loft(body, bp, rings, coat, sides=16)
    local_ellipsoid(body, bp, (0, fl * .52, shoulder_z - body_rz * .22),
                    (body_rx * .76, body_len * .26, body_rz * .72), belly, 14, 7)
    if name == "SikaDeer":
        for sx in (-1, 1):
            for sy in (-0.18, 0.04, 0.22):
                local_ellipsoid(body, bp, (sx * body_rx * .88, sy * body_len, shoulder_z + body_rz * .35),
                                (.024, .034, .024), "deer_spot", 8, 5)
    if name == "Cat_Tabby":
        for sy in (-0.18, 0.04, 0.26):
            local_ellipsoid(body, bp, (0, sy * body_len, shoulder_z + body_rz * .78),
                            (body_rx * .62, .032, .025), "cat_stripe", 10, 5)

    # Neck & Head
    np = (0, fl * .72, shoulder_z + body_rz * .38)
    neck, _ = a.part("Neck", np, "Body")
    neck_top = (0, fl * .90 - neck_len * .35, np[2] + neck_len)
    local_tube(neck, np, np, neck_top, body_rx * .55, coat, head_r * .78, sides=12)

    hp = (0, neck_top[1] - head_r * .25, neck_top[2] + head_r * .45)
    head, _ = a.part("Head", hp, "Neck")
    local_ellipsoid(head, hp, hp, (head_r * .92, head_r * 1.02, head_r * .90), coat, 14, 8)
    # Snout + nose + eyes
    snout_c = (0, hp[1] - head_r * .85 - muzzle_len * .38, hp[2] - head_r * .22)
    local_ellipsoid(head, hp, snout_c, (head_r * .48, muzzle_len * .62, head_r * .42), belly, 12, 7)
    local_ellipsoid(head, hp, (0, snout_c[1] - muzzle_len * .56, snout_c[2] + head_r * .14),
                    (head_r * .20, head_r * .16, head_r * .15),
                    "pink_nose" if name == "Cat_Tabby" else "nose_dark", 10, 6)
    for side in (-1, 1):
        local_ellipsoid(head, hp, (side * head_r * .56, hp[1] - head_r * .78, hp[2] + head_r * .16),
                        (head_r * .14, head_r * .12, head_r * .15), "eye_dark", 10, 6)
        ear_base = (side * head_r * .62, hp[1] + head_r * .18, hp[2] + head_r * .64)
        if ear_type == "flop":
            local_ellipsoid(head, hp, (ear_base[0] * 1.18, ear_base[1] + .02, ear_base[2] - ear_h * .65),
                            (head_r * .25, head_r * .42, ear_h * .65), coat, 10, 6)
        elif ear_type == "antler":
            local_tube(head, hp, ear_base, (ear_base[0] * 1.45, ear_base[1] + .06, ear_base[2] + ear_h),
                       head_r * .18, coat, head_r * .06, 8)
            ab = (side * head_r * .38, hp[1] + .01, hp[2] + head_r * .78)
            at = (side * head_r * 1.35, hp[1] + .08, hp[2] + head_r * 3.1)
            local_tube(head, hp, ab, at, .016, "deer_antler", .007, 6)
            local_tube(head, hp, (ab[0] * 1.6, ab[1], ab[2] + .10),
                       (side * head_r * 1.7, hp[1] - .06, hp[2] + head_r * 2.2), .012, "deer_antler", .005, 6)
        else:
            tip = (ear_base[0] * 1.15, ear_base[1] + .02, ear_base[2] + ear_h)
            local_tube(head, hp, ear_base, tip, head_r * .32, coat, head_r * .06, 8)
            local_tube(head, hp, (ear_base[0], ear_base[1] - .012, ear_base[2]),
                       (tip[0], tip[1] - .010, tip[2] - ear_h * .18), head_r * .18, belly, head_r * .03, 6)

    # Tail (anchored cleanly inside rump)
    tp = (0, bl * .88, hip_z + body_rz * .36)
    tail, _ = a.part("Tail", tp, "Body")
    if tail_type == "pom":
        local_ellipsoid(tail, tp, (0, tp[1] + .05, tp[2] + .02), (.045, .055, .048), belly, 10, 6)
    elif tail_type == "curl":
        mid = (0, tp[1] + tail_len * .45, tp[2] + tail_len * .55)
        tip = (0, tp[1] + tail_len * .18, tp[2] + tail_len * .85)
        local_tube(tail, tp, tp, mid, leg_r * .75, coat, leg_r * .65, 8)
        local_tube(tail, tp, mid, tip, leg_r * .65, coat, leg_r * .45, 8)
    else:
        mid = (0, tp[1] + tail_len * .62, tp[2] - tail_len * .15)
        tip = (0, tp[1] + tail_len, tp[2] + tail_len * .22)
        local_tube(tail, tp, tp, mid, leg_r * .68, coat, leg_r * .50, 8)
        local_tube(tail, tp, mid, tip, leg_r * .50, belly if name == "SikaDeer" else coat, leg_r * .28, 8)

    # 4 Articulated Legs (ground at z = 0)
    for tag, lx, ly, top_z in [
        ("Leg_FL", -body_rx * .62, fl * .56, shoulder_z - body_rz * .18),
        ("Leg_FR",  body_rx * .62, fl * .56, shoulder_z - body_rz * .18),
        ("Leg_BL", -body_rx * .62, bl * .60, hip_z - body_rz * .18),
        ("Leg_BR",  body_rx * .62, bl * .60, hip_z - body_rz * .18),
    ]:
        lp = (lx, ly, top_z)
        leg, _ = a.part(tag, lp, "Body")
        knee_y = ly + (.02 if "F" in tag else .04)
        knee_z = top_z * .48
        foot_y = ly - (.01 if "F" in tag else .03)
        local_tube(leg, lp, lp, (lx, knee_y, knee_z), leg_r * 1.15, coat, leg_r * .82, 10)
        local_tube(leg, lp, (lx, knee_y, knee_z), (lx, foot_y, leg_r * .65), leg_r * .80, coat, leg_r * .62, 10)
        paw_len = leg_r * (1.7 if name == "Rabbit" and "B" in tag else 1.25)
        local_ellipsoid(leg, lp, (lx, foot_y - paw_len * .35, leg_r * .55),
                        (leg_r * .75, paw_len, leg_r * .55), belly, 10, 6)
    return a


def build_bird(name, body_col, neck_col, wing_col, tip_col, scale=1.0):
    a = WildlifeAsset(name)
    bz = .22 * scale
    bp = (0, 0, bz)
    body, _ = a.part("Body", bp)
    local_loft(body, bp, [
        (0, -.18 * scale, bz + .03 * scale, .04 * scale, .045 * scale),
        (0, -.06 * scale, bz, .095 * scale, .095 * scale),
        (0, .08 * scale, bz - .01 * scale, .085 * scale, .08 * scale),
        (0, .24 * scale, bz + .02 * scale, .035 * scale, .025 * scale),
    ], body_col, 14)

    # Tail feathers
    tp = (0, .22 * scale, bz + .02 * scale)
    tail, _ = a.part("Tail", tp, "Body")
    tail.polygon([(-.05 * scale, 0, 0), (.05 * scale, 0, 0),
                  (.09 * scale, .16 * scale, .025 * scale), (-.09 * scale, .16 * scale, .025 * scale)],
                 tip_col, two_sided=True)

    # Head & Beak
    hp = (0, -.16 * scale, bz + .06 * scale)
    head, _ = a.part("Head", hp, "Body")
    local_tube(head, hp, hp, (0, -.20 * scale, bz + .14 * scale), .055 * scale, neck_col, .045 * scale, 12)
    hc = (0, -.21 * scale, bz + .17 * scale)
    local_ellipsoid(head, hp, hc, (.052 * scale, .062 * scale, .050 * scale), neck_col if name == "ParkPigeon" else body_col, 12, 7)
    beak_col = "beak_gold" if name == "Seagull" else "nose_dark"
    local_tube(head, hp, (0, hc[1] - .05 * scale, hc[2] - .005 * scale),
               (0, hc[1] - .13 * scale, hc[2] - .025 * scale), .018 * scale, beak_col, .004 * scale, 8)
    for sx in (-1, 1):
        local_ellipsoid(head, hp, (sx * .044 * scale, hc[1] - .028 * scale, hc[2] + .012 * scale),
                        (.011 * scale, .011 * scale, .011 * scale), "eye_dark", 8, 5)

    # Articulated 2-segment wings
    for side, tag in ((-1, "L"), (1, "R")):
        wp = (side * .08 * scale, -.06 * scale, bz + .04 * scale)
        win, _ = a.part(f"Wing_{tag}_Inner", wp, "Body")
        span1 = .24 * scale
        win.polygon([(0, -.05 * scale, 0), (side * span1, -.02 * scale, .01 * scale),
                     (side * span1, .11 * scale, 0), (0, .11 * scale, -.01 * scale)], wing_col, two_sided=True)

        op = (wp[0] + side * span1, wp[1], wp[2] + .01 * scale)
        wout, _ = a.part(f"Wing_{tag}_Outer", op, f"Wing_{tag}_Inner")
        span2 = .26 * scale
        wout.polygon([(0, -.02 * scale, 0), (side * span2, .06 * scale, .01 * scale),
                      (side * span2 * .88, .13 * scale, 0), (0, .11 * scale, -.01 * scale)], tip_col, two_sided=True)

    # Legs (grounded at z = 0)
    for side, tag in ((-1, "L"), (1, "R")):
        lp = (side * .042 * scale, .02 * scale, bz - .05 * scale)
        leg, _ = a.part(f"Leg_{tag}", lp, "Body")
        local_tube(leg, lp, lp, (lp[0], .03 * scale, .015), .012 * scale, "beak_gold", .008 * scale, 6)
        local_ellipsoid(leg, lp, (lp[0], -.01 * scale, .010), (.024 * scale, .038 * scale, .010), "beak_gold", 8, 5)
    return a


def build_butterfly():
    a = WildlifeAsset("Butterfly")
    bp = (0, 0, .06)
    body, _ = a.part("Body", bp)
    local_tube(body, bp, (0, -.05, .06), (0, .06, .055), .012, "butterfly_dark", .009, 8)
    local_ellipsoid(body, bp, (0, -.055, .063), (.014, .014, .014), "butterfly_dark", 8, 5)
    for sx, tag in ((-1, "L"), (1, "R")):
        local_tube(body, bp, (sx * .005, -.06, .068), (sx * .022, -.095, .095), .0025, "butterfly_dark", .0015, 5)
        wp = (sx * .01, 0, .065)
        wing, _ = a.part(f"Wing_{tag}", wp, "Body")
        # Forewing + hindwing
        wing.polygon([(0, -.035, 0), (sx * .11, -.065, .025), (sx * .12, .015, .018), (0, .020, 0)],
                     "butterfly_orange", two_sided=True)
        wing.polygon([(0, .015, 0), (sx * .09, .025, .008), (sx * .055, .085, 0), (0, .060, -.004)],
                     "butterfly_gold", two_sided=True)
        wing.polygon([(sx * .085, -.048, .022), (sx * .115, -.068, .027),
                      (sx * .124, .016, .020), (sx * .090, .016, .015)], "butterfly_dark", two_sided=True)
    return a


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
    PALETTE.update({k: material("Wildlife " + k, *v) for k, v in COLORS.items()})

    animals = [
        build_bird("Seagull", "gull_white", "gull_white", "gull_wing", "gull_tip", 1.15),
        build_bird("ParkPigeon", "pigeon_body", "pigeon_neck", "pigeon_wing", "gull_tip", 0.72),
        build_quadruped("Dog_Golden", "golden_fur", "golden_belly", "flop", "wag",
                        (.76, .54, .52, .16, .16, .16, .125, .11, .11, .048, .38)),
        build_quadruped("Dog_Shiba", "shiba_fur", "shiba_cream", "point", "curl",
                        (.62, .44, .43, .135, .135, .14, .115, .095, .09, .042, .26)),
        build_quadruped("Cat_Tabby", "cat_orange", "cat_cream", "point", "wag",
                        (.46, .28, .29, .085, .095, .09, .080, .045, .055, .028, .32)),
        build_quadruped("SikaDeer", "deer_coat", "deer_spot", "antler", "short",
                        (.96, .88, .86, .18, .21, .34, .12, .13, .13, .040, .15)),
        build_quadruped("Rabbit", "rabbit_fur", "rabbit_white", "point", "pom",
                        (.34, .18, .19, .095, .105, .04, .070, .042, .14, .030, .06)),
        build_butterfly(),
    ]

    for i, animal in enumerate(animals):
        root = animal.export()
        root.location = ((i % 4 - 1.5) * 1.4, (i // 4 - .5) * 1.6, 0)
        root.rotation_euler = (0, 0, math.radians(-28))

    if args.render:
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = 1440
        scene.render.resolution_y = 900
        if hasattr(scene, "eevee"):
            scene.eevee.taa_render_samples = max(16, min(64, args.samples))
        world = bpy.data.worlds.new("WildlifeWorld")
        scene.world = world
        if world.node_tree and world.node_tree.nodes.get("Background"):
            bg = world.node_tree.nodes["Background"]
            bg.inputs[0].default_value = (0.76, 0.84, 0.90, 1.0)
            bg.inputs[1].default_value = 0.90
        plinth = MeshBuffer({"p": material("Preview Plinth", "D7D5CE", .75, 0)})
        plinth.box((0, 0, -.12), (8.0, 5.5, .24), "p")
        plinth.finish("PreviewStage", scene.collection)
        for name, loc, e, col in (
            ("Sun1", (-4, -5, 6), 3.0, (1, .95, .88)),
            ("Sun2", (5, -3, 4), 1.4, (.80, .90, 1)),
        ):
            ld = bpy.data.lights.new(name, "SUN")
            ld.energy = e
            ld.color = col
            lo = bpy.data.objects.new(name, ld)
            scene.collection.objects.link(lo)
            lo.location = loc
            _look_at(lo, (0, 0, .35))
        cd = bpy.data.cameras.new("Cam")
        cd.lens = 38.0
        cam = bpy.data.objects.new("Cam", cd)
        scene.collection.objects.link(cam)
        cam.location = (0.3, -5.0, 2.75)
        _look_at(cam, (0, 0, .30))
        scene.camera = cam
        PREVIEW.parent.mkdir(parents=True, exist_ok=True)
        scene.render.filepath = str(PREVIEW)
        bpy.ops.render.render(write_still=True)
    print(f"Exported {len(animals)} wildlife models to {OUT}")


if __name__ == "__main__":
    main()
