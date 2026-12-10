"""Prepare stable-name FBX meshes and baked Standard PBR maps for Unity.

Only writes the staging directory. Installation is performed by the Unity tool.
"""
import hashlib
import json
from pathlib import Path
import re
import shutil
import sys

import bpy
import numpy as np

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[1]
OUT = ROOT / 'Art/AuroraIsland/Realism-Review'
STAGE = OUT / 'Unity-Ready'
sys.dont_write_bytecode = True
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
sys.path.insert(0, str(TOOLS))
sys.path.insert(0, str(Path.home() / 'AppData/Local/Temp/opencode/aurora-art-deps'))
from PIL import Image
from aurora_realism_materials import category


def srgb(v):
    return np.where(v <= .0031308, v * 12.92, 1.055 * np.maximum(v, 0) ** (1 / 2.4) - .055)


def safe_id(key):
    return 'AR_' + re.sub('[^A-Za-z0-9_]', '_', key) + '_' + hashlib.sha1(key.encode()).hexdigest()[:7]


def texture_bake(key, mat, sources):
    bsdf = mat.node_tree.nodes.get('Principled BSDF')
    color = np.array(mat.diffuse_color[:3], dtype=np.float32)
    roughness = float(bsdf.inputs['Roughness'].default_value)
    metallic = float(bsdf.inputs['Metallic'].default_value)
    name = safe_id(key)
    kind = category(key)
    row = dict(key=key, sourceName=name, legacyName=mat.get('legacy_name', key), kind=kind,
               color=[float(v) for v in srgb(color)] + [1], metallic=metallic, roughness=roughness,
               emission=float(bsdf.inputs['Emission Strength'].default_value), tileMetres=1,
               albedo='', normal='', mask='')
    if key[0].isupper():
        row['legacyName'] = 'AA_' + key
    if key == 'pine_spray':
        atlas = name + '_BaseColor.png'
        shutil.copyfile(OUT / 'Textures/Aurora-Pine-Spray.png', STAGE / 'Textures' / atlas)
        row.update(kind='needle', albedo=atlas, color=[1, 1, 1, 1], roughness=.62)
        return row
    source = next((r for r in sources.values() if r['asset'] == mat.get('pbr_source')), None)
    if source:
        photo = np.asarray(Image.open(OUT / source['maps']['color']['file']).convert('RGB'), dtype=np.float32) / 255
        rgb = np.where(photo <= .04045, photo / 12.92, ((photo + .055) / 1.055) ** 2.4)
        grey = rgb @ np.array([.2126, .7152, .0722], dtype=np.float32)
        low_value, high_value = (.006, .16) if kind == 'wood' else (.08, .72)
        fac = np.clip((grey - low_value) / (high_value - low_value), 0, 1)
        low = .52 if kind in ('wood', 'bark', 'rock') else .74
        high = 1.35 if kind in ('wood', 'bark') else 1.13
        light = color * low
        dark = np.minimum(color * high, .9)
        tinted = light[None, None, :] + (dark - light)[None, None, :] * fac[:, :, None]
        pixels = np.uint8(np.clip(srgb(tinted), 0, 1) * 255 + .5)
        albedo = name + '_BaseColor.png'
        Image.fromarray(pixels).save(STAGE / 'Textures' / albedo, compress_level=1)
        normal = 'AR_' + source['asset'] + '_Normal.jpg'
        if not (STAGE / 'Textures' / normal).exists():
            shutil.copyfile(OUT / source['maps']['normal']['file'], STAGE / 'Textures' / normal)
        rough = np.asarray(Image.open(OUT / source['maps']['roughness']['file']).convert('L'), dtype=np.float32) / 255
        lower, upper = (.36, .7) if kind == 'wood' else (.58, .94)
        rough = lower + rough * (upper - lower)
        mask = np.zeros((*rough.shape, 4), dtype=np.uint8)
        mask[:, :, 0] = int(metallic * 255)
        mask[:, :, 3] = np.uint8((1 - rough) * 255)
        mask_name = 'AR_' + source['asset'] + '_' + kind + '_' + str(int(metallic * 255)) + '_MetallicSmoothness.png'
        if not (STAGE / 'Textures' / mask_name).exists():
            Image.fromarray(mask).save(STAGE / 'Textures' / mask_name, compress_level=1)
        row.update(albedo=albedo, normal=normal, mask=mask_name,
                   tileMetres=float(mat.get('real_world_tile_metres', source['tile_metres'])))
    return row


