"""Street and circuit buildings for the Aurora kit. All dimensions are metres."""


def panel(mesh, x, y, z, width, height, glass="glass", frame="dark", divisions=2):
    mesh.box((x, y - .019, z), (width + .16, .14, height + .16), "recess", .025)
    mesh.box((x, y - .105, z), (width, .04, height), glass)
    mesh.box((x, y - .14, z + height / 2), (width + .10, .12, .058), frame)
    mesh.box((x, y - .14, z - height / 2), (width + .10, .12, .058), frame)
    for i in range(divisions + 1):
        xx = x - width / 2 + width * i / divisions
        mesh.box((xx, y - .14, z), (.055, .12, height), frame)
    if height > 1.5:
        mesh.box((x, y - .13, z + height * .31), (width, .07, .038), frame)


def side_windows(mesh, x, stations, levels, width=.84, height=1.43):
    for z in levels:
        for i, y in enumerate(stations):
            mesh.box((x, y, z), (.105, width + .14, height + .14), "recess", .02)
            mesh.box((x + .065, y, z), (.045, width, height), "glass" if i % 2 else "glass_dark")
            for edge in (-1, 1):
                mesh.box((x + .097, y + edge * width / 2, z), (.065, .045, height), "dark")
            mesh.box((x + .10, y, z - height / 2), (.20, width + .19, .11), "cement")


def balcony(mesh, x, y, z, width, depth=.97, painted=False):
    front = y - depth
    mesh.box((x, y - depth / 2, z), (width, depth + .12, .19), "cement", .035)
    mesh.box((x, y - depth / 2, z + .105), (width - .1, depth, .045), "sandstone")
    rail_z = z + .91
    mesh.box((x, front, rail_z), (width, .056, .06), "dark", .012)
    for i in range(9):
        xx = x - width / 2 + .038 + (width - .076) * i / 8
        mesh.box((xx, front, z + .51), (.031, .031, .78), "dark")
    for side in (-1, 1):
        xx = x + side * (width / 2 - .03)
        mesh.box((xx, y - depth / 2, rail_z), (.053, depth, .054), "dark")
        for i in range(3):
            mesh.box((xx, y - depth * i / 3, z + .51), (.032, .032, .76), "dark")
    if painted:
        flower_box(mesh, x + width * .28, front + .18, z + .15, .68)


def flower_box(mesh, x, y, z, width):
    mesh.box((x, y, z + .15), (width, .29, .30), "roof", .05)
    for i in range(5):
        xx = x + width * (i / 4 - .5) * .81
        mesh.ellipsoid((xx, y, z + .38 + .035 * (i % 2)), (.107, .146, .14),
                       "palm_light" if i % 2 else "palm_dark", 7, 5)


def awning(mesh, x, y, z, width, depth, mat):
    for i in range(13):
        w = width / 13
        left = x - width / 2 + w * i
        key = mat if i % 2 == 0 else "limestone"
        mesh.polygon([(left, y - depth, z - .26), (left + w, y - depth, z - .26),
                      (left + w, y, z), (left, y, z)], key, two_sided=True)
        mesh.box((left + w / 2, y - depth, z - .32), (w, .055, .16), key, .012)
    mesh.tube((x - width / 2, y - depth, z - .25), (x + width / 2, y - depth, z - .25),
              .024, "dark", sides=8)
    for xx in (x - width / 2 + .13, x + width / 2 - .13):
        mesh.tube((xx, y, z - .53), (xx, y - depth, z - .24), .024, "hardware", sides=8)


