"""Clothed, animation-ready bodies for the existing Aurora humanoid rig.

Public API: build_upper_body(mesh, variant), build_lower_body(mesh, variant).
The caller owns the head/neck, final object, armature, and role scaling.  Units
and bind-pose joints are deliberately identical to aurora_people.py.  All new
vertices receive normalized weights; no extra/finger bones are required.

Hands use the CC0 Blender Human Base Meshes realistic hand (not a nude body).
Only SOURCE_OBJECT_NAMES must be packed in the small project source library.
Materials use exportable constant base colours, roughness and metallic values;
there is no dependence on procedural shader textures or a special UV layout.
"""

import math
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import barycentric_transform


ROOT = Path(__file__).resolve().parents[2]
SOURCE_PATH = ROOT / "Art/AuroraIsland/Character-Sources/Aurora-Human-Foundation.blend"
SOURCE_OBJECT_NAMES = ("Hand  - Realistic",)
__all__ = ("build_upper_body", "build_lower_body", "SOURCE_OBJECT_NAMES")
_DEV_SOURCE_PATH = Path(
    r"C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-Human-Source"
    r"\human-base-meshes-bundle-v1.4.1\human_base_meshes_bundle.blend"
)
_HAND_CACHE = None
_STYLES = {
    "local": dict(skin="skin_bronze", top="polo", pants="denim_dark"),
    "visitor": dict(skin="skin_warm", top="jacket", pants="denim"),
    "marshal": dict(skin="skin_deep", top="uniform", pants="uniform"),
}


def _smooth(a, b, value):
    t = max(0.0, min(1.0, (value - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def _normalized(influences):
    positive = {bone: max(0.0, float(w)) for bone, w in influences.items() if w > 1e-7}
    if len(positive) > 4:
        positive = dict(sorted(positive.items(), key=lambda item: item[1], reverse=True)[:4])
    total = sum(positive.values())
    if not total:
        raise ValueError("An outfit vertex has no bone influence")
    result = {bone: round(w / total, 6) for bone, w in positive.items() if round(w / total, 6) > 0}
    largest = max(result, key=result.get)
    result[largest] += 1.0 - sum(result.values())
    return result


def _add(mesh, vertices, faces, material, weights, smooth=True):
    """Append without changing another component's weights or palette."""
    if not faces:
        return
    used = sorted({index for face in faces for index in face})
    if len(used) != len(vertices):
        remap = {old: new for new, old in enumerate(used)}
        vertices = [vertices[index] for index in used]
        faces = [tuple(remap[index] for index in face) for face in faces]
        if isinstance(weights, list):
            weights = [weights[index] for index in used]
    offset = len(mesh.vertices)
    mesh.add([tuple(p) for p in vertices], faces, material, smooth)
    for i, point in enumerate(vertices):
        influences = weights(point) if callable(weights) else weights[i] if isinstance(weights, list) else weights
        for bone, value in _normalized(influences).items():
            mesh.weights.setdefault((bone, value), []).append(offset + i)


def _subdivided(vertices, faces, weights, levels=1, weld=False):
    """Bake a small local Catmull-Clark surface, including interpolated skin."""
    data = bpy.data.meshes.new("Aurora outfit construction")
    data.from_pydata([tuple(p) for p in vertices], [], faces)
    data.update()
    obj = bpy.data.objects.new("Aurora outfit construction", data)
    bpy.context.scene.collection.objects.link(obj)
    obj.hide_render = True
    try:
        if not callable(weights):
            grouped = {}
            for i, entry in enumerate(weights):
                for bone, value in _normalized(entry).items():
                    grouped.setdefault((bone, value), []).append(i)
            groups = {}
            for (bone, value), indices in grouped.items():
                if bone not in groups:
                    groups[bone] = obj.vertex_groups.new(name=bone)
                groups[bone].add(indices, value, "REPLACE")
        bm = bmesh.new()
        bm.from_mesh(data)
        if weld:
            bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=.000015)
            bmesh.ops.dissolve_degenerate(bm, edges=list(bm.edges), dist=.000015)
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.to_mesh(data)
        bm.free()
        modifier = obj.modifiers.new("Tailored quad smoothing", "SUBSURF")
        modifier.levels = levels
        modifier.render_levels = levels
        evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        result = evaluated.to_mesh()
        try:
            points = [tuple(v.co) for v in result.vertices]
            polygons = [tuple(p.vertices) for p in result.polygons]
            if callable(weights):
                skin = [weights(p) for p in points]
            else:
                names = {g.index: g.name for g in obj.vertex_groups}
                skin = [{names[g.group]: g.weight for g in v.groups} for v in result.vertices]
        finally:
            evaluated.to_mesh_clear()
        return points, polygons, skin
    finally:
        bpy.data.objects.remove(obj, do_unlink=True)
        if data.users == 0:
            bpy.data.meshes.remove(data)


def _material(mesh, name, color, roughness=.78, metallic=0.0):
    color = tuple(max(0.0, min(1.0, c)) for c in color[:3])
    token = "".join(f"{round(c * 255):02x}" for c in color)
    key = "outfit_" + name + "_" + token
    if key not in mesh.palette:
        datablock_name = "Aurora · " + name + " · " + token
        mat = bpy.data.materials.get(datablock_name)
        if mat is None:
            mat = bpy.data.materials.new(datablock_name)
            mat.use_nodes = True
            mat.diffuse_color = (*color, 1.0)
            node = mat.node_tree.nodes.get("Principled BSDF")
            node.inputs["Base Color"].default_value = (*color, 1.0)
            node.inputs["Roughness"].default_value = roughness
            node.inputs["Metallic"].default_value = metallic
        mesh.palette[key] = mat
    return key


def _palette(mesh, variant):
    if variant not in _STYLES:
        raise ValueError("Unknown Aurora outfit variant: " + str(variant))
    style = dict(_STYLES[variant])
    driver = bool(getattr(mesh, "is_driver", False))
    if driver and variant == "marshal" and "hi_vis" in mesh.palette:
        style["top"] = "hi_vis"
    # Existing role keys are intentional: driver callers may customize them.
    missing = [key for key in style.values() if key not in mesh.palette]
    if missing:
        from aurora_geometry import build_palette
        default = build_palette()
        for key in missing:
            mesh.palette[key] = default[key]
    top = tuple(mesh.palette[style["top"]].diffuse_color[:3])
    pants = tuple(mesh.palette[style["pants"]].diffuse_color[:3])
    skin = tuple(mesh.palette[style["skin"]].diffuse_color[:3])
    style.update(
        seam=_material(mesh, variant + " topstitch", [c * .70 + .025 for c in top]),
        rib=_material(mesh, variant + " rib knit", [c * .66 for c in top], .91),
        panel=_material(mesh, variant + " cloth panels", [c * .90 + .012 for c in top]),
        denim_seam=_material(mesh, variant + " trouser stitch", [c * .83 + .038 for c in pants], .85),
        trouser_shadow=_material(mesh, variant + " trouser welt", [c * .64 for c in pants], .89),
        cream=_material(mesh, "ivory jersey", (.69, .66, .58), .91),
        metal=_material(mesh, "brushed nickel", (.28, .32, .33), .32, .73),
        dark=_material(mesh, "graphite trim", (.025, .031, .034), .68),
        sole=_material(mesh, "rubber outsole", (.040, .044, .045), .9),
        midsole=_material(mesh, "warm off white cupsole", (.66, .64, .58), .84),
        shoe=_material(mesh, variant + " shoe leather", (.064, .073, .071) if variant == "marshal" else (.37, .34, .28) if variant == "local" else (.66, .63, .57), .62),
        suede=_material(mesh, variant + " shoe suede", (.045, .052, .049) if variant == "marshal" else (.25, .23, .19) if variant == "local" else (.46, .43, .40), .89),
        lace=_material(mesh, variant + " shoelace", (.15, .17, .15) if variant == "marshal" else (.72, .69, .62), .92),
        reflective=_material(mesh, "silver safety tape", (.53, .60, .57), .40, .25),
        safety=_material(mesh, "pit saffron fabric", (.66, .56, .064), .79),
        nail=_material(mesh, variant + " natural fingernail", [c * .85 + .10 for c in skin], .50),
    )
    style["driver"] = driver
    style["accent"] = "driver_patch" if driver and "driver_patch" in mesh.palette else style["panel"]
    return style


def _sample(profile, height):
    """Linear interpolation deliberately preserves designed garment landmarks."""
    if height <= profile[0][0]:
        return profile[0][1:]
    for a, b in zip(profile, profile[1:]):
        if height <= b[0]:
            t = (height - a[0]) / (b[0] - a[0])
            return tuple(x + (y - x) * t for x, y in zip(a[1:], b[1:]))
    return profile[-1][1:]


class _GarmentProfile(list):
    """Analytical landmarks plus the final smoothed garment for fitted trim."""


def _torso_profile(variant):
    female = variant == "visitor"
    stocky = variant == "marshal"
    return _GarmentProfile([
        (.947, .145 if female else .154 if stocky else .149, .096, .010),
        (.959, .145 if female else .152 if stocky else .147, .096, .010),
        (.980, .140 if female else .147 if stocky else .140, .092, .010),
        (1.025, .120 if female else .138 if stocky else .128, .079 if female else .089, .008),
        (1.077, .117 if female else .140 if stocky else .132, .079 if female else .090, .006),
        (1.132, .133 if female else .148 if stocky else .142, .090, .004),
        (1.190, .149 if female else .160 if stocky else .156, .104 if female else .098, .004),
        (1.235, .160 if female else .172 if stocky else .168, .102, .006),
        (1.267, .167 if female else .178 if stocky else .173, .098, .009),
        (1.300, .173 if female else .183 if stocky else .178, .092, .011),
        (1.333, .168 if female else .177 if stocky else .173, .082, .012),
        (1.355, .139 if female else .149 if stocky else .145, .070, .012),
        (1.375, .082, .054, .012),
        (1.386, .051, .045, .011),
    ])


def _torso_point(profile, angle, z, folds=True):
    rx, ry, cy = _sample(profile, z)
    c, s = math.cos(angle), math.sin(angle)
    # Rounded rib cage, not the circular cross-section of a cylinder.
    x = rx * math.copysign(abs(c) ** .90, c)
    y = cy + ry * math.copysign(abs(s) ** .91, s)
    if folds:
        hem = math.exp(-((z - .999) / .057) ** 2)
        drape = .0019 * math.sin(5 * angle + 1.1) * hem
        drape += .0011 * math.sin(9 * angle - z * 36) * math.exp(-((z - 1.10) / .12) ** 2)
        x += drape * c
        y += drape * s
    return (x, y, z)


def _front(profile, x, z, offset=.0015, back=False):
    if hasattr(profile, "surface"):
        origin = Vector((x, .6 if back else -.6, z))
        direction = Vector((0, -1 if back else 1, 0))
        point, _, _, _ = profile.surface.ray_cast(origin, direction, 1.2)
        if point is not None:
            return (x, point.y + (offset if back else -offset), z)
    rx, ry, cy = _sample(profile, z)
    co = min(.999, abs(x / rx)) ** (1 / .90)
    sine = math.sqrt(max(0.0, 1 - co * co))
    return (x, cy + (1 if back else -1) * (ry * sine ** .91 + offset), z)


def _garment_weights(profile, point):
    if not hasattr(profile, "surface"):
        return _torso_weights(point)
    nearest, _, triangle, _ = profile.surface.find_nearest(Vector(point))
    if nearest is None:
        return _torso_weights(point)
    indices = profile.triangles[triangle]
    a, b, c = [Vector(profile.points[index]) for index in indices]
    bary = barycentric_transform(nearest, a, b, c,
                                 Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)))
    weights = {}
    for index, factor in zip(indices, bary):
        for bone, weight in profile.skin[index].items():
            weights[bone] = weights.get(bone, 0) + max(0.0, factor) * weight
    return _normalized(weights)


