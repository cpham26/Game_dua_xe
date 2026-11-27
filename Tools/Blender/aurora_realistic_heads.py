"""Anatomical Aurora portraits, adapted from Blender Studio's CC0 head asset.

Public API: ``build_head(mesh, variant)`` appends native, smooth geometry to an
aurora_geometry.MeshBuffer.  Coordinates are metres, +Z up and -Y forward;
role/build scaling and object/armature creation remain the caller's job.

The single source object below includes the continuous face, lips, nostrils,
ears, eyelids and neck.  Its sculpted level-one Multires surface is evaluated
before extraction.  Eyes, eyebrows, opaque groom geometry and jewellery are
original procedural additions.  No UV, custom vertex attributes, hair system,
external textures, add-on, or MeshBuffer API extension is required.

Source: Human Base Meshes bundle v1.4.1, Blender Studio, CC0.
Official distribution: https://www.blender.org/download/demo-files/#assets
The project maintains the source/third-party notice separately.
"""

import math
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


ROOT = Path(__file__).resolve().parents[2]
SOURCE_LIBRARY = ROOT / "Art/AuroraIsland/Character-Sources/Aurora-Human-Foundation.blend"
SOURCE_OBJECT_NAMES = ("GEO-head_animation_realistic",)
DEVELOPMENT_SOURCE_LIBRARY = Path(
    r"C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-Human-Source"
    r"\human-base-meshes-bundle-v1.4.1\human_base_meshes_bundle.blend"
)

_SOURCE_CACHE = {}
_SKIN = {"local": "B27C63", "visitor": "CF9F88", "marshal": "996750"}
_EYE_CENTRES = ((-.0358767, -.1153812, .3100375), (.0358767, -.1153812, .3100375))