def roof_tiles(mesh, width, depth, z, pitch=.31):
    x, y, rise = width / 2, depth / 2, pitch * depth / 2
    for side in (-1, 1):
        eave = y * side
        face = [(-x, eave, z), (x, eave, z), (x, 0, z + rise), (-x, 0, z + rise)]
        mesh.polygon(face if side < 0 else list(reversed(face)), "roof", two_sided=True)
        for i in range(26):
            xx = -x + width * i / 25
            mesh.tube((xx, eave, z + .035), (xx, 0, z + rise + .035), .044, "roof", sides=6)
        mesh.box((0, eave, z - .05), (width, .15, .14), "wood", .022)
    mesh.tube((-x, 0, z + rise + .04), (x, 0, z + rise + .04), .082, "roof", sides=8)
    for side in (-1, 1):
        gable = [(x * side, -y, z - .032), (x * side, y, z - .032), (x * side, 0, z + rise)]
        mesh.polygon(gable if side > 0 else list(reversed(gable)), "limestone")
        mesh.box((x * side, 0, z - .065), (.115, depth, .15), "wood", .025)


def townhouse(mesh, teal):
    wall = "plaster_teal" if teal else "plaster_peach"
    cloth = "fabric_teal" if teal else "fabric_coral"
    w, depth, y = 6.3, 8.4, -4.20
    mesh.box((0, 0, .13), (w + .24, depth + .32, .26), "sandstone", .035)
    mesh.box((0, 0, 1.52), (w, depth, 2.86), "limestone", .06)
    mesh.box((0, .04, 6.08), (w - .15, depth - .09, 6.36), wall, .07)
    mesh.box((0, 0, 2.99), (w + .13, depth + .12, .23), "warm_white", .03)
    mesh.box((0, 0, 6.20), (w + .03, depth + .08, .11), "warm_white", .025)
    mesh.box((0, 0, 9.23), (w + .28, depth + .31, .23), "warm_white", .035)
    roof_tiles(mesh, w + .68, depth + .66, 9.37, .22 if teal else .28)
    panel(mesh, -.86, y, 1.37, 2.99, 2.28, "glass_dark", "dark", 3)
    panel(mesh, 2.02, y, 1.27, 1.34, 2.11, "glass_light", "wood")
    mesh.box((2.35, y - .17, 1.11), (.038, .044, .32), "hardware", .008)
    awning(mesh, -.78, y - .18, 2.74, 4.4, .95, cloth)
    for side in (-1, 1):
        mesh.box((side * (w / 2 - .18), y + .025, 5.96), (.24, .20, 5.95), "warm_white", .025)
    for floor, z in enumerate((4.64, 7.72)):
        if (floor == 0) == teal:
            panel(mesh, 0, y + .03, z, 3.68, 2.03, "glass", "dark", 3)
            balcony(mesh, 0, y - .16, z - 1.06, 4.66, 1.04, True)
        else:
            for offset in (-1.38, 1.38):
                panel(mesh, offset, y + .03, z, 1.47, 1.75, "glass_light", "wood")
                mesh.box((offset, y - .18, z - .99), (1.77, .29, .14), "warm_white", .025)
                for side in (-1, 1):
                    xx = offset + side * .91
                    mesh.box((xx, y - .105, z), (.23, .09, 1.55), "wood", .022)
                    for i in range(9):
                        mesh.box((xx, y - .159, z - .65 + i * .16), (.19, .022, .024), "limestone")
    side_windows(mesh, w / 2 - .05, (-2.55, .35, 2.62), (4.68, 7.78))
    mesh.box((-.82, y - .16, 2.77), (1.93, .09, .35), "dark", .025)
    mesh.text("TIEM LUA" if teal else "NHA VUON", (-.82, y - .212, 2.68), .23, "white")
    flower_box(mesh, 2.58, y - .37, .26, .61)
    mesh.box((w / 2 - .27, y - .16, 1.91), (.16, .06, .20), "fabric_teal", .014)
    mesh.text("16" if teal else "18", (w / 2 - .27, y - .195, 1.86), .09, "white")


