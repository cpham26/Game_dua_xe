"""Road furniture, planting, and race equipment for the Aurora kit."""

import math

from mathutils import Vector


def streetlamp(mesh):
    mesh.box((0, 0, .078), (.49, .49, .156), "cement", .035)
    mesh.tube((0, 0, .13), (0, 0, .47), .126, "dark", .105, 12)
    mesh.tube((0, 0, .45), (0, 0, 5.40), .076, "dark", .050, 12)
    curve = [(0, 0, 5.36), (0, -.044, 5.74), (0, -.25, 6.04),
             (0, -.58, 6.16), (0, -1.09, 6.20)]
    for a, b in zip(curve, curve[1:]):
        mesh.tube(a, b, .052, "dark", sides=10)
    mesh.box((0, -1.23, 6.19), (.48, .84, .15), "dark", .056)
    mesh.box((0, -1.30, 6.109), (.30, .53, .035), "lamp", .01)
    mesh.box((0, -.077, .50), (.17, .030, .23), "hardware", .012)
    for x in (-.16, .16):
        for y in (-.16, .16):
            mesh.tube((x, y, .144), (x, y, .186), .028, "hardware", sides=6)


def traffic_signal(mesh):
    mesh.box((0, 0, .064), (.65, .65, .128), "cement", .035)
    mesh.tube((0, 0, .07), (0, 0, 5.63), .12, "dark", .082, 12)
    mast = [(0, 0, 5.38), (.31, 0, 5.62), (1.23, 0, 5.70), (3.63, 0, 5.70)]
    for a, b in zip(mast, mast[1:]):
        mesh.tube(a, b, .071, "dark", sides=10)
    for x, low, factor in ((3.16, 4.63, 1.0), (.13, 2.67, .78)):
        height = 1.16 * factor
        mesh.box((x, -.085, low + height / 2), (.47 * factor, .37, height), "dark", .057)
        mesh.box((x, -.274, low + height / 2), (.41 * factor, .05, height - .06), "recess", .021)
        for i, key in enumerate(("reflect_green", "reflect_amber", "reflect_red")):
            z = low + factor * (.217 + i * .36)
            mesh.tube((x, -.268, z), (x, -.394, z), .148 * factor, "dark", sides=14)
            mesh.tube((x, -.393, z), (x, -.417, z), .106 * factor, key, sides=14)
            mesh.box((x, -.427, z + .126 * factor), (.28 * factor, .24, .056), "dark", .019)
    mesh.box((0, -.104, 1.08), (.215, .107, .53), "hardware", .03)


def bench(mesh):
    for x in (-.71, .71):
        mesh.box((x, -.25, .065), (.21, .21, .13), "dark", .033)
        mesh.box((x, .27, .065), (.21, .21, .13), "dark", .033)
        mesh.tube((x, -.25, .095), (x, -.23, .47), .043, "dark", sides=8)
        mesh.tube((x, .27, .095), (x, .32, .88), .044, "dark", sides=8)
        mesh.box((x, .00, .43), (.093, .62, .075), "dark", .016)
    for i in range(5):
        mesh.box((0, -.243 + .112 * i, .501), (1.91, .100, .050), "wood", .014)
    for i in range(3):
        mesh.box((0, .263 + i * .013, .632 + i * .105), (1.91, .060, .085), "wood", .014)
    for x in (-.73, .73):
        mesh.tube((x, -.22, .59), (x, -.22, .63), .030, "dark", sides=8)
        mesh.tube((x, -.22, .631), (x, .237, .631), .030, "dark", sides=8)