def _torso_weights(point):
    x, y, z = point
    chest = _smooth(1.068, 1.207, z)
    hips = .25 * (1 - _smooth(.947, 1.005, z))
    influence = {"Hips": hips, "Spine": (1 - hips) * (1 - chest), "Chest": (1 - hips) * chest}
    arm = .66 * _smooth(.110, .184, abs(x)) * _smooth(1.235, 1.282, z)
    arm *= 1 - _smooth(1.345, 1.383, z)
    if arm:
        side = "Left" if x > 0 else "Right"
        influence = {bone: weight * (1 - arm) for bone, weight in influence.items()}
        influence[side + "UpperArm"] = arm * .80
        influence[side + "Shoulder"] = arm * .20
    return influence


def _arm_joints(side):
    return (Vector((side * .164, .013, 1.321)), Vector((side * .299, .003, 1.164)),
            Vector((side * .393, -.021, .997)))


def _arm_position(side, distance):
    shoulder, elbow, wrist = _arm_joints(side)
    upper, lower = (elbow - shoulder).length, (wrist - elbow).length
    if distance <= upper:
        center = shoulder.lerp(elbow, distance / upper)
    else:
        center = elbow.lerp(wrist, (distance - upper) / lower)
    t = _smooth(upper - .035, upper + .035, distance)
    direction = (elbow - shoulder).normalized().lerp((wrist - elbow).normalized(), t).normalized()
    front = Vector((0, -1, 0))
    u = (front - direction * front.dot(direction)).normalized()
    v = direction.cross(u).normalized()
    return center, u, v, upper, lower


