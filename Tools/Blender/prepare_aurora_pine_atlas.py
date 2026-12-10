"""Original needle spray atlas, generated locally from observed pine branching."""
import math
from pathlib import Path
import random
import sys

sys.path.insert(0, str(Path.home() / 'AppData/Local/Temp/opencode/aurora-art-deps'))
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[2] / 'Art/AuroraIsland/Realism-Review/Textures'


def main():
    scale = 2
    image = Image.new('RGBA', (512 * scale, 1024 * scale), (59, 77, 37, 0))
    draw = ImageDraw.Draw(image)
    rng = random.Random(55215)
    for index in range(180):
        t = rng.uniform(.04, .98)
        x = .5 + .014 * math.sin(t * 11)
        y = .95 - t * .84
        spread = .36 * math.sin(math.pi * t ** .65) + .065
        side = -1 if index % 2 else 1
        reach = spread * rng.uniform(.65, 1)
        tip_x, tip_y = x + side * reach, y - rng.uniform(.04, .19)
        shade = rng.uniform(.65, 1.10)
        color = tuple(int(v * shade) for v in (89, 111, 52)) + (255,)
        # Slightly curved needles with pointed ends, in three-needle fascicles.
        for fascicle in range(3):
            lift = (fascicle - 1) * .014
            points = [(x * 512 * scale, y * 1024 * scale),
                      ((x + tip_x) * .5 * 512 * scale, ((y + tip_y) * .5 - .018 + lift) * 1024 * scale),
                      (tip_x * 512 * scale, (tip_y + lift) * 1024 * scale)]
            draw.line(points, fill=color, width=rng.choice((2, 3)) * scale)
    draw.line([(256 * scale, 980 * scale), (256 * scale, 35 * scale)], fill=(102, 82, 48, 255), width=3 * scale)
    image = image.resize((512, 1024), Image.Resampling.LANCZOS)
    image.save(OUT / 'Aurora-Pine-Spray.png', compress_level=3)
    print('PINE_ATLAS_READY')


if __name__ == '__main__':
    main()
