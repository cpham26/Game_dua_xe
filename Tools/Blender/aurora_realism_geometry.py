"""Refined environment geometry. The game and the original builders remain untouched."""
import math
import random

from mathutils import Vector

from aurora_geometry import MeshBuffer
from aurora_realism_materials import category


class RealBuffer(MeshBuffer):
    def __init__(self, palette, identity='', architectural=True):
        super().__init__(palette)
        self.identity = identity
        self.architectural = architectural
        self.rng = random.Random(identity)
        self.bodies = []
        self.windows = []
        self.roofs = []
        self.internal = False
        self.openings = 0
        self.tile_count = 0
        self.leaf_count = 0
        self.completed = False

    def add(self, vertices, faces, mat, smooth=False, bone=None):
        # Remove coincident reversed faces: Cycles already shades both sides.
        seen, unique, flags = set(), [], []
        for index, face in enumerate(faces):
            signature = tuple(sorted(face))
            if signature in seen:
                continue
            seen.add(signature)
            pts = [Vector(vertices[i]) for i in face]
            area = sum((pts[i] - pts[0]).cross(pts[i + 1] - pts[0]).length for i in range(1, len(pts) - 1))
            if area < 1e-10:
                continue
            unique.append(face)
            flags.append(smooth if isinstance(smooth, bool) else smooth[index])
            if not self.internal and mat in ('roof', 'roof_cedar') and len(face) == 4 and area > 2:
                normal = (pts[1] - pts[0]).cross(pts[2] - pts[0]).normalized()
                if .25 < normal.z < .995:
                    self.roofs.append(pts)
        super().add(vertices, unique, mat, flags, bone)

    def box(self, center, size, mat, bevel=0, bone=None):
        size = tuple(abs(v) for v in size)
        if min(size) < 1e-6:
            return
        kind = category(mat)
        if not self.internal:
            if kind == 'glass' and min(size[:2]) < .55 and size[2] > .38:
                self.windows.append((tuple(center), size))
            if self.architectural and mat == 'recess' and min(size[:2]) < .4 and max(size[:2]) > .5 and size[2] > .4:
                return
            if self.architectural and kind not in ('glass', 'leaf', 'water', 'ground') and size[0] > 3 and size[1] > 3 and size[2] > 2:
                self.bodies.append((tuple(center), size, mat))
                return
            # Old shop "shelves" were emissive stripes on the outside of the glazing.
            if mat == 'warm_glow' and size[0] > .6 and size[1] < .05 and size[2] < .2:
                return
        bevel = min(max(bevel * .65, .006), .025, min(size) * .15)
        super().box(center, size, mat, bevel, bone)

    def tube(self, start, end, radius, mat, end_radius=None, sides=10, bone=None, cap=True):
        if (Vector(end) - Vector(start)).length < 1e-6:
            return
        if not self.internal and mat in ('roof', 'roof_cedar') and radius < .06 and (Vector(end) - Vector(start)).length > 1:
            return
        sides = max(sides, 12 if radius > .06 else 8)
        super().tube(start, end, radius, mat, end_radius, sides, bone, cap)

    def ellipsoid(self, center, radius, mat, sides=16, rings=9, bone=None):
        kind = category(mat)
        if kind == 'leaf' and min(radius) > .07:
            self.leafy_cluster(center, radius)
            return
        if ('floral' in mat or 'blossom' in mat) and min(radius) > .03:
            self.flower(Vector(center), max(radius) * .85, mat)
            return
        super().ellipsoid(center, radius, mat, max(sides, 16), max(rings, 8), bone)

    def leaf(self, start, end, width, mat=None, roll=0):
        a, b = Vector(start), Vector(end)
        direction = b - a
        reference = Vector((0, 0, 1)) if abs(direction.normalized().z) < .9 else Vector((0, 1, 0))
        side = direction.cross(reference).normalized()
        side = side * math.cos(roll) + direction.normalized().cross(side) * math.sin(roll)
        middle = a.lerp(b, .48)
        ridge = middle + direction.cross(side).normalized() * width * .12
        vertices = [a, middle + side * width * .5, b, middle - side * width * .5, ridge]
        key = mat or self.rng.choice(('leaf_olive', 'leaf_green', 'leaf_green', 'leaf_sun'))
        super().add([tuple(p) for p in vertices], [(0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4)], key, True)
        self.leaf_count += 1

    def leafy_cluster(self, center, radius, density=160):
        c = Vector(center)
        rx, ry, rz = radius
        count = min(950, max(35, int(rx * ry * rz * density)))
        for _ in range(count):
            az = self.rng.uniform(0, math.tau)
            polar = self.rng.uniform(-1, 1)
            r = self.rng.random() ** .3
            q = math.sqrt(1 - polar * polar)
            p = c + Vector((rx * r * q * math.cos(az), ry * r * q * math.sin(az), rz * r * polar))
            length = self.rng.uniform(.09, .21)
            delta = Vector((self.rng.uniform(-1, 1), self.rng.uniform(-1, 1), self.rng.uniform(-.4, .7))).normalized() * length
            self.leaf(p, p + delta, length * .5, roll=self.rng.uniform(-1, 1))

    def flower(self, center, radius, mat='petal'):
        for i in range(5):
            a = math.tau * i / 5 + self.rng.random() * .2
            p = center + Vector((math.cos(a), math.sin(a), .25)) * radius
            self.leaf(center, p, radius * .62, mat, roll=.2)
        super().ellipsoid(center + Vector((0, 0, radius * .16)), (radius * .15,) * 3, 'yellow', 8, 4)

    def _wall(self, center, size, axis, sign, mat):
        u = 1 - axis
        mid, dimensions = list(center), list(size)
        plane = center[axis] + sign * size[axis] * .5
        mid[axis] = plane - sign * .11
        dimensions[axis] = .22
        low_u, high_u = center[u] - size[u] / 2, center[u] + size[u] / 2
        low_z, high_z = center[2] - size[2] / 2, center[2] + size[2] / 2
        holes = []
        for c, s in self.windows:
            if s[axis] > .55 or abs(c[axis] - plane) > .7:
                continue
            if c[u] + s[u] / 2 < low_u or c[u] - s[u] / 2 > high_u:
                continue
            if c[2] + s[2] / 2 < low_z or c[2] - s[2] / 2 > high_z:
                continue
            holes.append((max(low_u, c[u] - s[u] * .5 + .012), min(high_u, c[u] + s[u] * .5 - .012),
                          max(low_z, c[2] - s[2] * .5 + .012), min(high_z, c[2] + s[2] * .5 - .012)))
        us = sorted(set([low_u, high_u] + [v for h in holes for v in h[:2]]))
        zs = sorted(set([low_z, high_z] + [v for h in holes for v in h[2:]]))
        for a, b in zip(us, us[1:]):
            for z0, z1 in zip(zs, zs[1:]):
                cu, cz = (a + b) / 2, (z0 + z1) / 2
                if b - a < .0001 or z1 - z0 < .0001 or any(h[0] < cu < h[1] and h[2] < cz < h[3] for h in holes):
                    continue
                p, d = list(mid), list(dimensions)
                p[u], p[2], d[u], d[2] = cu, cz, b - a, z1 - z0
                self.box(p, d, mat)
        self.openings += len(holes)

    def _room(self, c, s, index):
        axis = 0 if s[0] < s[1] else 1
        u = 1 - axis
        sign = -1 if c[axis] < 0 else 1
        if s[u] < .7 or s[2] < .7 or s[u] > 30:
            return
        p, d = list(c), list(s)
        p[axis] -= sign * .95
        d[axis] = .06
        self.box(p, d, 'room')
        # Folded linen curtains set behind the glass, with gaps into the room.
        if c[2] > 3.3:
            for side in (-1, 1):
                for k in range(6):
                    curtain, cd = list(c), [.035, .035, s[2] * .91]
                    curtain[u] += side * s[u] * (.32 + k * .025)
                    curtain[axis] -= sign * (.22 + .025 * math.sin(k * 2.4))
                    cd[u] = s[u] * .026
                    self.box(curtain, cd, 'linen')
        else:
            # Shop display shelves, physical books / jars, no glowing paint strips.
            for row in range(2):
                shelf, sd = list(c), list(s)
                shelf[axis] -= sign * .45
                shelf[2] = c[2] - s[2] * .35 + row * s[2] * .36
                sd[axis], sd[2], sd[u] = .33, .035, s[u] * .87
                self.box(shelf, sd, 'wood')
                for k in range(min(14, max(3, int(s[u] * 4)))):
                    q, qd = list(shelf), [.06, .06, .12 + .12 * self.rng.random()]
                    q[u] = c[u] + s[u] * (.78 * (k / max(1, min(14, max(3, int(s[u] * 4)))) - .39))
                    q[2] += qd[2] * .5 + .025
                    qd[u], qd[axis] = .07, .10
                    self.box(q, qd, 'book_blue' if (k + index) % 3 else 'book_red')

    def _tiles(self, pts):
        p0, p1, p2, p3 = pts
        # Rows follow roof fall, columns run horizontally along the ridge.
        if abs((p1 - p0).z) > abs((p3 - p0).z):
            p0, p1, p2, p3 = p1, p2, p3, p0
        normal = (p1 - p0).cross(p3 - p0).normalized()
        if normal.z < 0:
            normal = -normal
        cols = max(1, min(140, math.ceil((p1 - p0).length / .25)))
        rows = max(1, min(65, math.ceil((p3 - p0).length / .43)))

        def point(u, v):
            return p0.lerp(p1, u).lerp(p3.lerp(p2, u), v)

        for j in range(rows):
            for i in range(cols):
                vertices = []
                for v in (j / rows, min(1, (j + 1.10) / rows)):
                    for k in range(5):
                        u = (i + .02 + .96 * k / 4) / cols
                        lift = .018 + .036 * math.sin(math.pi * k / 4) + .009 * (1 - (j % 2))
                        vertices.append(tuple(point(u, v) + normal * lift))
                faces = [(k, k + 1, k + 6, k + 5) for k in range(4)]
                super().add(vertices, faces, self.rng.choice(('clay_mid', 'clay_mid', 'clay_dark', 'clay_light')), True)
                self.tile_count += 1

    def complete(self):
        if self.completed:
            return
        self.completed = True
        self.internal = True
        for c, s, mat in self.bodies:
            for axis in (0, 1):
                for sign in (-1, 1):
                    self._wall(c, s, axis, sign, mat)
            for sign in (-1, 1):
                p = (c[0], c[1], c[2] + sign * (s[2] / 2 - .08))
                self.box(p, (s[0], s[1], .16), mat)
        if self.architectural:
            for i, (c, s) in enumerate(self.windows):
                self._room(c, s, i)
        for patch in self.roofs:
            self._tiles(patch)
        if self.architectural and self.bodies:
            # Weatherproof drainage on the rear elevation; joints and wall clips.
            c, s, _ = max(self.bodies, key=lambda body: body[0][2] + body[1][2] * .5)
            height = c[2] + s[2] * .5
            if 4 < height < 35 and s[0] < 55:
                for sign in (-1, 1):
                    x, y = c[0] + sign * (s[0] * .5 - .16), c[1] + s[1] * .5 + .07
                    self.tube((x, y, .16), (x, y, height - .12), .041, 'hardware', sides=12)
                    for j in range(max(2, int(height / 1.8))):
                        z = .6 + j * 1.8
                        self.box((x, y, z), (.10, .11, .025), 'dark')
        self.internal = False

    def finish(self, name, collection):
        self.complete()
        obj = super().finish(name, collection)
        if 'pine_spray' in self.face_material:
            material_index = next(i for i, mat in enumerate(obj.data.materials) if mat == self.palette['pine_spray'])
            uv = obj.data.uv_layers.active
            for polygon in obj.data.polygons:
                if polygon.material_index != material_index:
                    continue
                for loop, value in zip(polygon.loop_indices, ((0, 0), (1, 0), (1, 1), (0, 1))):
                    uv.uv[loop].vector = value
        obj['real_openings'] = self.openings
        obj['individual_roof_tiles'] = self.tile_count
        obj['individual_leaves'] = self.leaf_count
        obj['approval_only'] = True
        return obj