def _arm_weights(side, distance, shoulder_blend=False):
    _, _, _, upper, lower = _arm_position(side, distance)
    prefix = "Left" if side > 0 else "Right"
    t = _smooth(upper - .047, upper + .047, distance)
    hand = .60 * _smooth(upper + lower - .017, upper + lower + .008, distance)
    result = {prefix + "UpperArm": 1 - t, prefix + "LowerArm": t * (1 - hand), prefix + "Hand": t * hand}
    if shoulder_blend:
        chest = .30 * (1 - _smooth(.004, .068, distance))
        result = {bone: w * (1 - chest) for bone, w in result.items()}
        result["Chest"] = chest
    return result


def _line(mesh, points, material, radius, weights, sides=6):
    points = [Vector(p) for p in points]
    if len(points) < 2:
        return
    vertices, skin = [], []
    previous_u = None
    for i, point in enumerate(points):
        d = (points[min(i + 1, len(points) - 1)] - points[max(0, i - 1)]).normalized()
        ref = Vector((0, 0, 1)) if abs(d.z) < .90 else Vector((0, 1, 0))
        u = d.cross(ref).normalized() if previous_u is None else previous_u - d * previous_u.dot(d)
        if u.length < .001:
            u = d.cross(ref)
        u.normalize()
        v = d.cross(u).normalized()
        previous_u = u
        for j in range(sides):
            p = point + radius * (u * math.cos(j * math.tau / sides) + v * math.sin(j * math.tau / sides))
            vertices.append(tuple(p))
            skin.append(weights(p) if callable(weights) else weights)
    faces = [(r * sides + i, r * sides + (i + 1) % sides,
              (r + 1) * sides + (i + 1) % sides, (r + 1) * sides + i)
             for r in range(len(points) - 1) for i in range(sides)]
    faces.extend([tuple(reversed(range(sides))), tuple(range((len(points) - 1) * sides, len(points) * sides))])
    _add(mesh, vertices, faces, material, skin)


def _panel(mesh, points, material, weights, thickness=.0013):
    """Thin sewn panels with a physical edge, never a reversed duplicate face."""
    front = [Vector(p) for p in points]
    normal = (front[1] - front[0]).cross(front[2] - front[0]).normalized()
    if normal.y > 0:
        front.reverse()
        normal = -normal
    vertices = [tuple(p) for p in front] + [tuple(p - normal * thickness) for p in front]
    count = len(front)
    faces = [tuple(range(count)), tuple(reversed(range(count, count * 2)))]
    faces += [(i, (i + 1) % count, (i + 1) % count + count, i + count) for i in range(count)]
    _add(mesh, vertices, faces, material, weights)


def _surface_patch(mesh, profile, x0, x1, z0, z1, material, offset=.003, back=False):
    vertices = []
    n = 6
    for row in range(n + 1):
        z = z0 + (z1 - z0) * row / n
        for col in range(n + 1):
            x = x0 + (x1 - x0) * col / n
            bulge = .002 * math.sin(math.pi * row / n) * math.sin(math.pi * col / n)
            vertices.append(_front(profile, x, z, offset + bulge, back))
    faces = [(r * (n + 1) + c, r * (n + 1) + c + 1,
              (r + 1) * (n + 1) + c + 1, (r + 1) * (n + 1) + c)
             for r in range(n) for c in range(n)]
    if back:
        faces = [tuple(reversed(f)) for f in faces]
    _add(mesh, vertices, faces, material, lambda point: _garment_weights(profile, point))


def _shirt(mesh, variant, materials, profile):
    sides = 32
    vertices = [_torso_point(profile, j * math.tau / sides, row[0]) for row in profile for j in range(sides)]
    skin = [_torso_weights(p) for p in vertices]
    faces = []
    # Two proper armholes; sleeves share this boundary and the same subdivision
    # surface.  This removes the old intersecting shoulder-ball silhouette.
    hole_bottom, hole_top, half_hole = 8, 11, 3
    for r in range(len(profile) - 1):
        for j in range(sides):
            angular_hole = any((j - center) % sides in {sides - 3, sides - 2, sides - 1, 0, 1, 2} for center in (0, 16))
            if hole_bottom <= r < hole_top and angular_hole:
                continue
            faces.append((r * sides + j, r * sides + (j + 1) % sides,
                          (r + 1) * sides + (j + 1) % sides, (r + 1) * sides + j))
    for side, middle in ((1, 0), (-1, 16)):
        boundary = [(hole_bottom, j) for j in range(middle - half_hole, middle + half_hole + 1)]
        boundary += [(r, middle + half_hole) for r in range(hole_bottom + 1, hole_top + 1)]
        boundary += [(hole_top, j) for j in range(middle + half_hole - 1, middle - half_hole - 1, -1)]
        boundary += [(r, middle - half_hole) for r in range(hole_top - 1, hole_bottom, -1)]
        boundary = [r * sides + j % sides for r, j in boundary]
        center, u, v, upper, lower = _arm_position(side, .012)
        # Preserve the actual topological boundary order.  Sorting a sloping
        # shoulder in projected polar coordinates can exchange two adjacent
        # points and leave a small open triangle at the front shoulder seam.
        first = Vector(vertices[boundary[0]]) - center
        phase = math.atan2(first.dot(v), first.dot(u))
        step = math.tau / len(boundary)
        second = Vector(vertices[boundary[1]]) - center
        turn = math.atan2(second.dot(v), second.dot(u)) - phase
        turn = (turn + math.pi) % math.tau - math.pi
        angles = [phase + (1 if turn > 0 else -1) * step * j for j in range(len(boundary))]
        if variant == "local":
            sections = [(.033, .058, .061), (.065, .056, .058), (.100, .050, .053), (.119, .048, .051), (.125, .048, .051)]
        else:
            sections = [(.033, .055, .060), (.065, .053, .057), (.110, .048, .052), (.155, .043, .047),
                        (.182, .042, .045), (.198, .042, .044), (.211, .043, .045), (.225, .041, .044),
                        (.241, .043, .045), (.263, .041, .043)]
            if variant == "visitor" or materials["driver"]:
                sections += [(.290, .039, .040), (.320, .036, .037), (.350, .032, .034),
                             (.373, .029, .031), (.392, .028, .030), (.398, .028, .030)]
            else:
                sections += [(.277, .043, .045), (.283, .043, .045)]
        previous = boundary
        for distance, depth, width in sections:
            center, u, v, _, _ = _arm_position(side, distance)
            current = []
            for angle in angles:
                fold = 0.0
                if variant != "local":
                    fold = .0025 * math.exp(-((distance - upper) / .061) ** 2) * math.sin(distance * 169 + angle * 2)
                p = center + u * (depth + fold) * math.cos(angle) + v * (width + fold) * math.sin(angle)
                current.append(len(vertices))
                vertices.append(tuple(p))
                skin.append(_arm_weights(side, distance, True))
            count = len(current)
            faces += [(previous[j], previous[(j + 1) % count], current[(j + 1) % count], current[j]) for j in range(count)]
            previous = current
    points, polygons, weights = _subdivided(vertices, faces, skin, 1)
    _add(mesh, points, polygons, materials["top"], weights)
    profile.points, profile.skin = points, weights
    profile.triangles = [(face[0], face[i], face[i + 1])
                         for face in polygons for i in range(1, len(face) - 1)]
    profile.surface = BVHTree.FromPolygons(points, profile.triangles, all_triangles=True)
    mesh.garment_profile = profile