def bus_shelter(mesh):
    for x in (-1.93, 1.93):
        for y in (-.62, .62):
            mesh.box((x, y, .040), (.24, .24, .080), "cement", .021)
            mesh.box((x, y, 1.33), (.103, .103, 2.57), "dark", .018)
        mesh.box((x, -.01, 2.64), (.15, 1.60, .12), "dark", .025)
    mesh.box((0, -.015, 2.75), (4.20, 1.73, .16), "plaster_teal", .055)
    mesh.box((0, -.899, 2.785), (4.18, .088, .18), "dark", .022)
    mesh.text("BEN XE BUYT", (0, -.952, 2.727), .135, "white")
    for x in (-1.28, 0, 1.28):
        mesh.box((x, .62, 1.51), (1.19, .049, 1.53), "glass_light", .016)
        for side in (-1, 1):
            mesh.box((x + side * .605, .61, 1.52), (.040, .082, 1.65), "dark")
        mesh.box((x, .579, 1.51), (1.20, .016, .042), "white")
    for x in (-1.08, .20):
        mesh.box((x, .24, .252), (.105, .48, .474), "dark", .021)
    for i in (0, 1, 2, 3):
        mesh.box((-.44, .045 + i * .11, .517), (1.91, .095, .064), "wood", .016)
    mesh.box((1.19, .52, 1.62), (.86, .11, 1.1), "dark", .035)
    mesh.box((1.19, .454, 1.62), (.72, .018, .96), "warm_white", .012)
    mesh.text("AURORA", (1.19, .438, 1.950), .097, "dark")
    for k, z in enumerate((1.82, 1.67, 1.52, 1.39)):
        mesh.box((1.18, .435, z), (.49 - .04 * k, .013, .037), "fabric_teal" if k % 2 == 0 else "fabric_coral")
        mesh.box((.99 + .035 * k, .425, z), (.04, .012, .075), "warm_white", .006)
    mesh.box((0, -.024, 2.656), (3.29, .092, .034), "lamp", .009)


def street_bin(mesh):
    mesh.tube((0, 0, 0), (0, 0, .12), .26, "dark", .23, 14)
    mesh.tube((0, 0, .095), (0, 0, .785), .226, "recess", .243, 16)
    for i in range(16):
        angle = i * math.tau / 16
        xy = (math.cos(angle), math.sin(angle))
        mesh.tube((.224 * xy[0], .224 * xy[1], .148), (.25 * xy[0], .25 * xy[1], .784),
                  .026, "wood", .022, 6)
    mesh.tube((0, 0, .772), (0, 0, .856), .285, "dark", .264, 16)
    mesh.box((0, 0, .878), (.30, .13, .036), "recess", .013)
    mesh.box((0, -.260, .638), (.21, .035, .13), "plaster_teal", .014)
    mesh.text("BIN", (0, -.287, .601), .08, "white")


def bollard(mesh):
    mesh.tube((0, 0, 0), (0, 0, .075), .15, "cement", .131, 12)
    mesh.tube((0, 0, .068), (0, 0, .702), .092, "dark", .074, 12)
    mesh.tube((0, 0, .566), (0, 0, .636), .080, "yellow", .079, 12)
    mesh.ellipsoid((0, 0, .702), (.075, .075, .052), "dark", 12, 5)


def palm(mesh):
    path = [Vector((-.17 * u * u + .44 * u, -.43 * u * u, 5.9 * u)) for u in [i / 17 for i in range(18)]]
    for i, (a, b) in enumerate(zip(path, path[1:])):
        radius = .209 - .105 * i / 17
        mesh.tube(a, b, radius, "bark", radius - .006, sides=11, cap=i == 0)
        z = a.lerp(b, .14 + .10 * (i % 3))
        mesh.tube(z, z.lerp(b, .089), radius * 1.034, "bark_light", radius * 1.02, sides=11, cap=False)
    crown = path[-1]
    mesh.ellipsoid(tuple(crown + Vector((0, 0, -.136))), (.22, .22, .49), "palm_dark", 12, 7)
    for i in range(12):
        angle = math.tau * i / 12 + .12 * (i % 3)
        direction = Vector((math.cos(angle), math.sin(angle), 0))
        side = Vector((-direction.y, direction.x, 0))
        raised = i % 3 == 1
        reach = 2.02 + .33 * math.sin(i * 4.39)
        lift = 1.04 if raised else .75
        drop = .63 if raised else 1.18

        def frond(t):
            return crown + direction * (reach * t) + Vector((0, 0, .09 + lift * math.sin(t * math.pi) - drop * t * t))

        for j in range(8):
            a, b = frond(j / 8), frond((j + 1) / 8)
            mesh.tube(a, b, .035 * (1 - j / 9), "palm_young", .031 * (1 - j / 9), sides=6, cap=False)
        for j in range(1, 12):
            t = j / 12
            middle = frond(t)
            width = .54 * math.sin(math.pi * (t ** .83)) + .05
            for sign in (-1, 1):
                tip = middle + side * (sign * width) + direction * (.20 + .34 * t) - Vector((0, 0, .20 + .14 * t))
                ridge = middle.lerp(tip, .51) + Vector((0, 0, .07))
                base1 = frond(t - .036)
                base2 = frond(t + .039)
                mat = "palm_dark" if (i + j + sign) % 5 == 0 else "palm_light" if i % 3 else "palm_young"
                mesh.polygon([tuple(base1), tuple(ridge), tuple(base2)], mat, two_sided=True)
                mesh.polygon([tuple(base2), tuple(ridge), tuple(tip)], mat, two_sided=True)
                mesh.polygon([tuple(tip), tuple(ridge), tuple(base1)], mat, two_sided=True)
    for angle in (0, 1.8, 3.4, 5.2):
        mesh.ellipsoid(tuple(crown + Vector((.17 * math.cos(angle), .17 * math.sin(angle), -.19))),
                       (.103, .105, .142), "bark", 8, 5)


