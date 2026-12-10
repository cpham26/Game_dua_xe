"""Bake tileable, 512px indirect-light cavity maps from the island's tangent normals."""
from pathlib import Path
import struct
import zlib

import bpy
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
TEXTURES = ROOT / 'Assets/05_DiaHinh/Realism/Textures'


def png_chunk(name, data):
    return struct.pack('>I', len(data)) + name + data + struct.pack('>I', zlib.crc32(name + data))


for source in sorted(TEXTURES.glob('*_Normal.jpg')):
    image = bpy.data.images.load(str(source), check_existing=False)
    image.colorspace_settings.name = 'Non-Color'
    image.scale(512, 512)
    pixels = np.empty(512 * 512 * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    normals = pixels.reshape(512,512,4)[:,:,:2] * 2 - 1
    # Blender reads bottom row first. Opposing normals point into a crevice.
    cavity = np.zeros((512,512), dtype=np.float32)
    for offset, weight in ((1,.48),(3,.34),(7,.18)):
        for axis, component in ((1,0),(0,1)):
            d = normals[:,:,component]
            inward = np.roll(d, offset, axis=axis) - np.roll(d, -offset, axis=axis)
            cavity += weight * np.maximum(inward,0)
    gray = np.uint8(255 * (1 - np.minimum(.58, .53*cavity)) + .5)
    rows = b''.join(b'\x00' + row.tobytes() for row in gray[::-1])
    header = struct.pack('>2I5B',512,512,8,0,0,0,0)
    output = source.with_name(source.name.replace('_Normal.jpg','_Cavity.png'))
    output.write_bytes(b'\x89PNG\r\n\x1a\n' + png_chunk(b'IHDR',header) +
                       png_chunk(b'IDAT',zlib.compress(rows,9)) + png_chunk(b'IEND',b''))
    bpy.data.images.remove(image)
    print(output.name, int(gray.min()), int(gray.max()))
