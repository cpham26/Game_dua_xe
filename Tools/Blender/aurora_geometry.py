"""Indexed meshes and reusable material palette for the Aurora asset kit."""

import math

import bpy
from mathutils import Vector


MATERIALS = {}


def material(name, hex_color, roughness=.66, metallic=0, emission=0):
    if name in MATERIALS:
        return MATERIALS[name]
    srgb = [int(hex_color[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    rgb = [c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4 for c in srgb]
    color = (*rgb, 1)
    result = bpy.data.materials.new(name)
    result.diffuse_color = color
    result.use_nodes = True
    principled = result.node_tree.nodes.get("Principled BSDF")
    principled.inputs["Base Color"].default_value = color
    principled.inputs["Roughness"].default_value = roughness
    principled.inputs["Metallic"].default_value = metallic
    principled.inputs["Emission Color"].default_value = color
    principled.inputs["Emission Strength"].default_value = emission
    MATERIALS[name] = result
    return result


def build_palette():
    entries = {
        "limestone": ("Vôi màu cát", "DCC6A4"),
        "warm_white": ("Sơn trắng ngà", "F3E4CC"),
        "plaster_teal": ("Vữa xanh vịnh", "528D87"),
        "plaster_peach": ("Vữa cam nhạt", "D08168"),
        "cement": ("Bê tông xám ấm", "A49F94"),
        "sandstone": ("Đá ốp vàng", "B49A79"),
        "roof": ("Ngói đất nung", "9B4F3E"),
        "wood": ("Gỗ dầu", "9C6544"),
        "dark": ("Thép sơn than", "243839", .46, .35),
        "hardware": ("Thép kẽm", "728988", .39, .52),
        "recess": ("Hốc cửa", "172C32"),
        "glass": ("Kính xanh vịnh", "4D777E", .23, .27),
        "glass_light": ("Kính phản chiếu trời", "7D9F9D", .25, .27),
        "glass_dark": ("Kính trong bóng râm", "294D5A", .23, .24),
        "fabric_teal": ("Vải bạt xanh", "207E78"),
        "fabric_coral": ("Vải bạt cam", "C45D47"),
        "white": ("Vạch và chữ trắng", "F8EBDD", .53),
        "yellow": ("Sơn vạch vàng", "EBC663", .55),
        "red": ("Sơn đỏ tín hiệu", "BC453F", .48),
        "reflect_red": ("Kính đèn đỏ", "E84F42", .25, .15, .40),
        "reflect_amber": ("Kính đèn vàng", "F5B456", .25, .15, .35),
        "reflect_green": ("Kính đèn xanh", "3FA685", .25, .15, .32),
        "lamp": ("Kính đèn trắng", "F7DCA0", .23, .03, .65),
        "bark": ("Vỏ cây nâu", "785D42"),
        "bark_light": ("Sẹo vòng trên vỏ", "A18159"),
        "pine_dark": ("Lá thông xanh sẫm", "2F594E"),
        "pine_light": ("Lá thông xanh sáng", "547866"),
        "palm_dark": ("Lá cọ xanh sẫm", "2A6556"),
        "palm_light": ("Lá cọ xanh sáng", "588A65"),
        "palm_young": ("Lá cọ non", "7C9B66"),
        "asphalt": ("Nhựa đường", "424C4D"),
        "pavement": ("Gạch vỉa hè", "B7B4A8"),
        "pavement_alt": ("Gạch vỉa hè sáng", "C7C1AF"),
        "grass": ("Đất cỏ", "81956D"),
        "dirt": ("Đất đèo", "A67557"),
        "dirt_edge": ("Đất đèo khô", "BC8F6A"),
        "water": ("Nước vịnh", "4A9293", .26, .08),
        "water_highlight": ("Sóng ven bờ", "75A9A3", .31),
        "skin_bronze": ("Da nâu ấm", "B27C63", .61),
        "skin_warm": ("Da sáng ấm", "CF9F88", .61),
        "skin_deep": ("Da rám nắng", "996750", .61),
        "skin_shadow": ("Da vùng má", "AA715E", .66),
        "hair": ("Tóc đen nâu", "282628", .72),
        "hair_brown": ("Tóc nâu", "4B3430", .72),
        "iris": ("Mắt nâu", "42312C", .39),
        "eye_white": ("Lòng trắng", "E8D9CB", .49),
        "mouth": ("Môi", "8F544D", .69),
        "denim": ("Vải denim xanh", "486579", .87),
        "denim_dark": ("Vải denim đậm", "344F61", .85),
        "polo": ("Vải polo xanh", "467F76", .86),
        "jacket": ("Vải khoác hồng đất", "BC7977", .85),
        "uniform": ("Vải đồng phục than", "394846", .85),
        "cotton": ("Vải cotton kem", "DFD0B5", .85),
        "hi_vis": ("Áo phản quang vàng chanh", "D7C844", .69),
        "reflective": ("Băng phản quang bạc", "C7D6CD", .38, .22),
        "sneaker": ("Da giày nâu xám", "716B62", .75),
        "sole": ("Cao su đế giày", "BDAD94", .86),
        "gold_trim": ("Đồng ánh vàng", "C69551", .35, .60),
        "studio": ("Sàn studio xám lam", "84999B", .82),
        "plinth": ("Bục studio sáng", "C9C0AE", .76),
    }
    return {key: material(*properties) for key, properties in entries.items()}


class MeshBuffer:
    def __init__(self, palette):
        self.palette = palette
        self.vertices = []
        self.faces = []
        self.face_material = []
        self.face_smooth = []
        self.weights = {}

    def add(self, vertices, faces, mat, smooth=False, bone=None):
        offset = len(self.vertices)
        self.vertices.extend(vertices)
        self.faces.extend(tuple(index + offset for index in face) for face in faces)
        self.face_material.extend([mat] * len(faces))
        self.face_smooth.extend([smooth] * len(faces) if isinstance(smooth, bool) else smooth)
        if bone is not None:
            self.weights.setdefault((bone, 1.0), []).extend(range(offset, len(self.vertices)))

    def box(self, center, size, mat, bevel=0, bone=None):
        x, y, z = center
        a, b, c = [value / 2 for value in size]
        radius = min(bevel, .49 * min(a, b, c))
        if radius <= 0:
            verts = [(x + sx * a, y + sy * b, z + sz * c)
                     for sz in (-1, 1) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            faces = [(3, 2, 1, 0), (4, 5, 6, 7)]
            faces.extend((i, (i + 1) % 4, (i + 1) % 4 + 4, i + 4) for i in range(4))
            self.add(verts, faces, mat, bone=bone)
            return
        verts = []
        for zz, inset, corner in ((-c, radius * .60, radius * .30), (-c + radius, 0, radius),
                                   (c - radius, 0, radius), (c, radius * .60, radius * .30)):
            u, v = a - inset, b - inset
            outline = [(-u + corner, -v), (u - corner, -v), (u, -v + corner), (u, v - corner),
                       (u - corner, v), (-u + corner, v), (-u, v - corner), (-u, -v + corner)]
            verts.extend((x + xx, y + yy, z + zz) for xx, yy in outline)
        faces = [tuple(reversed(range(8))), tuple(range(24, 32))]
        faces.extend((base + i, base + (i + 1) % 8, base + (i + 1) % 8 + 8, base + i + 8)
                     for base in (0, 8, 16) for i in range(8))
        self.add(verts, faces, mat, bone=bone)

    def tube(self, start, end, radius, mat, end_radius=None, sides=10, bone=None, cap=True):
        end_radius = radius if end_radius is None else end_radius
        a, b = Vector(start), Vector(end)
        direction = (b - a).normalized()
        reference = Vector((0, 0, 1)) if abs(direction.z) < .92 else Vector((0, 1, 0))
        tangent = direction.cross(reference).normalized()
        bitangent = direction.cross(tangent)
        angles = [math.tau * i / sides for i in range(sides)]
        dirs = [tangent * math.cos(phi) + bitangent * math.sin(phi) for phi in angles]
        verts = [tuple(point + ray * r) for point, r in ((a, radius), (b, end_radius)) for ray in dirs]
        faces = [(i, (i + 1) % sides, (i + 1) % sides + sides, i + sides) for i in range(sides)]
        if cap:
            faces.extend((tuple(reversed(range(sides))), tuple(range(sides, 2 * sides))))
        self.add(verts, faces, mat, [True] * sides + ([False, False] if cap else []), bone)

    def loft(self, rings, mat, sides=14, bone=None, skin=None):
        """Build smooth oval sections from ordered (x, y, z, radius_x, radius_y) rings."""
        verts = []
        for x, y, z, rx, ry in rings:
            verts.extend((x + rx * math.cos(math.tau * i / sides), y + ry * math.sin(math.tau * i / sides), z)
                         for i in range(sides))
        last = (len(rings) - 1) * sides
        faces = [tuple(reversed(range(sides))), tuple(range(last, last + sides))]
        faces.extend((base + i, base + (i + 1) % sides, base + (i + 1) % sides + sides, base + i + sides)
                     for base in range(0, last, sides) for i in range(sides))
        offset = len(self.vertices)
        self.add(verts, faces, mat, [False, False] + [True] * (len(faces) - 2), bone)
        if skin is not None:
            for index, influences in enumerate(skin):
                for joint, weight in influences.items():
                    first = offset + index * sides
                    self.weights.setdefault((joint, weight), []).extend(range(first, first + sides))

    def ellipsoid(self, center, radius, mat, sides=16, rings=9, bone=None):
        x, y, z = center
        rx, ry, rz = radius
        sections = []
        for index in range(1, rings):
            theta = -math.pi / 2 + math.pi * index / rings
            sections.append((x, y, z + rz * math.sin(theta), rx * math.cos(theta), ry * math.cos(theta)))
        verts = [(x, y, z - rz)]
        verts.extend((cx + a * math.cos(math.tau * i / sides), cy + b * math.sin(math.tau * i / sides), zz)
                     for cx, cy, zz, a, b in sections for i in range(sides))
        verts.append((x, y, z + rz))
        top = len(verts) - 1
        last = top - sides
        faces = [(0, 1 + (i + 1) % sides, 1 + i) for i in range(sides)]
        faces.extend((base + i, base + (i + 1) % sides, base + (i + 1) % sides + sides, base + i + sides)
                     for base in range(1, last, sides) for i in range(sides))
        faces.extend((last + i, last + (i + 1) % sides, top) for i in range(sides))
        self.add(verts, faces, mat, True, bone)

    def polygon(self, vertices, mat, bone=None, two_sided=False):
        face = tuple(range(len(vertices)))
        self.add(vertices, [face, tuple(reversed(face))] if two_sided else [face], mat, bone=bone)

    def text(self, label, position, size, mat, bone=None, typeface=None):
        font = bpy.data.curves.new(label, "FONT")
        if typeface is not None:
            font.font = typeface
        font.body = label
        font.size = size
        font.align_x = "CENTER"
        obj = bpy.data.objects.new(label, font)
        bpy.context.scene.collection.objects.link(obj)
        obj.location = position
        obj.rotation_euler.x = math.pi / 2
        graph = bpy.context.evaluated_depsgraph_get()
        graph.update()
        evaluated = obj.evaluated_get(graph)
        mesh = evaluated.to_mesh()
        if mesh is not None:
            self.add([tuple(evaluated.matrix_world @ vertex.co) for vertex in mesh.vertices],
                     [tuple(face.vertices) for face in mesh.polygons], mat, bone=bone)
        evaluated.to_mesh_clear()
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.curves.remove(font)

    def finish(self, name, collection):
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(self.vertices, [], self.faces)
        mesh.update()
        material_indices = {key: i for i, key in enumerate(dict.fromkeys(self.face_material))}
        for key in material_indices:
            mesh.materials.append(self.palette[key])
        uv = mesh.uv_layers.new(name="UVMap")
        for face, key, smooth in zip(mesh.polygons, self.face_material, self.face_smooth):
            face.material_index = material_indices[key]
            face.use_smooth = smooth
            skip = max(range(3), key=lambda axis: abs(face.normal[axis]))
            axes = [axis for axis in range(3) if axis != skip]
            for loop_index in face.loop_indices:
                point = mesh.vertices[mesh.loops[loop_index].vertex_index].co
                uv.uv[loop_index].vector = (point[axes[0]], point[axes[1]])
        result = bpy.data.objects.new(name, mesh)
        collection.objects.link(result)
        for (bone, weight), vertices in self.weights.items():
            group = result.vertex_groups.get(bone)
            if group is None:
                group = result.vertex_groups.new(name=bone)
            group.add(vertices, weight, "REPLACE")
        return result