def _linear(hex_color):
    srgb = [int(hex_color[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4
                 for c in srgb) + (1.0,)


def _material(key, color, roughness=.57, metallic=0, skin=False, coat=0):
    name = "Aurora Portrait · " + key
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = _linear(color)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = mat.diffuse_color
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Specular IOR Level"].default_value = (
        .22 if "hair_fibre" in key else .10 if "hair" in key else (.25 if skin else .30)
    )
    bsdf.inputs["Coat Weight"].default_value = coat
    bsdf.inputs["Coat Roughness"].default_value = .19
    if skin:
        bsdf.inputs["Subsurface Weight"].default_value = .035
        bsdf.inputs["Subsurface Radius"].default_value = (1.0, .43, .22)
        bsdf.inputs["Subsurface Scale"].default_value = .008
    return mat


def palette(materials):
    """Ensure all exportable, constant-colour PBR slots; return the same dict."""
    entries = {
        "portrait_sclera": ("D5CCC0", .29, 0, False, .14),
        "portrait_limbus": ("191510", .35),
        "portrait_iris": ("36271E", .36),
        "portrait_iris_fibre": ("503B28", .40),
        "portrait_pupil": ("080807", .21, 0, False, .25),
        "portrait_glint": ("E8E1D2", .15),
        "portrait_hair": ("151618", .78),
        "portrait_hair_soft": ("1C1B1D", .73),
        "portrait_hair_light": ("252223", .76),
        "portrait_hair_fibre": ("292525", .48),
        "portrait_hair_grey": ("595653", .58),
        "portrait_brow": ("2E2521", .76),
        "portrait_lash": ("211B19", .69),
        "portrait_gold": ("C3A273", .31, .72),
    }
    for role, color in _SKIN.items():
        entries["portrait_skin_" + role] = (color, .59, 0, True)
    for role, upper, lower, crease in (
        ("local", "AC7865", "B5806B", "674439"),
        ("visitor", "C49087", "CE9A8A", "865650"),
        ("marshal", "92634F", "9E6C58", "54382E"),
    ):
        entries["portrait_lip_upper_" + role] = (upper, .60, 0, True)
        entries["portrait_lip_lower_" + role] = (lower, .53, 0, True)
        entries["portrait_crease_" + role] = (crease, .74)
    for key, properties in entries.items():
        if key not in materials:
            materials[key] = _material(key, *properties)
    return materials


def _source_surface():
    """Read an isolated library object, retaining its sculpted Multires form."""
    path = SOURCE_LIBRARY if SOURCE_LIBRARY.is_file() else DEVELOPMENT_SOURCE_LIBRARY
    if not path.is_file():
        raise FileNotFoundError(
            "Missing CC0 Aurora head library: " + str(SOURCE_LIBRARY)
            + ". Pack SOURCE_OBJECT_NAMES from the Blender Human Base Meshes bundle."
        )
    cache_key = (str(path), path.stat().st_mtime_ns)
    if cache_key in _SOURCE_CACHE:
        return _SOURCE_CACHE[cache_key]
    with bpy.data.libraries.load(str(path), link=False) as (library, requested):
        missing = set(SOURCE_OBJECT_NAMES) - set(library.objects)
        if missing:
            raise ValueError("Head source library is missing: " + ", ".join(sorted(missing)))
        requested.objects = list(SOURCE_OBJECT_NAMES)
    obj = requested.objects[0]
    if obj is None or obj.type != "MESH":
        raise ValueError("CC0 anatomical head source must be a mesh.")
    source_data = obj.data
    temporary = bpy.data.collections.new("__AuroraPortraitSourceRead")
    bpy.context.scene.collection.children.link(temporary)
    temporary.objects.link(obj)
    extracted = None
    bm = None
    evaluated = None
    try:
        for modifier in obj.modifiers:
            if modifier.type == "MULTIRES":
                modifier.levels = min(1, modifier.total_levels)
            elif modifier.type == "SUBSURF":
                modifier.levels = 1
        reduction = obj.modifiers.new("Portrait bounded topology", "DECIMATE")
        reduction.ratio = .42
        reduction.use_collapse_triangulate = True
        obj.hide_render = True
        bpy.context.view_layer.update()
        graph = bpy.context.evaluated_depsgraph_get()
        evaluated = obj.evaluated_get(graph)
        extracted = evaluated.to_mesh()
        bm = bmesh.new()
        bm.from_mesh(extracted)
        # Discard the CC0 bust's shoulders, retaining its continuous neck.
        bmesh.ops.bisect_plane(
            bm, geom=list(bm.verts) + list(bm.edges) + list(bm.faces),
            plane_co=(0, 0, .130), plane_no=(0, 0, 1),
            clear_inner=True, clear_outer=False, dist=.000001,
        )
        bm.verts.ensure_lookup_table()
        bm.verts.index_update()
        vertices = tuple(tuple(vertex.co) for vertex in bm.verts)
        faces = tuple(tuple(vertex.index for vertex in face.verts) for face in bm.faces)
        if len(vertices) < 3000 or not faces:
            raise ValueError("CC0 anatomical surface did not evaluate correctly.")
        _SOURCE_CACHE.clear()
        _SOURCE_CACHE[cache_key] = vertices, faces
        return vertices, faces
    finally:
        if bm is not None:
            bm.free()
        if extracted is not None and evaluated is not None:
            evaluated.to_mesh_clear()
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.collections.remove(temporary)
        if source_data.users == 0:
            bpy.data.meshes.remove(source_data)


def _gauss(value, center, spread):
    return math.exp(-((value - center) / spread) ** 2)


def _position(point, variant, identity=""):
    """Landmark-preserving identity sculpt; never applies role height/build."""
    x, y, z = point
    face = _gauss(y, -.125, .070)
    jaw = _gauss(z, .211, .048) * face
    cheek = _gauss(z, .284, .033) * _gauss(abs(x), .055, .032) * face
    nose = _gauss(x, 0, .025) * _gauss(z, .278, .032)
    brow = _gauss(z, .332, .016) * _gauss(abs(x), .036, .025) * face
    if variant == "visitor":
        x *= 1 - .105 * jaw + .025 * cheek
        x *= 1 - .10 * nose
        y += .0035 * nose + .0022 * brow - .0014 * cheek
        z += .0030 * _gauss(z, .191, .025) * face
    elif variant == "marshal":
        x *= 1 + .072 * jaw + .025 * cheek
        y -= .0021 * brow + .0013 * nose
        y += .0017 * _gauss(z, .258, .030) * _gauss(abs(x), .060, .020) * face
    else:
        x *= 1 + .022 * jaw + .012 * cheek
        y += .0016 * nose
    if "duy" in identity:
        x *= 1 + .050 * jaw - .015 * cheek
        y -= .0015 * nose
        z -= .0010 * jaw
    elif "lan" in identity:
        x *= 1 + .050 * jaw + .018 * cheek
        y += .0010 * nose
        z += .0010 * _gauss(z, .230, .018) * _gauss(abs(x), .025, .010)
    elif "khoa" in identity:
        x *= 1 - .050 * jaw + .010 * cheek
        y -= .0017 * nose
        z += .0010 * jaw
    xx = x * .7526
    yy = y * .755 + .0270
    if z >= .3100375:
        zz = 1.581 + (z - .3100375) * .943
    elif z >= .179:
        zz = 1.581 + (z - .3100375) * .9005
    else:
        zz = 1.463 + (z - .179) * 1.78
        # Bring the original bust smoothly into the character's narrow collar.
        t = max(0, min(1, (.179 - z) / .049))
        xx *= 1 - .38 * t
        yy = .008 + (yy - .008) * (1 - .46 * t)
    return xx, yy, zz


def _skin_material(point, variant):
    x, y, z = point
    u = abs(x) / .030
    if u < 1 and y < -.143:
        cupid = .0025 * _gauss(abs(x), .009, .005) - .0010 * _gauss(x, 0, .004)
        top = .2405 - .0100 * u ** 1.6 + cupid
        bottom = .2175 + .0130 * u ** 1.6
        if bottom < z < top:
            return "portrait_lip_" + ("upper_" if z > .2302 else "lower_") + variant
    return "portrait_skin_" + variant


def _add_anatomy(mesh, variant, identity):
    source_vertices, source_faces = _source_surface()
    vertices = []
    for x, y, z in source_vertices:
        # A relaxed upper lid covers the top of the iris, avoiding a fixed stare.
        orbit = _gauss(abs(x), .03588, .018) * _gauss(y, -.129, .022)
        upper = _gauss(z, .319, .010) * min(1, max(0, (z - .310) / .005))
        lower = _gauss(z, .303, .007) * min(1, max(0, (.310 - z) / .005))
        lid = .0016 if variant == "marshal" else .0012
        z += orbit * (-lid * upper + .00035 * lower)
        vertices.append(_position((x, y, z), variant, identity))
    batches = {}
    for face in source_faces:
        center = tuple(sum(source_vertices[i][axis] for i in face) / len(face)
                       for axis in range(3))
        key = _skin_material(center, variant)
        batches.setdefault(key, []).append(face)
    # One shared vertex block preserves smooth normals at lip/skin boundaries.
    start = len(mesh.vertices)
    mesh.add(vertices, (), "portrait_skin_" + variant, True)
    for key, faces in batches.items():
        mesh.faces.extend(tuple(start + i for i in face) for face in faces)
        mesh.face_material.extend([key] * len(faces))
        mesh.face_smooth.extend([True] * len(faces))
    for index, point in enumerate(vertices):
        bone = "Neck" if point[2] < 1.459 else "Head"
        mesh.weights.setdefault((bone, 1.0), []).append(start + index)
    return BVHTree.FromPolygons(vertices, source_faces, all_triangles=False)


def _spline(points, steps=5):
    points = [Vector(point) for point in points]
    result = []
    for index in range(len(points) - 1):
        a = points[max(0, index - 1)]
        b = points[index]
        c = points[index + 1]
        d = points[min(len(points) - 1, index + 2)]
        for step in range(steps):
            t = step / steps
            result.append(.5 * ((2 * b) + (-a + c) * t
                                 + (2 * a - 5 * b + 4 * c - d) * t * t
                                 + (-a + 3 * b - 3 * c + d) * t * t * t))
    result.append(points[-1])
    return result


def _lock(mesh, points, width, depth, key, sides=6, steps=4, taper=True):
    """Opaque flattened groom strand with tapered ends, not a hair-card shader."""
    path = _spline(points, steps)
    vertices, faces = [], []
    for index, point in enumerate(path):
        tangent = (path[min(len(path) - 1, index + 1)]
                   - path[max(0, index - 1)]).normalized()
        outward = Vector((point.x / .070, (point.y - .008) / .088,
                          (point.z - 1.610) / .108))
        outward -= tangent * outward.dot(tangent)
        if outward.length < .0001:
            outward = Vector((0, -1, 0))
        outward.normalize()
        across = outward.cross(tangent).normalized()
        t = index / (len(path) - 1)
        end_scale = (.18 + .82 * math.sin(math.pi * t) ** .36) if taper else 1
        for side in range(sides):
            phi = math.tau * side / sides
            vertices.append(tuple(point + across * (math.cos(phi) * width * end_scale)
                                  + outward * (math.sin(phi) * depth * end_scale)))
    for i in range(len(path) - 1):
        for j in range(sides):
            faces.append((i * sides + j, i * sides + (j + 1) % sides,
                          (i + 1) * sides + (j + 1) % sides, (i + 1) * sides + j))
    faces.extend((tuple(reversed(range(sides))),
                  tuple(range((len(path) - 1) * sides, len(path) * sides))))
    mesh.add(vertices, faces, key, True, "Head")


def _front_surface(surface, x, z, offset=.0005):
    hit, normal, _, _ = surface.ray_cast(Vector((x, -.35, z)), Vector((0, 1, 0)), .6)
    return (x, hit.y - offset, z) if hit is not None else (x, -.066, z)


def _ribbon(mesh, points, width, key, steps=2):
    """An opaque strand laid on a solid groom; outward faces need no alpha."""
    path = _spline(points, steps)
    vertices, faces = [], []
    for i, point in enumerate(path):
        tangent = (path[min(len(path) - 1, i + 1)] - path[max(0, i - 1)]).normalized()
        normal = Vector((point.x / .070, (point.y - .003) / .088,
                         (point.z - 1.607) / .104)).normalized()
        across = normal.cross(tangent).normalized()
        t = i / (len(path) - 1)
        taper = .12 + .88 * math.sin(math.pi * t) ** .4
        vertices.extend((tuple(point + across * width * taper),
                         tuple(point - across * width * taper)))
    for i in range(len(path) - 1):
        faces.append((2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2))
    mesh.add(vertices, faces, key, True, "Head")


def _eyes(mesh, variant, identity):
    for eye_index, center in enumerate(_EYE_CENTRES):
        # Anatomical sockets, globe and iris share the exact source landmarks.
        vertices, faces = [], []
        sides, rings, radius = 28, 14, .01336
        for row in range(rings + 1):
            latitude = -math.pi / 2 + math.pi * row / rings
            for col in range(sides):
                phi = math.tau * col / sides
                point = (center[0] + radius * math.cos(latitude) * math.cos(phi),
                         center[1] + radius * math.cos(latitude) * math.sin(phi),
                         center[2] + radius * math.sin(latitude))
                vertices.append(_position(point, variant, identity))
        for row in range(rings):
            for col in range(sides):
                a = row * sides + col
                b = row * sides + (col + 1) % sides
                faces.append((a, b, b + sides, a + sides))
        mesh.add(vertices, faces, "portrait_sclera", True, "Head")
        # Spherical, flush iris rings keep the silhouette inside the eyelids.
        radial = (.0, .00265, .00300, .00605, .00655, .00685)
        ring_keys = ("portrait_pupil", "portrait_pupil", "portrait_iris",
                     "portrait_iris", "portrait_limbus")
        iris_vertices = []
        for distance in radial:
            for col in range(64):
                angle = math.tau * col / 64
                xx = distance * math.cos(angle)
                zz = distance * math.sin(angle)
                yy = -math.sqrt(max(0, radius * radius - distance * distance)) - .00012
                iris_vertices.append(_position((center[0] + xx, center[1] + yy,
                                                center[2] + zz), variant, identity))
        iris_start = len(mesh.vertices)
        mesh.add(iris_vertices, (), "portrait_iris", True, "Head")
        for row, key in enumerate(ring_keys):
            ring_faces = []
            for col in range(64):
                ring_faces.append((row * 64 + col, (row + 1) * 64 + col,
                                   (row + 1) * 64 + (col + 1) % 64, row * 64 + (col + 1) % 64))
            # Reuse the same coordinates; ring boundaries are smooth and flush.
            mesh.faces.extend(tuple(iris_start + index for index in face) for face in ring_faces)
            mesh.face_material.extend([key] * len(ring_faces))
            mesh.face_smooth.extend([True] * len(ring_faces))
        # Tiny low-contrast fibres, contained within the brown iris.
        for col in range(20):
            angle = math.tau * col / 20 + eye_index * .17
            fibre = []
            for distance in (.0033, .0044, .0058):
                a = angle + .035 * math.sin(col * 2.4 + distance * 500)
                point = (center[0] + distance * math.cos(a),
                         center[1] - math.sqrt(radius * radius - distance * distance) - .00017,
                         center[2] + distance * math.sin(a))
                fibre.append(_position(point, variant, identity))
            fibre_vertices = []
            for point in fibre:
                fibre_vertices.extend(((point[0] - .000045, point[1], point[2]),
                                       (point[0] + .000045, point[1], point[2])))
            mesh.add(fibre_vertices, ((0, 1, 3, 2), (2, 3, 5, 4)),
                     "portrait_iris_fibre", True, "Head")
        glint = _position((center[0] - .0018, center[1] - .01313,
                           center[2] + .0020), variant, identity)
        mesh.ellipsoid(glint, (.00029, .00015, .00031), "portrait_glint", 8, 5, "Head")


def _brows(mesh, variant, surface):
    for side in (-1, 1):
        points = []
        for i in range(11):
            t = i / 10
            x = side * (.012 + .036 * t)
            z = 1.600 + .0048 * math.sin(math.pi * t) - .0026 * t
            if variant == "visitor":
                z += .0015
            if variant == "marshal":
                z -= .0009 * t
            points.append(_front_surface(surface, x, z, .0006))
        thickness = .0016 if variant == "visitor" else .0021
        _lock(mesh, points, thickness, .00022, "portrait_brow", 4, 1)
        for i in range(23):
            t = i / 22
            x = side * (.0125 + .0340 * t)
            z = 1.600 + .0048 * math.sin(math.pi * t) - .0026 * t
            if variant == "visitor":
                z += .0015
            height = thickness * (.9 + .30 * math.sin(i * 2.3))
            line = [_front_surface(surface, x + side * d, z + h, .00085)
                    for d, h in ((-.0004, -height), (.0001, 0), (.0008, height * .60))]
            _lock(mesh, line, .00011, .00007, "portrait_hair_soft", 4, 1)


def _hairline(phi, variant):
    front = max(0, math.cos(phi))
    line = -.48 + .84 * front ** .40
    if variant == "marshal":
        line += .11 * front + .10 * abs(math.sin(phi)) * front
    elif variant == "visitor":
        line += .025 * math.sin(phi * 1.5)
    else:
        line -= .035 * math.sin(phi * 2 + .4) * front
    line += .014 * math.sin(phi * 9 + .6) * front
    return line


def _scalp(phi, latitude, variant, lift=0):
    width = .069 if variant != "visitor" else .070
    rx, ry, rz = width + lift, .088 + lift, .104 + lift
    if variant == "marshal":
        rz -= .002
    return Vector((rx * math.cos(latitude) * math.sin(phi),
                   .003 - ry * math.cos(latitude) * math.cos(phi),
                   1.607 + rz * math.sin(latitude)))


def _cover_scalp(point, surface, clearance=.0012):
    """Keep the groom outside the actual CC0 cranium, including rear quarters."""
    point = Vector(point)
    if point.z < 1.605:
        return point
    center = Vector((0, .003, 1.607))
    direction = (point - center).normalized()
    hit, _, _, _ = surface.ray_cast(center + direction * .35, -direction, .40)
    if hit is not None and (hit - point).dot(direction) > -clearance:
        return hit + direction * clearance
    return point


def _hair(mesh, variant, surface):
    sides, rings = 56, 13
    vertices, faces = [], []
    for row in range(rings):
        t = row / rings
        for col in range(sides):
            phi = math.tau * col / sides
            low = _hairline(phi, variant)
            lat = low + (math.pi / 2 - low) * t
            vertices.append(tuple(_cover_scalp(_scalp(phi, lat, variant), surface)))
    pole = len(vertices)
    vertices.append(tuple(_cover_scalp(_scalp(0, math.pi / 2, variant), surface)))
    for row in range(rings - 1):
        for col in range(sides):
            faces.append((row * sides + col, row * sides + (col + 1) % sides,
                          (row + 1) * sides + (col + 1) % sides, (row + 1) * sides + col))
    for col in range(sides):
        faces.append(((rings - 1) * sides + col,
                      (rings - 1) * sides + (col + 1) % sides, pole))
    mesh.add(vertices, faces, "portrait_hair", True, "Head")
    # Swept short hairstyle / parted crown: broad, shallow locks lie on the cap.
    for i in range(121 if variant != "visitor" else 0):
        x = -.064 + .128 * i / 120
        direction = -1
        sweep = .036
        start = .36 + .25 * (abs(x) / .065) ** 4
        start += .015 * math.sin(i * 2.3)
        if variant == "marshal":
            start += .13
            sweep *= .42
        path = []
        for j in range(11):
            t = j / 10
            arc = start + (3.48 - start) * t
            lift = .00045 + (.00065 if variant == "marshal" else .0018) * math.sin(math.pi * t)
            lift *= 1 + .18 * math.sin(i * 1.7)
            xx = x + direction * sweep * math.sin(math.pi * t) * (1 - abs(x) / .080)
            xx += .0007 * math.sin(i * 2.7 + t * 7) * math.sin(math.pi * t)
            cross = math.sqrt(max(.02, 1 - (xx / (.069 + lift)) ** 2))
            path.append((xx, .003 - (.088 + lift) * cross * math.cos(arc),
                         1.607 + (.104 + lift) * cross * math.sin(arc)))
        key = "portrait_hair_fibre" if i % 7 == 2 else "portrait_hair_soft"
        if variant == "marshal" and i % 13 == 4:
            key = "portrait_hair_grey"
        width = .00025 * (1 + .20 * math.sin(i * 2.2))
        path = [_cover_scalp(p, surface, .0019) for p in path]
        _ribbon(mesh, path, width, key)
    # Short side/back grain follows the head instead of radial helmet seams.
    for i in range(85):
        phi = 1.15 + (math.tau - 2.30) * i / 84
        low = _hairline(phi, variant)
        path = [tuple(_scalp(phi + .09 * t, .86 * (1 - t) + low * t,
                              variant, .0008)) for t in (0, .25, .50, .75, 1)]
        key = "portrait_hair_soft" if i % 7 else "portrait_hair_fibre"
        _ribbon(mesh, [_cover_scalp(p, surface, .0019) for p in path], .00022, key)
    # Uneven fine roots soften the hairline without a shell-shaped fringe.
    for i in range(43):
        phi = -1.3 + 2.6 * i / 42
        low = _hairline(phi, variant)
        root = [tuple(_scalp(phi + .018 * t, low - .012 + .085 * t, variant, .00035))
                for t in (0, .33, .66, 1)]
        _ribbon(mesh, [_cover_scalp(p, surface, .0017) for p in root],
                .00015, "portrait_hair_soft", 1)
    if variant == "visitor":
        _female_crown(mesh, surface)
        _bob(mesh, surface)
    elif variant == "marshal":
        for side in (-1, 1):
            for i in range(9):
                phi = side * (1.18 + .045 * i)
                path = [tuple(_scalp(phi, lat, variant, .0010)) for lat in (.25, .10, -.06, -.25)]
                _lock(mesh, path, .00022, .00012, "portrait_hair_grey", 4, 1)


def _female_crown(mesh, surface):
    """Fan the crown away from a side part rather than laying vertical stripes."""
    for side in (-1, 1):
        for i in range(78):
            t = i / 77
            arc = .35 + 2.40 * t
            root = Vector((.012 / .071, -math.cos(arc) * .985, math.sin(arc) * .985)).normalized()
            phi = side * (.90 + 1.60 * t)
            latitude = .27 - .73 * t
            edge = Vector((math.cos(latitude) * math.sin(phi),
                           -math.cos(latitude) * math.cos(phi), math.sin(latitude)))
            path = []
            for j in range(9):
                s = j / 8
                direction = root.lerp(edge, s).normalized()
                lift = .00065 + .0003 * math.sin(math.pi * s)
                path.append((direction.x * (.070 + lift),
                             .003 + direction.y * (.088 + lift),
                             1.607 + direction.z * (.104 + lift)))
            key = "portrait_hair_fibre" if i % 7 == 3 else "portrait_hair_soft"
            _ribbon(mesh, [_cover_scalp(p, surface, .0019) for p in path], .00028, key)


def _bob(mesh, surface):
    """Collar-length layered bob, open at the face and tapered around the ears."""
    # Back and side locks overlap into a solid silhouette; no opacity cards.
    for i in range(43):
        phi = .84 + (math.tau - 1.68) * i / 42
        xx, yy = math.sin(phi), -math.cos(phi)
        side = abs(xx)
        end_z = 1.434 + .025 * side + .004 * math.sin(i * 1.7)
        path = [
            tuple(_scalp(phi - .08, .92, "visitor", .002)),
            tuple(_scalp(phi - .03, .47, "visitor", .003)),
            (xx * .074, .008 + yy * .084, 1.606),
            (xx * (.076 + .004 * math.sin(phi * 2)), .014 + yy * .081, 1.539),
            (xx * .070, .017 + yy * .071, end_z + .018),
            (xx * .061, .013 + yy * .063, end_z),
        ]
        key = "portrait_hair_light" if i % 9 == 0 else "portrait_hair_soft"
        path = [tuple(_cover_scalp(p, surface, .0022)) for p in path]
        _lock(mesh, path, .0070, .0025, key, 5, 2)
        if i % 2 == 0:
            _lock(mesh, [tuple(Vector(p) + Vector((xx * .0018, yy * .0018, .0002))) for p in path],
                  .00020, .00012, "portrait_hair_light", 4, 1)
    # Face-framing tresses curve outward from a natural off-centre part.
    for side in (-1, 1):
        for i in range(5):
            d = i * .0015
            path = [tuple(_scalp(side * (.42 + i * .055), 1.14 - i * .014, "visitor", .003)),
                    tuple(_scalp(side * (.76 + i * .025), .75 - i * .015, "visitor", .003)),
                    (side * (.061 + d), -.051, 1.620),
                    (side * (.068 + d * .3), -.037, 1.557),
                    (side * (.067 + d * .3), -.012, 1.492),
                    (side * (.056 + d * .2), .003, 1.469 + i * .001)]
            path = [tuple(_cover_scalp(p, surface, .0022)) for p in path]
            _lock(mesh, path, .0024, .0009, "portrait_hair_soft", 6, 2)
        # Small flattened gold hoops sit at the actual earlobes.
        center = Vector((side * .0705, -.010, 1.528))
        points = [tuple(center + Vector((.0042 * math.cos(math.tau * i / 28),
                                         0, .0060 * math.sin(math.tau * i / 28))))
                  for i in range(29)]
        _lock(mesh, points, .00065, .00065, "portrait_gold", 6, 1, False)


def build_head(mesh, variant):
    """Append one portrait (local/visitor/marshal); create no object or rig.

    Uses MeshBuffer.add/ellipsoid and its existing public storage lists for a
    shared, smooth anatomical surface with separate skin/lip material slots.
    All head/groom/jewellery vertices are Head weighted; lower neck is Neck.
    Requires only the single CC0 SOURCE_OBJECT_NAMES asset with its Multires
    data retained.  Additional PBR keys are installed in mesh.palette locally.
    """
    if variant not in _SKIN:
        raise ValueError("Expected Aurora head variant: local, visitor, or marshal")
    first_vertex = len(mesh.vertices)
    palette(mesh.palette)
    identity = str(getattr(mesh, "character_label", "")).lower()
    surface = _add_anatomy(mesh, variant, identity)
    _eyes(mesh, variant, identity)
    _brows(mesh, variant, surface)
    _hair(mesh, variant, surface)
    # Keep the scalp/eye landmarks and collar anchor while reducing the long,
    # exposed neck seen in the integrated full-body and cockpit captures.
    for index in range(first_vertex, len(mesh.vertices)):
        x, y, z = mesh.vertices[index]
        lower = max(0.0, min(1.0, (z - 1.385) / .065))
        upper = max(0.0, min(1.0, (1.715 - z) / .155))
        lower = lower * lower * (3 - 2 * lower)
        upper = upper * upper * (3 - 2 * upper)
        mesh.vertices[index] = (x, y, z - .022 * lower * upper)