def bay_cafe(mesh):
    y = -3.6
    mesh.box((0, 0, .11), (9.0, 7.4, .22), "sandstone", .03)
    mesh.box((0, .12, 1.93), (8.73, 7.19, 3.58), "warm_white", .12)
    mesh.box((-.91, -.12, 3.73), (7.47, 6.67, .45), "plaster_teal", .08)
    mesh.box((.01, -.14, 4.02), (9.27, 7.54, .21), "warm_white", .04)
    for i in range(4):
        mesh.box((0, .08 + i * .06, 4.15 + i * .075), (9.06 - i * .39, 7.02 - i * .36, .10), "roof", .04)
    mesh.box((0, y - .14, 3.40), (6.2, .21, .51), "dark", .055)
    mesh.text("BAY  CAFE", (0, y - .26, 3.25), .44, "white")
    panel(mesh, -2.16, y, 1.55, 3.12, 2.49, "glass_light", "wood", 3)
    panel(mesh, 1.57, y, 1.61, 3.50, 2.63, "glass_dark", "dark", 3)
    awning(mesh, -2.02, y - .18, 2.96, 3.52, 1.13, "fabric_teal")
    awning(mesh, 1.77, y - .18, 2.96, 3.54, 1.13, "fabric_teal")
    for x in (-3.66, 3.33):
        flower_box(mesh, x, y - .62, .2, .67)
    side_windows(mesh, 4.34, (-1.96, .58, 2.50), (1.65,), width=1.45, height=2.37)
    mesh.box((3.5, -.20, 4.39), (1.02, 1.66, .36), "cement", .055)
    for y2 in (-.75, -.40, -.05, .30, .64):
        mesh.box((3.5, y2, 4.60), (.84, .04, .05), "hardware")


def harbour_market(mesh):
    y = -4.1
    mesh.box((0, 0, .14), (10.75, 8.45, .28), "sandstone", .05)
    mesh.box((0, .12, 2.07), (10.48, 8.16, 3.90), "limestone", .08)
    mesh.box((0, y - .035, 3.72), (10.53, .27, .61), "plaster_teal", .05)
    mesh.text("CHO BEN TAU", (0, y - .19, 3.56), .48, "white")
    roof_tiles(mesh, 11.13, 8.74, 4.07, .25)
    mesh.box((0, y - .78, 2.99), (10.69, 1.63, .16), "roof", .035)
    for i in range(28):
        mesh.box((-5.17 + .383 * i, y - .79, 3.086), (.044, 1.65, .054), "roof", .008)
    for x in (-4.92, -2.48, 0, 2.48, 4.92):
        mesh.box((x, y - 1.37, 1.59), (.18, .20, 2.65), "dark", .024)
    for i, x in enumerate((-3.71, -1.24, 1.24, 3.71)):
        panel(mesh, x, y, 1.52, 2.04, 2.38, ["glass_dark", "glass", "glass_light", "glass_dark"][i],
              "wood", 2)
        mesh.box((x, y - .20, .41), (2.11, .36, .16), "warm_white", .02)
    side_windows(mesh, 5.22, (-2.29, .26, 2.61), (2.43,), 1.18, 1.05)
    for x in (-4.3, 4.3):
        flower_box(mesh, x, y - 1.74, .22, .73)