def _band(mesh, z0, z1, rx, ry, cy, material, weights, ribbing=False):
    sides = 64
    vertices = []
    for z, scale in ((z0, .994), (z0 + .003, 1.0), (z1 - .003, 1.0), (z1, .994)):
        for j in range(sides):
            angle = math.tau * j / sides
            ripple = .0006 * math.cos(32 * angle) if ribbing else 0
            c, s = math.cos(angle), math.sin(angle)
            c = math.copysign(abs(c) ** .90, c) if ribbing else c
            s = math.copysign(abs(s) ** .91, s) if ribbing else s
            vertices.append(((rx * scale + ripple) * c, cy + (ry * scale + ripple) * s, z))
    faces = [(r * sides + j, r * sides + (j + 1) % sides, (r + 1) * sides + (j + 1) % sides, (r + 1) * sides + j)
             for r in range(3) for j in range(sides)]
    _add(mesh, vertices, faces, material, weights)


def _cuff(mesh, side, start, end, depth, width, material, knit=False):
    vertices, skin = [], []
    sides = 40
    for distance, scale in ((start, .99), (start + .003, 1.0), (end - .003, 1.0), (end, .98)):
        center, u, v, _, _ = _arm_position(side, distance)
        for j in range(sides):
            a = math.tau * j / sides
            rib = .0007 * math.cos(20 * a) if knit else 0
            p = center + u * (depth * scale + rib) * math.cos(a) + v * (width * scale + rib) * math.sin(a)
            vertices.append(tuple(p)); skin.append(_arm_weights(side, distance))
    faces = [(r * sides + j, r * sides + (j + 1) % sides, (r + 1) * sides + (j + 1) % sides, (r + 1) * sides + j)
             for r in range(3) for j in range(sides)]
    _add(mesh, vertices, faces, material, skin)


def _load_hand():
    global _HAND_CACHE
    if _HAND_CACHE is not None:
        return _HAND_CACHE
    source = SOURCE_PATH if SOURCE_PATH.exists() else _DEV_SOURCE_PATH
    if not source.exists():
        raise FileNotFoundError("Pack the realistic hand in " + str(SOURCE_PATH))
    with bpy.data.libraries.load(str(source), link=False) as (available, loaded):
        if SOURCE_OBJECT_NAMES[0] not in available.objects:
            raise ValueError("Missing source hand object: " + SOURCE_OBJECT_NAMES[0])
        loaded.objects = list(SOURCE_OBJECT_NAMES)
    obj = loaded.objects[0]
    original_data = obj.data
    bpy.context.scene.collection.objects.link(obj)
    obj.hide_render = True
    try:
        # Inspected source: location=(1.40478,.01133,.35365), unit scale,
        # identity rotation.  Remove its asset-browser display translation,
        # while honouring rotation/scale if the packed object is transformed.
        basis = obj.matrix_basis.to_3x3().copy()
        for modifier in list(obj.modifiers):
            obj.modifiers.remove(modifier)
        modifier = obj.modifiers.new("Realistic hand surface", "SUBSURF")
        modifier.levels = 2
        modifier.render_levels = 2
        evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        data = evaluated.to_mesh()
        bm = bmesh.new()
        bm.from_mesh(data)
        evaluated.to_mesh_clear()
        # Keep a 20 mm forearm overlap for a closed wrist seam.  Never import
        # the source's unrelated body, eyes, cameras, or display layout.
        bmesh.ops.bisect_plane(bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
                              plane_co=(0, 0, .020), plane_no=(0, 0, 1),
                              clear_outer=True, clear_inner=False, dist=.000001)
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.verts.ensure_lookup_table(); bm.verts.index_update()
        neighbours = {}
        for edge in bm.edges:
            if edge.is_boundary:
                a, b = [v.index for v in edge.verts]
                neighbours.setdefault(a, []).append(b)
                neighbours.setdefault(b, []).append(a)
        if not neighbours or any(len(adjacent) != 2 for adjacent in neighbours.values()):
            raise ValueError("The realistic hand must have one simple wrist boundary")
        boundary = [min(neighbours)]
        while True:
            candidates = [i for i in neighbours[boundary[-1]] if len(boundary) < 2 or i != boundary[-2]]
            following = candidates[0]
            if following == boundary[0]:
                break
            if following in boundary:
                raise ValueError("Unexpected hand boundary topology")
            boundary.append(following)
        if len(boundary) != len(neighbours):
            raise ValueError("The realistic hand has multiple open boundaries")
        _HAND_CACHE = ([tuple(basis @ v.co) for v in bm.verts],
                       [tuple(v.index for v in f.verts) for f in bm.faces], boundary)
        bm.free()
    finally:
        bpy.data.objects.remove(obj, do_unlink=True)
        if original_data.users == 0:
            bpy.data.meshes.remove(original_data)
    return _HAND_CACHE