def palm(mesh, variant=0):
    rng = mesh.rng
    h = 6.1 + variant * .75
    path = [Vector((.65 * (i / 36) ** 1.8, -.3 * (i / 36) ** 2, h * i / 36)) for i in range(37)]
    for i, (a, b) in enumerate(zip(path, path[1:])):
        r = .225 - i * .0033
        mesh.tube(a, b, r, 'coconut_trunk', r - .0033, 16, cap=i == 0)
        scar = a.lerp(b, .32)
        mesh.tube(scar, scar.lerp(b, .07), r * 1.024, 'bark_light', r * 1.02, 16, cap=False)
    crown = path[-1]
    for i in range(23):
        angle = math.tau * i / 23 + rng.uniform(-.17, .17)
        direction = Vector((math.cos(angle), math.sin(angle), 0))
        side = Vector((-direction.y, direction.x, 0))
        reach, lift, droop = rng.uniform(2.1, 3.25), rng.uniform(.6, 1.5), rng.uniform(.8, 1.9)
        if i > 17:
            reach, lift, droop = reach * .55, 2.2, .55

        def frond(t):
            return crown + direction * reach * t + Vector((0, 0, lift * math.sin(t * math.pi * .8) - droop * t * t))

        for j in range(15):
            mesh.tube(frond(j / 15), frond((j + 1) / 15), .022 * (1 - j / 16), 'palm_young', .02 * (1 - j / 16), 6, cap=False)
        for j in range(1, 39):
            t = j / 40
            p = frond(t)
            length = (.1 + .68 * math.sin(math.pi * t ** .8)) * rng.uniform(.85, 1.1)
            for sign in (-1, 1):
                end = p + side * length * sign + direction * (.12 + .21 * t) - Vector((0, 0, .12 + t * .19))
                mesh.leaf(p, end, .055 + .016 * rng.random(), roll=rng.uniform(-.3, .3))
    for i in range(7):
        a = i * 2.4
        MeshBuffer.ellipsoid(mesh, crown + Vector((.19 * math.cos(a), .19 * math.sin(a), -.26 - .05 * (i % 3))), (.13, .14, .18), 'leaf_olive', 14, 8)