def pine(mesh):
    mesh.tube((0, 0, 0), (.075, -.085, 7.32), .23, "bark", .067, 10)
    mesh.tube((0, 0, .07), (.03, -.03, 1.5), .23, "bark_light", .165, 10)
    for tier in range(7):
        z = 1.69 + .765 * tier
        radius = 2.00 - .22 * tier
        tip_z = z + 2.16 - .105 * tier
        vertices = []
        sides = 16
        for tier_z, scale in ((z, .67), (z + .25, 1), (z + .57, .76), (tip_z, .09)):
            for i in range(sides):
                angle = math.tau * i / sides + tier * .39
                scatter = 1 + .17 * math.sin(i * 6.19 + tier * 4) + .13 * (-1) ** i
                vertices.append((.055 * tier + math.cos(angle) * radius * scale * scatter,
                                 -.023 * tier + math.sin(angle) * radius * scale * scatter,
                                 tier_z + math.sin(i * 1.7 + tier) * (1 - tier / 9) * .17))
        key = "pine_dark" if tier % 3 != 2 else "pine_light"
        for base in (0, sides, sides * 2):
            for i in range(sides):
                j = (i + 1) % sides
                mat = "pine_light" if base > 0 and (i + tier) % 5 == 0 else key
                mesh.polygon([vertices[base + i], vertices[base + j], vertices[base + j + sides],
                              vertices[base + i + sides]], mat)
        mesh.polygon(list(reversed(vertices[:sides])), key)
        mesh.polygon(vertices[-sides:], key)


def rally_marker(mesh):
    for x in (-.58, .58):
        mesh.box((x, .013, .052), (.24, .20, .104), "cement", .025)
        mesh.box((x, .042, .815), (.078, .076, 1.55), "hardware", .012)
    mesh.box((0, -.02, 1.31), (1.65, .114, .76), "dark", .060)
    mesh.box((0, -.086, 1.31), (1.52, .034, .64), "white", .035)
    polygon = [(-.54, 1.25), (-.54, 1.43), (.06, 1.43), (.06, 1.59),
               (.55, 1.34), (.06, 1.09), (.06, 1.25)]
    mesh.polygon([(x, -.107, z) for x, z in polygon], "fabric_coral", two_sided=True)
    mesh.box((-.38, -.02, .819), (.71, .093, .19), "dark", .018)
    mesh.text("RALLY", (-.38, -.069, .776), .117, "white")


def race_barrier(mesh):
    mesh.box((0, 0, .114), (2.18, .70, .178), "red", .065)
    mesh.box((0, 0, .432), (2.10, .44, .60), "red", .090)
    mesh.box((0, 0, .737), (1.93, .40, .086), "red", .027)
    for x in (-.72, .72):
        mesh.box((x, 0, .074), (.51, .77, .148), "red", .052)
    for side in (-1, 1):
        for x in (-.69, 0, .69):
            mesh.box((x, side * .221, .434), (.57, .037, .192), "dark", .015)
            for i in range(5):
                x2 = x - .22 + i * .11
                mesh.box((x2, side * .243, .437), (.104, .017, .10), "white" if i % 2 else "red", .004)
        mesh.box((0, side * .343, .193), (1.52, .033, .047), "white", .008)
    for side in (-1, 1):
        mesh.box((side * 1.03, 0, .497), (.194, .23, .23), "hardware", .025)