def main():
    bpy.ops.wm.open_mainfile(filepath=str(OUT / 'Aurora-Environment-Review.blend'))
    for directory in ('Models', 'Textures'):
        (STAGE / directory).mkdir(parents=True, exist_ok=True)
    sources = json.loads((OUT / 'Material-Sources.json').read_text('utf-8'))
    catalog = json.loads((OUT / 'Catalog.json').read_text('utf-8'))
    materials = [m for m in bpy.data.materials if m.name.startswith('AR · ') and m.users > 0]
    selected = set()
    if '--only' in sys.argv:
        selected = set(sys.argv[sys.argv.index('--only') + 1].split(','))
    previous = json.loads((STAGE / 'Manifest.json').read_text('utf-8')) if selected else None
    material_rows = [] if previous is None else previous['materials']
    for mat in materials:
        key = mat.get('aurora_key', mat.name[5:])
        if previous is None:
            row = texture_bake(key, mat, sources)
            material_rows.append(row)
            print('MATERIAL_STAGED', key, flush=True)
        else:
            row = next((r for r in material_rows if r['key'] == key), None)
            if row is None:
                row = texture_bake(key, mat, sources)
                material_rows.append(row)
        if key[0].isupper():
            row['legacyName'] = 'AA_' + key
        mat.name = row['sourceName']
    models = [] if previous is None else [r for r in previous['models'] if r['id'] not in selected]
    for row in catalog:
        key = row['id']
        if selected and key not in selected:
            continue
        col = bpy.data.collections[row['collection']]
        objects = list(col.objects)
        airport = key.startswith('Airport_')
        filename = 'AA_' + key[8:] if airport else key
        if airport:
            for anchor, pos in [('Origin', (0, 0, 0)), ('AxisX', (1, 0, 0)), ('AxisY', (0, 1, 0)), ('AxisZ', (0, 0, 1))]:
                obj = bpy.data.objects.new(filename + '_' + anchor, None)
                col.objects.link(obj)
                obj.location = pos
                objects.append(obj)
        else:
            root = bpy.data.objects.new(key, None)
            col.objects.link(root)
            objects.append(root)
            for obj in objects:
                if obj.type == 'MESH':
                    obj.name = key + ' · Mesh'
                    obj.data.name = key + ' · Mesh'
                    obj.parent = root
            if key == 'Traffic_Signal':
                obj = next(o for o in objects if o.type == 'MESH')
                by_key = {m['key']: bpy.data.materials[m['sourceName']] for m in material_rows}
                order = ['cement', 'dark', 'recess', 'reflect_green', 'reflect_amber', 'reflect_red', 'hardware']
                previous = list(obj.data.materials)
                keys = [next(m['key'] for m in material_rows if m['sourceName'] == mat.name) for mat in previous]
                polygon_materials = [keys[p.material_index] for p in obj.data.polygons]
                obj.data.materials.clear()
                order += [k for k in keys if k not in order]
                for k in order:
                    obj.data.materials.append(by_key[k])
                for polygon, k in zip(obj.data.polygons, polygon_materials):
                    polygon.material_index = order.index(k)
        bpy.ops.object.select_all(action='DESELECT')
        for obj in objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objects[0]
        path = STAGE / 'Models' / (filename + '.fbx')
        bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, object_types={'MESH', 'EMPTY'},
            axis_forward='-Z', axis_up='Y', global_scale=1, apply_unit_scale=True,
            apply_scale_options='FBX_SCALE_UNITS', mesh_smooth_type='FACE',
            use_mesh_modifiers=True, add_leaf_bones=False, bake_anim=False, use_custom_props=True)
        destination = ('Assets/05_DiaHinh/AuroraAirport/Models/' if airport else 'Assets/05_DiaHinh/Art/') + filename + '.fbx'
        models.append(dict(id=key, file=filename + '.fbx', destination=destination,
                           sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                           oldSha256=hashlib.sha256((ROOT / destination).read_bytes()).hexdigest(),
                           triangles=row['triangles']))
        print('STAGED', key, flush=True)
    manifest = dict(models=models, materials=material_rows, sourceBlend='Aurora-Environment-Review.blend',
                    authorization='User requested direct integration; no approval wait.', schemaVersion=1)
    (STAGE / 'Manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), 'utf-8')
    print('UNITY_STAGE_COMPLETE', len(models), len(material_rows), flush=True)


if __name__ == '__main__':
    main()