def pine(mesh, variant=0):
    rng = mesh.rng
    h = 7.7 + variant * .9
    path = [Vector((.13 * math.sin(i / 14), .06 * math.sin(i / 8), h * i / 26)) for i in range(27)]
    for i, (a, b) in enumerate(zip(path, path[1:])):
        mesh.tube(a, b, .23 * (1 - i / 29), 'pine_trunk', .23 * (1 - (i + 1) / 29), 16)
    for tier in range(8):
        z = 2.65 + tier * .58 + rng.uniform(-.15, .15)
        for branch in range(6 if tier < 6 else 4):
            angle = branch * 2.399 + tier * 1.7 + rng.uniform(-.2, .2)
            radial = Vector((math.cos(angle), math.sin(angle), 0))
            reach = 2.12 * math.sqrt(max(.12, 1 - ((z / h - .59) / .43) ** 2)) * rng.uniform(.8, 1.2)
            a = Vector((.08, 0, z))
            b = a + radial * reach * .5 + Vector((0, 0, -.12))
            c = a + radial * reach + Vector((0, 0, .25))
            mesh.tube(a, b, .055 * (1 - tier * .06), 'pine_trunk', .022, 10)
            mesh.tube(b, c, .022, 'pine_trunk', .007, 8)
            for twig in range(14):
                t = .22 + twig * .055
                p = a.lerp(c, t)
                side = Vector((-radial.y, radial.x, 0)) * (-1 if twig % 2 else 1)
                q = p + side * rng.uniform(.25, .50) + radial * .25 + Vector((0, 0, rng.uniform(.04, .2)))
                mesh.tube(p, q, .009, 'bark', .002, 6)
                # Intersecting curved needle sprays use an alpha-tested atlas.
                # The silhouette contains individual needles while avoiding a
                # separate four-triangle mesh for every needle on 1,600 trees.
                pine_spray(mesh, p, q + radial * .20, .42)
    for ring in range(6):
        for shoot in range(4):
            angle = shoot * math.tau / 4 + ring * 1.3
            a = Vector((.08, 0, h - .9 + ring * .13))
            b = a + Vector((math.cos(angle), math.sin(angle), .6)) * (.36 - ring * .045)
            mesh.tube(a, b, .008, 'pine_trunk', .002, 6)
            pine_spray(mesh, a, b, .25)