def waterfront_hotel(mesh):
    w, y = 11.8, -4.65
    mesh.box((0, 0, .15), (w + .6, 9.6, .30), "sandstone", .07)
    mesh.box((0, 0, 1.82), (w, 9.3, 3.38), "limestone", .11)
    mesh.box((-.45, .19, 9.46), (10.83, 8.78, 12.05), "warm_white", .15)
    mesh.box((4.37, .43, 9.43), (2.94, 8.57, 11.94), "plaster_teal", .12)
    mesh.box((0, 0, 3.58), (w + .46, 9.62, .32), "sandstone", .065)
    mesh.box((-.2, .0, 15.63), (w + .26, 9.4, .28), "warm_white", .06)
    mesh.box((.17, 2.36, 16.18), (5.29, 3.27, 1.05), "cement", .13)
    for x in (-4.60, -.70, 3.98):
        panel(mesh, x, y, 1.79, 2.98 if x != -.70 else 3.53, 2.53, "glass_dark", "dark", 3)
    mesh.box((-.70, y - .66, 3.03), (4.21, 1.22, .21), "dark", .06)
    mesh.box((-.70, y - 1.22, 3.17), (4.21, .12, .30), "plaster_teal", .025)
    mesh.text("HOTEL AURORA", (-.70, y - 1.30, 3.09), .26, "white")
    for level, z in enumerate((5.03, 7.95, 10.86, 13.78)):
        mesh.box((-1.25, -4.40, z - 1.07), (8.92, .34, .21), "sandstone", .035)
        for i, x in enumerate((-4.4, -1.34, 1.76)):
            panel(mesh, x, -4.21, z, 2.18, 1.98, "glass_dark" if (level + i) % 3 == 0 else "glass",
                  "dark", 2)
            balcony(mesh, x, -4.36, z - 1.03, 2.70, .83, (i + level) % 2 == 0)
        panel(mesh, 4.64, -3.86, z + .02, 1.25, 2.32, "glass_light", "dark")
        for fin in (3.68, 5.44):
            mesh.box((fin, -4.05, z + .03), (.094, .39, 2.52), "wood", .019)
    side_windows(mesh, 5.87, (-2.43, -.13, 2.39), (4.98, 7.89, 10.80, 13.71), 1.09, 1.61)
    for x in (-3.65, -2.30, 2.72, 4.07):
        mesh.box((x, y - .42, .51), (.53, .52, .47), "sandstone", .07)
        mesh.ellipsoid((x, y - .42, 1.00), (.32, .30, .32), "palm_dark", 9, 6)


def pit_garage(mesh):
    y = -4.13
    mesh.box((0, 0, .14), (15.9, 8.48, .28), "cement", .055)
    mesh.box((0, .07, 2.61), (15.62, 8.14, 4.82), "warm_white", .11)
    mesh.box((0, .10, 5.02), (16.08, 8.50, .28), "dark", .06)
    mesh.box((0, y - .61, 4.45), (15.86, 1.42, .22), "dark", .04)
    mesh.box((0, y - 1.29, 4.45), (15.83, .10, .21), "fabric_coral", .025)
    mesh.box((4.87, .78, 5.73), (5.75, 4.87, 1.20), "cement", .10)
    mesh.box((4.86, -1.68, 5.76), (5.55, .11, .61), "glass_dark", .025)
    for i in range(5):
        mesh.box((2.39 + i * 1.25, -1.75, 5.76), (.049, .09, .67), "dark")
    mesh.box((4.88, .75, 6.39), (6.02, 5.04, .16), "warm_white", .03)
    mesh.tube((7.08, -1.02, 6.39), (7.08, -1.02, 7.02), .026, "hardware", sides=8)
    for i, x in enumerate((-4.88, -.28, 4.32)):
        mesh.box((x, y - .045, 1.91), (3.69, .18, 3.12), "dark", .04)
        mesh.box((x, y - .15, 1.90), (3.48, .10, 2.94), "hardware")
        for slat in range(12):
            mesh.box((x, y - .218, .59 + slat * .23), (3.49, .046, .036), "dark")
        mesh.box((x, y - .258, 2.56), (3.21, .060, .42), "glass_dark", .015)
        for ii in range(4):
            mesh.box((x - 1.16 + ii * .77, y - .293, 2.56), (.049, .054, .41), "dark")
        mesh.box((x, y - .23, 3.68), (1.04, .088, .38), "fabric_coral", .025)
        mesh.text(f"0{i + 1}", (x, y - .285, 3.58), .28, "white")
    for i in range(10):
        for j in range(2):
            key = "dark" if (i + j) % 2 else "white"
            mesh.box((-6.85 + i * .22, y - .065, 4.04 + j * .18), (.222, .04, .18), key)
    mesh.text("AURORA PIT", (1.28, y - .085, 4.00), .43, "dark")
    side_windows(mesh, 7.80, (-1.84, .81, 2.77), (2.67,), 1.18, .8)