def _arm_and_hand(mesh, side, variant, material, driver=False):
    """A single continuous skin surface from sleeve opening to fingertips."""
    source_vertices, source_faces, source_boundary = _load_hand()
    shoulder, elbow, wrist = _arm_joints(side)
    down = (Vector((side * .423, -.035, .937)) - wrist).normalized()
    # Both palms face the body's front.  The realistic source has its thumb on
    # +X; reflection gives actual left/right anatomy, including winding.
    lateral = Vector((-down.z * side, 0, abs(down.x))).normalized()
    front = down.cross(lateral).normalized() * side
    scale = {"local": .83, "visitor": .79, "marshal": .86}[variant]
    vertices, skin = [], []
    prefix = "Left" if side > 0 else "Right"
    for x, y, z in source_vertices:
        p = wrist + scale * (lateral * x + front * (-y) + down * (-z))
        vertices.append(tuple(p))
        lower = .65 * _smooth(-.005, .020, z)
        skin.append({prefix + "Hand": 1 - lower, prefix + "LowerArm": lower})
    if driver:
        # The retained 21-bone skeleton has no finger joints. Export separate
        # left/right grip morphs so driving can curl fingers without affecting
        # the open hands used by the standing roster and walking animation.
        targets = {}
        for index, (x, y, z) in enumerate(source_vertices):
            length = max(0.0, -z - .078)
            thumb = _smooth(.039, .078, x) * _smooth(.035, .065, -z)
            thumb *= 1 - _smooth(.115, .145, -z)
            angle = min(2.65, length / .036)
            if angle <= 0 and thumb <= 0:
                continue
            # Keep the fingertip's remaining length after reaching the curl
            # limit. Clamping its angle without this tangent extension folds
            # the whole tip onto one ring and collapses the skin triangles.
            remainder = max(0.0, length - .036 * angle)
            closed = 1 - math.cos(angle)
            xx = x * (1 - .22 * _smooth(.070, .130, -z))
            yy = y * math.cos(angle) - .036 * closed - remainder * math.sin(angle)
            zz = -.078 - (.036 + y) * math.sin(angle) - remainder * math.cos(angle) if length else z
            # Adduct the thumb as one volume around its basal joint. It must
            # not use the four-finger cylinder, which folds the thumbnail back
            # through the palm at the transition to the index finger.
            theta = .78
            tx = .030 + (x - .030) * math.cos(theta) + (y - .005) * math.sin(theta)
            ty = .005 - (x - .030) * math.sin(theta) + (y - .005) * math.cos(theta)
            xx, yy, zz = (xx * (1 - thumb) + tx * thumb,
                          yy * (1 - thumb) + ty * thumb,
                          zz * (1 - thumb) + (z - .005) * thumb)
            point = wrist + scale * (lateral * xx + front * (-yy) + down * (-zz))
            targets[index] = tuple(point)
    # The transform determinant is negative for the mirrored hand only.
    determinant = lateral.dot((front * -1).cross(down * -1))
    faces = list(source_faces) if determinant > 0 else [tuple(reversed(f)) for f in source_faces]
    boundary = list(source_boundary)
    cut_center = sum((Vector(vertices[i]) for i in boundary), Vector()) / len(boundary)
    _, _, _, upper, lower = _arm_position(side, 0)
    cut_distance = upper + lower - .020 * scale
    _, u, v, _, _ = _arm_position(side, cut_distance)
    def angle(index):
        delta = Vector(vertices[index]) - cut_center
        return math.atan2(delta.dot(v), delta.dot(u))
    turn = (angle(boundary[1]) - angle(boundary[0]) + math.pi) % math.tau - math.pi
    if turn < 0:
        boundary.reverse()
    angles = [angle(index) for index in boundary]
    long_sleeve = variant == "visitor" or (variant == "marshal" and driver)
    start = .369 if long_sleeve else .267 if variant == "marshal" else .109
    profile = [(.109, .043, .037), (.137, .043, .037), (.166, .039, .034), (.187, .034, .031),
               (.204, .032, .030), (.218, .034, .032), (.238, .039, .034), (.262, .039, .033),
               (.287, .036, .029), (.315, .032, .026), (.345, .027, .023), (.372, .024, .020),
               (.403, .024, .019)]
    distances = sorted({start, cut_distance - .008} | {row[0] for row in profile if start < row[0] < cut_distance - .012})
    previous = None
    for distance in distances:
        width, depth = _sample(profile, distance)
        center, u, v, _, _ = _arm_position(side, distance)
        conform = _smooth(cut_distance - .045, cut_distance, distance)
        # Fit both section shape and its centre to the actual source wrist.
        natural_center = _arm_position(side, cut_distance)[0]
        center += (cut_center - natural_center) * conform
        current = []
        for index, a in zip(boundary, angles):
            oval = u * (depth * math.cos(a)) + v * (width * math.sin(a))
            source_offset = Vector(vertices[index]) - cut_center
            point = center + oval.lerp(source_offset, conform)
            current.append(len(vertices)); vertices.append(tuple(point))
            skin.append(_arm_weights(side, distance))
        if previous is not None:
            n = len(current)
            faces += [(previous[j], previous[(j + 1) % n], current[(j + 1) % n], current[j]) for j in range(n)]
        previous = current
    n = len(boundary)
    faces += [(previous[j], previous[(j + 1) % n], boundary[(j + 1) % n], boundary[j]) for j in range(n)]
    if driver:
        # Bisecting the CC0 source can leave unused vertices. _add compacts
        # them, so morph targets must use the very same final index mapping.
        used = sorted({index for face in faces for index in face})
        remap = {old: new for new, old in enumerate(used)}
        offset = len(mesh.vertices)
        if not hasattr(mesh, "hand_grip_targets"):
            mesh.hand_grip_targets = {}
        mesh.hand_grip_targets[prefix + "Grip"] = {
            offset + remap[index]: point for index, point in targets.items() if index in remap
        }
    _add(mesh, vertices, faces, material, skin)