def pine_spray(mesh, start, end, width):
    a, b = Vector(start), Vector(end)
    direction = (b - a).normalized()
    tangent = direction.cross(Vector((0, 0, 1))).normalized()
    bitangent = direction.cross(tangent).normalized()
    for rotation in range(3):
        theta = rotation * math.pi / 3
        side = (tangent * math.cos(theta) + bitangent * math.sin(theta)) * width * .5
        vertices = [a - side, a + side, b + side, b - side]
        mesh.add([tuple(p) for p in vertices], [(0, 1, 2, 3)], 'pine_spray', True)


def bench(mesh):
    """Teak slats on bent steel side frames, with individual recessed fasteners."""
    for x in (-.72, .72):
        for y in (-.24, .25):
            mesh.box((x, y, .016), (.13, .17, .032), 'dark', .009)
            mesh.tube((x, y, .035), (x, y * .8, .45), .029, 'dark', sides=16)
            for dy in (-.05, .05):
                mesh.tube((x, y + dy, .031), (x, y + dy, .041), .008, 'hardware', sides=6)
        mesh.tube((x, -.25, .447), (x, .31, .447), .028, 'dark', sides=16)
        mesh.tube((x, .25, .44), (x, .37, .94), .028, 'dark', sides=16)
        for a, b in [((x, -.18, .45), (x, -.18, .69)), ((x, -.18, .69), (x, .30, .69)), ((x, .30, .69), (x, .33, .78))]:
            mesh.tube(a, b, .022, 'dark', sides=16)
    for j in range(5):
        y = -.22 + j * .1
        mesh.box((0, y, .491), (1.95, .087, .042), 'wood', .012)
        for x in (-.72, .72):
            mesh.tube((x, y, .513), (x, y, .516), .006, 'hardware', sides=8)
    for j in range(4):
        y, z = .30 + j * .023, .615 + j * .085
        mesh.box((0, y, z), (1.95, .038, .071), 'wood', .009)
        for x in (-.72, .72):
            mesh.tube((x, y - .021, z), (x, y - .024, z), .006, 'hardware', sides=8)


