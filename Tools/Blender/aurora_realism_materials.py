"""Physical materials for the approval-only Aurora environment library."""
import json
import re
from pathlib import Path

import bpy

OUT = Path(__file__).resolve().parents[2] / 'Art/AuroraIsland/Realism-Review'


def linear(hex_color):
    rgb = [int(hex_color[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4 for c in rgb) + (1,)


def plain(name, color, roughness=.6, metal=0, emission=0):
    mat = bpy.data.materials.new('AR · ' + name)
    mat.use_nodes = True
    mat.diffuse_color = linear(color)
    p = mat.node_tree.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value = mat.diffuse_color
    p.inputs['Roughness'].default_value = roughness
    p.inputs['Metallic'].default_value = metal
    p.inputs['Emission Color'].default_value = mat.diffuse_color
    p.inputs['Emission Strength'].default_value = emission
    return mat


def category(key):
    k = key.lower()
    if 'glass' in k or k == 'skylight':
        return 'glass'
    if 'water' in k and 'foam' not in k and 'highlight' not in k and 'shallow' not in k:
        return 'water'
    if k in ('bark', 'bark_light', 'pine_trunk', 'coconut_trunk'):
        return 'bark'
    if any(s in k for s in ('leaf', 'pine_dark', 'pine_light', 'palm_')):
        return 'leaf'
    if any(s in k for s in ('wood', 'timber', 'shutter', 'cedar')):
        return 'wood'
    if k == 'roof' or 'terracotta' in k or k == 'brick_warm':
        return 'clay'
    if any(s in k for s in ('granite', 'rock', 'moss')):
        return 'rock'
    if k in ('limestone', 'sandstone', 'marble'):
        return 'stone'
    if 'asphalt' in k or k in ('shoulder', 'skid'):
        return 'asphalt'
    if any(s in k for s in ('grass', 'turf', 'dirt')):
        return 'ground'
    if any(s in k for s in ('cement', 'concrete', 'pavement', 'track_apron')):
        return 'concrete'
    if k in ('warm_white', 'whitepaint', 'terminalwall', 'cream', 'pastel_peach', 'mint') or 'plaster' in k:
        return 'plaster'
    if any(s in k for s in ('fabric', 'cotton', 'soft_pad')):
        return 'fabric'
    return 'metal_or_paint'


def texture_nodes(mat, source, tile_metres, tint, kind):
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    p = nodes.get('Principled BSDF')
    coords = nodes.new('ShaderNodeTexCoord')
    scale = nodes.new('ShaderNodeVectorMath')
    scale.operation = 'SCALE'
    scale.inputs[3].default_value = 1 / tile_metres
    links.new(coords.outputs['UV'], scale.inputs[0])
    maps = {}
    for channel in ('color', 'normal', 'roughness'):
        node = nodes.new('ShaderNodeTexImage')
        path = OUT / source['maps'][channel]['file']
        node.image = bpy.data.images.load(str(path), check_existing=True)
        if channel != 'color':
            node.image.colorspace_settings.name = 'Non-Color'
        node.label = source['asset'] + ' · ' + channel
        links.new(scale.outputs['Vector'], node.inputs['Vector'])
        maps[channel] = node
    # Keep Aurora's paint identity while inheriting scanned surface variation.
    bw = nodes.new('ShaderNodeRGBToBW')
    links.new(maps['color'].outputs['Color'], bw.inputs[0])
    ramp = nodes.new('ShaderNodeValToRGB')
    low = .52 if kind in ('wood', 'bark', 'rock') else .74
    high = 1.35 if kind in ('wood', 'bark') else 1.13
    ramp.color_ramp.elements[0].position = .006 if kind == 'wood' else .08
    ramp.color_ramp.elements[0].color = tuple(max(.003, c * low) for c in tint[:3]) + (1,)
    ramp.color_ramp.elements[1].position = .16 if kind == 'wood' else .72
    ramp.color_ramp.elements[1].color = tuple(min(.9, c * high) for c in tint[:3]) + (1,)
    links.new(bw.outputs[0], ramp.inputs[0])
    links.new(ramp.outputs['Color'], p.inputs['Base Color'])
    rough = nodes.new('ShaderNodeMapRange')
    rough.inputs['To Min'].default_value = .36 if kind == 'wood' else .58
    rough.inputs['To Max'].default_value = .7 if kind == 'wood' else .94
    links.new(maps['roughness'].outputs['Color'], rough.inputs['Value'])
    links.new(rough.outputs['Result'], p.inputs['Roughness'])
    normal = nodes.new('ShaderNodeNormalMap')
    normal.inputs['Strength'].default_value = .5 if kind == 'plaster' else .72
    links.new(maps['normal'].outputs['Color'], normal.inputs['Color'])
    links.new(normal.outputs[0], p.inputs['Normal'])
    mat['pbr_source'] = source['asset']
    mat['source_license'] = 'CC0-1.0'
    mat['real_world_tile_metres'] = tile_metres


def enhance_palette(original):
    sources = json.loads((OUT / 'Material-Sources.json').read_text('utf-8'))
    result = {}
    for key, old in original.items():
        mat = old.copy()
        mat.name = 'AR · ' + key
        mat['aurora_key'] = key
        mat['legacy_name'] = re.sub(r'\.\d{3}$', '', old.name)
        nodes, links = mat.node_tree.nodes, mat.node_tree.links
        nodes.clear()
        out = nodes.new('ShaderNodeOutputMaterial')
        p = nodes.new('ShaderNodeBsdfPrincipled')
        links.new(p.outputs[0], out.inputs[0])
        oldp = old.node_tree.nodes.get('Principled BSDF')
        color = tuple(old.diffuse_color)
        mat.diffuse_color = color
        p.inputs['Base Color'].default_value = color
        p.inputs['Roughness'].default_value = oldp.inputs['Roughness'].default_value
        p.inputs['Metallic'].default_value = min(.92, oldp.inputs['Metallic'].default_value)
        p.inputs['Emission Color'].default_value = color
        p.inputs['Emission Strength'].default_value = min(2, oldp.inputs['Emission Strength'].default_value)
        kind = category(key)
        if kind == 'glass':
            p.inputs['Base Color'].default_value = (.78, .89, .91, 1)
            p.inputs['Metallic'].default_value = 0
            p.inputs['Roughness'].default_value = .075 if 'dark' not in key.lower() else .11
            p.inputs['Transmission Weight'].default_value = .94
            p.inputs['IOR'].default_value = 1.46
            p.inputs['Coat Weight'].default_value = .16
            p.inputs['Emission Strength'].default_value = 0
        elif kind == 'water':
            p.inputs['Base Color'].default_value = (.11, .40, .39, 1)
            p.inputs['Transmission Weight'].default_value = .8
            p.inputs['IOR'].default_value = 1.333
            p.inputs['Metallic'].default_value = 0
            p.inputs['Roughness'].default_value = .12
            p.inputs['Emission Strength'].default_value = 0
        elif kind == 'leaf':
            p.inputs['Roughness'].default_value = .56
            p.inputs['Subsurface Weight'].default_value = .035
            trans = nodes.new('ShaderNodeBsdfTranslucent')
            trans.inputs[0].default_value = tuple(c * .75 for c in color[:3]) + (1,)
            mix = nodes.new('ShaderNodeMixShader')
            mix.inputs[0].default_value = .22
            links.new(p.outputs[0], mix.inputs[1])
            links.new(trans.outputs[0], mix.inputs[2])
            links.new(mix.outputs[0], out.inputs[0])
        elif kind in sources or kind in ('stone', 'clay'):
            source_key = 'plaster' if kind == 'clay' else 'wood_grain' if kind == 'wood' else kind
            if key == 'pine_trunk':
                source_key = 'pine_bark'
            if key == 'coconut_trunk':
                source_key = 'palm_bark'
            source = sources[source_key]
            tile = .8 if kind == 'clay' else source['tile_metres']
            texture_nodes(mat, source, tile, color, kind)
        else:
            tex = nodes.new('ShaderNodeTexNoise')
            tex.inputs['Scale'].default_value = 180 if kind == 'fabric' else 90
            tex.inputs['Detail'].default_value = 2
            bump = nodes.new('ShaderNodeBump')
            bump.inputs['Strength'].default_value = .18
            bump.inputs['Distance'].default_value = .0018 if kind == 'fabric' else .0005
            links.new(tex.outputs['Fac'], bump.inputs['Height'])
            links.new(bump.outputs[0], p.inputs['Normal'])
        if kind == 'water':
            noise = nodes.new('ShaderNodeTexNoise')
            noise.inputs['Scale'].default_value = 26
            noise.inputs['Roughness'].default_value = .65
            bump = nodes.new('ShaderNodeBump')
            bump.inputs['Distance'].default_value = .017
            bump.inputs['Strength'].default_value = .3
            links.new(noise.outputs['Fac'], bump.inputs['Height'])
            links.new(bump.outputs[0], p.inputs['Normal'])
        result[key] = mat
    for key, color, rough, metal, emit in [
        ('room', '56534A', .84, 0, 0), ('linen', 'C8BD9D', .94, 0, 0),
        ('ceramic', 'E0D8C5', .25, 0, 0), ('book_blue', '2B4859', .82, 0, 0),
        ('book_red', '9F5944', .8, 0, 0), ('soil', '38332A', 1, 0, 0),
        ('warm_led', 'FFE5B3', .25, 0, 1.5), ('rubber_gasket', '161C1C', .7, 0, 0),
        ('leaf_olive', '607544', .57, 0, 0), ('leaf_green', '3F6135', .58, 0, 0),
        ('leaf_sun', '7B8E50', .56, 0, 0), ('petal', 'C5646B', .57, 0, 0),
        ('clay_light', 'AC6F50', .84, 0, 0), ('clay_dark', '784535', .88, 0, 0),
        ('clay_mid', '95553C', .87, 0, 0),
    ]:
        result[key] = plain(key, color, rough, metal, emit)
        result[key]['aurora_key'] = key
    for key in ('leaf_olive', 'leaf_green', 'leaf_sun'):
        mat = result[key]
        n, l = mat.node_tree.nodes, mat.node_tree.links
        p = n.get('Principled BSDF')
        p.inputs['Subsurface Weight'].default_value = .025
        trans = n.new('ShaderNodeBsdfTranslucent')
        trans.inputs[0].default_value = mat.diffuse_color
        mix = n.new('ShaderNodeMixShader')
        mix.inputs[0].default_value = .28
        l.new(p.outputs[0], mix.inputs[1])
        l.new(trans.outputs[0], mix.inputs[2])
        l.new(mix.outputs[0], n.get('Material Output').inputs[0])
    spray = plain('pine_spray', '536738', .62)
    spray['aurora_key'] = 'pine_spray'
    spray['legacy_name'] = 'Lá kim thông ba lá'
    n, l = spray.node_tree.nodes, spray.node_tree.links
    p = n.get('Principled BSDF')
    texture = n.new('ShaderNodeTexImage')
    texture.image = bpy.data.images.load(str(OUT / 'Textures/Aurora-Pine-Spray.png'), check_existing=True)
    l.new(texture.outputs['Color'], p.inputs['Base Color'])
    l.new(texture.outputs['Alpha'], p.inputs['Alpha'])
    result['pine_spray'] = spray
    return result