def _shirt_details(mesh, variant, m, profile):
    seam = m["seam"]
    weights = lambda point: _garment_weights(profile, point)
    # A small folded collar stays below the head agent's neck landmarks.
    _band(mesh, 1.370, 1.393 if variant != "marshal" else 1.391, .057, .049, .011,
          m["rib"] if variant == "visitor" else m["top"], {"Chest": .94, "Neck": .06}, variant == "visitor")
    if variant == "local":
        for side in (-1, 1):
            collar = [(side * .012, -.041, 1.391), (side * .052, -.019, 1.391),
                      (side * .068, -.048, 1.365), (side * .045, -.085, 1.326),
                      (side * .012, -.078, 1.349)]
            _panel(mesh, collar, m["panel"], {"Chest": 1})
            _line(mesh, [collar[2], collar[3], collar[4]], seam, .00065, {"Chest": 1})
        _surface_patch(mesh, profile, -.009, .009, 1.237, 1.345, m["panel"], .0035)
        for z in (1.253, 1.284, 1.315):
            p = _front(profile, 0, z, .006)
            mesh.ellipsoid(p, (.0024, .0012, .0024), m["cream"], 10, 6, "Chest")
        _surface_patch(mesh, profile, .072, .104, 1.245, 1.251, m["cream"], .003)
        _line(mesh, [_front(profile, x, .962, .0035) for x in [i * .011 for i in range(-11, 12)]], seam, .00065, weights)
    else:
        if variant == "visitor":
            _panel(mesh, [(-.031, -.049, 1.389), (.031, -.049, 1.389), (.023, -.076, 1.346),
                          (0, -.081, 1.337), (-.023, -.076, 1.346)], m["cream"], {"Chest": 1})
            _band(mesh, .948, .976, .146, .097, .010, m["rib"], weights, True)
        ztop = 1.350 if variant == "visitor" else 1.369
        zipper = [_front(profile, 0, .985 + (ztop - .985) * i / 30, .0045) for i in range(31)]
        _line(mesh, zipper, m["dark"], .0024, weights, 8)
        _line(mesh, [(x, y - .0014, z) for x, y, z in zipper], m["metal"], .0008, weights)
        for i in range(41):
            z = .990 + (ztop - .995) * i / 40
            p = _front(profile, 0, z, .0063)
            _line(mesh, [(p[0] - .0017, p[1], p[2]), (p[0] + .0017, p[1], p[2])], m["metal"], .00055, weights, 4)
        pull = _front(profile, .004, ztop - .019, .008)
        _panel(mesh, [(pull[0] - .002, pull[1], pull[2] + .007), (pull[0] + .002, pull[1], pull[2] + .007),
                      (pull[0] + .0025, pull[1] - .001, pull[2] - .007), (pull[0] - .0025, pull[1] - .001, pull[2] - .007)],
               m["metal"], {"Chest": 1}, .0015)
        for side in (-1, 1):
            points = [_front(profile, side * (.065 + t * .041), 1.015 + t * .062, .004) for t in [i / 12 for i in range(13)]]
            _line(mesh, points, m["rib"] if variant == "visitor" else m["dark"], .0030, weights, 8)
            _line(mesh, [(x + side * .005, y - .0002, z - .003) for x, y, z in points], seam, .0007, weights)
            if variant == "visitor":
                points = [_front(profile, side * x, z, .0025) for x, z in ((.100, 1.290), (.092, 1.230), (.079, 1.165), (.080, 1.101), (.097, 1.030))]
                _line(mesh, points, seam, .00065, weights)
        if variant == "marshal" and not m["driver"]:
            for side in (-1, 1):
                _surface_patch(mesh, profile, side * .029, side * .133, 1.270, 1.306, m["safety"], .0025)
                x0, x1 = sorted((side * .043, side * .116))
                _surface_patch(mesh, profile, x0, x1, 1.166, 1.244, m["panel"], .006)
                flap = [_front(profile, x, z, .009) for x, z in ((x0, 1.246), (x1, 1.246), (x1, 1.226), ((x0 + x1) / 2, 1.216), (x0, 1.226))]
                _panel(mesh, flap, m["panel"], {"Chest": 1})
                _line(mesh, flap[2:] + [flap[0]], seam, .0007, {"Chest": 1})
                button = _front(profile, (x0 + x1) / 2, 1.226, .012)
                mesh.ellipsoid(button, (.0025, .0016, .0025), m["dark"], 10, 6, "Chest")
            _surface_patch(mesh, profile, -.142, .142, 1.114, 1.130, m["reflective"], .0025)
            _surface_patch(mesh, profile, -.148, .148, 1.247, 1.269, m["safety"], .003, True)
            _surface_patch(mesh, profile, -.148, .148, 1.218, 1.231, m["reflective"], .003, True)
        if m["driver"]:
            for side in (-1, 1):
                _line(mesh, [_front(profile, side * x, z, .0035) for x, z in
                             ((.036, 1.358), (.071, 1.327), (.113, 1.289), (.126, 1.236))],
                      m["accent"], .00135, weights, 7)
    # Shoulder seam and back yoke lie on the fabric surface, with sub-mm piping.
    for side in (-1, 1):
        _line(mesh, [_front(profile, side * x, z, .0035) for x, z in ((.052, 1.373), (.088, 1.357), (.122, 1.339), (.150, 1.321))], seam, .0007, weights)
    _line(mesh, [_front(profile, x, 1.300, .0035, True) for x in [i * .012 for i in range(-13, 14)]], seam, .0007, weights)
    for side in (-1, 1):
        if variant == "local":
            _cuff(mesh, side, .113, .128, .049, .052, m["rib"], True)
        elif variant == "visitor" or m["driver"]:
            _cuff(mesh, side, .379, .404, .029, .031, m["rib"], True)
        else:
            _cuff(mesh, side, .259, .287, .044, .046, m["panel"])
            _cuff(mesh, side, .267, .275, .045, .047, m["top"])


def _leg_weights(side, point):
    x, y, z = point
    prefix = "Left" if side > 0 else "Right"
    calf = 1 - _smooth(.448, .550, z)
    hips = _smooth(.805, .970, z)
    inner = (1 - _smooth(.000, .030, abs(x))) * _smooth(.825, .889, z)
    # Both thighs influence the actual crotch seam; no rigid pelvis shell pulls
    # a sitting character's entire upper trousers through the seat.
    return {"Hips": hips,
            prefix + "UpperLeg": (1 - hips) * (1 - calf) * (1 - inner * .5),
            ("Right" if side > 0 else "Left") + "UpperLeg": (1 - hips) * (1 - calf) * inner * .5,
            prefix + "LowerLeg": (1 - hips) * calf}


def _pants_profile(variant):
    female, cargo = variant == "visitor", variant == "marshal"
    return [
        (.124, .116, .039, .045, .006), (.137, .115, .040, .047, .006),
        (.153, .114, .041, .048, .006), (.178, .113, .041, .049, .006),
        (.220, .111, .043, .051, .007), (.285, .108, .047, .055, .008),
        (.353, .105, .050, .057, .006), (.415, .102, .050, .053, .001),
        (.461, .100, .050, .051, -.006), (.483, .099, .052, .055, -.008),
        (.501, .098, .054, .057, -.008), (.523, .097, .055, .055, -.006),
        (.551, .096, .057, .056, -.002), (.605, .093, .062, .060, .002),
        (.680, .089, .070, .068, .008), (.755, .084, .076, .075, .012),
        (.810, .080, .078, .081, .013), (.843, .077, .082, .086, .013),
        (.877, .072, .090 if female else .087, .090, .015),
        (.915, .064, .095 if female else .091, .092, .015),
        (.950, .059, .082 if female else .086, .083, .013),
        (.978, .057, .074 if female else .080, .077, .011),
        (.998, .056, .073 if female else .079, .076, .011),
    ]


def _pant_point(profile, side, angle, z, variant):
    cx, rx, ry, cy = _sample(profile, z)
    if variant == "visitor" and z < .80:
        rx *= .93
        ry *= .94
    elif variant == "marshal" and z < .84:
        rx *= 1.055
        ry *= 1.045
    c, s = math.cos(angle), math.sin(angle)
    x = cx + rx * c
    y = cy + ry * s
    # Small compression creases, localized to knees and hems.  The silhouette
    # remains tailored; there are no regularly stacked torus-like folds.
    knee = math.exp(-((z - .505) / .057) ** 2)
    hem = math.exp(-((z - .154) / .027) ** 2)
    fold = .0023 * knee * math.sin(147 * z + 2.2 * angle) * (.35 + .65 * max(0, -s))
    fold += .0016 * hem * math.sin(172 * z - 3 * angle)
    x += fold * c
    y += fold * s
    return (side * max(0.0, x), y, z)


def _pants(mesh, variant, materials):
    profile = _pants_profile(variant)
    sides = 32
    vertices, faces = [], []
    for side in (-1, 1):
        offset = len(vertices)
        for row in profile:
            for j in range(sides):
                vertices.append(_pant_point(profile, side, math.tau * j / sides, row[0], variant))
        for row in range(len(profile) - 1):
            for j in range(sides):
                face = (offset + row * sides + j, offset + row * sides + (j + 1) % sides,
                        offset + (row + 1) * sides + (j + 1) % sides, offset + (row + 1) * sides + j)
                if all(abs(vertices[index][0]) < 1e-8 for index in face):
                    continue
                faces.append(face if side > 0 else tuple(reversed(face)))
    def weights(point):
        return _leg_weights(1 if point[0] >= 0 else -1, point)
    points, polygons, skin = _subdivided(vertices, faces, weights, 1, True)
    _add(mesh, points, polygons, materials["pants"], skin)
    return profile