def shade_tree(mesh):
    rng = mesh.rng
    for i in range(12):
        a = Vector((.05 * math.sin(i), .03 * math.cos(i), i * .29))
        b = Vector((.05 * math.sin(i + 1), .03 * math.cos(i + 1), (i + 1) * .29))
        mesh.tube(a, b, .48 - i * .022, 'bark', .48 - (i + 1) * .022, 16)
    for branch in range(10):
        angle = branch * 2.399
        radial = Vector((math.cos(angle), math.sin(angle), 0))
        start = Vector((0, 0, 2.0 + branch * .12))
        mid = radial * rng.uniform(1.1, 1.5) + Vector((0, 0, 4.4 + rng.random()))
        tip = radial * rng.uniform(2.5, 3.6) + Vector((0, 0, 5.6 + rng.random() * .65))
        mesh.tube(start, mid, .19, 'bark', .095, 12)
        mesh.tube(mid, tip, .095, 'bark', .025, 10)
        for j in range(6):
            a = mid.lerp(tip, j / 6)
            side = Vector((-radial.y, radial.x, 0)) * (-1 if j % 2 else 1)
            end = a + radial * .4 + side * rng.uniform(.4, 1.1) + Vector((0, 0, .6))
            mesh.tube(a, end, .035, 'bark', .006, 8)
            mesh.leafy_cluster(end, (.78, .73, .40), density=950)
    for j in range(7):
        a = j * math.tau / 7
        mesh.tube((0, 0, .35), (.8 * math.cos(a), .8 * math.sin(a), .03), .17, 'bark', .035, 10)
