"""Model the four Aurora civic buildings in metres and export their game meshes."""

import math
from pathlib import Path
import sys

import bpy

TOOLS = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(TOOLS))
from aurora_buildings import panel, side_windows
from aurora_geometry import build_palette
from build_aurora_kit import export_asset


def sign(m, word, x, y, z, width, size, background="dark"):
    m.box((x, y, z), (width, .16, size * 1.47), background, .06)
    m.text(word, (x, y - .09, z - size * .32), size, "white", typeface=face)


def block(m, x, y, w, d, h, wall):
    m.box((x, y, h / 2), (w, d, h), wall, .055)
    m.box((x, y, .17), (w + .32, d + .32, .34), "sandstone", .04)
    m.box((x, y, h + .14), (w + .68, d + .68, .28), "warm_white", .045)


def shade(m, x, y, z, w, d, color):
    m.box((x, y, z), (w, d, .36), color, .07)
    for side in (-1, 1):
        m.tube((x + side * (w / 2 - .5), y - d / 2 + .5, 0),
               (x + side * (w / 2 - .5), y - d / 2 + .5, z), .16, "hardware", sides=10)


def school(m):
    block(m, 0, 3, 48, 13, 10.8, "limestone")
    for z in (1.75, 5.24, 8.79):
        for x in (-20, -14, -8, 8, 14, 20):
            panel(m, x, -3.51, z, 4.22, 1.96, divisions=3)
        m.box((0, -3.91, z + 1.36), (48.5, 1.05, .21), "roof", .03)
    # Raised central entrance, clock and colonnade.
    block(m, 0, -3.8, 8.9, 5.1, 12.65, "plaster_peach")
    panel(m, 0, -6.37, 1.7, 5.4, 3.0, divisions=4)
    shade(m, 0, -8.05, 3.7, 10.8, 3.8, "warm_white")
    sign(m, "TRƯỜNG THCS HẢI VÂN", 0, -6.46, 6, 8.5, .70)
    m.tube((0, -6.31, 9.65), (0, -6.59, 9.65), 1.32, "white", sides=32)
    m.box((0, -6.62, 10.03), (.10, .08, .80), "dark")
    m.box((.27, -6.64, 9.66), (.63, .08, .11), "dark")
    for side in (-1, 1):
        for y in (0, 4.2, 8):
            for z in (2, 5.4, 8.85):
                m.box((side * 24.02, y, z), (.12, 2.15, 1.68), "glass")
    # Schoolyard with a marked basketball court and two hoops to the east.
    x, y = 36, .4
    m.box((x, y, .045), (15.5, 27.8, .09), "plaster_teal", .035)
    for dx in (-7.1, 7.1):
        m.box((x + dx, y, .105), (.11, 26.5, .025), "white")
    for dy in (-13.2, 0, 13.2):
        m.box((x, y + dy, .106), (14.3, .11, .027), "white")
    for side in (-1, 1):
        yy = y + side * 13
        m.tube((x, yy + side, .08), (x, yy + side, 3.65), .094, "dark")
        m.tube((x, yy + side, 3.62), (x, yy, 3.53), .066, "hardware")
        m.box((x, yy, 3.52), (1.8, .13, 1.07), "warm_white")
        for i in range(16):
            a, b = math.tau * i / 16, math.tau * (i + 1) / 16
            m.tube((x + .24 * math.cos(a), yy - side * .36 + .24 * math.sin(a), 3.05),
                   (x + .24 * math.cos(b), yy - side * .36 + .24 * math.sin(b), 3.05), .025, "red", sides=6)
    # Front boundary has two pedestrian openings, at the lobby and at the marked crossing.
    for start, end in ((-24, -3), (3, 22.5), (27.5, 45)):
        length = end - start
        mid = (start + end) / 2
        m.box((mid, -17.7, .18), (length, .38, .36), "limestone", .045)
        for h in (.49, 1.33):
            m.box((mid, -17.7, h), (length, .075, .07), "plaster_teal")
        for i in range(math.ceil(length / .48)):
            m.box((start + .23 + i * .48, -17.7, .92), (.047, .055, .89), "dark")
        bays = math.ceil(length / 4)
        for i in range(bays + 1):
            m.box((start + length * i / bays, -17.7, .78), (.34, .42, 1.56), "plaster_peach", .04)