def _pants_details(mesh, variant, m, profile):
    _band(mesh, .976, .997, .131 if variant == "visitor" else .137, .079, .011, m["pants"], {"Hips": 1})
    # Belt/waistband tucked beneath the shirt; visible when animated or seated.
    _band(mesh, .982, .995, .133 if variant == "visitor" else .139, .081, .011, m["dark"], {"Hips": 1})
    for side in (-1, 1):
        weight = lambda p, side=side: _leg_weights(side, p)
        for angle in (-.16, math.pi + .12):
            points = []
            for i in range(26):
                z = .150 + .755 * i / 25
                x, y, zz = _pant_point(profile, side, angle, z, variant)
                points.append((x + side * .0008 * math.cos(angle), y + .0008 * math.sin(angle), zz))
            _line(mesh, points, m["denim_seam"], .00065, weight)
        # Front slanted pocket opening follows the hip surface, not a box.
        pocket = []
        for i in range(13):
            t = i / 12
            z = .964 - .086 * t
            angle = -1.35 + .79 * t
            x, y, z = _pant_point(profile, side, angle, z, variant)
            pocket.append((x, y - .002, z))
        _line(mesh, pocket, m["trouser_shadow"], .0018, weight)
        _line(mesh, [(x + side * .004, y - .0002, z) for x, y, z in pocket], m["denim_seam"], .0007, weight)
        # Sewn back pockets, a subtle raised layer rather than geometric lumps.
        pts = []
        for angle, z in ((.60, .938), (1.57, .938), (1.57, .864), (1.11, .846), (.60, .864)):
            x, y, z = _pant_point(profile, side, angle, z, variant)
            pts.append((x, y + .0025, z))
        # Back-facing panels use consistent outward winding.
        _panel(mesh, pts, m["pants"], weight, .001)
        _line(mesh, pts + [pts[0]], m["denim_seam"], .00075, weight)
        if variant == "marshal":
            cargo = []
            for angle, z in ((-.50, .748), (.55, .748), (.55, .628), (0, .617), (-.50, .628)):
                x, y, z = _pant_point(profile, side, angle, z, variant)
                cargo.append((x + side * .005, y, z))
            _panel(mesh, cargo, m["panel"], weight, .002)
            _line(mesh, cargo + [cargo[0]], m["denim_seam"], .00075, weight)
            for z in (.751, .724):
                points = []
                for i in range(13):
                    x, y, _ = _pant_point(profile, side, -.48 + .99 * i / 12, z, variant)
                    points.append((x + side * .006, y, z))
                _line(mesh, points, m["trouser_shadow"], .0012, weight)
        # Double-turn hems with a fine, physically raised stitch.
        for z in (.134, .144):
            points = []
            for i in range(41):
                a = math.tau * i / 40
                x, y, zz = _pant_point(profile, side, a, z, variant)
                points.append((x + side * .0013 * math.cos(a), y + .0013 * math.sin(a), zz))
            _line(mesh, points, m["denim_seam"], .0007, weight)


def _foot_weights(side, point):
    _, y, z = point
    prefix = "Left" if side > 0 else "Right"
    toe = .68 * (1 - _smooth(-.165, -.088, y))
    ankle = .32 * _smooth(.110, .155, z) * _smooth(-.040, .005, y)
    return {prefix + "Foot": (1 - toe) * (1 - ankle), prefix + "Toes": toe * (1 - ankle), prefix + "LowerLeg": ankle}


_SHOE_OUTLINE = [(0, .067), (.024, .064), (.036, .046), (.040, .012), (.039, -.031),
                 (.046, -.080), (.048, -.126), (.041, -.163), (.024, -.183),
                 (0, -.190), (-.024, -.185), (-.041, -.168), (-.046, -.135),
                 (-.041, -.090), (-.035, -.040), (-.034, .010), (-.031, .044), (-.022, .062)]


def _closed_spline(points, subdivisions=3):
    result = []
    count = len(points)
    for i in range(count):
        a, b, c, d = [Vector(points[j % count]) for j in (i - 1, i, i + 1, i + 2)]
        for k in range(subdivisions):
            t = k / subdivisions
            p = .5 * ((2 * b) + (-a + c) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (-a + 3 * b - 3 * c + d) * t * t * t)
            result.append(tuple(p))
    return result


def _shoe_panels(mesh, points, polygons, materials, weights):
    """Split the upper at a sewn toe-cap edge, without a stair-step mask."""
    vertices = list(points)
    faces, suede, edge_points, seam_edges = [], [], {}, []
    cut_y = -.109
    def intersection(a, b):
        key = tuple(sorted((a, b)))
        if key not in edge_points:
            p, q = Vector(vertices[a]), Vector(vertices[b])
            t = (cut_y - p.y) / (q.y - p.y)
            edge_points[key] = len(vertices)
            vertices.append(tuple(p.lerp(q, t)))
        return edge_points[key]
    def clipped(face, front):
        result = []
        for a, b in zip(face, face[1:] + face[:1]):
            ina = vertices[a][1] <= cut_y if front else vertices[a][1] >= cut_y
            inb = vertices[b][1] <= cut_y if front else vertices[b][1] >= cut_y
            if ina:
                result.append(a)
            if ina != inb:
                result.append(intersection(a, b))
        return tuple(result)
    for original in polygons:
        face = tuple(original)
        low = min(vertices[i][1] for i in face)
        high = max(vertices[i][1] for i in face)
        if high <= cut_y:
            faces.append(face); suede.append(True)
        elif low >= cut_y:
            faces.append(face); suede.append(False)
        else:
            front, back = clipped(face, True), clipped(face, False)
            if len(front) >= 3:
                faces.append(front); suede.append(True)
            if len(back) >= 3:
                faces.append(back); suede.append(False)
            border = [i for i in front if abs(vertices[i][1] - cut_y) < .0000001]
            if len(border) == 2:
                seam_edges.append(tuple(border))
    offset = len(mesh.faces)
    _add(mesh, vertices, faces, materials["shoe"], weights)
    for i, is_suede in enumerate(suede):
        if is_suede:
            mesh.face_material[offset + i] = materials["suede"]
    neighbours = {}
    for a, b in seam_edges:
        neighbours.setdefault(a, []).append(b)
        neighbours.setdefault(b, []).append(a)
    if not neighbours:
        return []
    ends = [i for i, adjacent in neighbours.items() if len(adjacent) == 1]
    path = [min(ends or list(neighbours))]
    while True:
        following = [i for i in neighbours[path[-1]] if i not in path]
        if not following:
            break
        path.append(following[0])
    return [vertices[i] for i in path]