def hospital(m):
    block(m, 0, 2, 42, 17, 18.8, "warm_white")
    for floor in range(5):
        z = 2 + floor * 3.65
        for x in (-17, -10, 10, 17):
            panel(m, x, -6.51, z, 5.65, 2.0, "glass_light", divisions=3)
        m.box((0, -6.89, z + 1.33), (42.3, .86, .27), "plaster_teal")
    side_windows(m, 21, (-3, 2, 7), (2, 5.7, 9.4, 13, 16.6), width=3, height=2.0)
    block(m, 0, -5.3, 9.8, 6.9, 20.3, "glass_dark")
    for x in (-3.9, 0, 3.9):
        m.box((x, -8.82, 10.3), (.17, .14, 19.4), "hardware")
    for z in (3.9, 7.6, 11.3, 15):
        m.box((0, -8.87, z), (9.7, .12, .16), "hardware")
    sign(m, "BỆNH VIỆN ĐẢO AURORA", 0, -8.99, 13.5, 13.6, .94, "fabric_teal")
    # White medical cross on a teal panel above the main lobby.
    m.box((0, -8.95, 17.3), (3.35, .16, 3.35), "fabric_teal", .15)
    m.box((0, -9.06, 17.3), (.75, .09, 2.45), "white")
    m.box((0, -9.10, 17.3), (2.45, .09, .75), "white")
    panel(m, 0, -8.93, 1.62, 6.4, 2.9, divisions=4)
    shade(m, 0, -10.9, 4.3, 12, 5.1, "plaster_teal")
    block(m, 27, 1.1, 12.2, 14, 5.7, "limestone")
    panel(m, 27, -5.95, 1.72, 7.1, 3, divisions=4)
    shade(m, 27, -10, 4.5, 12.7, 9.1, "warm_white")
    sign(m, "CẤP CỨU  24/7", 27, -14.62, 4.52, 10.5, .82, "red")
    for x in (-12, 13):
        m.box((x, 3, 19.82), (5.5, 4.4, 1.7), "hardware", .09)


def fire_station(m):
    block(m, -5, 1, 24, 15, 7.3, "roof")
    for x in (-13, -5, 3):
        m.box((x, -6.56, 2.62), (6.25, .17, 5.15), "recess")
        m.box((x, -6.69, 2.53), (5.85, .09, 4.85), "red")
        for j in range(10):
            m.box((x, -6.76, .38 + .45 * j), (5.80, .055, .055), "roof")
        for dx in (-1.5, 0, 1.5):
            m.box((x + dx, -6.79, 3.24), (1.14, .05, .56), "glass_dark")
    sign(m, "CỨU HỎA  •  114", -5, -6.69, 6.25, 17, 1.20)
    block(m, 13, 1, 11.8, 15, 9.6, "limestone")
    for z in (2, 5.3, 8):
        panel(m, 13, -6.54, z, 8.8, 1.82, divisions=4)
    block(m, 17.1, 5.2, 5.5, 6.3, 16, "roof")
    for z in (8.7, 11.5, 14.3):
        panel(m, 17.1, 2.02, z, 3.1, 1.7)


def library(m):
    block(m, 0, 0, 29, 13, 7.7, "sandstone")
    for x in (-10.7, -5.4, 0, 5.4, 10.7):
        panel(m, x, -6.56, 3.35, 4.82, 5.6, "glass_dark", divisions=2)
    for x in (-13.55, -8.1, 8.1, 13.55):
        for dx in (-.66, 0, .66):
            m.box((x + dx, -7.21, 3.52), (.16, 1.33, 6.9), "wood", .028)
    shade(m, 0, -7.86, 6.93, 30.8, 4.6, "warm_white")
    sign(m, "THƯ VIỆN VEN VỊNH", 0, -10.24, 6.97, 13.8, .93)
    block(m, -7.4, 2.15, 14.3, 8.4, 11.25, "plaster_teal")
    for x in (-11.8, -7.45, -3.2):
        panel(m, x, -2.1, 9.5, 3.65, 1.85)
    for x in (-10.5, 10.5):
        m.box((x, -11.3, .43), (4.8, 1.05, .86), "sandstone", .12)
        m.box((x, -11.3, .88), (4.78, 1.12, .14), "wood", .035)


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    scene.name = "Công trình công cộng Aurora"
    scene.unit_settings.system = "METRIC"
    palette = build_palette()
    candidates = (Path("C:/Windows/Fonts/arialbd.ttf"), Path("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"))
    face = next((bpy.data.fonts.load(str(p)) for p in candidates if p.exists()), None)
    out = TOOLS.parents[1] / "Art" / "AuroraIsland"
    for i, (key, name, draw) in enumerate((
            ("Island_School", "Trường THCS Hải Vân", school), ("Island_Hospital", "Bệnh viện đảo Aurora", hospital),
            ("Fire_Station", "Trạm cứu hỏa", fire_station), ("Bay_Library", "Thư viện ven vịnh", library))):
        collection, root, row = export_asset(scene, out, key, name, "building", draw, palette)
        root.location = (90 * (i % 2), 50 * (i // 2), 0)
        collection.instance_offset = root.location
        print(row, flush=True)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.shading.color_type = "MATERIAL"
                area.spaces.active.region_3d.view_distance = 145
                area.spaces.active.region_3d.view_location = (44, 22, 4)
    bpy.ops.wm.save_as_mainfile(filepath=str(out / "Aurora-Civic.blend"))