def _shoe(mesh, side, variant, m):
    boot = variant == "marshal"
    outline = _closed_spline(_SHOE_OUTLINE, 3)
    n = len(outline)
    cx = side * .116
    breadth = 1.055 if boot else .97 if variant == "visitor" else 1.0
    weight = lambda p: _foot_weights(side, p)
    # True, flat contact sole with a narrow welt and slight toe spring.
    vertices = []
    sections = ((.008, .98), (.012, 1.015), (.021 if boot else .019, 1.015), (.032 if boot else .029, 1.0))
    for height, scale in sections:
        for x, y in outline:
            spring = .0045 * (1 - _smooth(-.183, -.125, y))
            vertices.append((cx + side * x * breadth * scale, -.035 + (y + .035) * scale, height + spring))
    for row in range(len(sections) - 1):
        faces = [(row * n + j, row * n + (j + 1) % n, (row + 1) * n + (j + 1) % n, (row + 1) * n + j) for j in range(n)]
        _add(mesh, vertices, faces, m["sole"] if row == 0 or boot else m["midsole"], weight)
    _add(mesh, vertices[:n], [tuple(reversed(range(n)))], m["sole"], weight, False)
    # Anatomical last, with broad toe box, narrow waist and shaped heel counter.
    vertices, faces = [], []
    for t, z in ((0, .030), (.12, .047), (.30, .067), (.52, .088), (.74, .110), (.91, .124), (1.0, .128)):
        for i, (x, y) in enumerate(outline):
            angle = math.atan2((y + .035) / .130, x / .046)
            pull = t ** 1.8
            collar_x = .030 * math.cos(angle)
            collar_y = .010 + .035 * math.sin(angle)
            xx = x * (1 - pull) + collar_x * pull
            yy = y * (1 - pull) + collar_y * pull
            height = z + (.024 * t if boot else 0)
            height -= .010 * math.sin(math.pi * t) * max(0, -(y + .035) / .155)
            vertices.append((cx + side * xx * breadth, yy, height))
    for row in range(6):
        for j in range(n):
            faces.append((row * n + j, row * n + (j + 1) % n, (row + 1) * n + (j + 1) % n, (row + 1) * n + j))
    # Bake before assigning panels so all panels share exactly the same edge.
    points, polygons, skin = _subdivided(vertices, faces, weight, 1)
    shoe_tree = BVHTree.FromPolygons([Vector(p) for p in points], polygons, all_triangles=False)
    def upper_point(x, y, fallback, offset=.002):
        hit, normal, index, distance = shoe_tree.ray_cast(Vector((x, y, .50)), Vector((0, 0, -1)), .60)
        return (x, y, (hit.z if hit is not None else fallback) + offset)
    toe_seam = _shoe_panels(mesh, points, polygons, m, weight)
    # Padded collar, tongue, six pairs of eyelets and individual crossed laces.
    collar_z = .151 if boot else .128
    for z, radius in ((collar_z - .005, .0024), (collar_z, .0020)):
        pts = [(cx + side * .030 * breadth * math.cos(i * math.tau / 48),
                .010 + .035 * math.sin(i * math.tau / 48), z) for i in range(49)]
        _line(mesh, pts, m["suede"], radius, weight, 8)
    tongue, tongue_faces = [], []
    for row in range(13):
        y = -.124 + .108 * row / 12
        span = .018 + .002 * math.sin(math.pi * row / 12)
        for col in range(7):
            x = cx - span + 2 * span * col / 6
            tongue.append(upper_point(x, y, .110, .0022))
    for row in range(12):
        for col in range(6):
            tongue_faces.append((row * 7 + col, row * 7 + col + 1, (row + 1) * 7 + col + 1, (row + 1) * 7 + col))
    _add(mesh, tongue, tongue_faces, m["shoe"], weight)
    for i in range(6):
        y = -.108 + .014 * i
        z = .087 + .0053 * i + (.006 * i / 5 if boot else 0)
        span = .021 - .002 * i / 5
        for sign in (-1, 1):
            p = upper_point(cx + sign * span, y, z, .0033)
            mesh.ellipsoid(p, (.0030, .0027, .0013), m["metal"] if boot else m["suede"], 10, 5, ("Left" if side > 0 else "Right") + "Foot")
        _line(mesh, [upper_point(cx - span, y, z, .004), upper_point(cx, y + .004, z, .006), upper_point(cx + span, y + .010, z, .004)], m["lace"], .00125, weight, 7)
        _line(mesh, [upper_point(cx + span, y, z, .0045), upper_point(cx, y + .004, z, .0065), upper_point(cx - span, y + .010, z, .0045)], m["lace"], .00125, weight, 7)
    # Curved toe-cap seam, side panel stitch and heel pull tab.
    _line(mesh, [(x + (.0004 if x > cx else -.0004), y, z + .0007) for x, y, z in toe_seam],
          m["denim_seam"] if boot else m["lace"], .0007, weight)
    for sign in (-1, 1):
        _line(mesh, [(cx + sign * .040 * breadth, -.081, .055), (cx + sign * .037 * breadth, -.035, .076),
                     (cx + sign * .032 * breadth, .020, .099)], m["suede"], .0010, weight)
    _panel(mesh, [(cx - .007, .043, collar_z - .015), (cx + .007, .043, collar_z - .015),
                  (cx + .006, .047, collar_z + .007), (cx - .006, .047, collar_z + .007)], m["suede"], weight, .002)
    # Actual shallow tread on the bottom, useful in a seated driver shot.
    for i in range(7):
        y = -.150 + i * .027
        half = .036 if i < 4 else .028
        _panel(mesh, [(cx - half, y - .004, .007), (cx + half, y - .004, .007),
                      (cx + half, y + .004, .007), (cx - half, y + .004, .007)], m["sole"], weight, .001)


def build_upper_body(mesh, variant):
    """Append a tailored shirt/jacket, anatomical forearms and realistic hands.

    local: premium short-sleeve polo; visitor: fitted bomber/jersey layers;
    marshal: outdoor pit overshirt with rolled sleeves and safety details.
    Does not add a head/neck, finish an object, or apply role scaling.
    """
    m = _palette(mesh, variant)
    profile = _torso_profile(variant)
    _shirt(mesh, variant, m, profile)
    for side in (-1, 1):
        _arm_and_hand(mesh, side, variant, m["skin"], m["driver"])
    _shirt_details(mesh, variant, m, profile)


def build_lower_body(mesh, variant):
    """Append seamless articulated trousers, sewn details and constructed shoes."""
    m = _palette(mesh, variant)
    profile = _pants(mesh, variant, m)
    _pants_details(mesh, variant, m, profile)
    for side in (-1, 1):
        _shoe(mesh, side, variant, m)
